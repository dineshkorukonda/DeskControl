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

    [Fact]
    public void FailedMeetingInputRestoresEveryPreviousOutputRole()
    {
        var policy = new MeetingPolicy();
        Assert.Throws<InvalidOperationException>(() => Switching.ApplyPair(policy, "out-ear", "in-ear"));
        foreach (var role in Enum.GetValues<Role>())
        {
            Assert.Equal("out-" + role, policy.Current(false,role));
            Assert.Equal("in-" + role, policy.Current(true,role));
        }
    }

    private sealed class MeetingPolicy : IPolicy
    {
        private readonly Dictionary<(bool,Role),string> values = new();
        public string Current(bool input, Role role) => values.GetValueOrDefault((input,role),(input ? "in-" : "out-") + role);
        public void Set(string id,Role role)
        {
            if (id == "in-ear" && role == Role.Communications) throw new InvalidOperationException();
            values[(id.StartsWith("in-"),role)] = id;
        }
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
