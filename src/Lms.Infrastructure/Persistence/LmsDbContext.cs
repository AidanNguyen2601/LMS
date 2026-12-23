using System.Reflection;
using System.Text.Json;
using Lms.Modules.Assessment;
using Lms.Modules.Engagement;
using Lms.Modules.Learning;
using Lms.Modules.Organization;
using Lms.Modules.Training;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Lms.Infrastructure.Persistence;

/// <summary>
/// Một DbContext cho cả monolith, mỗi module một schema PostgreSQL (org, learning, assessment, training, engagement).
/// - Tự lọc mọi bảng ITenantEntity theo tenant hiện tại (global query filter).
/// - Tự điền TenantId, CreatedAt/By, UpdatedAt/By; ghi audit log khi thêm/sửa/xoá.
/// </summary>
public sealed class LmsDbContext(DbContextOptions<LmsDbContext> options, ITenantContext tenant, ICurrentUser user, IClock clock, ConcurrencyExpectations expectations)
    : DbContext(options)
{
    public static readonly Assembly[] ModuleAssemblies =
        [OrganizationModule.Assembly, LearningModule.Assembly, AssessmentModule.Assembly, TrainingModule.Assembly, EngagementModule.Assembly];

    /// <summary>Dùng trong query filter; EF đọc giá trị theo từng instance DbContext.</summary>
    public Guid CurrentTenantId => tenant.TenantId ?? Guid.Empty;

    private static readonly HashSet<string> MaskedProperties = ["PasswordHash", "SecurityStamp", "TwoFactorSecret", "TwoFactorRecoveryCodes", "DataJson", "Raw", "Body", "Description"];

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        foreach (var asm in ModuleAssemblies) modelBuilder.ApplyConfigurationsFromAssembly(asm);
        modelBuilder.ApplyConfiguration(new AuditLogConfig());

        var types = modelBuilder.Model.GetEntityTypes().Select(t => t.ClrType).ToList();
        var keyMethod = typeof(LmsDbContext).GetMethod(nameof(ApplyKeyConvention), BindingFlags.NonPublic | BindingFlags.Static)!;
        foreach (var type in types.Where(t => typeof(Entity).IsAssignableFrom(t)))
            keyMethod.MakeGenericMethod(type).Invoke(null, [modelBuilder]);
        var filterMethod = typeof(LmsDbContext).GetMethod(nameof(ApplyTenantFilter), BindingFlags.NonPublic | BindingFlags.Instance)!;
        foreach (var type in types.Where(t => typeof(ITenantEntity).IsAssignableFrom(t)))
            filterMethod.MakeGenericMethod(type).Invoke(this, [modelBuilder]);
    }

    /// <summary>
    /// Id do ứng dụng sinh (Guid v7) → báo EF "không tự sinh khoá". Nếu không, entity mới thêm qua navigation
    /// (VD course.Lessons.Add(...)) có sẵn Id sẽ bị EF hiểu nhầm là bản ghi cũ và chạy UPDATE thay vì INSERT.
    /// </summary>
    private static void ApplyKeyConvention<T>(ModelBuilder modelBuilder) where T : Entity =>
        modelBuilder.Entity<T>().Property(e => e.Id).ValueGeneratedNever();

    private void ApplyTenantFilter<T>(ModelBuilder modelBuilder) where T : class, ITenantEntity
    {
        var b = modelBuilder.Entity<T>();
        b.HasQueryFilter(e => e.TenantId == CurrentTenantId);
        b.HasIndex(e => e.TenantId);
    }

    private const string ConflictMessage = "Dữ liệu vừa được người khác cập nhật. Vui lòng tải lại trang và thử lại.";

    public override int SaveChanges()
    {
        var applied = ApplyExpectations();
        BeforeSave();
        try { var n = base.SaveChanges(); Consume(applied); return n; }
        catch (DbUpdateConcurrencyException) { throw new Lms.SharedKernel.Errors.ConflictException(ConflictMessage); }
    }

    public override Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
    {
        var applied = ApplyExpectations();
        BeforeSave();
        return SaveDetectingConflictAsync(applied, cancellationToken);
    }

    private async Task<int> SaveDetectingConflictAsync(List<(Type, Guid)> applied, CancellationToken ct)
    {
        try { var n = await base.SaveChangesAsync(ct); Consume(applied); return n; }
        catch (DbUpdateConcurrencyException) { throw new Lms.SharedKernel.Errors.ConflictException(ConflictMessage); }
    }

    /// <summary>
    /// Đặt phiên bản form đã đọc (ConcurrencyExpectations) làm giá trị gốc của xmin → UPDATE/DELETE chỉ chạy khi chưa ai lưu chen vào.
    /// Bản ghi cha chưa đổi gì (VD chỉ sửa bảng con) vẫn bị buộc UPDATE để kiểm tra phiên bản.
    /// </summary>
    private List<(Type, Guid)> ApplyExpectations()
    {
        var applied = new List<(Type, Guid)>();
        if (!expectations.Any) return applied;
        foreach (var entry in ChangeTracker.Entries<Entity>())
        {
            var type = entry.Entity.GetType();
            if (!expectations.TryGet(type, entry.Entity.Id, out var version) || entry.Metadata.FindProperty(ConcurrencyExpectations.VersionProperty) is null) continue;
            if (entry.State == EntityState.Unchanged) entry.Property(nameof(Entity.UpdatedAt)).IsModified = true;
            if (entry.State is not (EntityState.Modified or EntityState.Deleted)) continue;
            entry.Property<uint>(ConcurrencyExpectations.VersionProperty).OriginalValue = version;
            applied.Add((type, entry.Entity.Id));
        }
        return applied;
    }

    /// <summary>Đã lưu thành công → bỏ kỳ vọng (xmin đã đổi; lần lưu sau trong cùng request dùng giá trị EF vừa đọc lại).</summary>
    private void Consume(List<(Type, Guid)> applied)
    {
        foreach (var (t, id) in applied) expectations.Remove(t, id);
    }

    private void BeforeSave()
    {
        var now = clock.UtcNow;
        var userId = user.UserId;
        var audits = new List<AuditLog>();
        foreach (var entry in ChangeTracker.Entries().ToList())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            if (entry.Entity is ITenantEntity te && entry.State == EntityState.Added && te.TenantId == Guid.Empty)
                te.TenantId = tenant.TenantId ?? throw new InvalidOperationException($"Thiếu tenant khi thêm {entry.Entity.GetType().Name}.");
            if (entry.Entity is Entity e)
            {
                if (entry.State == EntityState.Added)
                {
                    if (e.CreatedAt == default) e.CreatedAt = now;
                    e.CreatedBy ??= userId;
                }
                else if (entry.State == EntityState.Modified)
                {
                    e.UpdatedAt = now;
                    e.UpdatedBy = userId;
                }
                var type = entry.Entity.GetType();
                if (type.GetCustomAttribute<NotAuditedAttribute>() is not null) continue;
                var changes = entry.State == EntityState.Modified ? DescribeChanges(entry) : null;
                // Sửa mà không đổi gì đáng ghi (chỉ UpdatedAt hoặc thuộc tính [AuditIgnore] như lần đăng nhập cuối) → không sinh dòng audit
                if (entry.State == EntityState.Modified && changes is null) continue;
                audits.Add(new AuditLog
                {
                    TenantId = (entry.Entity as ITenantEntity)?.TenantId ?? tenant.TenantId, UserId = userId, At = now,
                    Action = entry.State.ToString(), EntityType = type.Name, EntityId = e.Id.ToString(), Changes = changes,
                });
            }
        }
        if (audits.Count > 0) AddRange(audits);
    }

    private static string? DescribeChanges(Microsoft.EntityFrameworkCore.ChangeTracking.EntityEntry entry)
    {
        var changes = new Dictionary<string, object?[]>();
        foreach (var p in entry.Properties.Where(p => p.IsModified && !Equals(p.OriginalValue, p.CurrentValue)))
        {
            var name = p.Metadata.Name;
            if (name is "UpdatedAt" or "UpdatedBy" || p.Metadata.PropertyInfo?.GetCustomAttribute<AuditIgnoreAttribute>() is not null) continue;
            changes[name] = MaskedProperties.Contains(name) ? ["***", "***"] : [p.OriginalValue, p.CurrentValue];
        }
        if (changes.Count == 0) return null;
        var json = JsonSerializer.Serialize(changes);
        return json.Length > 4000 ? json[..4000] : json;
    }
}

/// <summary>Nhật ký thao tác (ai, làm gì, lúc nào). Không xoá qua ứng dụng.</summary>
public sealed class AuditLog
{
    public long Id { get; set; }
    public Guid? TenantId { get; set; }
    public Guid? UserId { get; set; }
    public string Action { get; set; } = "";
    public string EntityType { get; set; } = "";
    public string EntityId { get; set; } = "";
    public string? Changes { get; set; }
    public DateTime At { get; set; }
}

internal sealed class AuditLogConfig : IEntityTypeConfiguration<AuditLog>
{
    public void Configure(EntityTypeBuilder<AuditLog> b)
    {
        b.ToTable("audit_logs", "audit");
        b.HasKey(x => x.Id);
        b.Property(x => x.Action).HasMaxLength(20);
        b.Property(x => x.EntityType).HasMaxLength(100);
        b.Property(x => x.EntityId).HasMaxLength(100);
        b.Property(x => x.Changes).HasColumnType("jsonb");
        b.HasIndex(x => new { x.TenantId, x.At });
        b.HasIndex(x => new { x.EntityType, x.EntityId });
    }
}

public sealed record AuditRow(DateTime At, Guid? UserId, string? UserName, string Action, string EntityType, string EntityId, string? Changes);

public sealed class AuditQueryService(LmsDbContext db, ITenantContext tenant, Modules.Organization.Application.UserDirectory directory)
{
    public async Task<List<AuditRow>> SearchAsync(string? entityType, Guid? userId, DateTime? fromUtc, int take = 200, CancellationToken ct = default)
    {
        var q = db.Set<AuditLog>().AsNoTracking().Where(a => a.TenantId == tenant.TenantId);
        if (!string.IsNullOrWhiteSpace(entityType)) q = q.Where(a => a.EntityType == entityType);
        if (userId is { } u) q = q.Where(a => a.UserId == u);
        if (fromUtc is { } f) q = q.Where(a => a.At >= f);
        var rows = await q.OrderByDescending(a => a.Id).Take(Math.Clamp(take, 1, 1000)).ToListAsync(ct);
        var names = (await directory.GetManyAsync(rows.Where(r => r.UserId != null).Select(r => r.UserId!.Value), ct)).ToDictionary(x => x.Id, x => x.FullName);
        return rows.Select(r => new AuditRow(r.At, r.UserId, r.UserId is { } id ? names.GetValueOrDefault(id) : "Hệ thống", r.Action, r.EntityType, r.EntityId, r.Changes)).ToList();
    }

    public Task<List<string>> EntityTypesAsync(CancellationToken ct = default) =>
        db.Set<AuditLog>().Where(a => a.TenantId == tenant.TenantId).Select(a => a.EntityType).Distinct().OrderBy(x => x).ToListAsync(ct);
}

/// <summary>Cho lệnh `dotnet ef migrations add ...` (không chạy khi ứng dụng chạy).</summary>
public sealed class LmsDbContextFactory : Microsoft.EntityFrameworkCore.Design.IDesignTimeDbContextFactory<LmsDbContext>
{
    public LmsDbContext CreateDbContext(string[] args)
    {
        var conn = Environment.GetEnvironmentVariable("ConnectionStrings__Default") ?? "Host=127.0.0.1;Port=5432;Database=lms;Username=lms;Password=lms";
        var options = new DbContextOptionsBuilder<LmsDbContext>().UseNpgsql(conn).Options;
        var ctx = new Context.RequestContext();
        return new LmsDbContext(options, ctx, ctx, new Context.SystemClock(), new ConcurrencyExpectations());
    }
}
