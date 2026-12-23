using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;

namespace InternalManagement.DesktopTests;

public sealed class DashboardTodayTests
{
    [Fact]
    public void Detail_FilterRecalculatesTotals_AndAccountShowsOnlyItsTransactions()
    {
        var account = Guid.NewGuid();
        var now = DateTime.UtcNow;
        var cash = new ApiClient.TodayGroup("balance", "cash", "Quỹ", "Finance", true,
            [new(account, "Quỹ MB", "MB", null, 450000, account)], 1, 450000);
        var net = new ApiClient.TodayGroup("net", "cash", "Ròng", "Finance", true,
            [new(Guid.NewGuid(), "Học phí", "CSCA", now, 500000, account),
             new(Guid.NewGuid(), "Chi lương", "Tháng 12", now, -50000, null)], 2, 450000);
        var data = new ApiClient.TodaySnapshot(Guid.NewGuid(), null, "company", now, [cash, net]);
        var details = new DashboardTodayDetails(new TodayCard(cash, data));
        Assert.Single(details.AccountRows!);
        Assert.Equal(500000m, details.AccountRows![0].Item.Amount);
        var flow = new DashboardTodayDetails(new TodayCard(net, data));
        Assert.Contains("450.000", flow.Summary);
        flow.Filter = "lương";
        Assert.Single(flow.Rows);
        Assert.Contains("-50.000", flow.Summary);
        flow.Filter = "abc-xyz";
        Assert.Empty(flow.Rows);
        Assert.Null(flow.Selected);
        Assert.False(flow.CanSave);
    }

    [Fact]
    public async Task Refresh_ClearsOldCardsOnFailure_AndKeepsLastKnownTimeForSameScopeOnly()
    {
        var handler = new TodayHandler();
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://localhost/") };
        using var api = new ApiClient(http);
        var vm = new DashboardViewModel(api);
        await vm.RefreshAsync();
        Assert.Single(vm.Today);
        Assert.Contains("20/12/2026", vm.TodayStatus);
        handler.Fail = true;
        await vm.RefreshAsync();
        Assert.Empty(vm.Today);
        Assert.Contains("gần nhất", vm.TodayStatus);
        await vm.RefreshAsync("fashion");
        Assert.Empty(vm.Today);
        Assert.DoesNotContain("20/12/2026", vm.TodayStatus);
    }

    private sealed class TodayHandler : HttpMessageHandler
    {
        public bool Fail { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var scope = request.RequestUri!.Query.Contains("fashion") ? "fashion" : "company";
            if (request.RequestUri.AbsolutePath.EndsWith("/today"))
            {
                if (Fail) return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
                var snapshot = new ApiClient.TodaySnapshot(Guid.NewGuid(), null, scope,
                    new DateTime(2026, 12, 19, 17, 30, 0, DateTimeKind.Utc),
                    [new("in", "cash", "Thu", "Finance", true, [], 0, 0)]);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    { Content = JsonContent.Create(new { success = true, data = snapshot }) });
            }
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                { Content = JsonContent.Create(new { success = true, data = new { scope, year = 2026 } }) });
        }
    }
}
