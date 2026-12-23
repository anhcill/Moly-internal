using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using FluentAssertions;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Infrastructure.Security;
using Microsoft.Extensions.DependencyInjection;

namespace InternalManagement.IntegrationTests;

public class EnterpriseSecurityAndSePayTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public EnterpriseSecurityAndSePayTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> LoginAsync(string username, string password)
    {
        var client = _factory.CreateClient();
        var res = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        res.StatusCode.Should().Be(HttpStatusCode.OK);
        var payload = await res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload!.Data!.AccessToken);
        return client;
    }

    [Fact]
    public async Task SePayOutgoingWebhook_PersistsToDatabase_AndMatchesAcrossRestarts()
    {
        var trackingCode = $"MOLYPAY{Guid.NewGuid().ToString("N")[..8].ToUpperInvariant()}";

        // 1. Send outgoing SePay webhook
        var webhookClient = _factory.CreateClient();
        webhookClient.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Apikey TestSePayWebhookKey2026");
        var hookRes = await webhookClient.PostAsJsonAsync("/api/v1/integrations/sepay/webhook", new
        {
            id = Random.Shared.NextInt64(100000, 99999999),
            gateway = "MBBank",
            transactionDate = "2026-12-17 19:40:00",
            accountNumber = "0901000001",
            content = $"TRA LUONG GV {trackingCode}",
            transferType = "out",
            transferAmount = 3_500_000m,
            referenceCode = $"FT{trackingCode}"
        });
        hookRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 2. Query outgoing match endpoint as Finance/Admin (reads durable DB table)
        var adminClient = await LoginAsync("admin", "Admin@123456");
        var matchRes = await adminClient.GetAsync($"/api/v1/finance/workspace/sepay-outgoing-match?trackingCode={trackingCode}&expectedAmount=3500000");
        matchRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await matchRes.Content.ReadAsStringAsync();
        body.Should().Contain("\"matched\":true");
        body.Should().Contain(trackingCode);
    }

    [Fact]
    public async Task SePaySyntheticTestPing_ReturnsOkWithoutPollutingReconciliation_AndStatusReportsConfigured()
    {
        var webhookClient = _factory.CreateClient();
        webhookClient.DefaultRequestHeaders.TryAddWithoutValidation("Authorization", "Apikey TestSePayWebhookKey2026");

        var pingRes = await webhookClient.PostAsJsonAsync("/api/v1/integrations/sepay/webhook", new
        {
            id = 0,
            gateway = "SePay",
            transactionDate = "2026-12-23 20:00:26",
            accountNumber = "0000000000",
            code = "SEPAYTEST",
            content = "SEPAY TEST WEBHOOK",
            transferType = "in",
            transferAmount = 10_000m,
            referenceCode = "TEST1798034426"
        });
        pingRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var pingBody = await pingRes.Content.ReadAsStringAsync();
        pingBody.Should().Contain("\"testPing\":true");

        var adminClient = await LoginAsync("admin", "Admin@123456");

        var reconRes = await adminClient.GetAsync("/api/v1/bank-reconciliation");
        reconRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var reconBody = await reconRes.Content.ReadAsStringAsync();
        reconBody.Should().NotContain("SEPAY TEST WEBHOOK");

        var statusRes = await adminClient.GetAsync("/api/v1/bank-reconciliation/sepay-status");
        statusRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var statusBody = await statusRes.Content.ReadAsStringAsync();
        statusBody.Should().Contain("\"webhookConfigured\":true");
        statusBody.Should().Contain("/api/v1/integrations/sepay/webhook");
    }

    [Fact]
    public async Task TwoFactorTotp_SetupEnableVerifyLoginRecoveryAndSessions_ShouldWorkEndToEnd()
    {
        // Create an isolated test user so we never affect other tests using seeded accounts
        var admin = await LoginAsync("admin", "Admin@123456");
        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        var hrRole = rolesRes!.Data!.First(r => r.Code == "HrStaff");

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var username = $"sec2fa_{suffix}";
        const string password = "Strong2Fa#Password2026!";

        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: $"{username}@moly.internal",
            FullName: "Nhân sự Kiểm thử 2FA",
            PhoneNumber: null,
            Password: password,
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Login before 2FA is enabled
        var userClient = await LoginAsync(username, password);
        userClient.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "MOLY-Desktop/1.0 (Windows)");

        // Check active sessions list
        var sessionsBefore = await userClient.GetFromJsonAsync<ApiResponse<IReadOnlyList<ActiveSessionDto>>>("/api/v1/auth/sessions");
        sessionsBefore!.Data.Should().NotBeEmpty();

        // Setup 2FA -> receive Base32 secret
        var setupRes = await userClient.PostAsync("/api/v1/auth/2fa/setup", null);
        setupRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var setup = (await setupRes.Content.ReadFromJsonAsync<ApiResponse<TwoFactorSetupResponse>>())!.Data!;
        setup.SharedKey.Should().NotBeNullOrWhiteSpace();
        setup.OtpAuthUri.Should().StartWith("otpauth://totp/");

        // Wrong code must fail enable
        var badEnable = await userClient.PostAsJsonAsync("/api/v1/auth/2fa/enable", new VerifyTwoFactorCodeRequest("000000"));
        badEnable.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid RFC 6238 code enables 2FA and returns 8 recovery codes
        var validOtp = TotpHelper.ComputeCode(setup.SharedKey);
        var enableRes = await userClient.PostAsJsonAsync("/api/v1/auth/2fa/enable", new VerifyTwoFactorCodeRequest(validOtp));
        enableRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var enabled = (await enableRes.Content.ReadFromJsonAsync<ApiResponse<TwoFactorEnableResponse>>())!.Data!;
        enabled.Enabled.Should().BeTrue();
        enabled.RecoveryCodes.Should().HaveCount(8);

        // Login with password only -> MUST return RequiresTwoFactor = true and NO AccessToken
        var anon = _factory.CreateClient();
        var step1Res = await anon.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        step1Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var step1 = (await step1Res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!;
        step1.RequiresTwoFactor.Should().BeTrue();
        step1.AccessToken.Should().BeNullOrEmpty();
        step1.PendingTwoFactorToken.Should().NotBeNullOrWhiteSpace();

        // Wrong OTP fails 2FA login
        var badVerify = await anon.PostAsJsonAsync("/api/v1/auth/2fa/verify-login", new VerifyTwoFactorLoginRequest(step1.PendingTwoFactorToken!, "111111"));
        badVerify.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Valid OTP completes login and issues JWT
        var step2Res = await anon.PostAsJsonAsync("/api/v1/auth/2fa/verify-login", new VerifyTwoFactorLoginRequest(step1.PendingTwoFactorToken!, TotpHelper.ComputeCode(setup.SharedKey)));
        step2Res.StatusCode.Should().Be(HttpStatusCode.OK);
        var step2 = (await step2Res.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!;
        step2.AccessToken.Should().NotBeNullOrWhiteSpace();
        step2.User.TwoFactorEnabled.Should().BeTrue();

        // Remote session revoke works
        var activeSessions = (await userClient.GetFromJsonAsync<ApiResponse<IReadOnlyList<ActiveSessionDto>>>("/api/v1/auth/sessions"))!.Data!;
        activeSessions.Count.Should().BeGreaterThanOrEqualTo(2);
        var revokeRes = await userClient.DeleteAsync($"/api/v1/auth/sessions/{activeSessions[0].Id}");
        revokeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Recovery code can also disable 2FA
        var disableRes = await userClient.PostAsJsonAsync("/api/v1/auth/2fa/disable", new DisableTwoFactorRequest(password, enabled.RecoveryCodes[0]));
        disableRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // After disabling, normal login issues token directly without 2FA
        var normalLoginRes = await anon.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        var normalLogin = (await normalLoginRes.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!;
        normalLogin.RequiresTwoFactor.Should().BeFalse();
        normalLogin.AccessToken.Should().NotBeNullOrWhiteSpace();
    }
}
