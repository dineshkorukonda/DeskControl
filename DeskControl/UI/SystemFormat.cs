using System;
using System.Globalization;

namespace DeskControl.UI;

internal static class SystemFormat
{
    public const string Dash = "\u2014";
    private const double Kb = 1024.0;
    private const double Mb = 1024.0 * 1024.0;
    private const double Gb = 1024.0 * 1024.0 * 1024.0;

    public static string FormatPercent(double? value, CultureInfo? culture = null)
    {
        if (value is not { } v || double.IsNaN(v) || double.IsInfinity(v))
            return Dash;

        var c = culture ?? CultureInfo.CurrentCulture;
        return $"{Math.Clamp(v, 0.0, 100.0).ToString("F0", c)}%";
    }

    public static string FormatSummary(SystemSnapshot? snapshot, CultureInfo? culture = null)
    {
        if (snapshot is null)
            return $"CPU {Dash}   RAM {Dash}";

        string cpu = FormatPercent(snapshot.Cpu, culture);
        double? ramPercent = snapshot.MemoryTotal > 0
            ? 100.0 * snapshot.MemoryUsed / snapshot.MemoryTotal
            : null;
        string ram = FormatPercent(ramPercent, culture);
        return $"CPU {cpu}   RAM {ram}";
    }

    public static string FormatMemory(long usedBytes, long totalBytes, CultureInfo? culture = null)
    {
        if (totalBytes <= 0)
            return Dash;

        var c = culture ?? CultureInfo.CurrentCulture;
        double usedGb = Math.Max(0.0, usedBytes) / Gb;
        double totalGb = totalBytes / Gb;
        return $"{usedGb.ToString("0.0", c)} / {totalGb.ToString("0.#", c)} GB";
    }

    public static string FormatDiskLabel(string? driveName) =>
        string.IsNullOrWhiteSpace(driveName) ? "Disk" : $"Disk {driveName}";

    public static string FormatDiskFree(long? freeBytes, CultureInfo? culture = null)
    {
        if (freeBytes is not { } free)
            return Dash;

        var c = culture ?? CultureInfo.CurrentCulture;
        double gb = Math.Max(0.0, free) / Gb;
        string formatted = gb >= 10.0 ? gb.ToString("F0", c) : gb.ToString("0.#", c);
        return $"{formatted} GB free";
    }

    public static string FormatRate(double? bytesPerSecond, CultureInfo? culture = null)
    {
        if (bytesPerSecond is not { } rate || double.IsNaN(rate) || double.IsInfinity(rate))
            return Dash;

        var c = culture ?? CultureInfo.CurrentCulture;
        double clamped = Math.Max(0.0, rate);
        if (clamped >= 0.1 * Mb)
            return $"{(clamped / Mb).ToString("F1", c)} MB/s";

        return $"{(clamped / Kb).ToString("F0", c)} KB/s";
    }

    public static string? FormatBattery(int? percent, bool charging, CultureInfo? culture = null)
    {
        if (percent is not { } pct)
            return null;

        var c = culture ?? CultureInfo.CurrentCulture;
        int clamped = Math.Clamp(pct, 0, 100);
        string text = $"{clamped.ToString(c)}%";
        return charging ? $"{text}, charging" : text;
    }

    public static string FormatUptime(TimeSpan uptime, CultureInfo? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        if (uptime < TimeSpan.Zero)
            uptime = TimeSpan.Zero;

        int days = (int)uptime.TotalDays;
        if (days >= 1)
            return $"{days.ToString(c)}d {uptime.Hours.ToString(c)}h";

        if (uptime.Hours >= 1)
            return $"{uptime.Hours.ToString(c)}h {uptime.Minutes.ToString(c)}m";

        return $"{uptime.Minutes.ToString(c)}m";
    }

    public static string FormatAppCpu(double cpuPercent, CultureInfo? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        double clamped = double.IsNaN(cpuPercent) || double.IsInfinity(cpuPercent)
            ? 0.0
            : Math.Clamp(cpuPercent, 0.0, 100.0);
        return $"{clamped.ToString("F1", c)}%";
    }

    public static string FormatAppMemory(long memoryBytes, CultureInfo? culture = null)
    {
        var c = culture ?? CultureInfo.CurrentCulture;
        double bytes = Math.Max(0.0, memoryBytes);
        if (bytes >= Gb)
            return $"{(bytes / Gb).ToString("F1", c)} GB";

        return $"{(bytes / Mb).ToString("F0", c)} MB";
    }

    public static double PercentRatio(double? percent) =>
        percent is { } v && !double.IsNaN(v) && !double.IsInfinity(v)
            ? Math.Clamp(v / 100.0, 0.0, 1.0)
            : 0.0;

    public static double UsageRatio(long used, long total) =>
        total > 0 ? Math.Clamp((double)used / total, 0.0, 1.0) : 0.0;

    public static double DiskUsedRatio(long? free, long? total) =>
        free is { } f && total is > 0
            ? Math.Clamp(1.0 - (double)f / total.Value, 0.0, 1.0)
            : 0.0;
}
