using System.IO.Compression;
using System.Xml.Linq;
using Lms.Modules.Learning.Domain;
using Lms.SharedKernel.Errors;

namespace Lms.Modules.Learning.Packages;

public sealed record PackageManifest(PackageStandard Standard, string LaunchPath, string? Title, string? ActivityId, string? MoveOn = null, decimal? MasteryScore = null);

/// <summary>Đọc imsmanifest.xml (SCORM 1.2/2004) hoặc tincan.xml (xAPI) để biết chuẩn và file khởi chạy.</summary>
public static class PackageManifestParser
{
    public static PackageManifest ParseScorm(string xml)
    {
        var doc = XDocument.Parse(xml);
        var root = doc.Root ?? throw new ValidationException("imsmanifest.xml rỗng.");
        XNamespace ns = root.GetDefaultNamespace();
        var schemaVersion = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "schemaversion")?.Value.Trim() ?? "";
        var standard = schemaVersion.StartsWith("1.2") || schemaVersion.Length == 0 && ns.NamespaceName.Contains("imscp_rootv1p1p2")
            ? PackageStandard.Scorm12 : PackageStandard.Scorm2004;

        var orgs = root.Elements().FirstOrDefault(e => e.Name.LocalName == "organizations");
        var defaultOrgId = orgs?.Attribute("default")?.Value;
        var org = orgs?.Elements().FirstOrDefault(e => e.Name.LocalName == "organization" && (defaultOrgId == null || e.Attribute("identifier")?.Value == defaultOrgId))
                  ?? orgs?.Elements().FirstOrDefault(e => e.Name.LocalName == "organization");
        var title = org?.Elements().FirstOrDefault(e => e.Name.LocalName == "title")?.Value.Trim();
        var firstItem = org?.Descendants().FirstOrDefault(e => e.Name.LocalName == "item" && e.Attribute("identifierref") != null);

        var resources = root.Elements().FirstOrDefault(e => e.Name.LocalName == "resources");
        var resource = resources?.Elements().FirstOrDefault(e => e.Name.LocalName == "resource" && e.Attribute("identifier")?.Value == firstItem?.Attribute("identifierref")?.Value)
                       ?? resources?.Elements().FirstOrDefault(e => e.Name.LocalName == "resource" && e.Attribute("href") != null);
        var href = resource?.Attribute("href")?.Value ?? throw new ValidationException("Không tìm thấy file khởi chạy (resource href) trong imsmanifest.xml.");
        XNamespace xmlNs = "http://www.w3.org/XML/1998/namespace";
        var basePath = (resources?.Attribute(xmlNs + "base")?.Value ?? "") + (resource.Attribute(xmlNs + "base")?.Value ?? "");
        var parameters = firstItem?.Attribute("parameters")?.Value;
        var launch = NormalizePath(basePath + href) + (string.IsNullOrEmpty(parameters) ? "" : (parameters.StartsWith('?') ? parameters : "?" + parameters));
        return new PackageManifest(standard, launch, title, null);
    }

    public static PackageManifest ParseTinCan(string xml)
    {
        var doc = XDocument.Parse(xml);
        var activity = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "activity" && e.Element(e.Name.Namespace + "launch") != null)
                       ?? doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "activity")
                       ?? throw new ValidationException("tincan.xml không có activity.");
        var launch = activity.Elements().FirstOrDefault(e => e.Name.LocalName == "launch")?.Value.Trim()
                     ?? throw new ValidationException("tincan.xml thiếu thẻ launch.");
        var title = activity.Elements().FirstOrDefault(e => e.Name.LocalName == "name")?.Value.Trim();
        return new PackageManifest(PackageStandard.Xapi, NormalizePath(launch), title, activity.Attribute("id")?.Value);
    }

    /// <summary>Đọc manifest trong file zip (gốc hoặc một thư mục con duy nhất). Gói cmi5 nhiều AU: trả AU đầu tiên — dùng <see cref="ReadUnitsFromZip"/> để lấy đủ.</summary>
    public static (PackageManifest Manifest, string RootPrefix) ReadFromZip(ZipArchive zip)
    {
        var (units, _, prefix) = ReadUnitsFromZip(zip);
        return (units[0], prefix);
    }

    /// <summary>
    /// Đọc manifest trong file zip: SCORM/xAPI cho một đơn vị; cmi5 cho mỗi AU một đơn vị (theo thứ tự trong cmi5.xml).
    /// PackageTitle = tên khoá học (cmi5) hoặc tên trong manifest. LaunchPath đã gồm thư mục chứa manifest.
    /// </summary>
    public static (List<PackageManifest> Units, string? PackageTitle, string RootPrefix) ReadUnitsFromZip(ZipArchive zip)
    {
        // Ưu tiên: cmi5.xml (cmi5) → imsmanifest.xml (SCORM) → tincan.xml (xAPI); manifest ở thư mục nông nhất
        static int Rank(string name) => name.Equals("cmi5.xml", StringComparison.OrdinalIgnoreCase) ? 0 : name.StartsWith("ims", StringComparison.OrdinalIgnoreCase) ? 1 : 2;
        var entry = zip.Entries.Where(e => e.Name.Equals("imsmanifest.xml", StringComparison.OrdinalIgnoreCase) || e.Name.Equals("tincan.xml", StringComparison.OrdinalIgnoreCase)
                                           || e.Name.Equals("cmi5.xml", StringComparison.OrdinalIgnoreCase))
            .OrderBy(e => e.FullName.Count(c => c == '/')).ThenBy(e => Rank(e.Name))
            .FirstOrDefault() ?? throw new ValidationException("File zip không phải gói SCORM/xAPI/cmi5 (thiếu imsmanifest.xml, tincan.xml hoặc cmi5.xml).");
        using var reader = new StreamReader(entry.Open());
        var xml = reader.ReadToEnd();
        var prefix = entry.FullName[..^entry.Name.Length];
        if (Rank(entry.Name) == 0)
            return (ParseCmi5All(xml).Select(m => m with { LaunchPath = prefix + m.LaunchPath }).ToList(), Cmi5Rules.CourseTitle(xml), prefix);
        var manifest = Rank(entry.Name) == 1 ? ParseScorm(xml) : ParseTinCan(xml);
        return ([manifest with { LaunchPath = prefix + manifest.LaunchPath }], manifest.Title, prefix);
    }

    public static PackageManifest ParseCmi5(string xml)
    {
        var au = Cmi5Rules.Parse(xml);
        return new PackageManifest(PackageStandard.Cmi5, NormalizePath(au.Url), au.Title, au.Id, au.MoveOn, au.MasteryScore);
    }

    /// <summary>Mỗi AU của cmi5.xml thành một đơn vị (Title = tên AU, kèm tên block nếu có).</summary>
    public static List<PackageManifest> ParseCmi5All(string xml) =>
        Cmi5Rules.ParseAll(xml).Select(au => new PackageManifest(PackageStandard.Cmi5, NormalizePath(au.Url),
            au.Block is { Length: > 0 } b && au.Title is { Length: > 0 } t ? $"{b} — {t}" : au.Title ?? au.Block, au.Id, au.MoveOn, au.MasteryScore)).ToList();

    /// <summary>Tên gói cho từng đơn vị: một đơn vị → tên gói; nhiều AU → "Tên gói — tên AU" (AU không tên → "AU n").</summary>
    public static string UnitTitle(string baseTitle, string? unitTitle, int index, int count)
    {
        var t = count <= 1 ? baseTitle : $"{baseTitle} — {(string.IsNullOrWhiteSpace(unitTitle) ? $"AU {index + 1}" : unitTitle.Trim())}";
        return t.Length <= 300 ? t : t[..300];
    }

    public static string NormalizePath(string path) => path.Replace('\\', '/').TrimStart('/');
}

/// <summary>Giải nén an toàn: chặn zip-slip (../), đường dẫn tuyệt đối, giới hạn dung lượng.</summary>
public static class SafeZip
{
    public const long MaxUncompressedBytes = 1024L * 1024 * 1024; // 1 GB
    public const int MaxEntries = 20000;

    public static long ExtractTo(ZipArchive zip, string destination)
    {
        var root = Path.GetFullPath(destination) + Path.DirectorySeparatorChar;
        if (zip.Entries.Count > MaxEntries) throw new ValidationException("Gói có quá nhiều file.");
        long total = 0;
        foreach (var entry in zip.Entries)
        {
            total += entry.Length;
            if (total > MaxUncompressedBytes) throw new ValidationException("Gói giải nén vượt quá 1 GB.");
            var target = Path.GetFullPath(Path.Combine(root, entry.FullName.Replace('\\', '/')));
            if (!target.StartsWith(root, StringComparison.Ordinal)) throw new ValidationException($"Đường dẫn không hợp lệ trong gói: {entry.FullName}");
            if (entry.FullName.EndsWith('/')) { Directory.CreateDirectory(target); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
        }
        return total;
    }

    public static bool IsInside(string root, string candidate)
    {
        var r = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(candidate).StartsWith(r, StringComparison.Ordinal);
    }
}

public sealed record ScormOutcome(bool Completed, bool? Passed, decimal? Score, string? CompletionStatus, string? SuccessStatus);

/// <summary>Diễn giải dữ liệu CMI do gói SCORM gửi về.</summary>
public static class ScormStatusInterpreter
{
    public static ScormOutcome Interpret(PackageStandard standard, IReadOnlyDictionary<string, string> cmi)
    {
        string? Get(string k) => cmi.TryGetValue(k, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim().ToLowerInvariant() : null;
        decimal? Num(string k) => cmi.TryGetValue(k, out var v) && decimal.TryParse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;

        if (standard == PackageStandard.Scorm12)
        {
            var status = Get("cmi.core.lesson_status");
            bool? passed = status switch { "passed" => true, "failed" => false, _ => null };
            return new ScormOutcome(status is "completed" or "passed", passed, Num("cmi.core.score.raw"), status, passed switch { true => "passed", false => "failed", _ => null });
        }
        var completion = Get("cmi.completion_status");
        var success = Get("cmi.success_status");
        bool? p = success switch { "passed" => true, "failed" => false, _ => null };
        var score = Num("cmi.score.raw") ?? (Num("cmi.score.scaled") is { } s ? Math.Round(s * 100, 2) : null);
        return new ScormOutcome(completion == "completed" || success == "passed", p, score, completion, success);
    }
}
