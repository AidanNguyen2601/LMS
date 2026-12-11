using Microsoft.Extensions.Configuration;

namespace Lms.Infrastructure.Pdf;

/// <summary>
/// Font TrueType có đủ dấu tiếng Việt cho PDF (chứng chỉ, báo cáo). Cấu hình Certificates:FontRegular / FontBold,
/// mặc định DejaVu Sans (Docker cài sẵn) hoặc Arial (Windows/macOS). Nạp một lần, dùng chung.
/// </summary>
public sealed class PdfFonts(IConfiguration config)
{
    private static readonly string[] RegularCandidates =
        ["/usr/share/fonts/truetype/dejavu/DejaVuSans.ttf", @"C:\Windows\Fonts\arial.ttf", "/Library/Fonts/Arial.ttf", "/System/Library/Fonts/Supplemental/Arial.ttf"];
    private static readonly string[] BoldCandidates =
        ["/usr/share/fonts/truetype/dejavu/DejaVuSans-Bold.ttf", @"C:\Windows\Fonts\arialbd.ttf", "/Library/Fonts/Arial Bold.ttf", "/System/Library/Fonts/Supplemental/Arial Bold.ttf"];
    private (TrueTypeFont Regular, TrueTypeFont Bold)? _fonts;
    private readonly Lock _lock = new();

    public (TrueTypeFont Regular, TrueTypeFont Bold) Get()
    {
        lock (_lock)
        {
            if (_fonts is { } f) return f;
            string Pick(string? configured, string[] candidates) =>
                (configured is { Length: > 0 } ? [configured, .. candidates] : candidates).FirstOrDefault(File.Exists)
                ?? throw new FileNotFoundException("Không tìm thấy font TrueType để tạo PDF. Cấu hình Certificates:FontRegular / Certificates:FontBold.");
            _fonts = (TrueTypeFont.Load(Pick(config["Certificates:FontRegular"], RegularCandidates)), TrueTypeFont.Load(Pick(config["Certificates:FontBold"], BoldCandidates)));
            return _fonts.Value;
        }
    }
}
