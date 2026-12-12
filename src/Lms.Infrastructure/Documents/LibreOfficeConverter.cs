using System.Diagnostics;
using System.Text;
using Lms.SharedKernel.Abstractions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Lms.Infrastructure.Documents;

/// <summary>Dựng tham số LibreOffice (thuần — xem tests). Hồ sơ riêng cho mỗi lần chạy để không tranh khoá và không phụ thuộc thư mục HOME.</summary>
public static class LibreOfficeArgs
{
    public static List<string> BuildPdf(string profileDir, string outputDir, string input) =>
    [
        "--headless", "--norestore", "--nolockcheck", "--nodefault", "--nofirststartwizard",
        $"-env:UserInstallation={new Uri(profileDir + Path.DirectorySeparatorChar).AbsoluteUri.TrimEnd('/')}",
        "--convert-to", "pdf", "--outdir", outputDir, input,
    ];
}

/// <summary>
/// Chạy LibreOffice headless (Preview:SofficePath, mặc định "soffice"). Tắt bằng Preview:Enabled=false.
/// Chép file vào thư mục tạm với tên cố định (input.docx...) rồi mới chuyển, nên tên file gốc lạ không ảnh hưởng. Quá Preview:TimeoutSeconds (mặc định 180) thì dừng.
/// Lưu ý bảo mật: macro không chạy (mức bảo mật mặc định của LibreOffice); xem README về rủi ro tài liệu độc hại.
/// </summary>
public sealed class LibreOfficeConverter(IConfiguration config, ILogger<LibreOfficeConverter> logger) : IDocumentConverter
{
    private readonly string _soffice = config["Preview:SofficePath"] is { Length: > 0 } p ? p : "soffice";
    private readonly Lazy<bool> _available = new(() => Probe(config, config["Preview:SofficePath"] is { Length: > 0 } p ? p : "soffice", logger));

    public bool IsAvailable => _available.Value;

    private static bool Probe(IConfiguration config, string soffice, ILogger logger)
    {
        if (string.Equals(config["Preview:Enabled"], "false", StringComparison.OrdinalIgnoreCase)) return false;
        var work = Path.Combine(Path.GetTempPath(), "lms-lo-probe-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            Directory.CreateDirectory(work);
            var psi = new ProcessStartInfo(soffice) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            psi.Environment["HOME"] = work;
            foreach (var a in new[] { "--headless", $"-env:UserInstallation={new Uri(work + "/").AbsoluteUri.TrimEnd('/')}", "--version" }) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return false;
            p.StandardOutput.ReadToEnd();
            return p.WaitForExit(30000) && p.ExitCode == 0;
        }
        catch (Exception ex)
        {
            logger.LogInformation("Không tìm thấy LibreOffice ({Message}) — tài liệu Office chỉ cho tải về, không xem trực tiếp.", ex.Message);
            return false;
        }
        finally { try { Directory.Delete(work, true); } catch { /* dọn sau */ } }
    }

    public async Task<DocumentConvertResult> ConvertToPdfAsync(string inputPath, string outputPdfPath, CancellationToken ct = default)
    {
        if (!IsAvailable) return new(false, "Máy chủ chưa cài LibreOffice.");
        var work = Path.Combine(Path.GetTempPath(), "lms-conv-" + Guid.NewGuid().ToString("N")[..10]);
        try
        {
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(outDir);
            var local = Path.Combine(work, "input" + Path.GetExtension(inputPath).ToLowerInvariant());
            File.Copy(inputPath, local);
            var psi = new ProcessStartInfo(_soffice) { RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false };
            psi.Environment["HOME"] = work;
            foreach (var a in LibreOfficeArgs.BuildPdf(Path.Combine(work, "profile"), outDir, local)) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Không chạy được LibreOffice.");
            var stderr = new StringBuilder();
            proc.ErrorDataReceived += (_, e) => { if (e.Data is not null && stderr.Length < 2000) stderr.AppendLine(e.Data); };
            proc.BeginErrorReadLine();
            _ = proc.StandardOutput.ReadToEndAsync(ct);
            var timeout = TimeSpan.FromSeconds(int.TryParse(config["Preview:TimeoutSeconds"], out var s) && s > 0 ? s : 180);
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(timeout);
            try { await proc.WaitForExitAsync(cts.Token); }
            catch (OperationCanceledException)
            {
                try { proc.Kill(entireProcessTree: true); } catch { /* đã thoát */ }
                if (ct.IsCancellationRequested) throw;
                return new(false, $"Chuyển đổi quá {timeout.TotalSeconds:0} giây.");
            }
            var pdf = Path.Combine(outDir, "input.pdf");
            if (proc.ExitCode != 0 || !File.Exists(pdf))
            {
                logger.LogWarning("LibreOffice lỗi (mã {Code}): {Err}", proc.ExitCode, stderr);
                return new(false, proc.ExitCode != 0 ? $"LibreOffice thoát mã {proc.ExitCode}." : "Không tạo được PDF (file hỏng hoặc có mật khẩu?).");
            }
            Directory.CreateDirectory(Path.GetDirectoryName(outputPdfPath)!);
            File.Move(pdf, outputPdfPath, overwrite: true);
            return new(true, null);
        }
        finally { try { Directory.Delete(work, true); } catch { /* dọn sau */ } }
    }
}
