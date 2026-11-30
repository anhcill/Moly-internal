using System.IO;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed record FinanceWorkspacePreferences(
    int? FromYear = null,
    int? FromMonth = null,
    int? HorizonMonths = null,
    string? DetailScope = null);

/// <summary>
/// Lưu tùy chọn Kỳ xem và phạm vi đối soát bảng lương theo người dùng Windows hiện tại.
/// </summary>
public sealed class FinanceWorkspacePreferencesStore
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true
    };

    private readonly object _syncRoot = new();
    private readonly string _filePath;
    private FinanceWorkspacePreferences? _cached;

    public FinanceWorkspacePreferencesStore(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        _filePath = filePath;
    }

    public static string DefaultFilePath { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MOLY",
        "InternalManagement",
        "finance-workspace-prefs.json");

    public static FinanceWorkspacePreferencesStore Shared { get; } = new(DefaultFilePath);

    public FinanceWorkspacePreferences Load()
    {
        lock (_syncRoot)
        {
            if (_cached is not null)
                return _cached;

            _cached = new FinanceWorkspacePreferences();
            try
            {
                if (!File.Exists(_filePath))
                    return _cached;

                using var stream = File.OpenRead(_filePath);
                var parsed = JsonSerializer.Deserialize<FinanceWorkspacePreferences>(stream, JsonOptions);
                if (parsed is not null)
                    _cached = Sanitize(parsed);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                // Lỗi đọc tệp cấu hình cục bộ không được làm gián đoạn màn hình tài chính.
            }

            return _cached;
        }
    }

    public DateTime? TryGetSavedFromMonth()
    {
        var prefs = Load();
        if (prefs.FromYear is >= 2000 and <= 2100 && prefs.FromMonth is >= 1 and <= 12)
            return new DateTime(prefs.FromYear.Value, prefs.FromMonth.Value, 1);
        return null;
    }

    public void Save(DateTime fromMonth, int horizonMonths, string? detailScope = null)
    {
        lock (_syncRoot)
        {
            var current = Load();
            var next = Sanitize(new FinanceWorkspacePreferences(
                FromYear: fromMonth.Year,
                FromMonth: fromMonth.Month,
                HorizonMonths: horizonMonths,
                DetailScope: string.IsNullOrWhiteSpace(detailScope) ? current.DetailScope : detailScope));

            _cached = next;
            TryWrite(next);
        }
    }

    public void SaveDetailScope(string detailScope)
    {
        if (string.IsNullOrWhiteSpace(detailScope))
            return;

        lock (_syncRoot)
        {
            var current = Load();
            var next = Sanitize(current with { DetailScope = detailScope.Trim() });
            _cached = next;
            TryWrite(next);
        }
    }

    private static FinanceWorkspacePreferences Sanitize(FinanceWorkspacePreferences prefs)
    {
        int? year = prefs.FromYear is >= 2000 and <= 2100 ? prefs.FromYear : null;
        int? month = prefs.FromMonth is >= 1 and <= 12 ? prefs.FromMonth : null;
        if (!year.HasValue || !month.HasValue)
        {
            year = null;
            month = null;
        }

        int? horizon = prefs.HorizonMonths is >= 1 and <= 24 ? prefs.HorizonMonths : null;
        var scope = prefs.DetailScope is "SelectedMonth" or "Horizon" or "All"
            ? prefs.DetailScope
            : null;

        return new FinanceWorkspacePreferences(year, month, horizon, scope);
    }

    private void TryWrite(FinanceWorkspacePreferences prefs)
    {
        try
        {
            var directory = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(directory))
                Directory.CreateDirectory(directory);

            var temporaryPath = $"{_filePath}.{Environment.ProcessId}.tmp";
            using (var stream = File.Create(temporaryPath))
            {
                JsonSerializer.Serialize(stream, prefs, JsonOptions);
            }

            File.Move(temporaryPath, _filePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Lưu tùy chọn là tiện ích phụ, không làm gián đoạn thao tác chính.
        }
    }
}
