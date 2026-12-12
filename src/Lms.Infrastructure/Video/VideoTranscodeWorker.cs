using Lms.Infrastructure.Context;
using Lms.Infrastructure.Persistence;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Video;

/// <summary>
/// Hàng đợi chuyển video sang HLS: lấy lần lượt các bài có HlsStatus = Pending (mọi doanh nghiệp), chạy ffmpeg, ghi kết quả.
/// Mỗi lần một video để không chiếm hết CPU. Khởi động lại thì các việc đang dở được xếp hàng lại.
/// Nếu file video bị thay trong lúc chuyển mã, kết quả cũ bị bỏ và bài được chuyển mã lại.
/// </summary>
public sealed class VideoTranscodeWorker(IServiceScopeFactory scopes, Lms.SharedKernel.Abstractions.IDistributedLock distributed, IVideoTranscoder transcoder, ILogger<VideoTranscodeWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!transcoder.IsAvailable) return;
        try { await Task.Delay(TimeSpan.FromSeconds(10), stoppingToken); } catch (OperationCanceledException) { return; }
        var recovered = false;
        while (!stoppingToken.IsCancellationRequested)
        {
            var worked = false;
            try
            {
                // Nhiều instance: chỉ một nơi chuyển mã tại một thời điểm; khôi phục việc dở cũng phải giữ khoá
                await using var gate = await distributed.TryAcquireAsync("video", stoppingToken);
                if (gate is not null)
                {
                    if (!recovered) { await RecoverAsync(stoppingToken); recovered = true; }
                    worked = await ProcessNextAsync(stoppingToken);
                }
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) { logger.LogError(ex, "Lỗi hàng đợi chuyển mã video"); }
            if (!worked)
                try { await Task.Delay(TimeSpan.FromSeconds(15), stoppingToken); } catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Việc đang xử lý dở khi ứng dụng dừng → xếp hàng lại.</summary>
    public async Task<int> RecoverAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        return await db.Set<Lesson>().IgnoreQueryFilters().Where(l => l.HlsStatus == HlsStatus.Processing)
            .ExecuteUpdateAsync(s => s.SetProperty(l => l.HlsStatus, HlsStatus.Pending), ct);
    }

    /// <summary>Xử lý một video. Trả về false nếu không còn việc.</summary>
    public async Task<bool> ProcessNextAsync(CancellationToken ct)
    {
        using var scope = scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LmsDbContext>();
        var storage = scope.ServiceProvider.GetRequiredService<IFileStorage>();
        var lesson = await db.Set<Lesson>().IgnoreQueryFilters().Where(l => l.HlsStatus == HlsStatus.Pending && l.FileKey != null)
            .OrderBy(l => l.UpdatedAt ?? l.CreatedAt).FirstOrDefaultAsync(ct);
        if (lesson is null) return false;
        scope.ServiceProvider.GetRequiredService<RequestContext>().SetTenant(lesson.TenantId);

        var inputKey = lesson.FileKey!;
        lesson.HlsStatus = HlsStatus.Processing;
        await db.SaveChangesAsync(ct);

        var outKey = $"{lesson.TenantId}/hls/{lesson.Id}";
        var outDir = storage.GetPhysicalPath(outKey);
        if (Directory.Exists(outDir)) Directory.Delete(outDir, recursive: true);
        VideoTranscodeResult result;
        var started = DateTime.UtcNow;
        try { result = await transcoder.TranscodeToHlsAsync(storage.GetPhysicalPath(inputKey), outDir, ct); }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) { result = new(false, ex.Message); }

        try { await db.Entry(lesson).ReloadAsync(ct); }
        catch (InvalidOperationException) { DeleteDir(outDir); return true; } // bài đã bị xoá trong lúc chuyển mã
        if (lesson.FileKey != inputKey || lesson.HlsStatus != HlsStatus.Processing)
        {
            DeleteDir(outDir); // file đã bị thay → bỏ kết quả cũ; bài đã được xếp hàng lại
            return true;
        }
        if (result.Success)
        {
            lesson.HlsKey = outKey; lesson.HlsStatus = HlsStatus.Ready; lesson.HlsError = null;
            logger.LogInformation("Đã chuyển HLS bài {Lesson} ({Seconds:0}s)", lesson.Id, (DateTime.UtcNow - started).TotalSeconds);
        }
        else
        {
            DeleteDir(outDir);
            lesson.HlsKey = null; lesson.HlsStatus = HlsStatus.Failed;
            lesson.HlsError = result.Error is { Length: > 500 } e ? e[..500] : result.Error;
            logger.LogWarning("Chuyển HLS bài {Lesson} thất bại: {Error}", lesson.Id, result.Error);
        }
        await db.SaveChangesAsync(ct);
        return true;
    }

    private static void DeleteDir(string dir) { try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); } catch { /* dọn sau */ } }
}
