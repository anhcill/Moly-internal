using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed partial class ApiClient
{
    public sealed class LoginResult
    {
        private LoginResult(bool succeeded, string? error, LoginResponse? response, bool requiresTwoFactor = false, string? pendingTwoFactorToken = null)
        {
            Succeeded = succeeded;
            Error = error;
            Response = response;
            RequiresTwoFactor = requiresTwoFactor;
            PendingTwoFactorToken = pendingTwoFactorToken;
        }

        private LoginResponse? Response { get; }
        public bool Succeeded { get; }
        public bool RequiresTwoFactor { get; }
        public string? PendingTwoFactorToken { get; }
        public string? Error { get; }
        public LoginResponse? Session => Response;
        public UserInfo? User => Response?.User;
        public string? AccessToken => Response?.AccessToken;
        public string? RefreshToken => Response?.RefreshToken;

        public static LoginResult Success(LoginResponse response) => new(true, null, response);
        public static LoginResult TwoFactorChallenge(LoginResponse response) => new(false, null, response, requiresTwoFactor: true, pendingTwoFactorToken: response.PendingTwoFactorToken);
        public static LoginResult Failed(string error) => new(false, error, null);
    }
}
