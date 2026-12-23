using System.Globalization;
using DeskControl;
using DeskControl.UI;

public class SystemMonitorTests
{
    [Fact]
    public void GroupsProcessesAndIgnoresMissingBaselines()
    {
        var before = new Dictionary<ProcessKey, ProcessReading>
        {
            [new(1, 1)] = new("browser", 100, 10),
            [new(2, 1)] = new("browser", 100, 10),
            [new(3, 1)] = new("reused", 900, 10)
        };
        var after = new Dictionary<ProcessKey, ProcessReading>
        {
            [new(1, 1)] = new("browser", 200, 20),
            [new(2, 1)] = new("Browser", 250, 30),
            [new(3, 2)] = new("reused", 5000, 40),
            [new(4, 1)] = new("Memory Compression", 0, 999)
        };

        var apps = SystemSampler.GroupApps(before, after, 1000);

        Assert.DoesNotContain(apps, a => a.Name == "Memory Compression");
        var browser = Assert.Single(apps, a => a.Name == "browser");
        Assert.Equal(25, browser.Cpu);
        Assert.Equal(50, browser.MemoryBytes);
        Assert.Equal(0, Assert.Single(apps, a => a.Name == "reused").Cpu);
        Assert.All(SystemSampler.GroupApps(before, after, 0), a => Assert.Equal(0, a.Cpu));
    }

    [Fact]
    public void ReadsPlausibleLiveValues()
    {
        var sampler = new SystemSampler();
        var first = sampler.Sample(3);
        Assert.Null(first.Cpu);
        Assert.Null(first.DownloadBytesPerSecond);
        Assert.Empty(first.TopCpu);

        Thread.Sleep(300);
        var second = sampler.Sample(3);
        Assert.InRange(second.Cpu!.Value, 0, 100);
        Assert.InRange(second.MemoryUsed, 1, second.MemoryTotal);
        Assert.InRange(second.DiskFree!.Value, 0, second.DiskTotal!.Value);
        Assert.Equal(3, second.TopMemory.Count);
        Assert.All(second.TopMemory, a =>
        {
            Assert.NotEmpty(a.Name);
            Assert.InRange(a.MemoryBytes, 1, second.MemoryTotal);
        });
    }

    [Fact]
    public async Task StopsReportingAfterCancellation()
    {
        using var cancellation = new CancellationTokenSource();
        int reports = 0;
        await new SystemMonitor().RunAsync(_ =>
        {
            if (++reports == 2) cancellation.Cancel();
        }, cancellation.Token).WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(2, reports);
    }

    [Fact]
    public void FormatsSystemMetricsAndHandlesNulls()
    {
        var enUs = CultureInfo.GetCultureInfo("en-US");
        var deDe = CultureInfo.GetCultureInfo("de-DE");
        const long GiB = 1024L * 1024 * 1024;
        const double MiB = 1024.0 * 1024.0;

        Assert.Equal("CPU \u2014   RAM \u2014", SystemFormat.FormatSummary(null, enUs));

        var partial = new SystemSnapshot(
            null, (long)(9.8 * GiB), 16 * GiB, "C:", null, null, null, null, null, false,
            TimeSpan.FromMinutes(25), [], []);
        Assert.Equal("CPU \u2014   RAM 61%", SystemFormat.FormatSummary(partial, enUs));
        Assert.Equal("\u2014", SystemFormat.FormatPercent(null, enUs));
        Assert.Equal("\u2014", SystemFormat.FormatPercent(double.NaN, enUs));
        Assert.Equal("\u2014", SystemFormat.FormatDiskFree(null, enUs));
        Assert.Equal("\u2014", SystemFormat.FormatRate(null, enUs));
        Assert.Null(SystemFormat.FormatBattery(null, false, enUs));
        Assert.Equal("25m", SystemFormat.FormatUptime(TimeSpan.FromMinutes(25), enUs));
        Assert.Equal("0m", SystemFormat.FormatUptime(TimeSpan.FromSeconds(-5), enUs));

        var full = new SystemSnapshot(
            23.4, (long)(9.8 * GiB), 16 * GiB, "C:", 142 * GiB, 500 * GiB,
            2.1 * MiB, 0.3 * MiB, 84, true, TimeSpan.FromDays(3) + TimeSpan.FromHours(4), [], []);
        Assert.Equal("CPU 23%   RAM 61%", SystemFormat.FormatSummary(full, enUs));
        Assert.Equal("23%", SystemFormat.FormatPercent(full.Cpu, enUs));
        Assert.Equal("9.8 / 16 GB", SystemFormat.FormatMemory(full.MemoryUsed, full.MemoryTotal, enUs));
        Assert.Equal("9,8 / 16 GB", SystemFormat.FormatMemory(full.MemoryUsed, full.MemoryTotal, deDe));
        Assert.Equal("\u2014", SystemFormat.FormatMemory(0, 0, enUs));
        Assert.Equal("Disk C:", SystemFormat.FormatDiskLabel(full.DriveName));
        Assert.Equal("Disk", SystemFormat.FormatDiskLabel(""));
        Assert.Equal("142 GB free", SystemFormat.FormatDiskFree(full.DiskFree, enUs));
        Assert.Equal("8.4 GB free", SystemFormat.FormatDiskFree((long)(8.4 * GiB), enUs));
        Assert.Equal("2.1 MB/s", SystemFormat.FormatRate(full.DownloadBytesPerSecond, enUs));
        Assert.Equal("0.3 MB/s", SystemFormat.FormatRate(full.UploadBytesPerSecond, enUs));
        Assert.Equal("42 KB/s", SystemFormat.FormatRate(42 * 1024, enUs));
        Assert.Equal("0 KB/s", SystemFormat.FormatRate(-100, enUs));
        Assert.Equal("84%, charging", SystemFormat.FormatBattery(84, true, enUs));
        Assert.Equal("84%", SystemFormat.FormatBattery(84, false, enUs));
        Assert.Equal("3d 4h", SystemFormat.FormatUptime(full.Uptime, enUs));
        Assert.Equal("4h 12m", SystemFormat.FormatUptime(TimeSpan.FromHours(4) + TimeSpan.FromMinutes(12), enUs));

        Assert.Equal("0.4%", SystemFormat.FormatAppCpu(0.4, enUs));
        Assert.Equal("23.4%", SystemFormat.FormatAppCpu(23.4, enUs));
        Assert.Equal("412 MB", SystemFormat.FormatAppMemory(412L * 1024 * 1024, enUs));
        Assert.Equal("1.5 GB", SystemFormat.FormatAppMemory((long)(1.5 * GiB), enUs));

        Assert.Equal(0.0, SystemFormat.PercentRatio(null));
        Assert.Equal(1.0, SystemFormat.PercentRatio(150));
        Assert.Equal(0.5, SystemFormat.UsageRatio(8, 16));
        Assert.Equal(0.0, SystemFormat.UsageRatio(8, 0));
        Assert.Equal(0.75, SystemFormat.DiskUsedRatio(25, 100), 6);
        Assert.Equal(0.0, SystemFormat.DiskUsedRatio(null, 100));
    }
}
