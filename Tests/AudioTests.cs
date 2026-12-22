using DeskControl;
using NAudio.CoreAudioApi;

public class AudioTests
{
    [Fact]
    public void SwitchAllRolesAndVerify()
    {
        var policy = new FakePolicy();
        Switching.Apply(policy, "next", false);
        Assert.All(Enum.GetValues<Role>(), role => Assert.Equal("next", policy.Current(false, role)));
    }

    [Fact]
    public void RestoreEarlierRolesOnError()
    {
        var policy = new FakePolicy { Fail = Role.Communications };
        Assert.Throws<InvalidOperationException>(() => Switching.Apply(policy, "next", true));
        Assert.All(Enum.GetValues<Role>(), role => Assert.Equal(role.ToString(), policy.Current(true, role)));
    }

    [Fact]
    public void DisconnectedCannotBeSelected()
    {
        Assert.False(new Endpoint("abc","Echo",false,"Unplugged",false,0,false).Available);
    }

    private sealed class FakePolicy : IPolicy
    {
        public Role? Fail;
        private readonly Dictionary<Role,string> values = new();
        public string Current(bool input, Role role) => values.GetValueOrDefault(role,role.ToString());
        public void Set(string id, Role role)
        {
            if (role == Fail) throw new InvalidOperationException();
            values[role] = id;
        }
    }
}
