using System.Diagnostics;

namespace PodWin.Core.Tests;

/// <summary>Set-HostedAppearance.ps1 changes Windows settings, so it may only work on a GitHub-hosted runner.</summary>
public sealed class HostedAppearanceScriptTests
{
    [Theory]
    [InlineData(null, null)]
    [InlineData("true", null)]
    [InlineData("true", "self-hosted")]
    [InlineData(null, "github-hosted")]
    public async Task RefusesEverywhereExceptOnAGitHubHostedRunner(string? actions, string? environment)
    {
        foreach (var mode in new[] { "Light100", "Text200", "HighContrast", "HighContrastText200" })
        {
            var (exitCode, output) = await RunAsync(mode, actions, environment);

            Assert.True(exitCode == 1, $"{mode} did not refuse: exit {exitCode}, {output}");
            Assert.Contains("runs only on a GitHub-hosted runner", output, StringComparison.Ordinal);
            Assert.DoesNotContain("CHANGE", output, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task EachModeChangesOnlyWhatItsNameSays()
    {
        const string text = "CHANGE Set-ItemProperty";
        const string contrast = "CHANGE Add-Type";

        var light = await RunAsync("Light100", "true", "github-hosted");
        Assert.Equal(0, light.ExitCode);
        Assert.DoesNotContain("CHANGE", light.Output, StringComparison.Ordinal);

        var large = await RunAsync("Text200", "true", "github-hosted");
        Assert.Equal(0, large.ExitCode);
        Assert.Contains(text + " TextScaleFactor 200", large.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(contrast, large.Output, StringComparison.Ordinal);

        var highContrast = await RunAsync("HighContrast", "true", "github-hosted");
        Assert.Contains(contrast, highContrast.Output, StringComparison.Ordinal);
        Assert.DoesNotContain(text, highContrast.Output, StringComparison.Ordinal);

        var both = await RunAsync("HighContrastText200", "true", "github-hosted");
        Assert.Contains(text + " TextScaleFactor 200", both.Output, StringComparison.Ordinal);
        Assert.Contains(contrast, both.Output, StringComparison.Ordinal);
    }

    // Every command of the script that can change something is replaced by one that only reports the call. The native
    // class then doesn't exist, so High Contrast can't be turned on even if the guard were broken. A command that isn't
    // in this list ends the test before the script runs, so a later change of the script can't reach a developer's PC.
    private static async Task<(int ExitCode, string Output)> RunAsync(string mode, string? actions, string? environment)
    {
        var script = Path.Combine(SourceTree.Root(), "tools", "Set-HostedAppearance.ps1").Replace("'", "''", StringComparison.Ordinal);
        var command =
            $"$ast = [System.Management.Automation.Language.Parser]::ParseFile('{script}', [ref]$null, [ref]$null); " +
            "$other = @($ast.FindAll({ $args[0] -is [System.Management.Automation.Language.CommandAst] }, $true) | " +
            "ForEach-Object { $_.GetCommandName() } | Where-Object { $_ -notin 'Set-StrictMode', 'Out-Null', " +
            "'Write-Output', 'ForEach-Object', 'Start-Sleep', 'New-Item', " +
            "'Test-Path', 'Set-ItemProperty', 'Add-Type', 'Start-Process', 'Get-Process', 'Stop-Process' }); " +
            "if ($other.Count -gt 0) { Write-Output \"UNKNOWN COMMAND $other\"; exit 97 }; " +
            "function New-Item { Write-Output 'CHANGE New-Item' }; " +
            "function Test-Path { $true }; " +
            "function Set-ItemProperty($LiteralPath, $Name, $Type, $Value) { Write-Output \"CHANGE Set-ItemProperty $Name $Value\" }; " +
            "function Add-Type { Write-Output 'CHANGE Add-Type' }; " +
            "function Start-Process { Write-Output 'CHANGE Start-Process' }; " +
            "function Get-Process { Write-Output 'CHANGE Get-Process' }; " +
            "function Stop-Process { Write-Output 'CHANGE Stop-Process' }; " +
            $"try {{ & '{script}' -Mode {mode} }} catch {{ Write-Output $_.Exception.Message; exit 1 }}";
        var start = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", command })
            start.ArgumentList.Add(argument);
        start.Environment.Remove("GITHUB_ACTIONS");
        start.Environment.Remove("RUNNER_ENVIRONMENT");
        if (actions is not null) start.Environment["GITHUB_ACTIONS"] = actions;
        if (environment is not null) start.Environment["RUNNER_ENVIRONMENT"] = environment;

        using var process = Process.Start(start) ?? throw new InvalidOperationException("powershell.exe did not start.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }

        return (process.ExitCode, await output + await error);
    }
}