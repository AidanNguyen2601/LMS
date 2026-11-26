using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace Lms.Infrastructure.Storage;

/// <summary>
/// Lưu file trên đĩa (Docker volume /data/files). Khoá file dạng "{tenantId}/{thư mục}/{guid}_{tên}".
/// Chống truy cập ngoài thư mục gốc. Muốn dùng S3/Azure Blob: viết class mới implement IFileStorage.
/// </summary>
public sealed partial class LocalFileStorage : SharedKernel.Abstractions.IFileStorage
{
    private readonly string _root;

    public LocalFileStorage(IConfiguration config, IHostEnvironment env)
    {
        var path = config["Storage:RootPath"] is { Length: > 0 } p ? p : "data/files";
        _root = Path.GetFullPath(Path.IsPathRooted(path) ? path : Path.Combine(env.ContentRootPath, path));
        Directory.CreateDirectory(_root);
    }

    public async Task<string> SaveAsync(Stream content, string folder, string fileName, CancellationToken ct = default)
    {
        var safeFolder = string.Join('/', folder.Split('/', StringSplitOptions.RemoveEmptyEntries).Select(s => UnsafeChars().Replace(s, "-")));
        var name = Path.GetFileName(fileName);
        var ext = UnsafeChars().Replace(Path.GetExtension(name).ToLowerInvariant(), "");
        var stem = UnsafeChars().Replace(Path.GetFileNameWithoutExtension(name), "-");
        if (stem.Length > 60) stem = stem[..60];
        var key = $"{safeFolder}/{Guid.NewGuid():N}_{stem}{(ext.Length > 0 ? "." + ext.TrimStart('.') : "")}";
        var full = GetPhysicalPath(key);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        await using var fs = File.Create(full);
        await content.CopyToAsync(fs, ct);
        return key;
    }

    public Task<Stream?> OpenReadAsync(string key, CancellationToken ct = default)
    {
        var full = GetPhysicalPath(key);
        return Task.FromResult<Stream?>(File.Exists(full) ? File.OpenRead(full) : null);
    }

    public Task DeleteAsync(string key, CancellationToken ct = default)
    {
        var full = GetPhysicalPath(key);
        if (File.Exists(full)) File.Delete(full);
        return Task.CompletedTask;
    }

    public Task DeleteFolderAsync(string folderKey, CancellationToken ct = default)
    {
        var full = GetPhysicalPath(folderKey);
        if (Directory.Exists(full) && full != _root) Directory.Delete(full, recursive: true);
        return Task.CompletedTask;
    }

    public string GetPhysicalPath(string key)
    {
        var full = Path.GetFullPath(Path.Combine(_root, key.Replace('\\', '/').TrimStart('/')));
        if (!full.StartsWith(_root, StringComparison.Ordinal)) throw new UnauthorizedAccessException("Đường dẫn file không hợp lệ.");
        return full;
    }

    [GeneratedRegex("[^a-zA-Z0-9._-]")] private static partial Regex UnsafeChars();
}
