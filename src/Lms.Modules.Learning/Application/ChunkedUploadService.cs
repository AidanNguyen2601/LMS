using System.Text.Json;
using Lms.SharedKernel.Abstractions;
using Lms.SharedKernel.Errors;

namespace Lms.Modules.Learning.Application;

public sealed record UploadStart(Guid UploadId, int ChunkSize);
public sealed record UploadProgress(long Received, long Size);

/// <summary>
/// Tải file lớn theo từng phần (mặc định 8 MB): khởi tạo → gửi lần lượt từng phần đúng vị trí → hoàn tất gắn vào bài giảng.
/// Mạng đứt thì hỏi lại số byte đã nhận rồi gửi tiếp (nối tiếp). File tạm nằm ở {tenant}/uploads, tự dọn sau 24 giờ.
/// Mỗi lượt tải chỉ chủ của nó được đụng tới; Id là Guid nên không thể trỏ ra ngoài thư mục.
/// </summary>
public sealed class ChunkedUploadService(IFileStorage storage, ITenantContext tenant, ICurrentUser user, CourseAdminService courses)
{
    public const int ChunkSize = 8 * 1024 * 1024;
    public static readonly TimeSpan StaleAfter = TimeSpan.FromHours(24);

    private sealed record Meta(Guid UserId, string FileName, long Size);

    private string Folder => $"{tenant.TenantId ?? throw new ForbiddenException()}/uploads";
    private string PartKey(Guid id) => $"{Folder}/{id:N}.part";
    private string MetaKey(Guid id) => $"{Folder}/{id:N}.meta";

    public async Task<UploadStart> StartAsync(string fileName, long size, CancellationToken ct = default)
    {
        var name = Path.GetFileName(fileName ?? "");
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (string.IsNullOrWhiteSpace(name) || !CourseAdminService.AllowedExtensions.Contains(ext)) throw new ValidationException($"Định dạng {(ext.Length == 0 ? "này" : ext)} không được hỗ trợ.");
        if (size <= 0) throw new ValidationException("File rỗng.");
        if (size > CourseAdminService.MaxUploadBytes) throw new ValidationException("File vượt quá 2 GB.");
        var id = Guid.NewGuid();
        Directory.CreateDirectory(Path.GetDirectoryName(storage.GetPhysicalPath(PartKey(id)))!);
        await using (File.Create(storage.GetPhysicalPath(PartKey(id)))) { }
        await File.WriteAllTextAsync(storage.GetPhysicalPath(MetaKey(id)), JsonSerializer.Serialize(new Meta(user.RequireUserId(), name, size)), ct);
        return new UploadStart(id, ChunkSize);
    }

    private async Task<Meta> LoadAsync(Guid id, CancellationToken ct)
    {
        var path = storage.GetPhysicalPath(MetaKey(id));
        if (!File.Exists(path)) throw new NotFoundException("lượt tải lên");
        var meta = JsonSerializer.Deserialize<Meta>(await File.ReadAllTextAsync(path, ct)) ?? throw new NotFoundException("lượt tải lên");
        if (meta.UserId != user.RequireUserId()) throw new ForbiddenException();
        return meta;
    }

    public async Task<UploadProgress> StatusAsync(Guid id, CancellationToken ct = default)
    {
        var meta = await LoadAsync(id, ct);
        return new UploadProgress(new FileInfo(storage.GetPhysicalPath(PartKey(id))).Length, meta.Size);
    }

    /// <summary>Nối một phần vào vị trí offset. Sai vị trí → lỗi kèm số byte máy chủ đã nhận (client dùng StatusAsync để gửi tiếp).</summary>
    public async Task<UploadProgress> AppendAsync(Guid id, long offset, Stream chunk, long length, CancellationToken ct = default)
    {
        var meta = await LoadAsync(id, ct);
        var path = storage.GetPhysicalPath(PartKey(id));
        var current = new FileInfo(path).Length;
        if (offset != current) throw new ValidationException($"Sai vị trí: máy chủ đã nhận {current} byte, cần gửi tiếp từ đó.");
        if (length <= 0 || length > ChunkSize) throw new ValidationException("Kích thước phần tải lên không hợp lệ.");
        if (current + length > meta.Size) throw new ValidationException("Dữ liệu vượt quá kích thước file đã khai báo.");
        long copied = 0;
        try
        {
            await using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.None);
            var buffer = new byte[81920];
            int n;
            while (copied < length && (n = await chunk.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - copied)), ct)) > 0)
            {
                await fs.WriteAsync(buffer.AsMemory(0, n), ct);
                copied += n;
            }
        }
        catch (IOException) { throw new ValidationException("Phần tải lên đang được xử lý ở một kết nối khác. Thử lại sau giây lát."); }
        if (copied != length)
        {
            // Đứt giữa chừng: cắt về vị trí cũ để client gửi lại cả phần
            await using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None);
            fs.SetLength(current);
            throw new ValidationException("Phần tải lên bị gián đoạn. Hãy gửi lại.");
        }
        return new UploadProgress(current + length, meta.Size);
    }

    /// <summary>Đủ dung lượng → gắn file vào bài giảng (dùng lại kiểm tra định dạng, dọn file cũ, xếp hàng HLS) rồi xoá file tạm.</summary>
    public async Task CompleteAsync(Guid id, Guid courseId, Guid lessonId, CancellationToken ct = default)
    {
        var meta = await LoadAsync(id, ct);
        var path = storage.GetPhysicalPath(PartKey(id));
        var length = new FileInfo(path).Length;
        if (length != meta.Size) throw new ValidationException($"Chưa tải đủ: {length}/{meta.Size} byte.");
        await using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            await courses.AttachLessonFileAsync(courseId, lessonId, fs, meta.FileName, length, ct);
        await DiscardAsync(id);
    }

    public Task AbortAsync(Guid id, CancellationToken ct = default) => LoadAsync(id, ct).ContinueWith(_ => DiscardAsync(id), ct).Unwrap();

    private Task DiscardAsync(Guid id)
    {
        foreach (var key in new[] { PartKey(id), MetaKey(id) }) { var p = storage.GetPhysicalPath(key); if (File.Exists(p)) File.Delete(p); }
        return Task.CompletedTask;
    }

    /// <summary>Job nền: xoá file tạm bị bỏ dở quá 24 giờ. Trả về số lượt tải đã dọn.</summary>
    public int CleanupStale(DateTime nowUtc)
    {
        if (tenant.TenantId is null) return 0;
        var dir = storage.GetPhysicalPath(Folder);
        if (!Directory.Exists(dir)) return 0;
        var removed = 0;
        foreach (var f in Directory.EnumerateFiles(dir).Where(f => nowUtc - File.GetLastWriteTimeUtc(f) > StaleAfter))
        {
            try { File.Delete(f); if (f.EndsWith(".part")) removed++; } catch (IOException) { /* đang dùng, dọn lần sau */ }
        }
        return removed;
    }
}
