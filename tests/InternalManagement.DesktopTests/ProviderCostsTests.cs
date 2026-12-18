using System.IO;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public class ProviderCostsTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 16, 0, 0, 0, TimeSpan.Zero);
    private static readonly ProviderSettings Config = new(new string('a', 32), "cf-secret", "stream-secret",
        .02m, .05m, "team_123", "team-secret");

    private sealed class Fake(params string[] replies) : HttpMessageHandler
    {
        public List<(Uri Address, string Method, string? Auth, string? Key, string Body)> Calls { get; } = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Calls.Add((request.RequestUri!, request.Method.Method, request.Headers.Authorization?.ToString(),
                request.Headers.TryGetValues("AccessKey", out var keys) ? keys.Single() : null,
                request.Content == null ? "" : await request.Content.ReadAsStringAsync(ct)));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(replies[Calls.Count-1]) };
        }
    }

    [Fact]
    public async Task R2_UsesOneFreeTierAndRoundsOnlyAfterAddingBuckets()
    {
        var handler = new Fake("""
          {"errors":null,"data":{"viewer":{"accounts":[{
            "r2StorageAdaptiveGroups":[
              {"dimensions":{"bucketName":"one"},"max":{"objectCount":8,"payloadSize":11000000000,"metadataSize":0}},
              {"dimensions":{"bucketName":"two"},"max":{"objectCount":1,"payloadSize":8999999999,"metadataSize":2}}
            ],
            "r2OperationsAdaptiveGroups":[
              {"dimensions":{"bucketName":"one","actionType":"PutObject"},"sum":{"requests":1000000}},
              {"dimensions":{"bucketName":"two","actionType":"ListObjects"},"sum":{"requests":1}},
              {"dimensions":{"bucketName":"one","actionType":"GetObject"},"sum":{"requests":10000001}},
              {"dimensions":{"bucketName":"two","actionType":"DeleteObject"},"sum":{"requests":5000000}}
            ]
          }]}}}
          """);
        var report = await new ProviderCosts(new(handler)).Read(CostSource.R2, Config, Now, default);
        Assert.Equal(4.875m, report.Cost);
        Assert.Equal(5, report.Lines!.Length);
        var call = Assert.Single(handler.Calls);
        Assert.Equal("api.cloudflare.com", call.Address.Host);
        Assert.Equal("POST", call.Method);
        Assert.Equal("Bearer cf-secret", call.Auth);
        Assert.DoesNotContain("secret", call.Body);
        Assert.Contains("2026-04-01T00:00:00Z", call.Body);
        Assert.DoesNotContain("mutation", call.Body);
    }

    [Fact]
    public async Task Bunny_ReadsAllPagesAndDoesNotExposeKeys()
    {
        var handler = new Fake("""
            {"Items":[{"Id":3,"Name":"alpha","StorageUsage":1000000000,"TrafficUsage":2000000000,"VideoCount":10,"ApiKey":"private"}],"HasMoreItems":true,"TotalItems":2}
            """, """
            {"Items":[{"Id":4,"Name":"beta","StorageUsage":2000000000,"TrafficUsage":0,"VideoCount":5}],"HasMoreItems":false,"TotalItems":2}
            """);
        var report = await new ProviderCosts(new(handler)).Read(CostSource.Bunny, Config, Now, default);
        Assert.Equal(.13m, report.Cost);
        Assert.Equal(2, report.Lines!.Length);
        Assert.DoesNotContain("private", JsonSerializer.Serialize(report));
        Assert.Contains("page=2", handler.Calls[1].Address.Query);
        Assert.All(handler.Calls, c => {
            Assert.Equal("api.bunny.net", c.Address.Host);
            Assert.Equal("GET", c.Method);
            Assert.Equal("stream-secret", c.Key);
            Assert.Null(c.Auth);
        });
    }

    [Fact]
    public async Task Bunny_NoRatesGivesUsageOnly()
    {
        var handler = new Fake("""
            {"Items":[{"Id":3,"Name":"alpha","StorageUsage":1000000000,"TrafficUsage":0,"VideoCount":10}],"HasMoreItems":false}
            """);
        var report = await new ProviderCosts(new(handler)).Read(CostSource.Bunny, Config with { StorageRate = null, TrafficRate = null }, Now, default);
        Assert.Null(report.Cost);
        Assert.Null(Assert.Single(report.Lines!).Cost);
    }

    [Fact]
    public async Task Vercel_AccumulatesUsdCreditsAcrossJsonLinesInUtc()
    {
        var handler = new Fake("""
            {"BillingCurrency":"USD","ServiceName":"Edge","BilledCost":"2.50"}
            {"BillingCurrency":"USD","ServiceName":"Edge","BilledCost":-0.6}
            {"BillingCurrency":"USD","ServiceName":"Storage","BilledCost":"0.10"}
            """);
        var report = await new ProviderCosts(new(handler)).Read(CostSource.Vercel, Config, Now.ToOffset(TimeSpan.FromHours(7)), default);
        Assert.Equal(2m, report.Cost);
        Assert.Equal(1.9m, report.Lines![0].Cost);
        var call = Assert.Single(handler.Calls);
        Assert.Equal("GET", call.Method);
        Assert.Equal("Bearer team-secret", call.Auth);
        Assert.Equal("https://api.vercel.com/v1/billing/charges?teamId=team_123&from=2026-04-01T00:00:00Z&to=2026-04-16T00:00:00Z", call.Address.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json team-secret")]
    [InlineData("""{"BillingCurrency":"EUR","ServiceName":"Edge","BilledCost":"3"}""")]
    public async Task UnavailableAndForeignChargesAreNeverRenderedAsFree(string body)
    {
        var reader = new ProviderCosts(new(new Fake(body)));
        var report = await reader.Read(CostSource.Vercel, Config, Now, default);
        Assert.Equal("—", report.Amount);
        Assert.DoesNotContain("secret", report.Status);
    }

    [Fact]
    public async Task Ai_UsesLedgerOnlyOnExplicitRequest()
    {
        var handler = new Fake();
        var calls = 0;
        var reader = new ProviderCosts(new(handler), (_, _) => {
            calls++;
            return Task.FromResult("""
              [{"provider":"router","model":"example","feature":"chat","requests":3,"tokens":70,"cost":0.000001}]
              """);
        });
        foreach (var source in new[] { CostSource.R2, CostSource.Bunny, CostSource.Vercel })
            Assert.Null((await reader.Read(source, new(), Now, default)).Cost);
        Assert.Equal(0, calls);
        var report = await reader.Read(CostSource.Ai, new(), Now, default);
        Assert.Equal("0.000001", report.Amount);
        Assert.Contains("chat", Assert.Single(report.Lines!).Usage);
        Assert.Equal(1, calls);
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public async Task CancelledRequestsSkipAiAndHttp()
    {
        var handler = new Fake();
        var calls = 0;
        var reader = new ProviderCosts(new(handler), (_, _) => { calls++; return Task.FromResult("[]"); });
        foreach (var source in Enum.GetValues<CostSource>())
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.Read(source, Config, Now, new(true)));
        Assert.Empty(handler.Calls);
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task GraphQlErrorDoesNotLeakDetailsOrMaskAiResults()
    {
        var reader = new ProviderCosts(new(new Fake("""{"errors":[{"message":"cf-secret"}]}""")), (_, _) =>
            Task.FromResult("""[{"provider":"router","model":"sample","feature":"review","requests":2,"tokens":90,"cost":null}]"""));
        var result = await Task.WhenAll(reader.Read(CostSource.R2, Config, Now, default), reader.Read(CostSource.Ai, Config, Now, default));
        Assert.DoesNotContain("cf-secret", result[0].Status);
        Assert.Contains("GraphQL", result[0].Status);
        Assert.Null(result[1].Cost);
        Assert.Contains("review", Assert.Single(result[1].Lines!).Usage);
    }

    [Fact]
    public void Profile_IsProtectedAndCanBeRemoved()
    {
        using var temp = new TempFolder();
        var store = new ProviderSettingsStore(Guid.NewGuid(), temp.Path);
        store.Save(Config);
        var file = Assert.Single(Directory.GetFiles(temp.Path, "*", SearchOption.AllDirectories));
        Assert.DoesNotContain("secret", Encoding.UTF8.GetString(File.ReadAllBytes(file)));
        Assert.Equal(Config, store.Load());
        Assert.Equal(new ProviderSettings(), new ProviderSettingsStore(Guid.NewGuid(), temp.Path).Load());
        Assert.Throws<UnauthorizedAccessException>(() => new ProviderSettingsStore(Guid.Empty, temp.Path).Save(Config));
        Assert.Throws<ArgumentException>(() => store.Save(Config with { VercelTeam = "team&other=1" }));
        Assert.Equal(Config, store.Load());
        store.Save(new());
        Assert.False(File.Exists(file));
    }

    private sealed class TempFolder : IDisposable
    {
        public string Path { get; } = Directory.CreateTempSubdirectory().FullName;
        public void Dispose() => Directory.Delete(Path, true);
    }
}
