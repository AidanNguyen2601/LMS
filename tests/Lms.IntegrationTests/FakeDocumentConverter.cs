using Lms.SharedKernel.Abstractions;

namespace Lms.IntegrationTests;

/// <summary>Chuyển PDF giả (không cần LibreOffice): ghi file PDF tối giản, hoặc báo lỗi.</summary>
public sealed class FakeDocumentConverter : IDocumentConverter
{
    public static readonly FakeDocumentConverter Instance = new();
    public bool IsAvailable => true;
    public bool Fail { get; set; }

    public async Task<DocumentConvertResult> ConvertToPdfAsync(string inputPath, string outputPdfPath, CancellationToken ct = default)
    {
        if (Fail) return new(false, "giả lập lỗi LibreOffice");
        Directory.CreateDirectory(Path.GetDirectoryName(outputPdfPath)!);
        await File.WriteAllTextAsync(outputPdfPath, "%PDF-1.4\n%%EOF\n", ct);
        return new(true, null);
    }
}
