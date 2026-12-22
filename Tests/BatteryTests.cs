using DeskControl;
public class BatteryTests
{
    [Fact]
    public void AlertOnlyOnceUntilRecovery()
    {
        var monitor = new BatteryAlerts();
        var mouse = new Peripheral("m","Mouse","Mouse","USB",true);
        Assert.False(monitor.Check(mouse,20));
        Assert.False(monitor.Check(mouse with { Battery=8, Connected=false },20));
        Assert.False(monitor.Check(mouse with { Battery=8, Charging=true },20));
        Assert.True(monitor.Check(mouse with { Battery=8 },20));
        Assert.False(monitor.Check(mouse with { Battery=8 },20));
        Assert.False(monitor.Check(mouse with { Battery=55 },20));
        Assert.True(monitor.Check(mouse with { Battery=20 },20));
        Assert.False(monitor.Check(mouse with { Battery=0 },0));
    }
}
