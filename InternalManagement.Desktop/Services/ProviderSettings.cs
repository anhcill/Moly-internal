using System.IO;
using System.Security.Cryptography;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

internal sealed record ProviderSettings(
    string CloudAccount = "", string CloudToken = "", string BunnyKey = "",
    decimal? StorageRate = null, decimal? TrafficRate = null,
    string VercelTeam = "", string VercelToken = "")
{
    public void Validate()
    {
        if (CloudAccount.Length != 0 && (CloudAccount.Length != 32 || !CloudAccount.All(char.IsAsciiHexDigit)))
            throw new ArgumentException("Account ID của Cloudflare phải có 32 ký tự hệ 16.");
        if ((CloudAccount.Length == 0) != (CloudToken.Length == 0))
            throw new ArgumentException("Cần cả Account ID và API token của Cloudflare.");
        if (VercelTeam.Length > 128 || VercelTeam.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not '_' and not '-')
            || (VercelTeam.Length == 0) != (VercelToken.Length == 0))
            throw new ArgumentException("Kiểm tra Team ID và token của Vercel.");
        if (new[] { CloudToken, VercelToken, BunnyKey }.Any(t => t.Any(c => c < 33 || c > 126)))
            throw new ArgumentException("Khóa API chứa khoảng trắng hoặc ký tự không hợp lệ.");
        if (StorageRate.HasValue != TrafficRate.HasValue || StorageRate < 0 || TrafficRate < 0 ||
            StorageRate > 10000 || TrafficRate > 10000)
            throw new ArgumentException("Nhập cả hai đơn giá Bunny bằng USD hoặc để trống cả hai.");
    }
}

internal sealed class ProviderSettingsStore(Guid actor, string? directory = null)
{
    private readonly string _file = Path.Combine(directory ??
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MolyServerCenter", actor.ToString("N") + ".dat");

    public ProviderSettings Load()
    {
        if (actor == Guid.Empty) throw new UnauthorizedAccessException();
        if (!File.Exists(_file)) return new();
        var bytes = ProtectedData.Unprotect(File.ReadAllBytes(_file), actor.ToByteArray(), DataProtectionScope.CurrentUser);
        try
        {
            var settings = JsonSerializer.Deserialize<ProviderSettings>(bytes) ?? throw new InvalidDataException();
            settings.Validate();
            return settings;
        }
        finally { CryptographicOperations.ZeroMemory(bytes); }
    }

    public void Save(ProviderSettings settings)
    {
        if (actor == Guid.Empty) throw new UnauthorizedAccessException();
        settings.Validate();
        if (settings == new ProviderSettings())
        {
            if (File.Exists(_file)) File.Delete(_file);
            return;
        }
        var bytes = JsonSerializer.SerializeToUtf8Bytes(settings);
        string temp = _file + "." + Guid.NewGuid().ToString("N");
        try
        {
            var data = ProtectedData.Protect(bytes, actor.ToByteArray(), DataProtectionScope.CurrentUser);
            Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
            File.WriteAllBytes(temp, data);
            File.Move(temp, _file, true);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(bytes);
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
