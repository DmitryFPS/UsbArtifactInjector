using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace UsbArtifactInjector.Services;

public sealed class UsbVendorDatabase
{
    private static readonly Lazy<UsbVendorDatabase> LazyInstance = new(LoadDefault);
    private readonly Dictionary<string, string> _vendors = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, Dictionary<string, string>> _products = new(StringComparer.OrdinalIgnoreCase);

    public static UsbVendorDatabase Instance => LazyInstance.Value;

    public IReadOnlyDictionary<string, string> Vendors => _vendors;

    public string? LookupVendor(string vid) =>
        _vendors.TryGetValue(NormalizeVid(vid), out var name) ? name : null;

    public string? LookupProduct(string vid, string pid)
    {
        var v = NormalizeVid(vid);
        var p = NormalizePid(pid);
        return _products.TryGetValue(v, out var map) && map.TryGetValue(p, out var name) ? name : null;
    }

    public IEnumerable<(string Vid, string Pid, string Vendor, string Product)> Search(
        string? vidFilter,
        string? pidFilter,
        string? nameFilter,
        int max = 200)
    {
        var vid = NormalizeOptionalHex(vidFilter, 4);
        var pid = NormalizeOptionalHex(pidFilter, 4);
        var name = nameFilter?.Trim() ?? "";

        if (vid is not null && pid is not null)
        {
            var vendorName = LookupVendor(vid) ?? "Unknown";
            var productName = LookupProduct(vid, pid) ?? "Unknown";
            return [(vid, pid, vendorName, productName)];
        }

        if (vid is not null)
        {
            var results = new List<(string, string, string, string)>();
            var vendorName = LookupVendor(vid) ?? "Unknown";
            if (_products.TryGetValue(vid, out var products))
            {
                foreach (var (productPid, productName) in products)
                {
                    if (string.IsNullOrEmpty(name)
                        || productName.Contains(name, StringComparison.OrdinalIgnoreCase)
                        || productPid.Contains(name, StringComparison.OrdinalIgnoreCase))
                    {
                        results.Add((vid, productPid, vendorName, productName));
                        if (results.Count >= max)
                        {
                            return results;
                        }
                    }
                }
            }
            else if (string.IsNullOrEmpty(name) || vendorName.Contains(name, StringComparison.OrdinalIgnoreCase))
            {
                results.Add((vid, "0000", vendorName, "Unknown"));
            }

            return results;
        }

        if (pid is not null)
        {
            var results = new List<(string, string, string, string)>();
            foreach (var (searchVid, vendorName) in _vendors)
            {
                if (!_products.TryGetValue(searchVid, out var products)
                    || !products.TryGetValue(pid, out var productName))
                {
                    continue;
                }

                if (!string.IsNullOrEmpty(name)
                    && !vendorName.Contains(name, StringComparison.OrdinalIgnoreCase)
                    && !productName.Contains(name, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                results.Add((searchVid, pid, vendorName, productName));
                if (results.Count >= max)
                {
                    return results;
                }
            }

            return results;
        }

        return string.IsNullOrEmpty(name) ? [] : Search(name, max);
    }

    public IEnumerable<(string Vid, string Pid, string Vendor, string Product)> Search(string query, int max = 200)
    {
        query = query.Trim();
        if (string.IsNullOrEmpty(query))
        {
            return [];
        }

        var pairMatch = Regex.Match(
            query,
            @"^(?<vid>[0-9A-Fa-f]{4})\s*[: ]\s*(?<pid>[0-9A-Fa-f]{4})$",
            RegexOptions.CultureInvariant);
        if (pairMatch.Success)
        {
            return Search(pairMatch.Groups["vid"].Value, pairMatch.Groups["pid"].Value, null, max);
        }

        var q = query.ToLowerInvariant();
        var results = new List<(string, string, string, string)>();
        foreach (var (vid, vendorName) in _vendors)
        {
            if (_products.TryGetValue(vid, out var products))
            {
                foreach (var (pid, productName) in products)
                {
                    if (Matches(vid, pid, vendorName, productName, q))
                    {
                        results.Add((vid, pid, vendorName, productName));
                        if (results.Count >= max)
                        {
                            return results;
                        }
                    }
                }
            }
            else if (vendorName.Contains(q, StringComparison.OrdinalIgnoreCase) || vid.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                results.Add((vid, "0000", vendorName, "Unknown"));
                if (results.Count >= max)
                {
                    return results;
                }
            }
        }

        return results;
    }

    private static bool Matches(string vid, string pid, string vendor, string product, string q) =>
        vid.Contains(q, StringComparison.OrdinalIgnoreCase)
        || pid.Contains(q, StringComparison.OrdinalIgnoreCase)
        || vendor.Contains(q, StringComparison.OrdinalIgnoreCase)
        || product.Contains(q, StringComparison.OrdinalIgnoreCase);

    private static UsbVendorDatabase LoadDefault()
    {
        var db = new UsbVendorDatabase();
        foreach (var path in CandidatePaths())
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                db.ParseFile(path);
                return db;
            }
            catch
            {
                // try next path
            }
        }

        return db;
    }

    private static IEnumerable<string> CandidatePaths()
    {
        yield return Path.Combine(AppContext.BaseDirectory, "Assets", "USBVendors.txt");
        yield return @"C:\funy\USBVendors.txt";
        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Desktop), "USBVendors.txt");
    }

    private void ParseFile(string path)
    {
        using var reader = new StreamReader(path, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
        Parse(reader);
    }

    private void Parse(TextReader reader)
    {
        var vendorRegex = new Regex(@"^(?<vid>[0-9A-Fa-f]{4})\s{1,}(?<name>.+)$", RegexOptions.Compiled);
        var productRegex = new Regex(@"^\t(?<pid>[0-9A-Fa-f]{4})\s{1,}(?<name>.+)$", RegexOptions.Compiled);
        string? currentVid = null;

        while (reader.ReadLine() is { } rawLine)
        {
            var line = rawLine.TrimEnd('\r');
            if (string.IsNullOrWhiteSpace(line) || line.StartsWith('#'))
            {
                continue;
            }

            var vendorMatch = vendorRegex.Match(line);
            if (vendorMatch.Success)
            {
                currentVid = vendorMatch.Groups["vid"].Value.ToUpperInvariant();
                _vendors[currentVid] = vendorMatch.Groups["name"].Value.Trim();
                continue;
            }

            if (currentVid is null)
            {
                continue;
            }

            var productMatch = productRegex.Match(line);
            if (!productMatch.Success)
            {
                continue;
            }

            if (!_products.TryGetValue(currentVid, out var pidMap))
            {
                pidMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                _products[currentVid] = pidMap;
            }

            pidMap[productMatch.Groups["pid"].Value.ToUpperInvariant()] =
                productMatch.Groups["name"].Value.Trim();
        }
    }

    private static string NormalizeVid(string vid) =>
        vid.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
            .Replace(":", "", StringComparison.Ordinal)
            .Trim()
            .PadLeft(4, '0')
            .ToUpperInvariant();

    private static string NormalizePid(string pid) =>
        pid.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
            .Replace(":", "", StringComparison.Ordinal)
            .Trim()
            .PadLeft(4, '0')
            .ToUpperInvariant();

    private static string? NormalizeOptionalHex(string? value, int length)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var cleaned = value.Replace("0x", "", StringComparison.OrdinalIgnoreCase)
            .Replace(":", "", StringComparison.Ordinal)
            .Trim();
        if (cleaned.Length == 0)
        {
            return null;
        }

        return cleaned.PadLeft(length, '0')[..length].ToUpperInvariant();
    }
}
