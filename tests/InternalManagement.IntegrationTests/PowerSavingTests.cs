using System.Net.Http.Json;
using InternalManagement.Infrastructure.Integration;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace InternalManagement.IntegrationTests;

public sealed class PowerSavingTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;
    public PowerSavingTests(CustomWebApplicationFactory factory) => _factory = factory;

    [Fact]
    public async Task HealthChecksAndDeniedRequestsLeaveWorkersParkedButLoginResumesThem()
    {
        await using var app = _factory.WithWebHostBuilder(b => b.UseSetting("PowerSaving:Enabled","true"));
        using var client = app.CreateClient();
        var activity = app.Services.GetRequiredService<WorkerActivity>();
        Assert.True(activity.Enabled);
        using var stop = new CancellationTokenSource();
        var worker = activity.WaitForTurnAsync(TimeSpan.Zero, stop.Token);
        using var probe = await client.GetAsync("/health/ready");
        probe.EnsureSuccessStatusCode();
        using var denied = await client.GetAsync("/api/v1/auth/me");
        Assert.False(denied.IsSuccessStatusCode);
        Assert.False(worker.IsCompleted);
        using var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { username="admin", password="Admin@123456" });
        login.EnsureSuccessStatusCode();
        await worker.WaitAsync(TimeSpan.FromSeconds(5));
    }
}
