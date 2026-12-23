using System.Globalization;
using System.Net;

namespace InternalManagement.Infrastructure.Services;

internal static class PasswordResetEmailTemplates
{
    public static (string Subject, string Html, string Text) BuildResetCodeEmail(
        string fullName,
        string username,
        string formattedCode,
        DateTime expiresAtUtc,
        string? ipAddress)
    {
        var expiresVn = expiresAtUtc.AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy", CultureInfo.InvariantCulture);
        var displayName = string.IsNullOrWhiteSpace(fullName) ? username : fullName.Trim();
        var ipLine = string.IsNullOrWhiteSpace(ipAddress) ? "Không xác định" : ipAddress.Trim();

        var subject = $"[MOLY Enterprise OS] Mã đặt lại mật khẩu: {formattedCode}";

        var html = $"""
<!DOCTYPE html>
<html lang="vi">
<body style="margin:0;padding:24px;background:#0b1220;font-family:'Segoe UI',Arial,sans-serif;color:#0f172a;">
  <div style="max-width:560px;margin:0 auto;background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e2e8f0;">
    <div style="background:linear-gradient(135deg,#0f172a,#1d4ed8);padding:22px 26px;color:#ffffff;">
      <div style="font-size:11px;letter-spacing:1.4px;text-transform:uppercase;opacity:.85;font-weight:700;">MOLY ENTERPRISE OS · BẢO MẬT TÀI KHOẢN</div>
      <h2 style="margin:6px 0 0;font-size:20px;font-weight:700;">Mã xác nhận đặt lại mật khẩu</h2>
    </div>
    <div style="padding:26px;">
      <p style="margin:0 0 12px;font-size:14px;line-height:1.6;">Xin chào <strong>{Enc(displayName)}</strong> (<code>@{Enc(username)}</code>),</p>
      <p style="margin:0 0 18px;font-size:14px;line-height:1.6;color:#334155;">
        Hệ thống vừa nhận được yêu cầu đặt lại mật khẩu cho tài khoản MOLY Enterprise OS của bạn. Hãy nhập mã xác nhận bên dưới vào ứng dụng để tạo mật khẩu mới:
      </p>
      <div style="background:#f1f5f9;border:1.5px dashed #2563eb;border-radius:12px;padding:18px;text-align:center;margin:0 0 18px;">
        <div style="font-size:11px;font-weight:700;letter-spacing:1.2px;color:#475569;text-transform:uppercase;margin-bottom:6px;">MÃ XÁC NHẬN (HIỆU LỰC 15 PHÚT)</div>
        <div style="font-family:Consolas,'Courier New',monospace;font-size:30px;font-weight:800;letter-spacing:4px;color:#1d4ed8;">{Enc(formattedCode)}</div>
        <div style="font-size:12px;color:#64748b;margin-top:8px;">Hết hạn lúc {Enc(expiresVn)} (giờ VN)</div>
      </div>
      <p style="margin:0 0 12px;font-size:12.5px;line-height:1.6;color:#475569;">
        • Địa chỉ IP gửi yêu cầu: <strong>{Enc(ipLine)}</strong><br/>
        • Mã này chỉ sử dụng được <strong>1 lần duy nhất</strong>.<br/>
        • Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này và báo ngay cho Quản trị viên Tổng công ty.
      </p>
      <hr style="border:none;border-top:1px solid #e2e8f0;margin:18px 0;" />
      <p style="margin:0;font-size:11.5px;color:#94a3b8;">Email tự động từ hệ thống MOLY Enterprise OS. Vui lòng không trả lời email này.</p>
    </div>
  </div>
</body>
</html>
""";

        var text = $"""
MOLY ENTERPRISE OS - MÃ XÁC NHẬN ĐẶT LẠI MẬT KHẨU

Xin chào {displayName} (@{username}),

Mã xác nhận đặt lại mật khẩu của bạn là: {formattedCode}
Hiệu lực: 15 phút (hết hạn lúc {expiresVn}, giờ VN).
IP gửi yêu cầu: {ipLine}

Hãy nhập mã này vào ứng dụng MOLY Enterprise OS để đặt mật khẩu mới.
Nếu bạn không thực hiện yêu cầu này, vui lòng bỏ qua email và liên hệ Quản trị viên.
""";

        return (subject, html, text);
    }

    public static (string Subject, string Html, string Text) BuildAdminResetPasswordEmail(
        string fullName,
        string username,
        string temporaryPassword,
        bool mustChangePassword,
        string? resetBy)
    {
        var displayName = string.IsNullOrWhiteSpace(fullName) ? username : fullName.Trim();
        var pwdLabel = mustChangePassword ? "Mật khẩu tạm" : "Mật khẩu mới";
        var actor = string.IsNullOrWhiteSpace(resetBy) ? "Quản trị viên hệ thống" : resetBy.Trim();
        var policyNote = mustChangePassword
            ? "Bạn sẽ được yêu cầu đổi sang mật khẩu cá nhân mới ngay ở lần đăng nhập kế tiếp."
            : "Bạn có thể đăng nhập ngay bằng mật khẩu này và nên đổi lại trong Trung tâm Bảo mật khi cần.";

        var subject = "[MOLY Enterprise OS] Mật khẩu tài khoản của bạn vừa được cấp lại";

        var html = $"""
<!DOCTYPE html>
<html lang="vi">
<body style="margin:0;padding:24px;background:#0b1220;font-family:'Segoe UI',Arial,sans-serif;color:#0f172a;">
  <div style="max-width:560px;margin:0 auto;background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e2e8f0;">
    <div style="background:linear-gradient(135deg,#0f172a,#047857);padding:22px 26px;color:#ffffff;">
      <div style="font-size:11px;letter-spacing:1.4px;text-transform:uppercase;opacity:.85;font-weight:700;">MOLY ENTERPRISE OS · CẤP LẠI MẬT KHẨU</div>
      <h2 style="margin:6px 0 0;font-size:20px;font-weight:700;">Thông tin đăng nhập mới của bạn</h2>
    </div>
    <div style="padding:26px;">
      <p style="margin:0 0 12px;font-size:14px;line-height:1.6;">Xin chào <strong>{Enc(displayName)}</strong>,</p>
      <p style="margin:0 0 16px;font-size:14px;line-height:1.6;color:#334155;">
        Quản trị viên (<strong>{Enc(actor)}</strong>) vừa đặt lại mật khẩu cho tài khoản MOLY Enterprise OS của bạn. Toàn bộ phiên đăng nhập cũ đã được thu hồi để đảm bảo an toàn.
      </p>
      <div style="background:#f8fafc;border:1px solid #cbd5e1;border-radius:12px;padding:16px 18px;margin:0 0 16px;">
        <div style="font-size:12px;color:#64748b;margin-bottom:4px;">Tên đăng nhập</div>
        <div style="font-family:Consolas,'Courier New',monospace;font-size:16px;font-weight:700;color:#0f172a;margin-bottom:12px;">{Enc(username)}</div>
        <div style="font-size:12px;color:#64748b;margin-bottom:4px;">{Enc(pwdLabel)}</div>
        <div style="font-family:Consolas,'Courier New',monospace;font-size:18px;font-weight:800;color:#047857;letter-spacing:1px;">{Enc(temporaryPassword)}</div>
      </div>
      <p style="margin:0 0 12px;font-size:13px;line-height:1.6;color:#334155;">{Enc(policyNote)}</p>
      <hr style="border:none;border-top:1px solid #e2e8f0;margin:18px 0;" />
      <p style="margin:0;font-size:11.5px;color:#94a3b8;">Vui lòng bảo mật email này và không chia sẻ mật khẩu với người khác.</p>
    </div>
  </div>
</body>
</html>
""";

        var text = $"""
MOLY ENTERPRISE OS - THÔNG TIN ĐĂNG NHẬP MỚI

Xin chào {displayName},
Quản trị viên ({actor}) vừa đặt lại mật khẩu cho tài khoản của bạn.

Tên đăng nhập: {username}
{pwdLabel}: {temporaryPassword}

{policyNote}
""";

        return (subject, html, text);
    }

    public static (string Subject, string Html, string Text) BuildPasswordChangedConfirmationEmail(
        string fullName,
        string username,
        DateTime changedAtUtc,
        string? ipAddress)
    {
        var changedVn = changedAtUtc.AddHours(7).ToString("HH:mm 'ngày' dd/MM/yyyy", CultureInfo.InvariantCulture);
        var displayName = string.IsNullOrWhiteSpace(fullName) ? username : fullName.Trim();
        var ipLine = string.IsNullOrWhiteSpace(ipAddress) ? "Không xác định" : ipAddress.Trim();

        var subject = "[MOLY Enterprise OS] Mật khẩu của bạn đã được đặt lại thành công";

        var html = $"""
<!DOCTYPE html>
<html lang="vi">
<body style="margin:0;padding:24px;background:#0b1220;font-family:'Segoe UI',Arial,sans-serif;color:#0f172a;">
  <div style="max-width:560px;margin:0 auto;background:#ffffff;border-radius:14px;overflow:hidden;border:1px solid #e2e8f0;">
    <div style="background:linear-gradient(135deg,#0f172a,#059669);padding:20px 26px;color:#ffffff;">
      <div style="font-size:11px;letter-spacing:1.4px;text-transform:uppercase;opacity:.85;font-weight:700;">MOLY ENTERPRISE OS · CẢNH BÁO BẢO MẬT</div>
      <h2 style="margin:6px 0 0;font-size:19px;font-weight:700;">Đặt lại mật khẩu thành công</h2>
    </div>
    <div style="padding:24px 26px;">
      <p style="margin:0 0 12px;font-size:14px;line-height:1.6;">Xin chào <strong>{Enc(displayName)}</strong> (<code>@{Enc(username)}</code>),</p>
      <p style="margin:0 0 14px;font-size:14px;line-height:1.6;color:#334155;">
        Mật khẩu tài khoản MOLY Enterprise OS của bạn vừa được đặt lại lúc <strong>{Enc(changedVn)}</strong> (IP: <strong>{Enc(ipLine)}</strong>). Toàn bộ phiên đăng nhập cũ trên các thiết bị khác đã được đăng xuất tự động.
      </p>
      <p style="margin:0;font-size:13px;line-height:1.6;color:#b91c1c;">
        Nếu bạn không thực hiện thao tác này, vui lòng liên hệ ngay Quản trị viên Tổng công ty để khóa tài khoản khẩn cấp.
      </p>
    </div>
  </div>
</body>
</html>
""";

        var text = $"""
Xin chào {displayName} (@{username}),
Mật khẩu tài khoản MOLY Enterprise OS của bạn vừa được đặt lại lúc {changedVn} (IP: {ipLine}).
Toàn bộ phiên đăng nhập cũ đã bị đăng xuất tự động.
Nếu không phải bạn thực hiện, vui lòng báo ngay cho Quản trị viên Tổng công ty.
""";

        return (subject, html, text);
    }

    private static string Enc(string? value) => WebUtility.HtmlEncode(value ?? string.Empty);
}
