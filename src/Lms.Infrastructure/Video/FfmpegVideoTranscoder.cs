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

    /// <summary>Mức chất lượng mặc định (Video:Renditions): 1080p, 720p, 480p.</summary>
    public static readonly int[] DefaultRenditions = [1080, 720, 480];

    /// <summary>Bitrate video mục tiêu theo chiều cao (kbps).</summary>
    public static int VideoKbps(int height) => height switch { >= 1080 => 5000, >= 720 => 2800, >= 480 => 1400, >= 360 => 800, _ => 500 };

    /// <summary>
    /// Các mức cần tạo: những mức cấu hình không lớn hơn video gốc (không phóng to). Video gốc nhỏ hơn mọi mức → một mức đúng kích thước gốc (làm chẵn).
    /// Không biết kích thước gốc → chỉ mức thấp nhất trong cấu hình.
    /// </summary>
    public static List<int> Ladder(int? sourceHeight, IEnumerable<int> configured)
    {
        var levels = configured.Where(h => h >= 144).Distinct().OrderByDescending(h => h).ToList();
        if (levels.Count == 0) levels = [.. DefaultRenditions];
        if (sourceHeight is not { } src || src <= 0) return [levels[^1]];
        var fit = levels.Where(h => h <= src).ToList();
        return fit.Count > 0 ? fit : [Math.Max(2, src / 2 * 2)];
    }

    /// <summary>
    /// HLS nhiều mức chất lượng (ABR): một playlist chính index.m3u8 trỏ tới v0/, v1/... (mỗi mức một playlist + đoạn 6 giây).
    /// Keyframe đều nhau (-g 48, tắt sc_threshold) để trình phát chuyển mức mượt. Video không có tiếng → không map audio.
    /// </summary>
    public static List<string> BuildHlsLadder(string input, string outputDirectory, IReadOnlyList<int> heights, bool hasAudio)
    {
        var n = heights.Count;
        var filter = $"[0:v:0]split={n}" + string.Concat(Enumerable.Range(0, n).Select(i => $"[s{i}]")) + ";"
                     + string.Join(";", heights.Select((h, i) => $"[s{i}]scale=-2:{h}[v{i}]"));
        var args = new List<string> { "-nostdin", "-hide_banner", "-loglevel", "error", "-y", "-i", input, "-filter_complex", filter };
        for (var i = 0; i < n; i++)
        {
            var kbps = VideoKbps(heights[i]);
            args.AddRange(["-map", $"[v{i}]", $"-c:v:{i}", "libx264", $"-b:v:{i}", $"{kbps}k", $"-maxrate:v:{i}", $"{kbps * 107 / 100}k", $"-bufsize:v:{i}", $"{kbps * 2}k"]);
            if (hasAudio) args.AddRange(["-map", "0:a:0", $"-c:a:{i}", "aac", $"-b:a:{i}", heights[i] >= 720 ? "128k" : "96k"]);
        }
        args.AddRange(["-preset", "veryfast", "-profile:v", "main", "-pix_fmt", "yuv420p", "-g", "48", "-keyint_min", "48", "-sc_threshold", "0"]);
        if (hasAudio) args.AddRange(["-ac", "2"]);
        args.AddRange([
            "-f", "hls", "-hls_time", "6", "-hls_playlist_type", "vod", "-hls_list_size", "0",
            "-master_pl_name", "index.m3u8",
            "-hls_segment_filename", Path.Combine(outputDirectory, "v%v", "seg_%05d.ts"),
            "-var_stream_map", string.Join(" ", Enumerable.Range(0, n).Select(i => hasAudio ? $"v:{i},a:{i}" : $"v:{i}")),
            Path.Combine(outputDirectory, "v%v", "index.m3u8"),
        ]);
        return args;
    }

    /// <summary>ffprobe: chiều cao luồng video đầu tiên và có luồng âm thanh hay không.</summary>
    public static List<string> BuildProbe(string input) =>
        ["-v", "error", "-show_entries", "stream=codec_type,height", "-of", "csv=p=0", input];

    /// <summary>Đọc kết quả ffprobe ("video,1080" / "audio," mỗi dòng).</summary>
    public static (int? Height, bool HasAudio) ParseProbe(string output)
    {
        int? height = null; var audio = false;
        foreach (var line in output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var parts = line.Split(',');
            if (parts[0] == "video" && height is null && parts.Length > 1 && int.TryParse(parts[1], out var h)) height = h;
            if (parts[0] == "audio") audio = true;
        }
        return (height, audio);
    }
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
        // Nhiều mức chất lượng khi dò được video (ffprobe); Video:Renditions = "720" (một số) → một mức như trước
        var configured = (config["Video:Renditions"] ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(x => int.TryParse(x, out var h) ? h : 0).Where(h => h > 0).ToList();
        var probe = await ProbeAsync(inputPath, ct);
        var heights = FfmpegArgs.Ladder(probe?.Height, configured.Count > 0 ? configured : FfmpegArgs.DefaultRenditions);
        var single = probe is null || heights.Count == 1 && configured.Count == 1;   // không dò được / cấu hình một mức
        var args = single ? FfmpegArgs.BuildHls(inputPath, outputDirectory) : FfmpegArgs.BuildHlsLadder(inputPath, outputDirectory, heights, probe!.Value.HasAudio);
        if (!single) foreach (var d in Enumerable.Range(0, heights.Count)) Directory.CreateDirectory(Path.Combine(outputDirectory, $"v{d}"));
        foreach (var a in args) psi.ArgumentList.Add(a);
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

    /// <summary>ffprobe nằm cạnh ffmpeg (Video:FfprobePath để chỉ định riêng). Lỗi/không có → null (chuyển một mức như trước).</summary>
    private async Task<(int? Height, bool HasAudio)?> ProbeAsync(string input, CancellationToken ct)
    {
        var ffprobe = config["Video:FfprobePath"] is { Length: > 0 } fp ? fp
            : Path.GetDirectoryName(_ffmpeg) is { Length: > 0 } dir ? Path.Combine(dir, "ffprobe") : "ffprobe";
        try
        {
            var psi = new ProcessStartInfo(ffprobe) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in FfmpegArgs.BuildProbe(input)) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            var output = await p.StandardOutput.ReadToEndAsync(ct);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(30));
            await p.WaitForExitAsync(cts.Token);
            return p.ExitCode == 0 ? FfmpegArgs.ParseProbe(output) : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogInformation("Không dò được thông tin video bằng ffprobe ({Message}) — chuyển một mức chất lượng.", ex.Message);
            return null;
        }
    }
}
