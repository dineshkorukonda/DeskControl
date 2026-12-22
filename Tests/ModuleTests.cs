using DeskControl;
using DeskControl.UI;
using System.IO;
using System.Windows;
using System.Windows.Threading;

public sealed class ModuleTests
{
    [Fact]
    public async Task SettingsOverviewAndRecoveryThroughModuleHost()
    {
        var result=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread=new Thread(()=>
        {
            string root=Directory.CreateTempSubdirectory("DeskControlTests-").FullName;
            try
            {
                var fake=new SpacesTests.FakeDesktop();
                var messages=new List<string>();
                using var modules=new Modules(root,messages.Add,()=>fake);
                modules.Start();
                Assert.Empty(modules.Monitors);
                Assert.False(modules.Options.NativeMouse);
                Assert.True(modules.Options.CoreEnabled);
                foreach(var action in modules.Options.Keys.Keys.ToArray()) modules.Options.Keys[action]="";
                modules.Options.Keys[SpaceInputs.Previous]="Ctrl+Alt+Shift+F23";
                modules.Options.Keys[SpaceInputs.Next]="Ctrl+Alt+Shift+F23";
                modules.Options.SpacesEnabled=true;
                modules.Save();
                Assert.Contains("conflict",modules.Status);
                Assert.Equal(2,modules.Monitors.Count);
                var desk=new PanelTests.FakeDesk{Modules=modules};
                var settings=new SettingsWindow(desk,()=>{},()=>{},messages.Add);
                settings.Measure(new Size(900,720));
                settings.Arrange(new Rect(settings.DesiredSize));
                settings.UpdateLayout();
                settings.NavWorkspaces.IsChecked=true;
                Assert.Equal(Visibility.Visible,settings.WorkspacesPanel.Visibility);
                Assert.True(settings.SpacesEnabledCheck.IsChecked);
                settings.NavMouseKeys.IsChecked=true;
                Assert.True(settings.KeysListStack.Children.Count>=17);
                settings.NavTaskbar.IsChecked=true;
                Assert.False(settings.BarAppearanceControlsPanel.IsEnabled);
                var overview=new WorkspaceOverviewWindow(modules,"Dark",messages.Add,"b");
                overview.Measure(new Size(1000,700));
                overview.Arrange(new Rect(overview.DesiredSize));
                overview.UpdateLayout();
                Assert.Equal("b",overview.FocusedDisplayId);
                var overlay=new SpaceOverlayWindow(true);
                Assert.False(overlay.ShowActivated);
                Assert.False(overlay.ShowInTaskbar);
                SpaceNotice? notice=null;
                modules.Switched+=n=>notice=n;
                Assert.True(modules.Options.Overlay,"Overlay turned off " + modules.Status);
                Assert.True(modules.Options.SpacesEnabled);
                modules.Step("a",1);
                Assert.True(notice!=null,modules.Status+" "+string.Join(" | ",messages));
                Assert.Equal("a",notice?.Display.Id);
                Assert.True(fake.Items[1].Minimized);
                fake.Cloaked=1;
                modules.RestoreAll();
                Assert.Contains("retry",modules.Status);
                fake.Cloaked=0;
                modules.RestoreAll();
                Assert.False(fake.Items[1].Minimized);
                Assert.False(modules.Options.SpacesEnabled);
                overlay.Close();
                overview.Close();
                settings.Close();
                result.SetResult();
            }
            catch(Exception e){result.SetException(e);}
            finally
            {
                Dispatcher.CurrentDispatcher.InvokeShutdown();
                File.Delete(Path.Combine(root,"workspaces.json"));
                Directory.Delete(root);
            }
        }) {IsBackground=true};
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await result.Task.WaitAsync(TimeSpan.FromSeconds(25));
    }
}
