using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace DeskControl.UI;

internal static class ThemeManager
{
    private static readonly Uri StylesUri = new("pack://application:,,,/DeskControl;component/UI/FluentStyles.xaml", UriKind.Absolute);

    public static bool IsSystemAppsLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("AppsUseLightTheme") is int value)
                return value != 0;
        }
        catch
        {
            // Default to dark if registry lookup fails.
        }
        return false;
    }

    public static bool IsSystemTaskbarLightTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            if (key?.GetValue("SystemUsesLightTheme") is int value)
                return value != 0;
        }
        catch
        {
            // Default to dark taskbar.
        }
        return false;
    }

    public static bool ResolveIsDark(string? themeSetting)
    {
        return themeSetting?.Trim().ToLowerInvariant() switch
        {
            "light" => false,
            "system" => !IsSystemAppsLightTheme(),
            _ => true
        };
    }

    public static void EnsureStylesLoaded(ResourceDictionary target)
    {
        if (!UriParser.IsKnownScheme("pack"))
            _ = System.IO.Packaging.PackUriHelper.UriSchemePack;

        if (target.MergedDictionaries.Any(d => d.Source == StylesUri))
            return;

        target.MergedDictionaries.Add(new ResourceDictionary { Source = StylesUri });
    }

    public static void ApplyPalette(ResourceDictionary target, bool isDark)
    {
        if (isDark)
        {
            SetBrush(target, "ShellBackgroundBrush", Color.FromArgb(0xF6, 0x1B, 0x1D, 0x22));
            SetBrush(target, "WindowBackgroundBrush", Color.FromRgb(0x18, 0x1A, 0x1E));
            SetBrush(target, "ShellOuterBorderBrush", Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF));
            SetBrush(target, "CardBackgroundBrush", Color.FromRgb(0x23, 0x26, 0x2C));
            SetBrush(target, "CardElevatedBrush", Color.FromRgb(0x2B, 0x2F, 0x37));
            SetBrush(target, "CardBorderBrush", Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));
            SetBrush(target, "ControlBackgroundBrush", Color.FromRgb(0x2F, 0x33, 0x3C));
            SetBrush(target, "ControlHoverBrush", Color.FromRgb(0x3A, 0x3F, 0x4A));
            SetBrush(target, "ControlPressedBrush", Color.FromRgb(0x26, 0x29, 0x30));
            SetBrush(target, "ControlBorderBrush", Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF));
            SetBrush(target, "DividerBrush", Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

            SetBrush(target, "TextPrimaryBrush", Color.FromRgb(0xF3, 0xF5, 0xF8));
            SetBrush(target, "TextSecondaryBrush", Color.FromRgb(0xA6, 0xAD, 0xBA));
            SetBrush(target, "TextMutedBrush", Color.FromRgb(0x73, 0x7A, 0x88));

            SetBrush(target, "AccentBrush", Color.FromRgb(0x4C, 0xC2, 0xFF));
            SetBrush(target, "AccentHoverBrush", Color.FromRgb(0x6D, 0xCE, 0xFF));
            SetBrush(target, "AccentPressedBrush", Color.FromRgb(0x38, 0xAF, 0xED));
            SetBrush(target, "AccentTextBrush", Color.FromRgb(0x0D, 0x16, 0x20));
            SetBrush(target, "AccentSubtleBrush", Color.FromArgb(0x24, 0x4C, 0xC2, 0xFF));
            SetBrush(target, "AccentBorderBrush", Color.FromArgb(0x66, 0x4C, 0xC2, 0xFF));

            SetBrush(target, "SuccessBrush", Color.FromRgb(0x6C, 0xCB, 0x5F));
            SetBrush(target, "SuccessSubtleBrush", Color.FromArgb(0x22, 0x6C, 0xCB, 0x5F));
            SetBrush(target, "WarningBrush", Color.FromRgb(0xF5, 0xBA, 0x42));
            SetBrush(target, "WarningSubtleBrush", Color.FromArgb(0x24, 0xF5, 0xBA, 0x42));
            SetBrush(target, "DangerBrush", Color.FromRgb(0xFF, 0x6B, 0x6B));
            SetBrush(target, "DangerSubtleBrush", Color.FromArgb(0x24, 0xFF, 0x6B, 0x6B));
            SetBrush(target, "SliderTrackBrush", Color.FromArgb(0x30, 0xFF, 0xFF, 0xFF));
            SetBrush(target, "ScrollThumbBrush", Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF));
            SetBrush(target, "PopupBackgroundBrush", Color.FromRgb(0x25, 0x28, 0x2F));
            SetBrush(target, "CameraSurfaceBrush", Color.FromRgb(0x11, 0x13, 0x17));
        }
        else
        {
            SetBrush(target, "ShellBackgroundBrush", Color.FromArgb(0xFA, 0xF6, 0xF7, 0xF9));
            SetBrush(target, "WindowBackgroundBrush", Color.FromRgb(0xF3, 0xF5, 0xF8));
            SetBrush(target, "ShellOuterBorderBrush", Color.FromArgb(0x26, 0x00, 0x00, 0x00));
            SetBrush(target, "CardBackgroundBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "CardElevatedBrush", Color.FromRgb(0xF2, 0xF4, 0xF7));
            SetBrush(target, "CardBorderBrush", Color.FromArgb(0x14, 0x00, 0x00, 0x00));
            SetBrush(target, "ControlBackgroundBrush", Color.FromRgb(0xEC, 0xEF, 0xF4));
            SetBrush(target, "ControlHoverBrush", Color.FromRgb(0xE1, 0xE5, 0xEC));
            SetBrush(target, "ControlPressedBrush", Color.FromRgb(0xD6, 0xDB, 0xE4));
            SetBrush(target, "ControlBorderBrush", Color.FromArgb(0x1E, 0x00, 0x00, 0x00));
            SetBrush(target, "DividerBrush", Color.FromArgb(0x12, 0x00, 0x00, 0x00));

            SetBrush(target, "TextPrimaryBrush", Color.FromRgb(0x17, 0x1A, 0x21));
            SetBrush(target, "TextSecondaryBrush", Color.FromRgb(0x55, 0x5C, 0x69));
            SetBrush(target, "TextMutedBrush", Color.FromRgb(0x82, 0x89, 0x97));

            SetBrush(target, "AccentBrush", Color.FromRgb(0x00, 0x67, 0xC0));
            SetBrush(target, "AccentHoverBrush", Color.FromRgb(0x00, 0x5A, 0xA6));
            SetBrush(target, "AccentPressedBrush", Color.FromRgb(0x00, 0x4A, 0x8A));
            SetBrush(target, "AccentTextBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "AccentSubtleBrush", Color.FromArgb(0x18, 0x00, 0x67, 0xC0));
            SetBrush(target, "AccentBorderBrush", Color.FromArgb(0x55, 0x00, 0x67, 0xC0));

            SetBrush(target, "SuccessBrush", Color.FromRgb(0x10, 0x7C, 0x10));
            SetBrush(target, "SuccessSubtleBrush", Color.FromArgb(0x18, 0x10, 0x7C, 0x10));
            SetBrush(target, "WarningBrush", Color.FromRgb(0xA6, 0x63, 0x00));
            SetBrush(target, "WarningSubtleBrush", Color.FromArgb(0x1C, 0xA6, 0x63, 0x00));
            SetBrush(target, "DangerBrush", Color.FromRgb(0xC4, 0x2B, 0x1C));
            SetBrush(target, "DangerSubtleBrush", Color.FromArgb(0x18, 0xC4, 0x2B, 0x1C));
            SetBrush(target, "SliderTrackBrush", Color.FromArgb(0x22, 0x00, 0x00, 0x00));
            SetBrush(target, "ScrollThumbBrush", Color.FromArgb(0x30, 0x00, 0x00, 0x00));
            SetBrush(target, "PopupBackgroundBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "CameraSurfaceBrush", Color.FromRgb(0xE8, 0xEB, 0xF0));
        }
    }

    private static void SetBrush(ResourceDictionary target, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        target[key] = brush;
    }
}
