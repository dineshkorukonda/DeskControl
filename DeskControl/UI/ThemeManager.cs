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
            // Pure black opaque base with neutral near-black surfaces and a restrained cool accent
            SetBrush(target, "ShellBackgroundBrush", Color.FromRgb(0x00, 0x00, 0x00));
            SetBrush(target, "WindowBackgroundBrush", Color.FromRgb(0x00, 0x00, 0x00));
            SetBrush(target, "ShellOuterBorderBrush", Color.FromRgb(0x26, 0x26, 0x26));
            SetBrush(target, "CardBackgroundBrush", Color.FromRgb(0x0C, 0x0C, 0x0C));
            SetBrush(target, "CardElevatedBrush", Color.FromRgb(0x14, 0x14, 0x14));
            SetBrush(target, "CardBorderBrush", Color.FromRgb(0x1F, 0x1F, 0x1F));
            SetBrush(target, "ControlBackgroundBrush", Color.FromRgb(0x18, 0x18, 0x18));
            SetBrush(target, "ControlHoverBrush", Color.FromRgb(0x24, 0x24, 0x24));
            SetBrush(target, "ControlPressedBrush", Color.FromRgb(0x12, 0x12, 0x12));
            SetBrush(target, "ControlBorderBrush", Color.FromRgb(0x2B, 0x2B, 0x2B));
            SetBrush(target, "DividerBrush", Color.FromRgb(0x1C, 0x1C, 0x1C));

            SetBrush(target, "TextPrimaryBrush", Color.FromRgb(0xF5, 0xF5, 0xF5));
            SetBrush(target, "TextSecondaryBrush", Color.FromRgb(0xA3, 0xA3, 0xA3));
            SetBrush(target, "TextMutedBrush", Color.FromRgb(0x73, 0x73, 0x73));

            SetBrush(target, "AccentBrush", Color.FromRgb(0x5B, 0x9C, 0xF6));
            SetBrush(target, "AccentHoverBrush", Color.FromRgb(0x74, 0xAD, 0xFA));
            SetBrush(target, "AccentPressedBrush", Color.FromRgb(0x47, 0x88, 0xE6));
            SetBrush(target, "AccentTextBrush", Color.FromRgb(0x05, 0x0A, 0x12));
            SetBrush(target, "AccentSubtleBrush", Color.FromRgb(0x12, 0x1B, 0x28));
            SetBrush(target, "AccentBorderBrush", Color.FromRgb(0x2A, 0x47, 0x70));

            SetBrush(target, "SuccessBrush", Color.FromRgb(0x4A, 0xDE, 0x80));
            SetBrush(target, "SuccessSubtleBrush", Color.FromRgb(0x0D, 0x1F, 0x14));
            SetBrush(target, "WarningBrush", Color.FromRgb(0xFB, 0xBF, 0x24));
            SetBrush(target, "WarningSubtleBrush", Color.FromRgb(0x22, 0x1A, 0x09));
            SetBrush(target, "DangerBrush", Color.FromRgb(0xF8, 0x71, 0x71));
            SetBrush(target, "DangerSubtleBrush", Color.FromRgb(0x24, 0x10, 0x10));
            SetBrush(target, "SliderTrackBrush", Color.FromRgb(0x26, 0x26, 0x26));
            SetBrush(target, "ScrollThumbBrush", Color.FromRgb(0x38, 0x38, 0x38));
            SetBrush(target, "PopupBackgroundBrush", Color.FromRgb(0x11, 0x11, 0x11));
            SetBrush(target, "CameraSurfaceBrush", Color.FromRgb(0x05, 0x05, 0x05));
        }
        else
        {
            SetBrush(target, "ShellBackgroundBrush", Color.FromRgb(0xF8, 0xF9, 0xFA));
            SetBrush(target, "WindowBackgroundBrush", Color.FromRgb(0xF3, 0xF4, 0xF6));
            SetBrush(target, "ShellOuterBorderBrush", Color.FromRgb(0xD8, 0xDC, 0xE2));
            SetBrush(target, "CardBackgroundBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "CardElevatedBrush", Color.FromRgb(0xF3, 0xF4, 0xF6));
            SetBrush(target, "CardBorderBrush", Color.FromRgb(0xE4, 0xE6, 0xEB));
            SetBrush(target, "ControlBackgroundBrush", Color.FromRgb(0xED, 0xEF, 0xF3));
            SetBrush(target, "ControlHoverBrush", Color.FromRgb(0xE2, 0xE5, 0xEB));
            SetBrush(target, "ControlPressedBrush", Color.FromRgb(0xD6, 0xDA, 0xE2));
            SetBrush(target, "ControlBorderBrush", Color.FromRgb(0xD4, 0xD8, 0xE0));
            SetBrush(target, "DividerBrush", Color.FromRgb(0xE8, 0xEA, 0xEE));

            SetBrush(target, "TextPrimaryBrush", Color.FromRgb(0x11, 0x13, 0x18));
            SetBrush(target, "TextSecondaryBrush", Color.FromRgb(0x52, 0x58, 0x66));
            SetBrush(target, "TextMutedBrush", Color.FromRgb(0x7A, 0x82, 0x90));

            SetBrush(target, "AccentBrush", Color.FromRgb(0x00, 0x67, 0xC0));
            SetBrush(target, "AccentHoverBrush", Color.FromRgb(0x00, 0x5A, 0xA6));
            SetBrush(target, "AccentPressedBrush", Color.FromRgb(0x00, 0x4A, 0x8A));
            SetBrush(target, "AccentTextBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "AccentSubtleBrush", Color.FromRgb(0xEA, 0xF3, 0xFC));
            SetBrush(target, "AccentBorderBrush", Color.FromRgb(0xA3, 0xCB, 0xEE));

            SetBrush(target, "SuccessBrush", Color.FromRgb(0x10, 0x7C, 0x10));
            SetBrush(target, "SuccessSubtleBrush", Color.FromRgb(0xEB, 0xF7, 0xEB));
            SetBrush(target, "WarningBrush", Color.FromRgb(0xA6, 0x63, 0x00));
            SetBrush(target, "WarningSubtleBrush", Color.FromRgb(0xFD, 0xF4, 0xE3));
            SetBrush(target, "DangerBrush", Color.FromRgb(0xC4, 0x2B, 0x1C));
            SetBrush(target, "DangerSubtleBrush", Color.FromRgb(0xFC, 0xEB, 0xE9));
            SetBrush(target, "SliderTrackBrush", Color.FromRgb(0xDD, 0xE0, 0xE6));
            SetBrush(target, "ScrollThumbBrush", Color.FromRgb(0xC4, 0xC9, 0xD2));
            SetBrush(target, "PopupBackgroundBrush", Color.FromRgb(0xFF, 0xFF, 0xFF));
            SetBrush(target, "CameraSurfaceBrush", Color.FromRgb(0xEA, 0xED, 0xF2));
        }
    }

    private static void SetBrush(ResourceDictionary target, string key, Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        target[key] = brush;
    }
}
