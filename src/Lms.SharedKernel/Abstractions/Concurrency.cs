namespace Lms.SharedKernel.Abstractions;

/// <summary>
/// Phiên bản dữ liệu (cột xmin, thuộc tính ẩn "Version") mà form sửa đã đọc lúc mở. Trang đăng ký trước khi gọi service;
/// DbContext dùng làm điều kiện khi lưu → người khác đã lưu trước thì báo ConflictException thay vì ghi đè. Mỗi request một bản (scoped).
/// </summary>
public sealed class ConcurrencyExpectations
{
    public const string VersionProperty = "Version";
    private readonly Dictionary<(Type Type, Guid Id), uint> _pending = [];

    public void Expect<T>(Guid? id, uint? version) where T : class
    {
        if (id is { } i && version is { } v) _pending[(typeof(T), i)] = v;
    }

    public bool TryGet(Type type, Guid id, out uint version) => _pending.TryGetValue((type, id), out version);
    public bool Any => _pending.Count > 0;
    public void Remove(Type type, Guid id) => _pending.Remove((type, id));
}
