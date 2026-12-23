using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using InternalManagement.Desktop.Services;
using InternalManagement.Desktop.ViewModels;

namespace InternalManagement.Desktop;

public partial class MainWindow
{
    private bool _isSyncingForgotPasswords;

    private void ForgotPasswordButton_Click(object sender, RoutedEventArgs e)
    {
        if (ForgotPasswordOverlay == null) return;

        if (ForgotUsernameOrEmailBox != null)
        {
            ForgotUsernameOrEmailBox.Text = UsernameTextBox?.Text?.Trim() ?? string.Empty;
        }
        if (ForgotFullNameBox != null) ForgotFullNameBox.Text = string.Empty;
        if (ForgotPhoneBox != null) ForgotPhoneBox.Text = string.Empty;
        if (ForgotNoteBox != null) ForgotNoteBox.Text = string.Empty;
        ClearForgotResetStepInputs();
        if (ForgotStatusBanner != null) ForgotStatusBanner.Visibility = Visibility.Collapsed;

        SetForgotPasswordStep(showResetStep: false, keepStatusBanner: false);
        ForgotPasswordOverlay.Visibility = Visibility.Visible;
        ForgotUsernameOrEmailBox?.Focus();
    }

    private void ClearForgotResetStepInputs()
    {
        _isSyncingForgotPasswords = true;
        try
        {
            if (ForgotResetTokenBox != null) ForgotResetTokenBox.Text = string.Empty;
            if (ForgotNewPasswordBox != null)
            {
                ForgotNewPasswordBox.Password = string.Empty;
                ForgotNewPasswordBox.Visibility = Visibility.Visible;
            }
            if (ForgotVisibleNewPasswordBox != null)
            {
                ForgotVisibleNewPasswordBox.Text = string.Empty;
                ForgotVisibleNewPasswordBox.Visibility = Visibility.Collapsed;
            }
            if (ForgotConfirmPasswordBox != null)
            {
                ForgotConfirmPasswordBox.Password = string.Empty;
                ForgotConfirmPasswordBox.Visibility = Visibility.Visible;
            }
            if (ForgotVisibleConfirmPasswordBox != null)
            {
                ForgotVisibleConfirmPasswordBox.Text = string.Empty;
                ForgotVisibleConfirmPasswordBox.Visibility = Visibility.Collapsed;
            }
        }
        finally
        {
            _isSyncingForgotPasswords = false;
        }
        UpdateForgotPasswordChecklist();
    }

    private void SetForgotPasswordStep(bool showResetStep, bool keepStatusBanner = false)
    {
        if (ForgotRequestPanel != null) ForgotRequestPanel.Visibility = showResetStep ? Visibility.Collapsed : Visibility.Visible;
        if (ForgotResetPanel != null) ForgotResetPanel.Visibility = showResetStep ? Visibility.Visible : Visibility.Collapsed;
        if (ForgotRequestActions != null) ForgotRequestActions.Visibility = showResetStep ? Visibility.Collapsed : Visibility.Visible;
        if (ForgotResetActions != null) ForgotResetActions.Visibility = showResetStep ? Visibility.Visible : Visibility.Collapsed;

        if (Application.Current.TryFindResource("PrimaryGradientButton") is Style activeStyle
            && Application.Current.TryFindResource("DarkOutlineButton") is Style inactiveStyle)
        {
            if (ForgotTabRequestButton != null) ForgotTabRequestButton.Style = showResetStep ? inactiveStyle : activeStyle;
            if (ForgotTabResetButton != null) ForgotTabResetButton.Style = showResetStep ? activeStyle : inactiveStyle;
        }

        if (!keepStatusBanner && ForgotStatusBanner != null)
        {
            ForgotStatusBanner.Visibility = Visibility.Collapsed;
        }
    }

    private void ForgotTabRequest_Click(object sender, RoutedEventArgs e)
    {
        SetForgotPasswordStep(showResetStep: false, keepStatusBanner: false);
        ForgotUsernameOrEmailBox?.Focus();
    }

    private void ForgotTabReset_Click(object sender, RoutedEventArgs e)
    {
        SetForgotPasswordStep(showResetStep: true, keepStatusBanner: false);
        UpdateForgotPasswordChecklist();
        ForgotResetTokenBox?.Focus();
    }

    private void CancelForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        if (ForgotPasswordOverlay != null)
        {
            ForgotPasswordOverlay.Visibility = Visibility.Collapsed;
        }
    }

    private async void SubmitForgotPassword_Click(object sender, RoutedEventArgs e)
    {
        var usernameOrEmail = ForgotUsernameOrEmailBox?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(usernameOrEmail))
        {
            ShowForgotStatus("Vui lòng nhập tên đăng nhập hoặc email tài khoản của bạn.", isError: true);
            ForgotUsernameOrEmailBox?.Focus();
            return;
        }

        var fullName = ForgotFullNameBox?.Text?.Trim();
        var phone = ForgotPhoneBox?.Text?.Trim();
        var note = ForgotNoteBox?.Text?.Trim();

        if (SubmitForgotPasswordButton != null)
        {
            SubmitForgotPasswordButton.IsEnabled = false;
            SubmitForgotPasswordButton.Content = "Đang gửi yêu cầu...";
        }

        try
        {
            var apiRecentlyHealthy = _lastApiHealthyAtUtc.HasValue
                && DateTime.UtcNow - _lastApiHealthyAtUtc.Value <= TimeSpan.FromSeconds(45);
            if (!apiRecentlyHealthy && !await WaitForApiReadyAsync())
            {
                ShowForgotStatus(
                    _isApiInMaintenance
                        ? "Hệ thống đang bảo trì. Vui lòng thử lại sau."
                        : "Máy chủ đang khởi động hoặc chưa kết nối được. Vui lòng chờ vài giây rồi thử lại.",
                    isError: true);
                return;
            }

            var result = await _apiClient.RequestPasswordResetAsync(usernameOrEmail, fullName, phone, note);
            if (result.Succeeded)
            {
                ClearForgotResetStepInputs();
                SetForgotPasswordStep(showResetStep: true, keepStatusBanner: true);
                ShowForgotStatus(result.Message, isError: false);
                ForgotResetTokenBox?.Focus();
            }
            else
            {
                ShowForgotStatus(result.Message, isError: true);
            }
        }
        catch (Exception ex)
        {
            ShowForgotStatus("Lỗi kết nối khi gửi yêu cầu: " + ex.Message, isError: true);
        }
        finally
        {
            if (SubmitForgotPasswordButton != null)
            {
                SubmitForgotPasswordButton.IsEnabled = true;
                SubmitForgotPasswordButton.Content = "Gửi mã & Báo Admin";
            }
        }
    }

    private string GetForgotNewPassword()
        => ForgotVisibleNewPasswordBox?.Visibility == Visibility.Visible
            ? ForgotVisibleNewPasswordBox.Text
            : ForgotNewPasswordBox?.Password ?? string.Empty;

    private string GetForgotConfirmPassword()
        => ForgotVisibleConfirmPasswordBox?.Visibility == Visibility.Visible
            ? ForgotVisibleConfirmPasswordBox.Text
            : ForgotConfirmPasswordBox?.Password ?? string.Empty;

    private void ForgotNewPasswordToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ForgotNewPasswordBox == null || ForgotVisibleNewPasswordBox == null) return;
        _isSyncingForgotPasswords = true;
        try
        {
            if (ForgotVisibleNewPasswordBox.Visibility == Visibility.Visible)
            {
                ForgotNewPasswordBox.Password = ForgotVisibleNewPasswordBox.Text;
                ForgotVisibleNewPasswordBox.Visibility = Visibility.Collapsed;
                ForgotNewPasswordBox.Visibility = Visibility.Visible;
                ForgotNewPasswordBox.Focus();
            }
            else
            {
                ForgotVisibleNewPasswordBox.Text = ForgotNewPasswordBox.Password;
                ForgotNewPasswordBox.Visibility = Visibility.Collapsed;
                ForgotVisibleNewPasswordBox.Visibility = Visibility.Visible;
                ForgotVisibleNewPasswordBox.CaretIndex = ForgotVisibleNewPasswordBox.Text.Length;
                ForgotVisibleNewPasswordBox.Focus();
            }
        }
        finally
        {
            _isSyncingForgotPasswords = false;
        }
    }

    private void ForgotConfirmPasswordToggle_Click(object sender, RoutedEventArgs e)
    {
        if (ForgotConfirmPasswordBox == null || ForgotVisibleConfirmPasswordBox == null) return;
        _isSyncingForgotPasswords = true;
        try
        {
            if (ForgotVisibleConfirmPasswordBox.Visibility == Visibility.Visible)
            {
                ForgotConfirmPasswordBox.Password = ForgotVisibleConfirmPasswordBox.Text;
                ForgotVisibleConfirmPasswordBox.Visibility = Visibility.Collapsed;
                ForgotConfirmPasswordBox.Visibility = Visibility.Visible;
                ForgotConfirmPasswordBox.Focus();
            }
            else
            {
                ForgotVisibleConfirmPasswordBox.Text = ForgotConfirmPasswordBox.Password;
                ForgotConfirmPasswordBox.Visibility = Visibility.Collapsed;
                ForgotVisibleConfirmPasswordBox.Visibility = Visibility.Visible;
                ForgotVisibleConfirmPasswordBox.CaretIndex = ForgotVisibleConfirmPasswordBox.Text.Length;
                ForgotVisibleConfirmPasswordBox.Focus();
            }
        }
        finally
        {
            _isSyncingForgotPasswords = false;
        }
    }

    private void ForgotResetPasswordInput_Changed(object sender, RoutedEventArgs e)
    {
        if (_isSyncingForgotPasswords) return;
        UpdateForgotPasswordChecklist();
    }

    private void UpdateForgotPasswordChecklist()
    {
        var pwd = GetForgotNewPassword();
        var confirm = GetForgotConfirmPassword();
        var okBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#34D399"));
        var mutedBrush = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#94A3B8"));

        void SetRule(TextBlock? tb, bool passed, string label)
        {
            if (tb == null) return;
            tb.Text = passed ? $"✓ {label}" : $"○ {label}";
            tb.Foreground = passed ? okBrush : mutedBrush;
        }

        SetRule(ForgotPwdRuleLength, pwd.Length >= 12, $"Tối thiểu 12 ký tự ({pwd.Length}/12)");
        SetRule(ForgotPwdRuleUpper, pwd.Any(char.IsUpper), "Có chữ HOA (A–Z)");
        SetRule(ForgotPwdRuleLower, pwd.Any(char.IsLower), "Có chữ thường (a–z)");
        SetRule(ForgotPwdRuleDigit, pwd.Any(char.IsDigit), "Có chữ số (0–9)");
        SetRule(ForgotPwdRuleSpecial, pwd.Any(ch => !char.IsLetterOrDigit(ch)), "Có ký tự đặc biệt (@#$%...)");
        SetRule(ForgotPwdRuleMatch, !string.IsNullOrEmpty(pwd) && pwd == confirm, "Khớp ô xác nhận");
    }

    private async void ConfirmResetPassword_Click(object sender, RoutedEventArgs e)
    {
        var token = ForgotResetTokenBox?.Text?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(token))
        {
            ShowForgotStatus("Vui lòng nhập mã xác nhận nhận được từ email.", isError: true);
            ForgotResetTokenBox?.Focus();
            return;
        }

        var newPassword = GetForgotNewPassword();
        var confirmPassword = GetForgotConfirmPassword();
        var policyError = ChangePasswordDialog.ValidateStrongPassword(newPassword);
        if (policyError is not null)
        {
            ShowForgotStatus(policyError, isError: true);
            if (ForgotVisibleNewPasswordBox?.Visibility == Visibility.Visible) ForgotVisibleNewPasswordBox.Focus();
            else ForgotNewPasswordBox?.Focus();
            return;
        }

        if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
        {
            ShowForgotStatus("Xác nhận mật khẩu mới chưa khớp.", isError: true);
            if (ForgotVisibleConfirmPasswordBox?.Visibility == Visibility.Visible) ForgotVisibleConfirmPasswordBox.Focus();
            else ForgotConfirmPasswordBox?.Focus();
            return;
        }

        if (ConfirmResetPasswordButton != null)
        {
            ConfirmResetPasswordButton.IsEnabled = false;
            ConfirmResetPasswordButton.Content = "Đang đặt lại mật khẩu...";
        }

        try
        {
            var apiRecentlyHealthy = _lastApiHealthyAtUtc.HasValue
                && DateTime.UtcNow - _lastApiHealthyAtUtc.Value <= TimeSpan.FromSeconds(45);
            if (!apiRecentlyHealthy && !await WaitForApiReadyAsync())
            {
                ShowForgotStatus("Máy chủ chưa sẵn sàng. Vui lòng thử lại sau vài giây.", isError: true);
                return;
            }

            var (succeeded, message) = await _apiClient.CompletePasswordResetAsync(token, newPassword);
            if (!succeeded)
            {
                ShowForgotStatus(message, isError: true);
                return;
            }

            var rememberedInput = ForgotUsernameOrEmailBox?.Text?.Trim();
            if (!string.IsNullOrWhiteSpace(rememberedInput) && UsernameTextBox != null && string.IsNullOrWhiteSpace(UsernameTextBox.Text))
            {
                UsernameTextBox.Text = rememberedInput;
                UpdateUsernameWatermark();
            }

            ClearForgotResetStepInputs();
            if (ForgotPasswordOverlay != null)
            {
                ForgotPasswordOverlay.Visibility = Visibility.Collapsed;
            }
            if (PasswordBox != null) PasswordBox.Password = string.Empty;
            if (VisiblePasswordTextBox != null) VisiblePasswordTextBox.Text = string.Empty;
            ShowLoginSuccess(message);
            PasswordBox?.Focus();
        }
        catch (Exception ex)
        {
            ShowForgotStatus("Lỗi kết nối khi đặt lại mật khẩu: " + ex.Message, isError: true);
        }
        finally
        {
            if (ConfirmResetPasswordButton != null)
            {
                ConfirmResetPasswordButton.IsEnabled = true;
                ConfirmResetPasswordButton.Content = "Đặt lại mật khẩu";
            }
        }
    }

    private void ShowForgotStatus(string message, bool isError)
    {
        if (ForgotStatusBanner == null || ForgotStatusText == null) return;

        ForgotStatusBanner.Background = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isError ? "#2D1515" : "#0B291B"));
        ForgotStatusBanner.BorderBrush = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isError ? "#7F1D1D" : "#166534"));
        ForgotStatusText.Foreground = new SolidColorBrush(
            (Color)ColorConverter.ConvertFromString(isError ? "#FCA5A5" : "#86EFAC"));
        ForgotStatusText.Text = (isError ? "⛔ " : "✓ ") + message;
        ForgotStatusBanner.Visibility = Visibility.Visible;
    }
}
