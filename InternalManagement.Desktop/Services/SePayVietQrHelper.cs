using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace InternalManagement.Desktop.Services;

public sealed record SePayBankOption(string Code, string DisplayName, string[] Aliases)
{
    public string Label => $"{Code} — {DisplayName}";
}

public static class SePayVietQrHelper
{
    public static IReadOnlyList<SePayBankOption> SupportedBanks { get; } =
    [
        new("VCB", "Vietcombank", ["vietcombank", "vcb", "ngoai thuong", "970436"]),
        new("TCB", "Techcombank", ["techcombank", "tcb", "ky thuong", "970407"]),
        new("MB", "MB Bank (Quân Đội)", ["mbbank", "mb bank", "mb", "quan doi", "970422"]),
        new("ACB", "ACB (Á Châu)", ["acb", "a chau", "970416"]),
        new("BIDV", "BIDV", ["bidv", "dau tu va phat trien", "970418"]),
        new("ICB", "VietinBank", ["vietinbank", "vietin", "icb", "cong thuong", "970415"]),
        new("VPB", "VPBank", ["vpbank", "vpb", "viet nam thinh vuong", "970432"]),
        new("TPB", "TPBank (Tiên Phong)", ["tpbank", "tpb", "tien phong", "970423"]),
        new("STB", "Sacombank", ["sacombank", "stb", "sai gon thuong tin", "970403"]),
        new("VBA", "Agribank", ["agribank", "vba", "nong nghiep", "970405"]),
        new("HDB", "HDBank", ["hdbank", "hdb", "phat trien tphcm", "970437"]),
        new("VIB", "VIB (Quốc Tế)", ["vib", "quoc te", "970441"]),
        new("SHB", "SHB (Sài Gòn - Hà Nội)", ["shb", "sai gon ha noi", "970443"]),
        new("EIB", "Eximbank", ["eximbank", "eib", "xuat nhap khau", "970431"]),
        new("MSB", "MSB (Hàng Hải)", ["msb", "hang hai", "maritime", "970426"]),
        new("OCB", "OCB (Phương Đông)", ["ocb", "phuong dong", "970448"]),
        new("LPB", "LPBank (Lộc Phát / Liên Việt)", ["lpbank", "lpb", "lienviet", "lien viet", "loc phat", "970449"]),
        new("SEAB", "SeABank (Đông Nam Á)", ["seabank", "seab", "dong nam a", "970440"]),
        new("NAB", "Nam A Bank", ["nam a", "namabank", "nab", "970428"]),
        new("ABB", "ABBank (An Bình)", ["abbank", "abb", "an binh", "970425"]),
        new("BAB", "Bac A Bank", ["bac a", "bacabank", "bab", "970409"]),
        new("PVCB", "PVcomBank", ["pvcombank", "pvcb", "dai chung", "970412"]),
        new("BVB", "BVBank (Bản Việt)", ["bvbank", "bvb", "ban viet", "vietcapital", "970454"]),
        new("CAKE", "CAKE by VPBank", ["cake", "546034"]),
        new("Ubank", "Ubank by VPBank", ["ubank", "546035"]),
        new("TIMO", "Timo by BVBank", ["timo", "963388"]),
        new("SHBVN", "Shinhan Bank", ["shinhan", "shbvn", "970424"]),
        new("WVN", "Woori Bank", ["woori", "wvn", "970457"]),
        new("KLB", "KienlongBank", ["kienlong", "klb", "970452"]),
        new("NCB", "NCB (Quốc Dân)", ["ncb", "quoc dan", "970419"]),
        new("VAB", "VietABank", ["vietabank", "viet a", "vab", "970427"]),
        new("VIETBANK", "VietBank", ["vietbank", "viet nam thuong tin", "970433"]),
        new("SGB", "SaigonBank", ["saigonbank", "sgb", "sai gon cong thuong", "970400"]),
        new("PGB", "PGBank", ["pgbank", "pgb", "xang dau", "970430"]),
        new("OCEANBANK", "MBV / OceanBank", ["oceanbank", "mbv", "dai duong", "970414"]),
        new("COOPBANK", "Co-opBank", ["coopbank", "co-op", "hop tac xa", "970446"]),
        new("HSBC", "HSBC Việt Nam", ["hsbc", "458761"]),
        new("UOB", "UOB Việt Nam", ["uob", "970458"]),
        new("CIMB", "CIMB Việt Nam", ["cimb", "422589"]),
        new("KBank", "KBank Việt Nam", ["kbank", "kasikorn", "668888"]),
        new("PBVN", "Public Bank", ["public bank", "pbvn", "970439"])
    ];

    public static string? ResolveBankCode(string? bankNameOrCode)
    {
        if (string.IsNullOrWhiteSpace(bankNameOrCode)) return null;
        var raw = bankNameOrCode.Trim();
        var normalized = RemoveDiacritics(raw).ToLowerInvariant();
        var compact = Regex.Replace(normalized, @"[^a-z0-9]", string.Empty);

        foreach (var bank in SupportedBanks)
        {
            if (string.Equals(bank.Code, raw, StringComparison.OrdinalIgnoreCase)
                || string.Equals(bank.Code, compact, StringComparison.OrdinalIgnoreCase))
            {
                return bank.Code;
            }
        }

        foreach (var bank in SupportedBanks)
        {
            foreach (var alias in bank.Aliases)
            {
                var aliasCompact = Regex.Replace(alias, @"[^a-z0-9]", string.Empty);
                if (normalized.Contains(alias, StringComparison.OrdinalIgnoreCase)
                    || (!string.IsNullOrEmpty(aliasCompact) && compact.Contains(aliasCompact, StringComparison.OrdinalIgnoreCase)))
                {
                    return bank.Code;
                }
            }
        }

        // Allow direct valid alphanumeric bank short code if caller entered one explicitly
        if (Regex.IsMatch(raw, @"^[A-Za-z0-9]{2,15}$"))
            return raw.ToUpperInvariant();

        return null;
    }

    public static SePayBankOption? FindBank(string? bankNameOrCode)
    {
        var code = ResolveBankCode(bankNameOrCode);
        if (string.IsNullOrWhiteSpace(code)) return null;
        return SupportedBanks.FirstOrDefault(b => string.Equals(b.Code, code, StringComparison.OrdinalIgnoreCase));
    }

    public static string FormatBankStorageName(string? bankNameOrCode)
    {
        if (string.IsNullOrWhiteSpace(bankNameOrCode)) return string.Empty;
        var matched = FindBank(bankNameOrCode);
        return matched is not null ? matched.Label : bankNameOrCode.Trim();
    }

    public static string FormatAccountHolder(string? fullName)
    {
        if (string.IsNullOrWhiteSpace(fullName)) return string.Empty;
        var ascii = RemoveDiacritics(fullName);
        ascii = Regex.Replace(ascii, @"[^A-Za-z0-9\s]", " ");
        ascii = Regex.Replace(ascii, @"\s+", " ").Trim();
        return ascii.ToUpperInvariant();
    }

    public static string SanitizeAccountNumber(string? accountNumber)
    {
        if (string.IsNullOrWhiteSpace(accountNumber)) return string.Empty;
        return Regex.Replace(accountNumber.Trim(), @"[^A-Za-z0-9]", string.Empty);
    }

    public static string GenerateTrackingCode()
    {
        var token = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        return $"MOLYPAY{token}";
    }

    public static string BuildTransferContent(string? rawNotes, string trackingCode, int maxLength = 88)
    {
        var safeCode = Regex.Replace((trackingCode ?? string.Empty).Trim().ToUpperInvariant(), @"[^A-Z0-9]", string.Empty);
        var asciiNotes = RemoveDiacritics(rawNotes ?? string.Empty);
        asciiNotes = Regex.Replace(asciiNotes, @"[^A-Za-z0-9 /\-\.]", " ");
        asciiNotes = Regex.Replace(asciiNotes, @"\s+", " ").Trim();

        if (!string.IsNullOrEmpty(safeCode))
        {
            if (asciiNotes.Contains(safeCode, StringComparison.OrdinalIgnoreCase))
            {
                return asciiNotes.Length <= maxLength ? asciiNotes : asciiNotes[..maxLength].Trim();
            }

            var maxPrefixLen = Math.Max(0, maxLength - safeCode.Length - 1);
            var prefix = asciiNotes.Length <= maxPrefixLen ? asciiNotes : asciiNotes[..maxPrefixLen].Trim();
            return string.IsNullOrEmpty(prefix) ? safeCode : $"{prefix} {safeCode}";
        }

        return asciiNotes.Length <= maxLength ? asciiNotes : asciiNotes[..maxLength].Trim();
    }

    public static string BuildQrImageUrl(
        string bankCode,
        string accountNumber,
        decimal amountVnd,
        string transferContent,
        string template = "compact")
    {
        var cleanAcc = SanitizeAccountNumber(accountNumber);
        var cleanBank = (bankCode ?? string.Empty).Trim();
        var roundedAmount = Math.Max(0L, (long)Math.Round(amountVnd, 0, MidpointRounding.AwayFromZero));
        var sb = new StringBuilder("https://qr.sepay.vn/img?acc=");
        sb.Append(Uri.EscapeDataString(cleanAcc));
        sb.Append("&bank=");
        sb.Append(Uri.EscapeDataString(cleanBank));
        if (roundedAmount > 0)
        {
            sb.Append("&amount=");
            sb.Append(roundedAmount.ToString(CultureInfo.InvariantCulture));
        }
        if (!string.IsNullOrWhiteSpace(transferContent))
        {
            sb.Append("&des=");
            sb.Append(Uri.EscapeDataString(transferContent.Trim()));
        }
        if (!string.IsNullOrWhiteSpace(template))
        {
            sb.Append("&template=");
            sb.Append(Uri.EscapeDataString(template.Trim()));
        }
        return sb.ToString();
    }

    public static string RemoveDiacritics(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var replaced = text.Replace('đ', 'd').Replace('Đ', 'D');
        var normalized = replaced.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(normalized.Length);
        foreach (var ch in normalized)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(ch);
            if (category != UnicodeCategory.NonSpacingMark)
                sb.Append(ch);
        }
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
