using System.Globalization;
using System.Text;
using QRCoder;

namespace Lms.Infrastructure.Qr;

/// <summary>Tạo mã QR (thư viện QRCoder, MIT): ma trận điểm để vẽ vào PDF, hoặc SVG để hiện trên web.</summary>
public static class QrCodes
{
    /// <summary>Ma trận điểm đen (true) kèm viền trắng 4 ô theo chuẩn. [hàng, cột].</summary>
    public static bool[,] Matrix(string text)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        var rows = data.ModuleMatrix;
        var n = rows.Count;
        var m = new bool[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++) m[r, c] = rows[r][c];
        return m;
    }

    /// <summary>SVG thuần (nhúng trực tiếp vào trang, không cần file ảnh). Mỗi ô = 1 đơn vị, co giãn theo width/height.</summary>
    public static string Svg(string text, int sizePx = 200)
    {
        var m = Matrix(text);
        var n = m.GetLength(0);
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture, $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {n} {n}\" width=\"{sizePx}\" height=\"{sizePx}\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"Mã QR\">");
        sb.Append(CultureInfo.InvariantCulture, $"<rect width=\"{n}\" height=\"{n}\" fill=\"#fff\"/><path fill=\"#000\" d=\"");
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                if (!m[r, c]) continue;
                var start = c;
                while (c + 1 < n && m[r, c + 1]) c++;
                sb.Append(CultureInfo.InvariantCulture, $"M{start} {r}h{c - start + 1}v1h-{c - start + 1}z");
            }
        sb.Append("\"/></svg>");
        return sb.ToString();
    }
}
