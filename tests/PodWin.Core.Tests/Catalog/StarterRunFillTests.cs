using System.Text.RegularExpressions;
using PodWin.Core.Catalog;

namespace PodWin.Core.Tests.Catalog;

public sealed class StarterRunFillTests
{
    private static StarterImageItem Item(string id) =>
        ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Single(item => item.Id == id);

    private static IEnumerable<StarterImageItem> Services() =>
        ShippedSafeStartersCatalogTests.Shipped().Catalog!.Items.Where(item => item.LaunchKind == StarterLaunchKind.Service);

    private static HostPortSnapshot Ports(params int[] inUse) => new(inUse);

    private static StarterRunFill Fill(string id, HostPortSnapshot? ports = null, params string[] taken) =>
        StarterRunFillBuilder.Build(Item(id), ports ?? Ports(), taken);

    [Fact]
    public void TheValuesOfThePresetAreTheValuesOfTheForm()
    {
        var fill = Fill("nginx-alpine");

        Assert.Equal("nginx-web", fill.Values.Name);
        Assert.Empty(fill.Values.Arguments);
        Assert.Equal([new RunFormPort("8080", "80")], fill.Values.Ports.ToArray());
        Assert.Equal("", fill.Values.WorkingDirectory);
        Assert.Equal(OrdinaryRestartPolicy.No, fill.Values.Restart);
        Assert.Empty(fill.Values.Environment);
        Assert.Equal(80, fill.WebContainerPort);
        Assert.Equal("nginx-web", fill.SuggestedName);
    }

    [Fact]
    public void TheArgumentsOfThePresetCome()
    {
        Assert.Equal(["start-dev"], Fill("keycloak").Values.Arguments.ToArray());
    }

    [Fact]
    public void AMountOfThePresetStaysWithoutAWindowsPathAndIsOptionalAndReadOnly()
    {
        var mount = Assert.Single(Fill("nginx-alpine").Values.Mounts);

        Assert.Equal(new RunFormMount(
            OrdinaryRunMountKind.WindowsFolder, "", "/usr/share/nginx/html", ReadOnly: true, Optional: true, "Static site files"), mount);
    }

    // Found with WSLc 3.1.0 on a real PC: PostgreSQL with its data folder shared read-only ended at once, "Read-only file system".
    // Sources, published files and web pages stay protected from the container until the person allows it.
    [Fact]
    public void OnlyTheDataFolderOfAServiceThatKeepsItsDataThereStartsWritable()
    {
        var writable = Services()
            .Where(item => StarterRunFillBuilder.Build(item, Ports(), []).Values.Mounts.Any(mount => !mount.ReadOnly))
            .Select(item => item.Id).Order(StringComparer.Ordinal);

        Assert.Equal(
            ["azurite", "mariadb-11", "mongo-8", "mssql-server-2022", "mysql-8-4", "postgres-17", "prometheus", "rabbitmq-4",
                "redis-7", "valkey-8"],
            writable);
    }

    [Fact]
    public void NoStarterEverProposesAWindowsFolderOrAVolumeOrARestartPolicyOrAWorkingDirectory()
    {
        foreach (var item in Services())
        {
            var values = StarterRunFillBuilder.Build(item, Ports(), []).Values;

            Assert.All(values.Mounts, mount =>
            {
                Assert.Equal("", mount.Source);
                Assert.Equal(OrdinaryRunMountKind.WindowsFolder, mount.Kind);
                Assert.True(mount.Optional, item.Id);
            });
            Assert.Equal("", values.WorkingDirectory);
            Assert.Equal(OrdinaryRestartPolicy.No, values.Restart);
        }
    }

    [Fact]
    public void ASecretIsEmptyHiddenAndRequiredAndNothingMakesUpAPassword()
    {
        var variables = Fill("postgres-17").Values.Environment.ToDictionary(variable => variable.Name);

        var password = variables["POSTGRES_PASSWORD"];
        Assert.Null(password.Value);
        Assert.True(password.Hidden);
        Assert.True(password.Required);
        Assert.Null(password.License);
        Assert.False(password.LicenseAccepted);
        Assert.Equal("Superuser password for the postgres role.", password.Description);
        Assert.Equal("postgres", variables["POSTGRES_USER"].Value!.Reveal());
        Assert.False(variables["POSTGRES_USER"].Hidden);
        Assert.False(variables["POSTGRES_USER"].Required);
        Assert.Equal("appdb", variables["POSTGRES_DB"].Value!.Reveal());
    }

    [Fact]
    public void ALicenseIsNotAcceptedAndItsVariableHoldsNothingUntilThePersonAccepts()
    {
        var variables = Fill("mssql-server-2022").Values.Environment.ToDictionary(variable => variable.Name);

        var eula = variables["ACCEPT_EULA"];
        Assert.Null(eula.Value);
        Assert.False(eula.LicenseAccepted);
        // The license is what keeps the Run off, not a typed value.
        Assert.False(eula.Required);
        Assert.Equal("SQL Server 2022 (Linux)", eula.License!.Name);
        Assert.StartsWith("https://", eula.License.Url, StringComparison.Ordinal);
        Assert.Equal("Y", eula.License.AcceptedValue);
        Assert.True(variables["MSSQL_SA_PASSWORD"].Required);
        Assert.Null(variables["MSSQL_SA_PASSWORD"].Value);
        Assert.Equal("Developer", variables["MSSQL_PID"].Value!.Reveal());
    }

    [Fact]
    public void ARequiredValueWithADefaultComesWithItsDefaultAndStaysRequired()
    {
        var variables = Fill("mongo-8").Values.Environment.ToDictionary(variable => variable.Name);

        Assert.Equal("admin", variables["MONGO_INITDB_ROOT_USERNAME"].Value!.Reveal());
        Assert.True(variables["MONGO_INITDB_ROOT_USERNAME"].Required);
        Assert.Null(variables["MONGO_INITDB_ROOT_PASSWORD"].Value);
    }

    [Fact]
    public void AFreePortIsKeptAndSaysNothingMoved()
    {
        var fill = Fill("nginx-alpine", Ports(8081, 9000));

        var port = Assert.Single(fill.Ports);
        Assert.Equal((80, 8080, 8080), (port.ContainerPort, port.SuggestedHostPort, port.HostPort));
        Assert.Equal(HostPortChoiceKind.AsRequested, port.Kind);
        Assert.False(port.IsMoved);
    }

    [Fact]
    public void APortInUseMovesToTheNextFreeOneAndKeepsWhatItFoundOut()
    {
        var fill = Fill("nginx-alpine", Ports(8080, 8081));

        var port = Assert.Single(fill.Ports);
        Assert.Equal(8082, port.HostPort);
        Assert.Equal(HostPortChoiceKind.Moved, port.Kind);
        Assert.Equal(HostPortState.InUse, port.SuggestedState);
        Assert.True(port.IsMoved);
        Assert.Equal([new RunFormPort("8082", "80")], fill.Values.Ports.ToArray());
    }

    [Fact]
    public void APortThatWindowsReservesMovesToo()
    {
        var snapshot = new HostPortSnapshot([], port => port == 8080 ? HostPortState.Reserved : HostPortState.Free);

        var port = Assert.Single(Fill("nginx-alpine", snapshot).Ports);

        Assert.Equal((8081, HostPortChoiceKind.Moved, HostPortState.Reserved), (port.HostPort, port.Kind, port.SuggestedState));
    }

    [Fact]
    public void TheSearchEndsTwentyPortsAboveTheSuggestionAndTheSuggestionStays()
    {
        var upToTwentyAbove = Ports([.. Enumerable.Range(8080, 21)]);
        var fill = Fill("nginx-alpine", upToTwentyAbove);

        var port = Assert.Single(fill.Ports);
        Assert.Equal(8080, port.HostPort);
        Assert.Equal(HostPortChoiceKind.NoneFree, port.Kind);
        Assert.False(port.IsMoved);
        Assert.Equal([new RunFormPort("8080", "80")], fill.Values.Ports.ToArray());
    }

    [Fact]
    public void ThePortTwentyAboveIsStillTried()
    {
        var port = Assert.Single(Fill("nginx-alpine", Ports([.. Enumerable.Range(8080, 20)])).Ports);

        Assert.Equal(8100, port.HostPort);
        Assert.Equal(HostPortChoiceKind.Moved, port.Kind);
    }

    [Fact]
    public void APortListThatWindowsCouldNotGiveLeavesEveryPortAsSuggestedAndSaysSo()
    {
        var fill = Fill("azurite", HostPortSnapshot.Unknown);

        Assert.Equal([10000, 10001, 10002], fill.Ports.Select(port => port.HostPort));
        Assert.All(fill.Ports, port => Assert.Equal(HostPortChoiceKind.Unknown, port.Kind));
        Assert.All(fill.Ports, port => Assert.False(port.IsMoved));
    }

    [Fact]
    public void APortThatMovesNeverTakesTheSuggestionOfAnotherPortOfTheSameStarter()
    {
        // Blob is taken. Queue and Table are free and have their own port, so Blob goes past them.
        var fill = Fill("azurite", Ports(10000));

        Assert.Equal([10003, 10001, 10002], fill.Ports.Select(port => port.HostPort));
        Assert.Equal([true, false, false], fill.Ports.Select(port => port.IsMoved));
        Assert.Equal(HostPortState.InUse, fill.Ports[0].SuggestedState);
        Assert.Equal(3, fill.Ports.Select(port => port.HostPort).Distinct().Count());
    }

    [Fact]
    public void TwoPortsThatBothMoveTakeTwoDifferentPorts()
    {
        var fill = Fill("rabbitmq-4", Ports(15672, 5672, 5673));

        Assert.Equal([15673, 5674], fill.Ports.Select(port => port.HostPort));
        Assert.Equal([HostPortState.InUse, HostPortState.InUse], fill.Ports.Select(port => port.SuggestedState));
    }

    [Fact]
    public void ThePortsKeepTheOrderOfThePresetSoTheWebPortComesFirstWhereThePresetHasOne()
    {
        Assert.Equal([15672, 5672], Fill("rabbitmq-4").Values.Ports.Select(port => int.Parse(port.ContainerPort, System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(15672, Fill("rabbitmq-4").WebContainerPort);
        Assert.Equal(18888, Fill("aspire-dashboard").WebContainerPort);
        Assert.Null(Fill("postgres-17").WebContainerPort);
        Assert.Null(Fill("redis-7").WebContainerPort);
        Assert.Null(Fill("azurite").WebContainerPort);
    }

    [Fact]
    public void AFreeNameIsTheNameOfThePreset()
    {
        Assert.Equal("nginx-web", Fill("nginx-alpine", null, "other", "nginx-web2", "xnginx-web").Values.Name);
    }

    [Fact]
    public void ANameThatIsTakenGetsTheFirstNumberFromTwoThatIsFree()
    {
        Assert.Equal("nginx-web-2", Fill("nginx-alpine", null, "nginx-web").Values.Name);
        Assert.Equal("nginx-web-3", Fill("nginx-alpine", null, "nginx-web", "nginx-web-2").Values.Name);
        Assert.Equal("nginx-web-2", Fill("nginx-alpine", null, "nginx-web", "nginx-web-3").Values.Name);
    }

    [Fact]
    public void ANameThatTheListShowsWithASlashIsTakenToo()
    {
        Assert.Equal("nginx-web-2", Fill("nginx-alpine", null, "/nginx-web").Values.Name);
    }

    [Fact]
    public void ANameIsCaseSensitiveLikeTheNamesOfTheRuntime()
    {
        Assert.Equal("nginx-web", Fill("nginx-alpine", null, "NGINX-WEB").Values.Name);
    }

    [Fact]
    public void ANumberNeverMakesTheNameLongerThanTheCatalogAllows()
    {
        var name = new string('a', StarterRunFillBuilder.MaximumNameLength);

        var free = StarterRunFillBuilder.FreeName(name, [name]);

        Assert.Equal(StarterRunFillBuilder.MaximumNameLength, free.Length);
        Assert.Equal(new string('a', StarterRunFillBuilder.MaximumNameLength - 2) + "-2", free);
        Assert.Matches(new Regex(@"\A[a-z0-9][a-z0-9-]{0,62}\z"), free);
    }

    [Fact]
    public void WhenEveryNumberIsTakenTheNameStaysAndThePersonChangesIt()
    {
        var taken = Enumerable.Range(2, StarterRunFillBuilder.HighestNameNumber - 1).Select(number => $"web-{number}").Prepend("web").ToArray();

        Assert.Equal("web", StarterRunFillBuilder.FreeName("web", taken));
        // One number less taken, and that number is the answer.
        Assert.Equal("web-999", StarterRunFillBuilder.FreeName("web", taken.Where(name => name != "web-999")));
    }

    [Fact]
    public void EveryServiceStarterOfTheCatalogFillsValuesThatAFormCanShow()
    {
        var services = Services().ToArray();
        Assert.Equal(16, services.Length);

        foreach (var item in services)
        {
            var fill = StarterRunFillBuilder.Build(item, Ports(), []);
            var values = fill.Values;

            Assert.Matches(new Regex(@"\A[a-z0-9][a-z0-9-]{0,62}\z"), values.Name);
            Assert.Equal(item.RunPreset.Ports.Length, values.Ports.Length);
            Assert.InRange(values.Ports.Length, 1, OrdinaryContainerRunPlan.MaximumPorts);
            Assert.All(fill.Ports, port => Assert.InRange(port.HostPort, 1024, 65535));
            Assert.Equal(fill.Ports.Length, fill.Ports.Select(port => port.HostPort).Distinct().Count());
            Assert.True(values.Environment.Length <= OrdinaryContainerRunPlan.MaximumEnvironmentValues, item.Id);
            Assert.True(values.Mounts.Length <= OrdinaryContainerRunPlan.MaximumMounts, item.Id);
            Assert.All(values.Arguments, argument => Assert.DoesNotContain('\n', argument));
            Assert.Equal(item.RunPreset.Environment.Length, values.Environment.Select(variable => variable.Name).Distinct().Count());
            // No secret has a value, and no license is accepted, whatever the starter is.
            Assert.All(values.Environment, variable =>
            {
                var preset = item.RunPreset.Environment.Single(candidate => candidate.Name == variable.Name);
                Assert.Equal(preset.IsSecret, variable.Hidden);
                Assert.False(variable.LicenseAccepted, item.Id);
                if (preset.IsSecret || preset.LicenseUrl is not null)
                    Assert.Null(variable.Value);
                if (preset.LicenseUrl is not null)
                    Assert.False(variable.Required);
            });
        }
    }

    [Fact]
    public void ABuilderNeverReadsAnythingButWhatItIsGiven()
    {
        var variables = Fill("mssql-server-2022").Values.Environment;

        // Building twice gives the same values: nothing in a fill is random or remembered between two calls.
        Assert.Equal(
            variables.Select(variable => (variable.Name, Value: variable.Value?.Reveal(), variable.Hidden, variable.Required)),
            Fill("mssql-server-2022").Values.Environment.Select(variable => (variable.Name, Value: variable.Value?.Reveal(), variable.Hidden, variable.Required)));
        Assert.Throws<ArgumentNullException>(() => StarterRunFillBuilder.Build(null!, Ports(), []));
        Assert.Throws<ArgumentNullException>(() => StarterRunFillBuilder.Build(Item("redis-7"), null!, []));
        Assert.Throws<ArgumentNullException>(() => StarterRunFillBuilder.Build(Item("redis-7"), Ports(), null!));
    }

    [Fact]
    public void AnImmutableArrayOfValuesIsNeverTheDefaultArray()
    {
        var values = Fill("memcached-alpine").Values;

        Assert.False(values.Arguments.IsDefault);
        Assert.False(values.Ports.IsDefault);
        Assert.False(values.Environment.IsDefault);
        Assert.False(values.Mounts.IsDefault);
        Assert.Empty(values.Mounts);
    }
}
