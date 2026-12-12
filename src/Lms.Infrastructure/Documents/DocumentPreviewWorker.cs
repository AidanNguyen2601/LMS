using Lms.Infrastructure.Context;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Documents;

/// <summary>
/// Hàng đợi tạo bản PDF cho tài liệu Office (PreviewStatus = Pending, mọi doanh nghiệp — truy vấn liên tenant có chủ đích, sau đó đặt tenant theo bài).
/// Mỗi lần một tài liệu. Khởi động lại thì việc dở được xếp hàng lại. File bị thay hoặc bài bị xoá giữa chừng → bỏ kết quả.
/// </summary>
public sealed class DocumentPreviewWorker(IServiceScopeFactory scopes, Lms.SharedKernel.Abstractions.IDistributedLock distributed, IDocumentConverter converter, ILogger<DocumentPreviewWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!converter.IsAvailable) return;
        try { await Task.Delay(TimeSpan.FromSeconds(12), stoppingToken); } catch (OperationCanceledException) { return; }
        var recovered = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                await using var gate = await distributed.TryAcquireAsync("preview", stoppingToken);
                if (gate is not null)
                {
                    if (!recovered) { await RecoverAsync(stoppingToken); recovered = true; }
                    worked = await ProcessNextAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { logger.LogError(ex, "Lỗi hàng đợi xem trước tài liệu"); }
            if (!worked)
                try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    public async Task<int> RecoverAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        return await db.Set<Lesson>().IgnoreQueryFilters().Where(l => l.PreviewStatus == PreviewStatus.Processing)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.PreviewStatus, PreviewStatus.Pending), ct);
    }

    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var lesson = await db.Set<Lesson>().IgnoreQueryFilters().Where(l => l.PreviewStatus == PreviewStatus.Pending && l.FileKey != null)
            .OrderBy(l => l.UpdatedAt ?? l.CreatedAt).FirstOrDefaultAsync(ct);
        if (lesson is null) return false;
        scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(lesson.TenantId);

        var inputKey = lesson.FileKey!;
        lesson.PreviewStatus = PreviewStatus.Processing;
        await db.SaveChangesAsync(ct);

        var outKey = $"{lesson.TenantId}/preview/{lesson.Id}/preview.pdf";
        var outPath = storage.GetPhysicalPath(outKey);
        DocumentConvertResult result;
        try { result = await converter.ConvertToPdfAsync(storage.GetPhysicalPath(inputKey), outPath, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { result = new(false, ex.Message); }

        try { await db.Entry(lesson).ReloadAsync(ct); }
        catch (InvalidOperationException) { DeleteFile(outPath); return true; }
        if (lesson.FileKey != inputKey || lesson.PreviewStatus != PreviewStatus.Processing)
        {
            DeleteFile(outPath);
            return true;
        }
        if (result.Success)
        {
            lesson.PreviewKey = outKey; lesson.PreviewStatus = PreviewStatus.Ready; lesson.PreviewError = null;
            logger.LogInformation("Đã tạo bản PDF xem trước cho bài {Lesson}", lesson.Id);
        }
        else
        {
            DeleteFile(outPath);
            lesson.PreviewKey = null; lesson.PreviewStatus = PreviewStatus.Failed;
            lesson.PreviewError = result.Error is { Length: > 500 } e ? e[..500] : result.Error;
            logger.LogWarning("Tạo PDF xem trước bài {Lesson} thất bại: {Error}", lesson.Id, result.Error);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void DeleteFile(string path) { try { if (File.Exists(path)) File.Delete(path); } catch { /* dọn sau */ } }
}
