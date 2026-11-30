using System.IO;
using InternalManagement.Desktop.Services;

namespace InternalManagement.DesktopTests;

public sealed class ThemeServiceTests
{
    [Fact]
    public void ToggleTheme_SwitchesThemeMode()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"moly-theme-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "theme-settings.json");
            var service = ThemeService.CreateForTests(settingsPath);
            service.SetTheme(AppTheme.Light);
            Assert.Equal(AppTheme.Light, service.CurrentTheme);
            Assert.False(service.IsDark);

            var toggled = service.ToggleTheme();
            Assert.Equal(AppTheme.Dark, toggled);
            Assert.Equal(AppTheme.Dark, service.CurrentTheme);
            Assert.True(service.IsDark);

            var toggledBack = service.ToggleTheme();
            Assert.Equal(AppTheme.Light, toggledBack);
            Assert.Equal(AppTheme.Light, service.CurrentTheme);
            Assert.False(service.IsDark);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void SetTheme_PersistsChosenThemeAcrossServiceInstancesAndFiresEvent()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"moly-theme-persist-{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var settingsPath = Path.Combine(tempDir, "theme-settings.json");
            var service = ThemeService.CreateForTests(settingsPath);
            service.SetTheme(AppTheme.Light);

            AppTheme? notifiedTheme = null;
            void OnThemeChanged(object? sender, AppTheme theme) => notifiedTheme = theme;

            service.ThemeChanged += OnThemeChanged;
            try
            {
                service.SetTheme(AppTheme.Dark);
                Assert.Equal(AppTheme.Dark, notifiedTheme);

                var reloadedDark = ThemeService.CreateForTests(settingsPath);
                reloadedDark.Initialize();
                Assert.Equal(AppTheme.Dark, reloadedDark.CurrentTheme);
                Assert.True(reloadedDark.IsDark);

                service.SetTheme(AppTheme.Light);
                Assert.Equal(AppTheme.Light, notifiedTheme);

                var reloadedLight = ThemeService.CreateForTests(settingsPath);
                reloadedLight.Initialize();
                Assert.Equal(AppTheme.Light, reloadedLight.CurrentTheme);
                Assert.False(reloadedLight.IsDark);
            }
            finally
            {
                service.ThemeChanged -= OnThemeChanged;
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }
}
