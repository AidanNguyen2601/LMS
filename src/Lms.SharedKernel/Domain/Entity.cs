namespace Lms.SharedKernel.Domain;

/// <summary>Entity gốc: khoá Guid v7 (tăng dần theo thời gian, tốt cho index PostgreSQL) + thông tin audit.</summary>
public abstract class Entity
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public DateTime CreatedAt { get; set; }
    public Guid? CreatedBy { get; set; }
    public DateTime? UpdatedAt { get; set; }
    public Guid? UpdatedBy { get; set; }
}

/// <summary>Dữ liệu thuộc về một doanh nghiệp (tenant). DbContext tự lọc theo tenant đang đăng nhập.</summary>
public interface ITenantEntity
{
    Guid TenantId { get; set; }
}

public abstract class TenantEntity : Entity, ITenantEntity
{
    public Guid TenantId { get; set; }
}

/// <summary>Đánh dấu entity không ghi audit log (bảng ghi nhiều như tiến độ, thống kê).</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class NotAuditedAttribute : Attribute
{
}

/// <summary>Thuộc tính thay đổi thường xuyên, không cần ghi audit (VD lần đăng nhập cuối). Bản ghi chỉ đổi các thuộc tính này thì không sinh dòng audit.</summary>
[AttributeUsage(AttributeTargets.Property)]
public sealed class AuditIgnoreAttribute : Attribute
{
}
