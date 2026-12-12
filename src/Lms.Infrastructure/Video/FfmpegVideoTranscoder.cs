using System.Diagnostics;
using System.Text;
using Lms.SharedKernel.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Video;

/// <summary>Dựng tham số ffmpeg (thuần — xem tests). Truyền qua ArgumentList, không qua shell → không có chèn lệnh.</summary>
public static class FfmpegArgs
{
    public const int MaxHeight = 720;

    /// <summary>
    /// MP4/WEBM/MOV → HLS VOD một mức chất lượng (H.264 + AAC, tối đa 720p, đoạn 6 giây). Video không có âm thanh vẫn chạy (map "a:0?").
    /// Chiều cao lẻ được làm chẵn (yêu cầu của H.264); video nhỏ hơn 720p giữ nguyên kích thước.
    /// </summary>
    public static List<string> BuildHls(string input, string outputDirectory) =>
    [
        "-nostdin", "-hide_banner", "-loglevel", "error", "-y",
        "-i", input,
        "-map", "0:v:0", "-map", "0:a:0?",
        "-vf", $"scale=-2:'min({MaxHeight},ih)'",
        "-c:v", "libx264", "-preset", "veryfast", "-crf", "23", "-profile:v", "main", "-pix_fmt", "yuv420p",
        "-c:a", "aac", "-b:a", "128k", "-ac", "2",
        "-f", "hls", "-hls_time", "6", "-hls_playlist_type", "vod", "-hls_list_size", "0",
        "-hls_segment_filename", Path.Combine(outputDirectory, "seg_%05d.ts"),
        Path.Combine(outputDirectory, "index.m3u8"),
    ];
}

/// <summary>Chạy ffmpeg (Video:FfmpegPath, mặc định "ffmpeg"). Tắt bằng Video:HlsEnabled=false. Quá Video:TranscodeTimeoutMinutes (mặc định 120) thì dừng.</summary>
public sealed class FfmpegVideoTranscoder(IConfiguration config, ILogger<FfmpegVideoTranscoder> logger) : IVideoTranscoder
{
    private readonly string _ffmpeg = config["Video:FfmpegPath"] is { Length: > 0 } p ? p : "ffmpeg";
    private readonly Lazy<bool> _available = new(() => Probe(config, config["Video:FfmpegPath"] is { Length: > 0 } p ? p : "ffmpeg", logger));

    public bool IsAvailable => _available.Value;

    private static bool Probe(IConfiguration config, string ffmpeg, ILogger logger)
    {
        if (string.Equals(config["Video:HlsEnabled"], "false", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(ffmpeg, "-version") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false });
            if (p is null) return false;
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(5000);
            return p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            logger.LogInformation("Không tìm thấy ffmpeg ({Message}) — video phát trực tiếp file gốc, không chuyển HLS.", ex.Message);
            return false;
        }
    }

    public async Task<VideoTranscodeResult> TranscodeToHlsAsync(string inputPath, string outputDirectory, CancellationToken ct = default)
    {
        if (!IsAvailable) return new(false, "Máy chủ chưa cài ffmpeg.");
        Directory.CreateDirectory(outputDirectory);
        var psi = new ProcessStartInfo(_ffmpeg) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
        foreach (var a in FfmpegArgs.BuildHls(inputPath, outputDirectory)) psi.ArgumentList.Add(a);
        var timeout = TimeSpan.FromMinutes(int.TryParse(config["Video:TranscodeTimeoutMinutes"], out var m) && m > 0 ? m : 120);
        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được ffmpeg.");
        var stderr = new StringBuilder();
        proc.ErrorDataReceived += (_, e) => { if (e.Data is not null && stderr.Length < 4000) stderr.AppendLine(e.Data); };
        proc.BeginErrorReadLine();
        _ = proc.StandardOutput.ReadToEndAsync(ct);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(timeout);
        try
        {
            await proc.WaitForExitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            try { proc.Kill(entireProcessTree: true); } catch { /* đã thoát */ }
            if (ct.IsCancellationRequested) throw;
            return new(false, $"Chuyển mã quá {timeout.TotalMinutes:0} phút.");
        }
        if (proc.ExitCode != 0)
        {
            logger.LogWarning("ffmpeg lỗi (mã {Code}): {Err}", proc.ExitCode, stderr);
            var last = stderr.ToString().Trim().Split('\n').LastOrDefault()?.Trim();
            return new(false, string.IsNullOrEmpty(last) ? $"ffmpeg thoát mã {proc.ExitCode}." : last);
        }
        return File.Exists(Path.Combine(outputDirectory, "index.m3u8")) ? new(true, null) : new(false, "ffmpeg không tạo được playlist.");
    }
}
