using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using InternalManagement.Application.Common.Interfaces;
using InternalManagement.Application.Common.Models;
using InternalManagement.Application.Common.Security;
using InternalManagement.Application.Features.Auth.DTOs;
using InternalManagement.Application.Features.Identity.DTOs;
using InternalManagement.Application.Features.Notifications.DTOs;

namespace InternalManagement.IntegrationTests;

public class UsersAndRolesApiTests : IClassFixture<CustomWebApplicationFactory>
{
    private readonly CustomWebApplicationFactory _factory;

    public UsersAndRolesApiTests(CustomWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private async Task<HttpClient> CreateAuthenticatedClientAsync(string username, string password)
    {
        var client = _factory.CreateClient();
        var loginRes = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, password));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginData = await loginRes.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        loginData!.Data.Should().NotBeNull();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginData.Data!.AccessToken);
        return client;
    }

    [Fact]
    public async Task UsersAndRolesEndpoints_ForNonAdmin_ShouldReturnForbidden()
    {
        var hrClient = await CreateAuthenticatedClientAsync("hr_staff", "Hr@123456");

        var usersRes = await hrClient.GetAsync("/api/v1/users");
        var rolesRes = await hrClient.GetAsync("/api/v1/roles");

        usersRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
        rolesRes.StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task CreateUser_WithAutoPassword_MustChangePasswordAndChangeClearsFlag()
    {
        var admin = await CreateAuthenticatedClientAsync("admin", "Admin@123456");

        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        rolesRes.Should().NotBeNull();
        var hrRole = rolesRes!.Data!.First(r => r.Code == "HrStaff");

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var username = $"iam_user_{suffix}";
        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: $"{username}@moly.internal",
            FullName: "Nhân sự Kiểm thử IAM",
            PhoneNumber: "0909123456",
            Password: null,
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: true));

        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await createRes.Content.ReadFromJsonAsync<ApiResponse<CreateUserResponse>>();
        created!.Success.Should().BeTrue();
        created.Data!.TemporaryPassword.Should().NotBeNullOrWhiteSpace();
        created.Data.TemporaryPassword!.Length.Should().BeGreaterThanOrEqualTo(12);
        created.Data.User.MustChangePassword.Should().BeTrue();

        // Login with temporary password -> MustChangePassword is true
        var userClient = _factory.CreateClient();
        var loginRes = await userClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, created.Data.TemporaryPassword!));
        loginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginPayload = await loginRes.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        loginPayload!.Data!.User.MustChangePassword.Should().BeTrue();

        // Change password -> clears MustChangePassword
        userClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", loginPayload.Data.AccessToken);
        const string newPassword = "MolyNewPass#2026!";
        var changeRes = await userClient.PostAsJsonAsync("/api/v1/auth/change-password", new ChangePasswordRequest(created.Data.TemporaryPassword!, newPassword));
        changeRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Login again with new password -> MustChangePassword is false
        var reloginClient = _factory.CreateClient();
        var reloginRes = await reloginClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, newPassword));
        reloginRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var reloginPayload = await reloginRes.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>();
        reloginPayload!.Data!.User.MustChangePassword.Should().BeFalse();
    }

    [Fact]
    public async Task ToggleUserActive_AndAdminResetPassword_ShouldEnforceSecurityRules()
    {
        var admin = await CreateAuthenticatedClientAsync("admin", "Admin@123456");

        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        var hrRole = rolesRes!.Data!.First(r => r.Code == "HrStaff");

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var username = $"lock_user_{suffix}";
        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: $"{username}@moly.internal",
            FullName: "Người dùng Kiểm thử Khóa",
            PhoneNumber: null,
            Password: "InitialPass#2026!",
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        var created = (await createRes.Content.ReadFromJsonAsync<ApiResponse<CreateUserResponse>>())!.Data!.User;

        // Deactivate -> login blocked
        var deactivateRes = await admin.PostAsJsonAsync($"/api/v1/users/{created.Id}/toggle-active", new ToggleUserActiveRequest(false));
        deactivateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var anonClient = _factory.CreateClient();
        var blockedLogin = await anonClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, "InitialPass#2026!"));
        blockedLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Reactivate -> admin reset password -> login with new temp password works
        var reactivateRes = await admin.PostAsJsonAsync($"/api/v1/users/{created.Id}/toggle-active", new ToggleUserActiveRequest(true));
        reactivateRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var resetRes = await admin.PostAsJsonAsync($"/api/v1/users/{created.Id}/reset-password", new AdminResetPasswordRequest(null, true));
        resetRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var resetData = (await resetRes.Content.ReadFromJsonAsync<ApiResponse<AdminResetPasswordResponse>>())!.Data!;
        resetData.TemporaryPassword.Should().NotBeNullOrWhiteSpace();
        resetData.MustChangePassword.Should().BeTrue();

        var loginWithReset = await anonClient.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, resetData.TemporaryPassword));
        loginWithReset.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CustomRole_PermissionMatrixAndSystemRoleProtection_ShouldWork()
    {
        var admin = await CreateAuthenticatedClientAsync("admin", "Admin@123456");

        var permsRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<PermissionItemDto>>>("/api/v1/roles/permissions");
        permsRes!.Data.Should().NotBeEmpty();
        var targetPerm = permsRes.Data!.First(p => p.Code == Permissions.EmployeesView);

        var suffix = Guid.NewGuid().ToString("N")[..5];
        var createRoleRes = await admin.PostAsJsonAsync("/api/v1/roles", new CreateRoleRequest(
            Code: $"Auditor_{suffix}",
            Name: $"Kiểm toán viên {suffix}",
            Description: "Chỉ xem nhân sự",
            PermissionIds: [targetPerm.Id]));
        createRoleRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var role = (await createRoleRes.Content.ReadFromJsonAsync<ApiResponse<RoleItemDto>>())!.Data!;
        role.IsSystem.Should().BeFalse();
        role.PermissionCodes.Should().Contain(Permissions.EmployeesView);

        // Update permissions on custom role
        var secondPerm = permsRes.Data!.First(p => p.Code == Permissions.FinanceReportsView);
        var updatePermRes = await admin.PutAsJsonAsync(
            $"/api/v1/roles/{role.Id}/permissions",
            new UpdateRolePermissionsRequest([targetPerm.Id, secondPerm.Id]));
        updatePermRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var updatedRole = (await updatePermRes.Content.ReadFromJsonAsync<ApiResponse<RoleItemDto>>())!.Data!;
        updatedRole.PermissionCodes.Should().Contain([Permissions.EmployeesView, Permissions.FinanceReportsView]);

        // System role cannot be deleted
        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        var superAdminRole = rolesRes!.Data!.First(r => r.Code == "SuperAdmin");
        var deleteSystemRes = await admin.DeleteAsync($"/api/v1/roles/{superAdminRole.Id}");
        deleteSystemRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Custom role with 0 users can be deleted
        var deleteCustomRes = await admin.DeleteAsync($"/api/v1/roles/{role.Id}");
        deleteCustomRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForgotPasswordRequest_ShouldAppearInAdminPasswordResetQueue()
    {
        var anon = _factory.CreateClient();
        var forgotRes = await anon.PostAsJsonAsync("/api/v1/auth/forgot-password", new PasswordResetRequestDto("hr_staff", "HR Staff", null, "Quên mật khẩu test IAM"));
        forgotRes.StatusCode.Should().Be(HttpStatusCode.OK);

        var admin = await CreateAuthenticatedClientAsync("admin", "Admin@123456");
        var queueRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<PasswordResetRequestItemDto>>>("/api/v1/users/password-reset-requests");
        queueRes.Should().NotBeNull();
        queueRes!.Data.Should().Contain(x => x.MatchedUsername == "hr_staff");
    }

    [Fact]
    public async Task DeleteUser_ShouldProtectSelfAndFreeUsernameOnSoftDelete()
    {
        var admin = await CreateAuthenticatedClientAsync("admin", "Admin@123456");

        var meRes = await admin.GetFromJsonAsync<ApiResponse<UserDto>>("/api/v1/auth/me");
        var adminId = meRes!.Data!.Id;

        // Self-delete is blocked
        var selfDelRes = await admin.DeleteAsync($"/api/v1/users/{adminId}");
        selfDelRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        var hrRole = rolesRes!.Data!.First(r => r.Code == "HrStaff");

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var username = $"del_user_{suffix}";
        var email = $"{username}@moly.internal";

        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: email,
            FullName: "Người dùng Kiểm thử Xóa",
            PhoneNumber: null,
            Password: "DeleteTest#2026!",
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdUser = (await createRes.Content.ReadFromJsonAsync<ApiResponse<CreateUserResponse>>())!.Data!.User;

        // Delete user succeeds
        var delRes = await admin.DeleteAsync($"/api/v1/users/{createdUser.Id}");
        delRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // Deleted user cannot login
        var anon = _factory.CreateClient();
        var blockedLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, "DeleteTest#2026!"));
        blockedLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Freed username & email can be reused cleanly
        var recreateRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: email,
            FullName: "Người dùng Tạo lại",
            PhoneNumber: null,
            Password: "RecreateTest#2026!",
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        recreateRes.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ForgotPassword_WithDeliverableEmail_ShouldSendCodeNotifyAdminAndAllowSelfReset()
    {
        var fakeEmail = new CapturingEmailService();
        using var factory = _factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<ITransactionalEmailService>();
                services.AddSingleton<ITransactionalEmailService>(fakeEmail);
            });
        });

        var admin = factory.CreateClient();
        var adminLogin = await admin.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest("admin", "Admin@123456"));
        adminLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminToken = (await adminLogin.Content.ReadFromJsonAsync<ApiResponse<LoginResponse>>())!.Data!.AccessToken;
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var rolesRes = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<RoleItemDto>>>("/api/v1/roles");
        var hrRole = rolesRes!.Data!.First(r => r.Code == "HrStaff");

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var username = $"reset_user_{suffix}";
        var externalEmail = $"reset.{suffix}@gmail.com";
        var initialPassword = "InitialPass#2026!";

        var createRes = await admin.PostAsJsonAsync("/api/v1/users", new CreateUserRequest(
            Username: username,
            Email: externalEmail,
            FullName: "Nhân sự Quên MK",
            PhoneNumber: "0909123456",
            Password: initialPassword,
            DefaultBusinessUnitId: null,
            RoleIds: [hrRole.Id],
            EmployeeId: null,
            MustChangePassword: false));
        createRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdUser = (await createRes.Content.ReadFromJsonAsync<ApiResponse<CreateUserResponse>>())!.Data!.User;

        // 1. User requests forgot-password anonymously
        var anon = factory.CreateClient();
        var forgotRes = await anon.PostAsJsonAsync("/api/v1/auth/forgot-password",
            new PasswordResetRequestDto(username, "Nhân sự Quên MK", "0909123456", "Quên mật khẩu máy cá nhân"));
        forgotRes.StatusCode.Should().Be(HttpStatusCode.OK);
        forgotRes.Headers.Contains("X-Reset-Email-Sent").Should().BeFalse();
        forgotRes.Headers.Contains("X-Reset-Masked-Email").Should().BeFalse();
        var unknown = await anon.PostAsJsonAsync("/api/v1/auth/forgot-password",
            new PasswordResetRequestDto("unknown-" + Guid.NewGuid().ToString("N"), null, null, null));
        unknown.StatusCode.Should().Be(forgotRes.StatusCode);
        var knownResult = await forgotRes.Content.ReadFromJsonAsync<ApiResponse<string>>();
        var unknownResult = await unknown.Content.ReadFromJsonAsync<ApiResponse<string>>();
        unknownResult!.Message.Should().Be(knownResult!.Message);
        unknownResult.Data.Should().Be(knownResult.Data);

        // 2. Brevo service received reset code email
        fakeEmail.Messages.Should().ContainSingle(m => m.ToEmail == externalEmail);
        var sentEmail = fakeEmail.Messages.Single(m => m.ToEmail == externalEmail);
        var codeMatch = Regex.Match(sentEmail.TextContent ?? sentEmail.HtmlContent, @"\b([A-Z2-9]{4}-[A-Z2-9]{4})\b");
        codeMatch.Success.Should().BeTrue("Reset email should contain an XXXX-XXXX verification code.");
        var resetCode = codeMatch.Groups[1].Value;

        // 3. Admin bell notification & reset queue both reflect the request
        var notifsRes = await admin.GetFromJsonAsync<ApiResponse<NotificationFeedDto>>("/api/v1/notifications?unreadOnly=true&category=Security");
        notifsRes!.Data!.Items.Should().Contain(n => n.TargetType == "PasswordResets" && n.TargetId == createdUser.Id.ToString("D"));

        var queueBefore = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<PasswordResetRequestItemDto>>>("/api/v1/users/password-reset-requests");
        queueBefore!.Data.Should().Contain(x => x.MatchedUsername == username && x.Status == "Chờ xử lý" && x.EmailCodeSent);

        // 4. User completes self-service reset using lowercase code without hyphen
        var newPassword = "BrandNewPass#2026!";
        var resetRes = await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
            new CompletePasswordResetRequest(resetCode.Replace("-", "").ToLowerInvariant(), newPassword));
        resetRes.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Reusing code fails, old password fails, new password succeeds
        var reuseRes = await anon.PostAsJsonAsync("/api/v1/auth/reset-password",
            new CompletePasswordResetRequest(resetCode, "AnotherNewPass#2026!"));
        reuseRes.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var oldLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, initialPassword));
        oldLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var newLogin = await anon.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(username, newPassword));
        newLogin.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Queue updates to "Đã tự đặt lại" and security notification auto-marks as read
        var queueAfter = await admin.GetFromJsonAsync<ApiResponse<IReadOnlyList<PasswordResetRequestItemDto>>>("/api/v1/users/password-reset-requests");
        queueAfter!.Data.Should().Contain(x => x.MatchedUsername == username && x.Status == "Đã tự đặt lại");

        var unreadAfter = await admin.GetFromJsonAsync<ApiResponse<NotificationFeedDto>>("/api/v1/notifications?unreadOnly=true&category=Security");
        unreadAfter!.Data!.Items.Should().NotContain(n => n.TargetType == "PasswordResets" && n.TargetId == createdUser.Id.ToString("D"));

        // 7. Admin manual reset with SendEmail=true delivers credentials via email
        var adminResetRes = await admin.PostAsJsonAsync(
            $"/api/v1/users/{createdUser.Id}/reset-password",
            new AdminResetPasswordRequest(NewPassword: null, MustChangePassword: true, SendEmail: true));
        adminResetRes.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminResetData = (await adminResetRes.Content.ReadFromJsonAsync<ApiResponse<AdminResetPasswordResponse>>())!.Data!;
        adminResetData.EmailSent.Should().BeTrue();
        fakeEmail.Messages.Should().Contain(m =>
            m.ToEmail == externalEmail
            && (m.TextContent ?? string.Empty).Contains(adminResetData.TemporaryPassword, StringComparison.Ordinal)
            && m.HtmlContent.Contains(WebUtility.HtmlEncode(adminResetData.TemporaryPassword), StringComparison.Ordinal));
    }

    private sealed class CapturingEmailService : ITransactionalEmailService
    {
        public bool IsConfigured => true;
        public List<(string ToEmail, string? ToName, string Subject, string HtmlContent, string? TextContent)> Messages { get; } = [];

        public Task<EmailDeliveryResult> SendHtmlAsync(
            string toEmail,
            string? toName,
            string subject,
            string htmlContent,
            string? textContent = null,
            CancellationToken ct = default)
        {
            Messages.Add((toEmail, toName, subject, htmlContent, textContent));
            return Task.FromResult(new EmailDeliveryResult(true, "FakeBrevo", $"msg-{Messages.Count}"));
        }
    }
}
