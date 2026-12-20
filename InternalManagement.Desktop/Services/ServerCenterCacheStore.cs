using System.IO;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

/// <summary>
/// Lưu cục bộ ảnh chụp (snapshot) trạng thái dịch vụ, chi phí và biểu đồ lịch sử của Trung tâm máy chủ
/// để mở trang tức thì mà không phải gọi Railway CLI mỗi lần chuyển tab.
/// Chỉ lưu dữ liệu vận hành không nhạy cảm (không lưu token, mật khẩu hay biến môi trường).
/// </summary>
internal sealed class ServerCenterCacheStore
{
    private const int MaxHistoryEntries = 40;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    private readonly string _cachePath;

    public ServerCenterCacheStore(string? cachePath = null)
    {
        _cachePath = string.IsNullOrWhiteSpace(cachePath)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MOLY",
                "InternalManagement",
                "server-center-cache.json")
            : cachePath;
    }

    public CachedServerSnapshot? Load()
    {
        try
        {
            if (!File.Exists(_cachePath)) return null;
            var json = File.ReadAllText(_cachePath);
            var snapshot = JsonSerializer.Deserialize<CachedServerSnapshot>(json, JsonOptions);
            if (snapshot?.Report is null) return null;
            return snapshot;
        }
        catch (IOException)
        {
            return null;
        }
        catch (JsonException)
        {
            DeleteQuietly();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(
        RailwayReport report,
        string? selectedProjectId,
        IReadOnlyDictionary<string, CachedMetricHistory>? histories = null)
    {
        ArgumentNullException.ThrowIfNull(report);

        try
        {
            var trimmedHistories = histories is null || histories.Count == 0
                ? new Dictionary<string, CachedMetricHistory>(StringComparer.Ordinal)
                : histories
                    .OrderByDescending(kv => kv.Value.FetchedAt)
                    .Take(MaxHistoryEntries)
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

            var snapshot = new CachedServerSnapshot(
                Version: 1,
                Report: report,
                SelectedProjectId: selectedProjectId ?? "",
                Histories: trimmedHistories);

            var dir = Path.GetDirectoryName(_cachePath);
            if (!string.IsNullOrWhiteSpace(dir))
            {
                Directory.CreateDirectory(dir);
            }

            var payload = JsonSerializer.Serialize(snapshot, JsonOptions);
            var tmpPath = $"{_cachePath}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmpPath, payload);
            File.Move(tmpPath, _cachePath, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public void Clear() => DeleteQuietly();

    public static string HistoryKey(ServiceStat row, string window)
        => $"{row.ProjectId}|{row.EnvId}|{row.Id}|{window}";

    public CachedProviderCostsSnapshot? LoadProviderCosts(Guid actor, string month)
    {
        if (actor == Guid.Empty || string.IsNullOrWhiteSpace(month)) return null;
        var path = ProviderCachePath(actor);
        try
        {
            if (!File.Exists(path)) return null;
            var snapshot = JsonSerializer.Deserialize<CachedProviderCostsSnapshot>(File.ReadAllText(path), JsonOptions);
            if (snapshot is null || !string.Equals(snapshot.Month, month, StringComparison.Ordinal)) return null;
            return snapshot;
        }
        catch (IOException) { return null; }
        catch (JsonException) { DeletePathQuietly(path); return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public void SaveProviderCosts(Guid actor, string month, IReadOnlyList<CachedProviderCostEntry> entries)
    {
        if (actor == Guid.Empty || string.IsNullOrWhiteSpace(month)) return;
        var path = ProviderCachePath(actor);
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrWhiteSpace(dir)) Directory.CreateDirectory(dir);
            var payload = JsonSerializer.Serialize(
                new CachedProviderCostsSnapshot(1, month, entries.ToArray(), DateTime.Now),
                JsonOptions);
            var tmpPath = $"{path}.{Environment.ProcessId}.tmp";
            File.WriteAllText(tmpPath, payload);
            File.Move(tmpPath, path, overwrite: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private string ProviderCachePath(Guid actor)
    {
        var dir = Path.GetDirectoryName(_cachePath) ?? Path.GetTempPath();
        return Path.Combine(dir, $"provider-costs-cache-{actor:N}.json");
    }

    private void DeleteQuietly() => DeletePathQuietly(_cachePath);

    private static void DeletePathQuietly(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

internal sealed record CachedMetricHistory(double[][] Series, DateTime FetchedAt);

internal sealed record CachedServerSnapshot(
    int Version,
    RailwayReport Report,
    string SelectedProjectId,
    Dictionary<string, CachedMetricHistory>? Histories);

internal sealed record CachedProviderCostEntry(CostReport Report, string Time);

internal sealed record CachedProviderCostsSnapshot(
    int Version,
    string Month,
    CachedProviderCostEntry[] Entries,
    DateTime SavedAt);
