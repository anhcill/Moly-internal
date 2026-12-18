using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

internal enum CostSource { R2, Bunny, Vercel, Ai }

internal sealed record UsageLine(string Item, string Usage, decimal? Cost = null)
{
    public string Amount => CostReport.Money(Cost);
}

internal sealed record CostReport(CostSource Source, string Status, decimal? Cost = null, UsageLine[]? Lines = null)
{
    public string Name => Source switch
    {
        CostSource.R2 => "Cloudflare R2",
        CostSource.Bunny => "Bunny Stream",
        CostSource.Vercel => "Vercel",
        _ => "AI API · CSCA Moly"
    };
    public string Amount => Money(Cost);
    public static string Money(decimal? amount) => amount is null ? "—" : amount.Value.ToString("N6", CultureInfo.InvariantCulture);
}

internal sealed partial class ProviderCosts(HttpClient? client = null,
    Func<DateTimeOffset, CancellationToken, Task<string>>? aiQuery = null)
{
    private static readonly HttpClient Shared = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false })
    {
        MaxResponseContentBufferSize = 32 * 1024 * 1024,
        Timeout = TimeSpan.FromSeconds(35)
    };
    private const decimal GB = 1_000_000_000m;

    public async Task<CostReport> Read(CostSource source, ProviderSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(TimeSpan.FromSeconds(60));
        try
        {
            ct.ThrowIfCancellationRequested();
            settings.Validate();
            now = now.ToUniversalTime();
            var start = new DateTimeOffset(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
            var result = source switch
            {
                CostSource.R2 when settings.CloudToken != "" => await R2(settings, start, now, limit.Token),
                CostSource.Bunny when settings.BunnyKey != "" => await Bunny(settings, now, limit.Token),
                CostSource.Vercel when settings.VercelToken != "" => await Vercel(settings, start, now, limit.Token),
                CostSource.Ai => Ai(await (aiQuery ?? QueryAi)(now, limit.Token).ConfigureAwait(false)),
                _ => new CostReport(source, "Chưa cấu hình")
            };
            limit.Token.ThrowIfCancellationRequested();
            return result;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return new(source, "Quá thời gian chờ. Thử tải lại."); }
        catch (HttpRequestException ex)
        {
            return new(source, ex.StatusCode switch
            {
                System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.Forbidden => "Kiểm tra khóa và quyền đọc.",
                System.Net.HttpStatusCode.TooManyRequests => "Đã đến giới hạn API. Thử lại sau.",
                null => "Không kết nối được API hoặc phản hồi quá lớn.",
                _ => $"API trả HTTP {(int)ex.StatusCode}. Kiểm tra cấu hình."
            });
        }
        // Never propagate provider payloads, CLI output or credentials into the view.
        catch (Exception)
        {
            return new(source, source == CostSource.Ai ? "Kiểm tra railway login, psql và bảng ai_token_usage."
                : "Không đọc đủ dữ liệu. Kiểm tra tài khoản, quyền và định dạng API.");
        }
    }

    private async Task<string> Send(HttpRequestMessage request, string key, CancellationToken ct)
    {
        if (request.RequestUri!.Host == "api.bunny.net") request.Headers.Add("AccessKey", key);
        else request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await (client ?? Shared).SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(ct);
    }

    private static decimal Number(JsonElement row, string key) =>
        decimal.Parse(row.GetProperty(key).ToString(), NumberStyles.Float, CultureInfo.InvariantCulture);

    private static string Timestamp(DateTimeOffset when) =>
        when.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private async Task<CostReport> Vercel(ProviderSettings settings, DateTimeOffset start, DateTimeOffset now, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"https://api.vercel.com/v1/billing/charges?teamId={settings.VercelTeam}&from={Timestamp(start)}&to={Timestamp(now)}");
        using var body = new StringReader(await Send(request, settings.VercelToken, ct).ConfigureAwait(false));
        var totals = new Dictionary<string, decimal>();
        while (body.ReadLine() is { } line)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(line)) continue;
            using var document = JsonDocument.Parse(line);
            var row = document.RootElement;
            if (row.GetProperty("BillingCurrency").GetString() != "USD")
                return new(CostSource.Vercel, "Khác USD • chưa quy đổi");
            var service = row.GetProperty("ServiceName").GetString() ?? throw new InvalidDataException();
            totals[service] = totals.GetValueOrDefault(service) + Number(row, "BilledCost");
        }
        if (totals.Count == 0) return new(CostSource.Vercel, "Chưa có dòng phí");
        return new(CostSource.Vercel, $"BilledCost · {totals.Count} dịch vụ", totals.Values.Sum(),
            totals.OrderByDescending(x => x.Value).Select(x => new UsageLine(x.Key, settings.VercelTeam, x.Value)).ToArray());
    }

    private async Task<CostReport> Bunny(ProviderSettings settings, DateTimeOffset now, CancellationToken ct)
    {
        var lines = new List<UsageLine>();
        var seen = new HashSet<long>();
        for (int page = 1; page <= 100; page++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get,
                $"https://api.bunny.net/videolibrary?page={page}&perPage=100");
            using var doc = JsonDocument.Parse(await Send(request, settings.BunnyKey, ct).ConfigureAwait(false));
            var data = doc.RootElement;
            foreach (var library in data.GetProperty("Items").EnumerateArray())
            {
                var id = library.GetProperty("Id").GetInt64();
                if (!seen.Add(id)) throw new InvalidDataException();
                var storage = Number(library, "StorageUsage") / GB;
                var traffic = Number(library, "TrafficUsage") / GB;
                var count = Number(library, "VideoCount");
                var cost = storage * settings.StorageRate * MonthFraction(now) + traffic * settings.TrafficRate;
                lines.Add(new($"{library.GetProperty("Name").GetString()} · #{id}",
                    $"{count:N0} video · {storage:N3} GB lưu · {traffic:N3} GB truyền", cost));
            }
            if (data.GetProperty("HasMoreItems").GetBoolean()) continue;
            if (data.TryGetProperty("TotalItems", out var total) && total.GetInt32() != lines.Count)
                throw new InvalidDataException();
            if (lines.Count == 0) return new(CostSource.Bunny, "Chưa có thư viện");
            return new(CostSource.Bunny, settings.StorageRate is null ? "Chưa nhập đơn giá" : "Ước tính lưu trữ và truyền tải",
                settings.StorageRate is null ? null : lines.Sum(x => x.Cost), lines.ToArray());
        }
        throw new InvalidDataException();
    }

    private static decimal MonthFraction(DateTimeOffset now) =>
        (now.Day - 1 + (decimal)now.TimeOfDay.TotalDays) / DateTime.DaysInMonth(now.Year, now.Month);

    private static async Task<string> QueryAi(DateTimeOffset now, CancellationToken ct)
    {
        var csca = new DatabaseKey(new("3cf689a0-e627-4e5d-a317-ea3d3aade4ed"),
            new("1907ef98-8db8-4359-b542-363cd8215d23"), new("9bf709e9-9062-4423-8478-c6178660100b"));
        var url = await new RailwayReader().DatabaseEndpoint(csca, ct);
        return await PostgresArchive.AiUsage(url, now, ct);
    }

    private static CostReport Ai(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var lines = doc.RootElement.EnumerateArray().Select(row => new UsageLine(
            $"{row.GetProperty("provider")} / {row.GetProperty("model")}",
            $"{row.GetProperty("feature")} · {Number(row, "requests"):N0} lượt · {Number(row, "tokens"):N0} token",
            row.GetProperty("cost").ValueKind == JsonValueKind.Null ? null : Number(row, "cost"))).ToArray();
        if (lines.Length == 0) return new(CostSource.Ai, "Chưa ghi nhận lượt gọi");
        if (lines.Any(l => l.Cost == null)) return new(CostSource.Ai, "Thiếu giá cho một số lượt gọi", null, lines);
        return new(CostSource.Ai, "Ước tính từ nhật ký token", lines.Sum(l => l.Cost), lines);
    }
}
