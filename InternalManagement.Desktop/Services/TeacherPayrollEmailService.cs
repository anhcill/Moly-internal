using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Mail;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace InternalManagement.Desktop.Services;

public sealed record GmailPayrollConfig(
    string SenderEmail,
    string SenderName,
    string AppPassword,
    string? DefaultCcEmail = null);

/// <summary>
/// DPAPI-encrypted local Gmail SMTP configuration + direct Gmail payslip sender
/// (sends rich HTML Vietnamese payslip email + attached .xlsx Excel workbook,
/// with zero-config Gmail Web compose fallback).
/// </summary>
public static class TeacherPayrollEmailService
{
    private static readonly CultureInfo Vi = CultureInfo.GetCultureInfo("vi-VN");
    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MOLY",
        "gmail-payroll-config.dat");

    public static GmailPayrollConfig? LoadConfig()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return null;
            var encrypted = File.ReadAllBytes(ConfigPath);
            var raw = ProtectedData.Unprotect(encrypted, null, DataProtectionScope.CurrentUser);
            return JsonSerializer.Deserialize<GmailPayrollConfig>(raw, JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static void SaveConfig(GmailPayrollConfig config)
    {
        var dir = Path.GetDirectoryName(ConfigPath)!;
        Directory.CreateDirectory(dir);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(config, JsonOpts);
        var encrypted = ProtectedData.Protect(bytes, null, DataProtectionScope.CurrentUser);
        File.WriteAllBytes(ConfigPath, encrypted);
    }

    public static void ClearConfig()
    {
        try { if (File.Exists(ConfigPath)) File.Delete(ConfigPath); } catch { }
    }

    public static string BuildDefaultSubject(
        ApiClient.FinanceTeacherCostItem teacher,
        DateTime periodMonth,
        string? scopeClassTitle = null)
    {
        var scopePart = string.IsNullOrWhiteSpace(scopeClassTitle)
            ? $"Tháng {periodMonth:MM/yyyy}"
            : $"{scopeClassTitle} · T{periodMonth:MM/yyyy}";
        return $"[MOLY] Bảng lương giảng dạy {scopePart} — {teacher.TeacherName}";
    }

    public static string BuildPlainTextSummary(
        ApiClient.FinanceTeacherCostItem teacher,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        DateTime periodMonth,
        string? customMessage = null)
    {
        var counted = sessions.Where(x => x.IsPayable && x.IsCompleted).OrderBy(x => x.StartTime).ToList();
        var sb = new StringBuilder();
        sb.AppendLine($"Kính gửi thầy/cô {teacher.TeacherName},");
        sb.AppendLine();
        if (!string.IsNullOrWhiteSpace(customMessage))
        {
            sb.AppendLine(customMessage.Trim());
            sb.AppendLine();
        }
        sb.AppendLine($"Trung tâm MOLY xin gửi bảng tổng hợp lương giảng dạy kỳ T{periodMonth:MM/yyyy}:");
        sb.AppendLine($"- Số buổi tính công: {counted.Count} buổi ({counted.Sum(x => x.DurationHours):0.##} giờ)");
        sb.AppendLine($"- Công buổi đã dạy: {Money(teacher.GrossEarnedAmount)}");
        if (teacher.BonusAmount > 0m) sb.AppendLine($"- Thưởng (+): {Money(teacher.BonusAmount)}");
        if (teacher.DeductionAmount > 0m) sb.AppendLine($"- Khấu trừ (−): {Money(teacher.DeductionAmount)}");
        sb.AppendLine($"- Lương thực nhận: {Money(teacher.EarnedAmount)}");
        sb.AppendLine($"- Đã trả / Cấn ứng: {Money(teacher.SettledAmount)}");
        sb.AppendLine($"- Còn phải chuyển: {Money(teacher.UnpaidEarned)} ({VietnameseNumberToWords.ToVndWords(teacher.UnpaidEarned)})");
        sb.AppendLine();
        if (counted.Count > 0)
        {
            sb.AppendLine("Chi tiết các buổi dạy tính công:");
            foreach (var s in counted.Take(30))
            {
                var notePart = string.IsNullOrWhiteSpace(s.SessionOverrideNote) ? string.Empty : $" [{s.SessionOverrideNote}]";
                sb.AppendLine($"• {s.TeachingDateDisplay} ({s.ScheduleTimeDisplay}) · {s.ClassAndSessionDisplay} · {s.DurationHours:0.##}h × {Money(s.EffectiveHourlyRate)} = {Money(s.EffectiveAmount)}{notePart}");
            }
            if (counted.Count > 30)
                sb.AppendLine($"... và {counted.Count - 30} buổi khác (xem đầy đủ trong file Excel đính kèm).");
            sb.AppendLine();
        }
        sb.AppendLine("Thầy/cô vui lòng kiểm tra chi tiết trong file Excel đính kèm và phản hồi lại nếu cần đối soát thêm.");
        sb.AppendLine("Trân trọng,");
        sb.AppendLine("Bộ phận Kế toán & Đào tạo MOLY");
        return sb.ToString();
    }

    public static string BuildPayslipEmailHtml(
        ApiClient.FinanceTeacherCostItem teacher,
        IReadOnlyList<ApiClient.FinanceMolyTeacherSessionItem> sessions,
        DateTime periodMonth,
        string? customMessage = null)
    {
        var counted = sessions.Where(x => x.IsPayable && x.IsCompleted).OrderBy(x => x.StartTime).ToList();
        var rowsHtml = new StringBuilder();
        foreach (var s in counted)
        {
            rowsHtml.Append("<tr>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;white-space:nowrap;\">{Enc(s.TeachingDateDisplay)}</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;white-space:nowrap;\">{Enc(s.ScheduleTimeDisplay)}</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;\"><strong>{Enc(s.ClassTitle)}</strong>" +
                        (string.IsNullOrWhiteSpace(s.SessionTitle) ? "" : $"<br/><span style=\"color:#64748b;font-size:11px;\">{Enc(s.SessionTitle)}</span>") + "</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;text-align:center;\">{s.DurationHours:0.##}h</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;text-align:right;\">{Enc(Money(s.EffectiveHourlyRate))}</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;text-align:right;font-weight:700;color:#047857;\">{Enc(Money(s.EffectiveAmount))}</td>")
                .Append($"<td style=\"padding:7px 8px;border-bottom:1px solid #e2e8f0;color:#475569;font-size:11.5px;\">{Enc(s.SessionOverrideNote ?? "")}</td>")
                .AppendLine("</tr>");
        }

        if (counted.Count == 0)
            rowsHtml.AppendLine("<tr><td colspan=\"7\" style=\"padding:12px;text-align:center;color:#64748b;font-style:italic;\">Chưa có buổi dạy tính công trong phạm vi này.</td></tr>");

        var introHtml = string.IsNullOrWhiteSpace(customMessage)
            ? string.Empty
            : $"<p style=\"margin:0 0 14px;padding:10px 12px;background:#f8fafc;border-left:3px solid #2563eb;color:#1e293b;\">{Enc(customMessage.Trim()).Replace("\n", "<br/>")}</p>";

        var bankLine = !string.IsNullOrWhiteSpace(teacher.BankAccountNumber)
            ? $"<p style=\"margin:10px 0 0;font-size:12px;color:#475569;\"><strong>Tài khoản nhận lương:</strong> {Enc(teacher.BankName ?? "Ngân hàng")} · {Enc(teacher.BankAccountNumber)} {(string.IsNullOrWhiteSpace(teacher.BankAccountHolder) ? "" : $"({Enc(teacher.BankAccountHolder)})")}</p>"
            : string.Empty;

        return $"""
<!DOCTYPE html>
<html lang="vi">
<body style="margin:0;padding:20px;background:#f1f5f9;font-family:'Segoe UI',Arial,sans-serif;color:#0f172a;font-size:13px;line-height:1.5;">
  <div style="max-width:760px;margin:0 auto;background:#ffffff;border:1px solid #e2e8f0;border-radius:10px;overflow:hidden;">
    <div style="background:#1e3a8a;color:#ffffff;padding:18px 24px;">
      <div style="font-size:11px;letter-spacing:1.2px;text-transform:uppercase;opacity:.85;">MOLY INTERNAL MANAGEMENT</div>
      <h2 style="margin:4px 0 0;font-size:19px;">BẢNG LƯƠNG GIẢNG DẠY · KỲ T{periodMonth:MM/yyyy}</h2>
    </div>
    <div style="padding:22px 24px;">
      <p style="margin:0 0 12px;">Kính gửi thầy/cô <strong>{Enc(teacher.TeacherName)}</strong>,</p>
      {introHtml}
      <table style="width:100%;border-collapse:collapse;margin-bottom:14px;background:#f8fafc;border:1px solid #e2e8f0;">
        <tr>
          <td style="padding:10px 12px;border-right:1px solid #e2e8f0;"><div style="font-size:10.5px;color:#64748b;font-weight:700;">CÔNG BUỔI DẠY</div><div style="font-size:16px;font-weight:800;">{Enc(Money(teacher.GrossEarnedAmount))}</div></td>
          <td style="padding:10px 12px;border-right:1px solid #e2e8f0;"><div style="font-size:10.5px;color:#64748b;font-weight:700;">THƯỞNG / KHẤU TRỪ</div><div style="font-size:14px;font-weight:700;"><span style="color:#047857;">+{Enc(Money(teacher.BonusAmount))}</span> / <span style="color:#b91c1c;">−{Enc(Money(teacher.DeductionAmount))}</span></div></td>
          <td style="padding:10px 12px;border-right:1px solid #e2e8f0;"><div style="font-size:10.5px;color:#64748b;font-weight:700;">ĐÃ TRẢ &amp; CẤN ỨNG</div><div style="font-size:16px;font-weight:800;color:#047857;">{Enc(Money(teacher.SettledAmount))}</div></td>
          <td style="padding:10px 12px;"><div style="font-size:10.5px;color:#64748b;font-weight:700;">CÒN PHẢI CHUYỂN</div><div style="font-size:16px;font-weight:800;color:#b91c1c;">{Enc(Money(teacher.UnpaidEarned))}</div></td>
        </tr>
      </table>
      <p style="margin:0 0 14px;font-size:12px;color:#334155;"><strong>Số tiền còn chuyển (bằng chữ):</strong> <em>{Enc(VietnameseNumberToWords.ToVndWords(teacher.UnpaidEarned))}</em></p>
      <h3 style="margin:0 0 8px;font-size:13.5px;color:#0f172a;">Chi tiết {counted.Count} buổi dạy tính công ({counted.Sum(x => x.DurationHours):0.##} giờ)</h3>
      <table style="width:100%;border-collapse:collapse;font-size:12px;">
        <thead>
          <tr style="background:#1e3a8a;color:#ffffff;">
            <th style="padding:8px;text-align:left;">Ngày</th>
            <th style="padding:8px;text-align:left;">Giờ</th>
            <th style="padding:8px;text-align:left;">Lớp &amp; Buổi học</th>
            <th style="padding:8px;text-align:center;">Giờ</th>
            <th style="padding:8px;text-align:right;">Đơn giá</th>
            <th style="padding:8px;text-align:right;">Thành tiền</th>
            <th style="padding:8px;text-align:left;">Ghi chú</th>
          </tr>
        </thead>
        <tbody>{rowsHtml}</tbody>
      </table>
      {bankLine}
      <p style="margin:16px 0 0;font-size:12px;color:#475569;">File Excel bảng lương chi tiết được đính kèm trong email này. Thầy/cô vui lòng kiểm tra và phản hồi nếu có nội dung cần đối soát.</p>
      <p style="margin:12px 0 0;font-size:12px;color:#0f172a;">Trân trọng,<br/><strong>Bộ phận Kế toán &amp; Đào tạo — MOLY</strong></p>
    </div>
  </div>
</body>
</html>
""";
    }

    public static async Task SendViaGmailSmtpAsync(
        GmailPayrollConfig config,
        string recipientEmail,
        string? ccEmails,
        string subject,
        string htmlBody,
        byte[]? excelAttachmentBytes,
        string? excelFileName,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(config.SenderEmail) || string.IsNullOrWhiteSpace(config.AppPassword))
            throw new InvalidOperationException("Vui lòng cấu hình Gmail gửi và Mật khẩu ứng dụng (App Password) trước khi gửi trực tiếp.");
        if (string.IsNullOrWhiteSpace(recipientEmail))
            throw new InvalidOperationException("Vui lòng nhập địa chỉ Gmail của giảng viên nhận bảng lương.");

        using var message = new MailMessage
        {
            From = new MailAddress(
                config.SenderEmail.Trim(),
                string.IsNullOrWhiteSpace(config.SenderName) ? "MOLY Payroll" : config.SenderName.Trim(),
                Encoding.UTF8),
            Subject = subject.Trim(),
            SubjectEncoding = Encoding.UTF8,
            Body = htmlBody,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = true
        };

        foreach (var to in SplitEmails(recipientEmail))
            message.To.Add(to);
        foreach (var cc in SplitEmails(ccEmails))
            message.CC.Add(cc);

        MemoryStream? attachmentStream = null;
        try
        {
            if (excelAttachmentBytes is { Length: > 0 })
            {
                attachmentStream = new MemoryStream(excelAttachmentBytes);
                var safeName = string.IsNullOrWhiteSpace(excelFileName) ? "BangLuong.xlsx" : excelFileName;
                message.Attachments.Add(new Attachment(
                    attachmentStream,
                    safeName,
                    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet"));
            }

            using var smtp = new SmtpClient("smtp.gmail.com", 587)
            {
                EnableSsl = true,
                DeliveryMethod = SmtpDeliveryMethod.Network,
                UseDefaultCredentials = false,
                Credentials = new NetworkCredential(
                    config.SenderEmail.Trim(),
                    config.AppPassword.Replace(" ", string.Empty, StringComparison.Ordinal)),
                Timeout = 30_000
            };

            ct.ThrowIfCancellationRequested();
            await smtp.SendMailAsync(message, ct).ConfigureAwait(false);
        }
        finally
        {
            attachmentStream?.Dispose();
        }
    }

    public static string BuildGmailWebComposeUrl(string recipientEmail, string? ccEmails, string subject, string plainBody)
    {
        var query = new List<string>
        {
            "view=cm",
            "fs=1",
            $"to={Uri.EscapeDataString(recipientEmail.Trim())}",
            $"su={Uri.EscapeDataString(subject.Trim())}",
            $"body={Uri.EscapeDataString(plainBody.Length > 1500 ? plainBody[..1500] + "\n...(Xem đầy đủ trong file Excel đính kèm)" : plainBody)}"
        };
        if (!string.IsNullOrWhiteSpace(ccEmails))
            query.Add($"cc={Uri.EscapeDataString(ccEmails.Trim())}");
        return "https://mail.google.com/mail/?" + string.Join("&", query);
    }

    public static async Task<string> OpenGmailWebWithExcelAttachmentFolderAsync(
        string recipientEmail,
        string? ccEmails,
        string subject,
        string plainBody,
        byte[] excelBytes,
        string excelFileName)
    {
        var folder = Path.Combine(Path.GetTempPath(), "MOLY_Payroll_Emails");
        Directory.CreateDirectory(folder);
        var filePath = Path.Combine(folder, excelFileName);
        await File.WriteAllBytesAsync(filePath, excelBytes).ConfigureAwait(false);

        var url = BuildGmailWebComposeUrl(recipientEmail, ccEmails, subject, plainBody);
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true });
        return filePath;
    }

    private static IEnumerable<string> SplitEmails(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) yield break;
        foreach (var part in raw.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.Contains('@')) yield return part;
        }
    }

    private static string Enc(string? value) =>
        (value ?? string.Empty)
            .Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal)
            .Replace("'", "&#39;", StringComparison.Ordinal);
    private static string Money(decimal value) => string.Format(Vi, "{0:N0} đ", Math.Round(value, 0));
}
