using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AgentMcpTextStateTests
{
    [Fact]
    public void FailureOutranksEnabled()
    {
        Assert.Equal(AgentMcpState.Unavailable, AgentMcpText.State(true, "E_PIPE"));
        Assert.Equal(AgentMcpState.Serving, AgentMcpText.State(true, null));
        Assert.Equal(AgentMcpState.Disabled, AgentMcpText.State(false, null));
        Assert.Equal(AgentMcpState.Unavailable, AgentMcpText.State(false, "E_PIPE"));
    }
}
