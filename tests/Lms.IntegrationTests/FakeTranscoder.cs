using Lms.SharedKernel.Abstractions;

namespace Lms.IntegrationTests;

/// <summary>Chuyển mã giả (không cần ffmpeg): ghi playlist rỗng, hoặc báo lỗi, hoặc chạy một hành động giữa chừng.</summary>
public sealed class FakeTranscoder : IVideoTranscoder
{
    public static readonly FakeTranscoder Instance = new();
    public bool IsAvailable => true;
    public bool Fail { get; set; }
    public Func<Task>? DuringTranscode { get; set; }

    public async Task<VideoTranscodeResult> TranscodeToHlsAsync(string inputPath, string outputDirectory, CancellationToken ct = default)
    {
        Directory.CreateDirectory(outputDirectory);
        if (DuringTranscode is { } hook) await hook();
        if (Fail) return new(false, "giả lập lỗi ffmpeg");
        await File.WriteAllTextAsync(Path.Combine(outputDirectory, "index.m3u8"), "#EXTM3U\n#EXT-X-ENDLIST\n", ct);
        return new(true, null);
    }
}
