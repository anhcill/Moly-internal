using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace InternalManagement.IntegrationTests;

public sealed class MaintenanceModeTests
{
    [Fact]
    public async Task MaintenanceStartsWithoutDatabaseAndRejectsNormalTraffic()
    {
        await using var app = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("MOLY_MAINTENANCE_MODE", "1"));
        using var client = app.CreateClient();
        foreach (var path in new[] { "/health", "/health/live" })
        {
            using var probe = await client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, probe.StatusCode);
            Assert.Contains("maintenance", await probe.Content.ReadAsStringAsync());
        }
        foreach (var path in new[] { "/health/ready", "/api/v1/finance", "/api/v1/auth/login", "/webhook", "/health" })
        {
            using var response = path == "/health/ready" ? await client.GetAsync(path) : await client.PostAsync(path, null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            Assert.Equal(TimeSpan.FromMinutes(5), response.Headers.RetryAfter?.Delta);
            Assert.True(response.Headers.CacheControl?.NoStore);
            Assert.Equal("1", response.Headers.GetValues("X-Maintenance-Mode").Single());
        }
    }
}
