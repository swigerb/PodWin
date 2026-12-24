using System.Diagnostics;

namespace PodWin.Core.Tests.Shells;

// At 200 percent text the review of Open shell scrolls. Once the path box has the focus, the first choice, /bin/sh, lies above the part
// of the review that shows: UI Automation finds it by its name and says that it is offscreen. A wait for a choice that is visible
// never ended there. A person scrolls to the choice and then chooses it, and so does the journey, with the stand-in that finds a
// choice out of view and brings it in when it is asked to.
public sealed class ContainerShellChoiceHarnessTests
{
    [Fact]
    public async Task ChoosingAShellScrollsToAChoiceThatIsOutOfViewBeforeItChoosesAndFailsWhereThereIsNoChoice()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            Add-Type -AssemblyName UIAutomationClient
            Add-Type -AssemblyName UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $definition = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ceq 'Select-ContainerShellChoice'
            }, $true))
            if ($definition.Count -ne 1) { throw "Expected one Select-ContainerShellChoice definition; found $($definition.Count)." }
            . ([scriptblock]::Create($definition[0].Extent.Text))

            $script:log = [Collections.Generic.List[string]]::new()
            $script:present = $true
            $script:inView = $false
            # The choice is found by its name, and it is offscreen until the viewer of the review has scrolled to it.
            function By-Name([string] $Name) {
                if (-not $script:present -or $Name -cne '/bin/sh (default)') { return }
                $element = [pscustomobject]@{ Current = [pscustomobject]@{} }
                $element.Current | Add-Member ScriptProperty IsOffscreen { -not $script:inView }
                $element | Add-Member ScriptMethod GetCurrentPattern {
                    param($Pattern)
                    [pscustomobject]@{} | Add-Member ScriptMethod Select {
                        $script:log.Add("select:inView=$($script:inView)")
                    } -PassThru
                }
                $element
            }
            function Visible-Name([string] $Name) {
                $element = By-Name $Name
                if ($element -and -not $element.Current.IsOffscreen) { $element }
            }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                for ($look = 0; $look -lt 2; $look++) {
                    $value = & $Condition
                    if ($value) { return $value }
                }
                throw "Timed out: $Description"
            }
            function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
                $element = & $Find
                if (-not $element) { throw "Timed out: $Description" }
                $script:log.Add("scroll:$Description;preserveFocus=$($PreserveFocus.IsPresent)")
                $script:inView = $true
                $element
            }

            Select-ContainerShellChoice '/bin/sh (default)'
            $expected = "scroll:the shell choice '/bin/sh (default)';preserveFocus=True,select:inView=True"
            if (($script:log -join ',') -cne $expected) { throw "The journey did '$($script:log -join ',')', not '$expected'." }

            $script:log.Clear()
            $script:present = $false
            try { Select-ContainerShellChoice '/bin/sh (default)' }
            catch { 'ok'; return }
            throw 'The journey chose a shell that the review does not offer.'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    private static async Task<PowerShellResult> RunPowerShellAsync(string script)
    {
        var powershell = Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe");
        Assert.True(File.Exists(powershell), $"PowerShell was not found at {powershell}.");
        var start = new ProcessStartInfo(powershell)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedSourcePath();
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        await process.WaitForExitAsync(cancellation.Token);
        return new(process.ExitCode, await output, await error);
    }

    private sealed record PowerShellResult(int ExitCode, string Output, string Error)
    {
        public string Failure => $"PowerShell failed:\n{Error}\n{Output}";
    }
}
