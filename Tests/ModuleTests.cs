using DeskControl;
using System.IO;
using System.Windows;
using System.Windows.Threading;

public sealed class ModuleTests
{
    [Fact]
    public void UpgradeKeepsOnlyCoreAndTaskbarSettings()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            File.WriteAllText(Path.Combine(folder.FullName, "workspaces.json"),
                """{"Options":{"CoreEnabled":true,"SpacesEnabled":true,"NativeMouse":true,"Bar":{"Enabled":true,"Effect":1}},"Assignments":{"unused":{}}}""");
            var style = new FakeStyle();
            using (var modules = new Modules(folder.FullName, Assert.Fail, style))
            {
                modules.Start();
                Assert.Equal(BarEffect.Transparent, style.Current);
                modules.Options.Bar.Opacity = 38;
                modules.Save();
            }
            Assert.True(style.Disposed);
            var data = File.ReadAllText(Path.Combine(folder.FullName, "modules.json"));
            Assert.DoesNotContain("Assignments", data);
            Assert.DoesNotContain("NativeMouse", data);
            Assert.DoesNotContain("SpacesEnabled", data);
            using var next = new Modules(folder.FullName, Assert.Fail, new FakeStyle());
            Assert.Equal(38, next.Options.Bar.Opacity);
            next.ResetStyle();
            using var reset = new Modules(folder.FullName, Assert.Fail, new FakeStyle());
            Assert.False(reset.Options.Bar.Enabled);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public void LateExplorerDoesNotLoseSavedStyleOrDisableCore()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var bar = new FakeStyle { Available = false };
            using var modules = new Modules(folder.FullName, Assert.Fail, bar);
            modules.Options.Bar = new() { Enabled = true, Effect = BarEffect.Transparent };
            bool core = false;
            modules.CoreChanged += enabled => core = enabled;
            modules.Start();
            Assert.True(core);
            Assert.False(modules.StyleReady);
            bar.Available = true;
            bar.Misses = 1;
            modules.CheckStyle();
            Assert.False(modules.StyleReady);
            modules.CheckStyle();
            Assert.True(modules.StyleReady);
            Assert.Equal(BarEffect.Transparent, bar.Current);
        }
        finally { folder.Delete(true); }
    }

    [Fact]
    public async Task SettingsStillExposeCoreAndTaskbarControls()
    {
        var result = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var folder = Directory.CreateTempSubdirectory();
            try
            {
                using var modules = new Modules(folder.FullName, Assert.Fail, new FakeStyle());
                modules.Start();
                var desk = new PanelTests.FakeDesk { Modules = modules };
                var settings = new DeskControl.UI.SettingsWindow(desk, () => { }, () => { }, Assert.Fail);
                settings.Measure(new Size(900, 720));
                settings.Arrange(new Rect(settings.DesiredSize));
                settings.UpdateLayout();
                Assert.Null(settings.FindName("NavWorkspaces"));
                Assert.Null(settings.FindName("NavMouseKeys"));
                settings.NavTaskbar.IsChecked = true;
                Assert.Equal(Visibility.Visible, settings.TaskbarPanel.Visibility);
                Assert.False(settings.BarAppearanceControlsPanel.IsEnabled);
                Assert.True(modules.Options.CoreEnabled);
                settings.Close();
                result.SetResult();
            }
            catch (Exception e) { result.SetException(e); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); folder.Delete(true); }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }

    private sealed class FakeStyle : IBarService
    {
        internal bool Available = true;
        internal int Misses;
        public bool WaitingForShell { get; private set; }
        internal bool Disposed;
        internal BarEffect Current;
        public bool Ready => Current != BarEffect.Default;
        public bool Starting => false;
        public IReadOnlyList<BarEffect> Supported => Available ? [BarEffect.Default, BarEffect.Transparent] : [BarEffect.Default];
        public string Status => "Test";
        public void Apply(BarOptions options)
        {
            WaitingForShell = !Available || Misses-- > 0;
            Current = WaitingForShell ? BarEffect.Default : options.Effect;
        }
        public void Reset() => Current = BarEffect.Default;
        public void Dispose() => Disposed = true;
    }
}
