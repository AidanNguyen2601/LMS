using Npgsql;

namespace Lms.Infrastructure.Persistence;

/// <summary>
/// Giới hạn pool kết nối PostgreSQL của ứng dụng (Database:MaxPoolSize, mặc định 50). Mặc định của Npgsql là 100 = đúng max_connections
/// mặc định của PostgreSQL: khi đông người, ứng dụng mở hết 100 kết nối, khoá phân tán/job nền/công cụ quản trị không còn chỗ, request lỗi
/// "too many clients". Giới hạn thấp hơn → request xếp hàng chờ kết nối rảnh (nhanh vì mỗi request giữ kết nối rất ngắn).
/// Chạy nhiều máy chủ: tổng (MaxPoolSize × số máy chủ) phải nhỏ hơn max_connections của PostgreSQL.
/// </summary>
public static class DbPool
{
    public const int DefaultMaxPoolSize = 50;

    public static string Apply(string connectionString, string? configured)
    {
        var b = new NpgsqlConnectionStringBuilder(connectionString);
        // Chuỗi kết nối đã ghi rõ Maximum Pool Size thì giữ nguyên
        if (connectionString.Contains("Maximum Pool Size", StringComparison.OrdinalIgnoreCase) || connectionString.Contains("Max Pool Size", StringComparison.OrdinalIgnoreCase))
            return connectionString;
        b.MaxPoolSize = int.TryParse(configured, out var n) && n is > 0 and <= 1000 ? n : DefaultMaxPoolSize;
        return b.ConnectionString;
    }
}
