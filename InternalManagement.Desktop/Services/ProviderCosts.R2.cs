using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

internal sealed partial class ProviderCosts
{
    private const string R2Query = """
        query R2($accountTag: string!, $start: Time, $recent: Time, $end: Time) {
          viewer { accounts(filter: {accountTag: $accountTag}) {
            r2StorageAdaptiveGroups(limit: 10000, filter: {datetime_geq: $recent, datetime_leq: $end}) {
              dimensions { bucketName }
              max { objectCount payloadSize metadataSize }
            }
            r2OperationsAdaptiveGroups(limit: 10000, filter: {datetime_geq: $start, datetime_leq: $end}) {
              dimensions { bucketName actionType }
              sum { requests }
            }
          }}
        }
        """;

    private sealed class Bucket
    {
        public decimal Storage, Objects, A, B, Other;
        public bool Measured;
        public void Count(string action, decimal requests)
        {
            switch (action)
            {
                case "ListBuckets" or "PutBucket" or "ListObjects" or "ListObjectsV2" or "PutObject" or "CopyObject"
                    or "CompleteMultipartUpload" or "CreateMultipartUpload" or "LifecycleStorageTierTransition"
                    or "ListMultipartUploads" or "UploadPart" or "UploadPartCopy" or "ListParts"
                    or "PutBucketEncryption" or "PutBucketCors" or "PutBucketLifecycleConfiguration":
                    A += requests;
                    break;
                case "HeadBucket" or "HeadObject" or "GetObject" or "UsageSummary" or "GetBucketEncryption"
                    or "GetBucketLocation" or "GetBucketCors" or "GetBucketLifecycleConfiguration":
                    B += requests;
                    break;
                case "DeleteObject" or "DeleteObjects" or "DeleteBucket" or "AbortMultipartUpload":
                    break;
                default:
                    Other += requests;
                    break;
            }
        }
    }

    private async Task<CostReport> R2(ProviderSettings settings, DateTimeOffset start, DateTimeOffset now, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "https://api.cloudflare.com/client/v4/graphql")
        {
            Content = JsonContent.Create(new
            {
                query = R2Query,
                variables = new { accountTag = settings.CloudAccount, start = Timestamp(start),
                    recent = Timestamp(now.AddDays(-1)), end = Timestamp(now) }
            })
        };
        using var doc = JsonDocument.Parse(await Send(request, settings.CloudToken, ct).ConfigureAwait(false));
        var root = doc.RootElement;
        if (root.TryGetProperty("errors", out var errors) && errors.ValueKind != JsonValueKind.Null && errors.GetArrayLength() > 0)
            return new(CostSource.R2, "Lỗi GraphQL · kiểm tra quyền Analytics");
        var account = root.GetProperty("data").GetProperty("viewer").GetProperty("accounts").EnumerateArray().Single();
        var storage = account.GetProperty("r2StorageAdaptiveGroups");
        var operations = account.GetProperty("r2OperationsAdaptiveGroups");
        if (storage.GetArrayLength() >= 10000 || operations.GetArrayLength() >= 10000)
            return new(CostSource.R2, "Chạm giới hạn GraphQL · thiếu dữ liệu");
        var buckets = new SortedDictionary<string, Bucket>();
        Bucket GetBucket(JsonElement row)
        {
            var name = row.GetProperty("dimensions").GetProperty("bucketName").GetString();
            if (string.IsNullOrEmpty(name)) name = "(Tài khoản)";
            if (!buckets.TryGetValue(name, out var bucket)) buckets[name] = bucket = new();
            return bucket;
        }
        foreach (var row in storage.EnumerateArray())
        {
            var bucket = GetBucket(row);
            var max = row.GetProperty("max");
            bucket.Measured = true;
            bucket.Objects = Number(max, "objectCount");
            bucket.Storage = (Number(max, "payloadSize") + Number(max, "metadataSize")) / GB;
        }
        foreach (var row in operations.EnumerateArray())
        {
            var action = row.GetProperty("dimensions").GetProperty("actionType").GetString() ?? "";
            GetBucket(row).Count(action, Number(row.GetProperty("sum"), "requests"));
        }
        if (buckets.Count == 0) return new(CostSource.R2, "Chưa có dữ liệu R2");
        var lines = new List<UsageLine>();
        foreach (var (name, bucket) in buckets)
        {
            string size = bucket.Measured ? $"{bucket.Objects:N0} tệp · {bucket.Storage:N3} GB" : "—";
            lines.Add(new(name, $"{size} · A {bucket.A:N0} · B {bucket.B:N0} · Khác {bucket.Other:N0}"));
        }
        if (storage.GetArrayLength() == 0 || buckets.Values.Any(b => b.Other > 0))
            return new(CostSource.R2, "Thiếu dung lượng hoặc thao tác chưa rõ giá", null, lines.ToArray());

        // Standard free tier and billing increments are applied once across the account.
        var gbMonth = buckets.Values.Sum(x => x.Storage) * MonthFraction(now);
        var a = buckets.Values.Sum(x => x.A);
        var b = buckets.Values.Sum(x => x.B);
        lines.Add(new("Lưu trữ Standard", $"{gbMonth:N3} GB-tháng", Math.Max(0, Math.Ceiling(gbMonth) - 10) * .015m));
        lines.Add(new("Class A", $"{a:N0} lượt", Math.Max(0, Math.Ceiling(a / 1_000_000m) - 1) * 4.50m));
        lines.Add(new("Class B", $"{b:N0} lượt", Math.Max(0, Math.Ceiling(b / 1_000_000m) - 10) * .36m));
        return new(CostSource.R2, "Ước tính theo giá Standard", lines.Sum(l => l.Cost), lines.ToArray());
    }
}
