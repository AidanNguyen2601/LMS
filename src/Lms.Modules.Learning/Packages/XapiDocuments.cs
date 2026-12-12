using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Lms.Modules.Learning.Packages;

/// <summary>Lỗi của xAPI Document API kèm mã HTTP (400, 409, 412, 413...).</summary>
public sealed class XapiException(int status, string message) : Exception(message)
{
    public int Status { get; } = status;
}

/// <summary>Quy tắc thuần của xAPI Document API 1.0.3 (xem tests): ETag, điều kiện đồng thời, gộp JSON.</summary>
public static class XapiDocumentRules
{
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>ETag = SHA-1 của nội dung (dạng chữ thường). Khi gửi ra header thì bọc trong dấu nháy kép.</summary>
    public static string ComputeETag(byte[] content) => Convert.ToHexString(SHA1.HashData(content)).ToLowerInvariant();

    private static string Clean(string? etag) => (etag ?? "").Trim().Trim('"').Replace("W/", "").Trim('"');

    /// <summary>
    /// Kiểm tra điều kiện trước khi ghi (PUT/POST/DELETE). existingETag = null nếu chưa có tài liệu.
    /// requireConcurrency: Activity/Agent Profile — nếu tài liệu đã có mà không gửi If-Match/If-None-Match thì 409 (spec).
    /// Trả về mã lỗi (409/412) hoặc null nếu được ghi.
    /// </summary>
    public static int? CheckWrite(string? existingETag, string? ifMatch, string? ifNoneMatch, bool requireConcurrency)
    {
        if (!string.IsNullOrEmpty(ifNoneMatch))
        {
            if (Clean(ifNoneMatch) == "*") return existingETag is not null ? 412 : null;
            return existingETag is not null && Clean(ifNoneMatch) == existingETag ? 412 : null;
        }
        if (!string.IsNullOrEmpty(ifMatch))
            return existingETag is not null && (Clean(ifMatch) == "*" || Clean(ifMatch) == existingETag) ? null : 412;
        return requireConcurrency && existingETag is not null ? 409 : null;
    }

    public static bool IsJson(string? contentType) =>
        contentType is not null && contentType.Split(';')[0].Trim().Equals("application/json", StringComparison.OrdinalIgnoreCase);

    /// <summary>POST: gộp hai tài liệu JSON (đối tượng) theo từng thuộc tính cấp cao nhất — thuộc tính mới ghi đè thuộc tính cũ cùng tên.</summary>
    public static byte[] MergeJson(byte[] existing, byte[] incoming)
    {
        JsonObject Parse(byte[] b, string which) =>
            (JsonNode.Parse(b) as JsonObject) ?? throw new XapiException(400, $"Tài liệu {which} không phải đối tượng JSON.");
        try
        {
            var target = Parse(existing, "hiện có");
            foreach (var p in Parse(incoming, "gửi lên").ToList()) { target.Remove(p.Key); target[p.Key] = p.Value?.DeepClone(); }
            return JsonSerializer.SerializeToUtf8Bytes(target);
        }
        catch (JsonException) { throw new XapiException(400, "JSON không hợp lệ."); }
    }
}

public sealed record XapiDocKey(XapiDocumentKind Kind, Guid UserId, string ActivityId, Guid Registration);

/// <summary>Lưu và đọc tài liệu xAPI (State, Activity Profile, Agent Profile) — cô lập theo doanh nghiệp bằng query filter, theo người học bằng UserId.</summary>
public sealed class XapiDocumentService(DbContext db, IClock clock)
{
    private static bool RequireConcurrency(XapiDocumentKind k) => k != XapiDocumentKind.State;

    private IQueryable<XapiDocument> Scope(XapiDocKey k) =>
        db.Set<XapiDocument>().Where(d => d.Kind == k.Kind && d.UserId == k.UserId && d.ActivityId == k.ActivityId && d.Registration == k.Registration);

    public Task<XapiDocument?> GetAsync(XapiDocKey k, string docId, CancellationToken ct = default) =>
        Scope(k).AsNoTracking().FirstOrDefaultAsync(d => d.DocId == docId, ct);

    public async Task<List<string>> ListIdsAsync(XapiDocKey k, DateTime? since, CancellationToken ct = default)
    {
        var q = Scope(k).AsNoTracking();
        if (since is { } s) q = q.Where(d => (d.UpdatedAt ?? d.CreatedAt) > s);
        return await q.OrderBy(d => d.DocId).Select(d => d.DocId).ToListAsync(ct);
    }

    /// <summary>PUT thay thế; POST gộp (chỉ khi cả hai là JSON, ngược lại thay thế). Trả về tài liệu đã lưu.</summary>
    public async Task<XapiDocument> WriteAsync(XapiDocKey k, string docId, byte[] content, string? contentType, bool merge, string? ifMatch, string? ifNoneMatch, CancellationToken ct = default)
    {
        if (content.Length > XapiDocumentRules.MaxBytes) throw new XapiException(413, "Tài liệu vượt quá 5 MB.");
        var doc = await Scope(k).FirstOrDefaultAsync(d => d.DocId == docId, ct);
        if (XapiDocumentRules.CheckWrite(doc?.ETag, ifMatch, ifNoneMatch, RequireConcurrency(k.Kind)) is { } code)
            throw new XapiException(code, code == 409 ? "Tài liệu đã tồn tại: cần gửi If-Match hoặc If-None-Match." : "Điều kiện If-Match/If-None-Match không thoả.");
        var type = string.IsNullOrWhiteSpace(contentType) ? "application/octet-stream" : contentType.Length > 200 ? contentType[..200] : contentType;
        if (merge && doc is not null && XapiDocumentRules.IsJson(doc.ContentType) && XapiDocumentRules.IsJson(type)) content = XapiDocumentRules.MergeJson(doc.Content, content);
        else if (merge && doc is not null && (XapiDocumentRules.IsJson(doc.ContentType) != XapiDocumentRules.IsJson(type))) throw new XapiException(400, "POST chỉ gộp được hai tài liệu cùng là JSON.");
        if (doc is null) db.Add(doc = new XapiDocument { Kind = k.Kind, UserId = k.UserId, ActivityId = k.ActivityId, Registration = k.Registration, DocId = docId });
        doc.Content = content; doc.ContentType = type; doc.ETag = XapiDocumentRules.ComputeETag(content);
        doc.UpdatedAt = clock.UtcNow;
        await db.SaveChangesAsync(ct);
        return doc;
    }

    /// <summary>Xoá một tài liệu (docId) hoặc toàn bộ tài liệu của phạm vi (docId = null — chỉ State có nghĩa theo spec).</summary>
    public async Task<bool> DeleteAsync(XapiDocKey k, string? docId, string? ifMatch, CancellationToken ct = default)
    {
        var docs = await Scope(k).Where(d => docId == null || d.DocId == docId).ToListAsync(ct);
        if (docs.Count == 0) return false;
        if (docId is not null && !string.IsNullOrEmpty(ifMatch) && XapiDocumentRules.CheckWrite(docs[0].ETag, ifMatch, null, false) is { } code)
            throw new XapiException(code, "Điều kiện If-Match không thoả.");
        db.RemoveRange(docs);
        await db.SaveChangesAsync(ct);
        return true;
    }
}
