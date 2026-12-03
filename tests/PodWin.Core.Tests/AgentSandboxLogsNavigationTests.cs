using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class AgentSandboxLogsNavigationTests
{
    [Fact]
    public void ResolveContainerRequiresOneExactReadyInventoryMatch()
    {
        var containers = new ContainersViewModel(LocalizationTests.English);
        var target = new ContainerSummary("sandbox-container", "sandbox", "ubuntu", "running", "Up", "");
        var other = new ContainerSummary("other-container", "other", "ubuntu", "exited", "Exited", "");

        Assert.Null(AgentSandboxLogsNavigation.ResolveContainer(containers, target.Id));
        containers.Apply([target, other]);
        Assert.Same(target, AgentSandboxLogsNavigation.ResolveContainer(containers, target.Id));
        containers.Invalidate();
        Assert.Null(AgentSandboxLogsNavigation.ResolveContainer(containers, target.Id));
        Assert.Null(AgentSandboxLogsNavigation.ResolveContainer(containers, "SANDBOX-CONTAINER"));
        Assert.Null(AgentSandboxLogsNavigation.ResolveContainer(containers, ""));

        containers.Apply([target, target]);
        Assert.Null(AgentSandboxLogsNavigation.ResolveContainer(containers, target.Id));
    }

    [Fact]
    public async Task OpenSelectsTheExactContainerAndRestoresContainersFiltersAfterClose()
    {
        var containers = new ContainersViewModel(LocalizationTests.English);
        var target = new ContainerSummary("sandbox-container", "sandbox", "ubuntu", "running", "Up", "");
        var other = new ContainerSummary("other-container", "other", "ubuntu", "exited", "Exited", "");
        containers.Apply([target, other]);
        containers.SearchText = "other";
        containers.OnlyRunning = true;
        var opened = false;

        await AgentSandboxLogsNavigation.OpenAsync(containers, target, () =>
        {
            opened = true;
            Assert.Same(target, containers.SelectedContainer);
            Assert.Equal("", containers.SearchText);
            Assert.False(containers.OnlyRunning);
            return Task.CompletedTask;
        }, CancellationToken.None);

        Assert.True(opened);
        Assert.Equal("other", containers.SearchText);
        Assert.True(containers.OnlyRunning);
    }

    [Fact]
    public async Task OpenRestoresContainersFiltersWhenOpeningLogsFails()
    {
        var containers = new ContainersViewModel(LocalizationTests.English)
        {
            SearchText = "keep-this",
            OnlyRunning = true
        };
        var target = new ContainerSummary("sandbox-container", "sandbox", "ubuntu", "running", "Up", "");
        var failure = new IOException("synthetic logs failure");

        var thrown = await Assert.ThrowsAsync<IOException>(() =>
            AgentSandboxLogsNavigation.OpenAsync(
                containers, target, () => Task.FromException(failure), CancellationToken.None));

        Assert.Same(failure, thrown);
        Assert.Equal("keep-this", containers.SearchText);
        Assert.True(containers.OnlyRunning);
    }
}
