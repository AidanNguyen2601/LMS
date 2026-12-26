using System.Text.Json;

namespace Lms.Web.Infrastructure;

/// <summary>
/// Chữ tiếng Việt do JavaScript tạo (lms.t('...') trong wwwroot/js và script trong trang). Bộ dịch HTML không thấy các chữ này,
/// nên khi giao diện tiếng Anh, _Layout nhúng từ điển {câu gốc: bản dịch} để lms.t tra. Thêm câu JS mới: thêm vào đây + SharedResource.en.resx.
/// </summary>
public static class JsStrings
{
    public static readonly string[] Keys =
    [
        // editor.js
        "Đậm (Ctrl+B)", "Nghiêng (Ctrl+I)", "Gạch chân (Ctrl+U)", "Tiêu đề lớn", "Tiêu đề nhỏ", "Đoạn văn thường", "Danh sách chấm", "Danh sách số",
        "Trích dẫn", "Chèn ảnh (PNG, JPG, GIF, WebP ≤ 5 MB)", "Chèn bảng", "Chèn liên kết", "Bỏ liên kết", "Xoá định dạng", "Hoàn tác (Ctrl+Z)", "Làm lại (Ctrl+Y)",
        "Ảnh tối đa 5 MB.", "Không tải được ảnh.", "Mô tả ảnh (cho người khiếm thị, có thể bỏ trống)", "Không tải được ảnh. Kiểm tra kết nối mạng.",
        "Số hàng x số cột (ví dụ 3x3). Hàng đầu là tiêu đề.", "Địa chỉ liên kết (https://...)", "Chọn file", "Xoá", "Sửa", "Đóng", "Lên", "Xuống", "Thêm thao tác", "Tải về", "Xác nhận", "Làm lại", "Đăng xuất", "Xem",
        // exam.js
        "Đang lưu...", "Đã lưu {0}", "Chưa lưu được: {0}", "Còn {0} câu chưa trả lời. Vẫn nộp bài?", "Nộp bài?",
        "Cảnh báo: bạn đã rời khỏi bài thi {0}/{1} lần. Đủ {1} lần bài thi sẽ tự nộp.", "Cảnh báo: hệ thống đã ghi nhận {0} lần bạn rời khỏi bài thi.",
        "Bạn đã thoát chế độ toàn màn hình. Bấm nút để quay lại làm bài.", "Camera đã bị tắt. Bật lại camera để tiếp tục làm bài.",
        "Bài thi yêu cầu camera. Hãy cho phép trình duyệt dùng camera (biểu tượng ổ khoá cạnh thanh địa chỉ) rồi bấm lại.",
        "Không vào được chế độ toàn màn hình. Hãy thử lại.",
        // upload.js
        "Mất kết nối mạng.", "Đã huỷ.", "Lỗi {0}", "{0}/giây · còn {1}", "Mất kết nối quá lâu. Bấm \"Tải lên\" để thử lại.", "Mất kết nối, thử lại lần {0}...",
        "Đang xử lý file...", "Hoàn tất. Đang tải lại trang...", "Tải lên thất bại.",
        // Script trong trang (biểu đồ, form câu hỏi)
        "Các đáp án được chấp nhận (không phân biệt hoa thường)", "Phương án (đánh dấu đáp án đúng)", "Chỉ một đáp án đúng.", "Có thể nhiều đáp án đúng.",
        "Quý {0}", "Dự toán", "Thực chi", "Tuân thủ (%)", "Quá hạn (lượt)", "Hoàn thành", "Đang/chưa học (còn hạn)", "Quá hạn",
    ];

    /// <summary>JSON {câu gốc: bản dịch} của các câu đã có bản dịch; JsonSerializer mã hoá &lt; nên an toàn khi nhúng trong thẻ script.</summary>
    public static string Json(Func<string, string?> lookup) =>
        JsonSerializer.Serialize(Keys.Distinct().Select(k => (k, v: lookup(k))).Where(x => x.v is not null).ToDictionary(x => x.k, x => x.v));
}
