using Lms.Infrastructure.Persistence;
using Lms.Modules.Assessment.Application;
using Lms.Modules.Assessment.Domain;
using Lms.Modules.Learning.Domain;
using Lms.Modules.Organization.Application;
using Lms.Modules.Organization.Domain;
using Lms.Modules.Training.Application;
using Lms.SharedKernel.Errors;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Lms.IntegrationTests;

[Collection(DbCollection.Name)]
public class TenantIsolationTests(LmsFixture f)
{
    [Fact]
    public async Task NewTenant_SeesOnlyItsOwnData()
    {
        Guid otherId;
        await using (var s = f.Scope())
        {
            var tenant = await s.ServiceProvider.GetRequiredService<TenantService>()
                .CreateAsync("it-iso", "Công ty Kiểm thử", "admin@iso.vn", "Quản trị ISO", "Iso@2026x", null);
            otherId = tenant.Id;
        }

        await using (var s = f.Scope(otherId))
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            Assert.Equal(["admin@iso.vn"], await db.Set<User>().Select(u => u.Email).ToListAsync());
            Assert.Equal(0, await db.Set<Course>().CountAsync());
            Assert.True(await db.Set<User>().IgnoreQueryFilters().CountAsync() > 1); // dữ liệu demo vẫn còn, chỉ bị lọc
        }

        await using (var s = f.Scope())
        {
            var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
            Assert.DoesNotContain("admin@iso.vn", await db.Set<User>().Select(u => u.Email).ToListAsync());
            Assert.Equal(3, await db.Set<Course>().CountAsync());
        }
    }

    [Fact]
    public async Task Insert_GetsCurrentTenantAutomatically()
    {
        await using var s = f.Scope();
        var db = s.ServiceProvider.GetRequiredService<LmsDbContext>();
        var jt = new JobTitle { Code = "IT-AUTO", Name = "Kiểm thử gán tenant" };
        db.Add(jt);
        await db.SaveChangesAsync();
        Assert.Equal(f.DemoTenantId, jt.TenantId);
    }
}

[Collection(DbCollection.Name)]
public class AuthTests(LmsFixture f)
{
    [Fact]
    public async Task FiveWrongPasswords_LockAccount_EvenForCorrectPassword()
    {
        await using var s = f.Scope();
        var auth = s.ServiceProvider.GetRequiredService<AuthService>();
        var tenant = (await auth.FindTenantByCodeAsync("demo"))!;
        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
            Assert.False((await auth.PasswordSignInAsync(tenant, "em@demo.vn", "SaiMatKhau1")).Success);
        var result = await auth.PasswordSignInAsync(tenant, "em@demo.vn", LmsFixture.DemoPassword);
        Assert.False(result.Success);
        Assert.Contains("tạm khoá", result.Error);
    }

    [Fact]
    public async Task PasswordReset_WorksOnce_AndUnlocks()
    {
        Guid tenantId, userId; string stamp;
        await using (var s = f.Scope())
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            var tenant = (await auth.FindTenantByCodeAsync("demo"))!;
            Assert.Null(await auth.FindUserForPasswordResetAsync(tenant, "khongtontai@demo.vn"));
            var user = (await auth.FindUserForPasswordResetAsync(tenant, "BINH@demo.vn"))!;
            (tenantId, userId, stamp) = (user.TenantId, user.Id, user.SecurityStamp);
            await auth.ResetPasswordAsync(tenantId, userId, stamp, "MoiMoi@2026");
            Assert.True((await auth.PasswordSignInAsync(tenant, "binh@demo.vn", "MoiMoi@2026")).Success);
        }
        await using (var s = f.Scope())
        {
            var auth = s.ServiceProvider.GetRequiredService<AuthService>();
            // Link cũ (stamp cũ) không dùng lại được
            await Assert.ThrowsAsync<ValidationException>(() => auth.ResetPasswordAsync(tenantId, userId, stamp, "KhacNua@2026"));
            // Mật khẩu yếu bị từ chối
            var fresh = await f.DemoUserAsync("binh@demo.vn");
            await Assert.ThrowsAsync<ValidationException>(() => auth.ResetPasswordAsync(tenantId, userId, fresh.SecurityStamp, "yeu"));
            // Trả lại mật khẩu demo
            await auth.ResetPasswordAsync(tenantId, userId, fresh.SecurityStamp, LmsFixture.DemoPassword);
        }
    }
}

[Collection(DbCollection.Name)]
public class CertificateTests(LmsFixture f)
{
    [Fact]
    public async Task Revoke_ShowsOnPublicVerify_AndRestore()
    {
        var user = await f.DemoUserAsync("an@demo.vn");
        string code; Guid id;
        await using (var s = f.Scope())
        {
            var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
            var cert = await certs.IssueAsync(user.Id, CertificateSource.Course, Guid.NewGuid(), Guid.NewGuid(), "Chứng chỉ kiểm thử", 90, null);
            (code, id) = (cert.Code, cert.Id);
            await Assert.ThrowsAsync<ValidationException>(() => certs.RevokeAsync(id, "  "));
            await certs.RevokeAsync(id, "Cấp nhầm");
        }
        await using (var s = f.Scope(Guid.Empty)) // trang tra cứu công khai: chưa đăng nhập, không có tenant
        {
            var result = await s.ServiceProvider.GetRequiredService<CertificateService>().VerifyAsync(code.ToLowerInvariant());
            Assert.NotNull(result);
            Assert.True(result!.Value.Cert.Revoked);
            Assert.Equal("Cấp nhầm", result.Value.Cert.RevokedReason);
        }
        await using (var s = f.Scope())
        {
            var certs = s.ServiceProvider.GetRequiredService<CertificateService>();
            await certs.RestoreAsync(id);
            var page = await certs.SearchAsync(code, revoked: false, 1);
            Assert.Single(page.Items);
            var notes = await s.ServiceProvider.GetRequiredService<LmsDbContext>().Set<Lms.Modules.Engagement.Domain.Notification>()
                .Where(n => n.UserId == user.Id).Select(n => n.Title).ToListAsync();
            Assert.Contains("Chứng chỉ đã bị thu hồi", notes);
        }
    }
}

[Collection(DbCollection.Name)]
public class AssignmentTests(LmsFixture f)
{
    [Fact]
    public async Task Sync_IsIdempotent_AndComplianceCountsTargets()
    {
        await using var s = f.Scope();
        var assignments = s.ServiceProvider.GetRequiredService<AssignmentService>();
        var a = (await assignments.ListAsync()).First(x => x.Title == "An toàn thông tin bắt buộc 2026");
        Assert.True(a.Assigned > 0);
        var again = await assignments.SyncAsync(a.Id);
        Assert.Equal(0, again.Added);

        var report = await s.ServiceProvider.GetRequiredService<ComplianceReportService>().BuildAsync(new ComplianceFilter(a.Id, null));
        Assert.Equal(a.Assigned, report.Totals.Total - report.Totals.Exempt);
        Assert.All(report.Rows, r => Assert.Equal("An toàn thông tin bắt buộc 2026", r.AssignmentTitle));
    }
}

[Collection(DbCollection.Name)]
public class HistoryReportTests(LmsFixture f)
{
    [Fact]
    public async Task CurrentPeriod_MatchesLiveComplianceReport()
    {
        await using var s = f.Scope();
        var reports = s.ServiceProvider.GetRequiredService<ComplianceReportService>();
        var tz = TimeZoneInfo.FindSystemTimeZoneById("Asia/Ho_Chi_Minh");
        var history = await reports.HistoryAsync(new ComplianceFilter(null, null), PeriodKind.Month, 12, tz);
        Assert.Equal(12, history.Count);
        var live = await reports.BuildAsync(new ComplianceFilter(null, null));
        var current = history[^1];
        Assert.Equal(live.Totals.Total, current.Total);
        Assert.Equal(live.Totals.Overdue, current.Overdue);
        Assert.Equal(live.Totals.Rate, current.Rate);
        Assert.Equal(0, history[0].Total); // 11 tháng trước chưa có lượt giao nào (dữ liệu demo vừa tạo)
    }
}
