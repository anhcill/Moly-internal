using System.IO;
using System.Text.Json.Nodes;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class ServerOperationsTests
{
    [Theory]
    [InlineData("Authorization: Bearer sensitive")]
    [InlineData("password=sensitive")]
    [InlineData("postgresql://user:sensitive@private-host/db")]
    [InlineData("GET /?id=sensitive")]
    [InlineData("email sensitive@example.com")]
    public void RedactsSensitiveLines(string line) =>
        Assert.DoesNotContain("sensitive",RailwayReader.Mask(line));

    [Fact]
    public void HttpLogStripsParametersAndClassifiesFailures()
    {
        var log=RailwayReader.ParseLog(new JsonObject { ["httpStatus"]=503,["method"]="GET",
            ["path"]="/api/classes/999?token=private", ["totalDuration"]=65 });
        Assert.Equal("ERROR",log.Level);
        Assert.Contains("/api/classes/:id",log.Text);
        Assert.DoesNotContain("private",log.Text);
        Assert.DoesNotContain("999",log.Text);
    }

    [Fact]
    public void BackupFoldersSeparateEnvironments()
    {
        var prod=new DatabaseKey(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid());
        var staging=prod with { Environment=Guid.NewGuid() };
        Assert.NotEqual(prod.Folder,staging.Folder);
        Assert.StartsWith(PostgresArchive.Root,prod.Folder);
    }

    [Fact]
    public async Task RejectsBadChecksumBeforeRunningPostgres()
    {
        var path=Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path+".sha256","invalid");
            await Assert.ThrowsAsync<InvalidDataException>(()=>PostgresArchive.Verify(path,default));
        }
        finally { File.Delete(path); File.Delete(path+".sha256"); }
    }

    [Fact]
    public void ServerCenterCacheStore_RoundTripsReportHistoriesAndProviderCosts()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"moly-server-cache-{Guid.NewGuid():N}");
        var cachePath = Path.Combine(dir, "server-center-cache.json");
        try
        {
            var store = new ServerCenterCacheStore(cachePath);
            Assert.Null(store.Load());

            var row = new ServiceStat("p1", "Moly", "e1", "production", "s1", "internal-api", "SUCCESS",
                "asia-southeast1", 0.05, 180.5, 12.3, 45.6, 500, 1024, 120, 95, 0, 1, 2, 1024);
            var cost = new ProjectCost("p1", "Moly", "Team", "01/12/26 – 01/01/27", 4.125, 3.8, 6.2, "internal-api 4.1250 USD");
            var report = new RailwayReport([row], [cost], [], new DateTime(2026, 12, 20, 11, 0, 0));
            var key = ServerCenterCacheStore.HistoryKey(row, "1h");
            var histories = new Dictionary<string, CachedMetricHistory>
            {
                [key] = new([[0.02, 0.05], [160, 180], [5, 12], [20, 45]], new DateTime(2026, 12, 20, 11, 1, 0))
            };

            store.Save(report, "p1", histories);
            var loaded = store.Load();
            Assert.NotNull(loaded);
            Assert.Equal("p1", loaded!.SelectedProjectId);
            Assert.Single(loaded.Report.Rows);
            Assert.Equal("internal-api", loaded.Report.Rows[0].Name);
            Assert.NotNull(loaded.Histories);
            Assert.True(loaded.Histories!.ContainsKey(key));
            Assert.Equal(180, loaded.Histories[key].Series[1][1]);

            var actor = Guid.NewGuid();
            var entries = new[] { new CachedProviderCostEntry(new CostReport(CostSource.R2, "OK", 0.15m, [new("Storage", "10 GB", 0.15m)]), "20/12 11:00") };
            store.SaveProviderCosts(actor, "12/2026", entries);
            var loadedProviders = store.LoadProviderCosts(actor, "12/2026");
            Assert.NotNull(loadedProviders);
            Assert.Single(loadedProviders!.Entries);
            Assert.Equal(0.15m, loadedProviders.Entries[0].Report.Cost);
            Assert.Null(store.LoadProviderCosts(actor, "01/2027"));
        }
        finally
        {
            if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
        }
    }
}
