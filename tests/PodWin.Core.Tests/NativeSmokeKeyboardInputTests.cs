using System.Diagnostics;

namespace PodWin.Core.Tests;

// The keys of a journey go through PodWinSmoke.Keyboard, a type that Initialize-KeyboardInput compiles. A journey that reads a
// consent with the keyboard stopped with "Unable to find type [PodWinSmoke.Keyboard]" where nothing had loaded it, because only
// some scenarios did. These tests do not send a key: the type that sends it is replaced by one that writes down what it was
// asked to send.
public sealed class NativeSmokeKeyboardInputTests
{
    // Every place of the harness that names the type has to load it first, so that no journey can reach a key without it, whatever
    // scenario it started from. A function that sends a key loads it itself, or asks Assert-ForegroundWindow to, as Send-Chord does,
    // and Assert-ForegroundWindow loads it before it asks which window has the keys.
    [Fact]
    public async Task EveryPlaceThatUsesTheKeyboardTypeLoadsItFirst()
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            $uses = @($ast.FindAll({
                param($node)
                $node -is [Management.Automation.Language.TypeExpressionAst] -and
                    $node.TypeName.FullName -ceq 'PodWinSmoke.Keyboard'
            }, $true))
            if ($uses.Count -lt 10) { throw "The check found $($uses.Count) uses of the type, far fewer than the harness has." }

            $problems = [Collections.Generic.List[string]]::new()
            $seen = [Collections.Generic.HashSet[string]]::new()
            foreach ($use in $uses) {
                $function = $null
                $scope = $null
                for ($parent = $use.Parent; $parent; $parent = $parent.Parent) {
                    if ($parent -is [Management.Automation.Language.FunctionDefinitionAst]) {
                        $function = $parent
                        $scope = $parent.Body
                        break
                    }
                    # Outside a function the scope is the statement of the script that holds the use.
                    if ($parent.Parent -is [Management.Automation.Language.NamedBlockAst]) { $scope = $parent }
                }
                if (-not $scope) { $scope = $ast }
                $name = if ($function) { $function.Name } else { "the script (line $($use.Extent.StartLineNumber))" }
                [void] $seen.Add($name)
                $loaders = if ($function -and $function.Name -ceq 'Assert-ForegroundWindow') {
                    @('Initialize-KeyboardInput')
                } else {
                    @('Initialize-KeyboardInput', 'Assert-ForegroundWindow')
                }
                $loaded = @($scope.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.CommandAst] -and
                        $loaders -contains $node.GetCommandName() -and
                        $node.Extent.StartOffset -lt $use.Extent.StartOffset
                }, $true))
                if (-not $loaded) { $problems.Add("$name (line $($use.Extent.StartLineNumber))") }
            }
            foreach ($required in 'Assert-ForegroundWindow', 'Send-Chord', 'Send-Text', 'Send-HeldKey', 'Get-AccessKeyTipWindows') {
                if (-not $seen.Contains($required)) { throw "The check never saw $required use the type." }
            }
            if ($problems.Count) {
                throw "These places use [PodWinSmoke.Keyboard] before anything loads it: $($problems -join '; ')."
            }
            'ok'
            """);

        Assert.True(result.ExitCode == 0, result.Failure);
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    // The way in of a journey, in a session that has not loaded the type, as a journey that did not start from a scenario with a
    // loader meets it: the real functions of the harness run against a stand-in type that is loaded by Initialize-KeyboardInput
    // alone, and each has to send what it was asked to, through it.
    [Theory]
    [InlineData("Read-ConsentTextWithKeyboard", "9:0:0,9:0:2,36:0:0,36:0:2,35:0:0,35:0:2")]
    [InlineData("Send-Chord", "13:0:0,13:0:2")]
    [InlineData("Send-Text", "0:97:4,0:97:6")]
    [InlineData("Send-HeldKey", "40:0:0,40:0:0,40:0:0,40:0:2")]
    [InlineData("Get-AccessKeyTipWindows", "")]
    public async Task AJourneyThatStartsWithoutTheKeyboardTypeFindsItLoadedByItsFirstKey(string entry, string expected)
    {
        var result = await RunPowerShellAsync("""
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref] $tokens, [ref] $errors)
            if ($errors.Count) { throw ($errors | Out-String) }
            foreach ($functionName in @(
                    'Assert-ForegroundWindow', 'Send-Chord', 'Send-Text', 'Send-HeldKey',
                    'Read-ConsentTextWithKeyboard', 'Get-AccessKeyTipWindows')) {
                $definition = @($ast.FindAll({
                    param($node)
                    $node -is [Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $functionName
                }, $true))
                if ($definition.Count -ne 1) {
                    throw "Expected one $functionName definition; found $($definition.Count)."
                }
                . ([scriptblock]::Create($definition[0].Extent.Text))
            }

            if ('PodWinSmoke.Keyboard' -as [type]) { throw 'The type was loaded before the journey started.' }
            $script:loads = 0
            $script:process = [pscustomobject]@{ MainWindowHandle = [IntPtr] 4242; Id = 4 }
            # The loader of the harness compiles the real type, whose Send injects keys into the foreground window. This one
            # is what stands in for it, and it is loaded the same way: by the first call that needs it.
            function Initialize-KeyboardInput {
                if ('PodWinSmoke.Keyboard' -as [type]) { return }
                $script:loads++
                Add-Type -TypeDefinition (@(
                    'namespace PodWinSmoke {',
                    '    public static class Keyboard {',
                    '        public static readonly System.Collections.Generic.List<string> Sent = new System.Collections.Generic.List<string>();',
                    '        public static System.IntPtr GetForegroundWindow() { return new System.IntPtr(4242); }',
                    '        public static bool RequestForeground(System.IntPtr handle) { return true; }',
                    '        public static uint Send(ushort vk, ushort scan, uint flags) { Sent.Add(vk + ":" + scan + ":" + flags); return 1; }',
                    '        public static System.IntPtr[] VisibleTopLevelWindows(uint processId, System.IntPtr mainWindow) { return new System.IntPtr[0]; }',
                    '    }',
                    '}') -join "`n")
            }
            function Start-Sleep { }
            function Wait-ForUi([scriptblock] $Condition, [string] $Description) {
                $value = & $Condition
                if ($value) { return $value }
                throw "Timed out: $Description"
            }
            function By-Id([string] $Id) {
                [pscustomobject]@{ Current = [pscustomobject]@{ HasKeyboardFocus = $true } }
            }
            function Assert-FocusedId([string] $Id, [string] $Description) { }
            # The scroll is where the last Home or End key left it.
            function Get-ConsentScroll {
                $last = @([PodWinSmoke.Keyboard]::Sent | Where-Object { $_ -match '^(35|36):0:0$' }) | Select-Object -Last 1
                $percent = if ($last -like '35:*') { 100 } else { 0 }
                [pscustomobject]@{ Pattern = [pscustomobject]@{ Current = [pscustomobject]@{ VerticalScrollPercent = $percent } } }
            }

            switch ($env:PODWIN_KEYBOARD_ENTRY) {
                'Read-ConsentTextWithKeyboard' { Read-ConsentTextWithKeyboard 'Probe consent' }
                'Send-Chord' { Send-Chord ([uint16[]] @()) ([uint16] 0x0D) }
                'Send-Text' { Send-Text 'a' }
                'Send-HeldKey' { Send-HeldKey ([uint16] 0x28) 2 }
                'Get-AccessKeyTipWindows' { $null = @(Get-AccessKeyTipWindows) }
                default { throw "Unknown entry '$($env:PODWIN_KEYBOARD_ENTRY)'." }
            }
            if ($script:loads -ne 1) { throw "The type was loaded $($script:loads) times, expected once." }
            $sent = [PodWinSmoke.Keyboard]::Sent -join ','
            $expected = [string] $env:PODWIN_KEYBOARD_EXPECTED
            if ($sent -cne $expected) { throw "The keys sent were '$sent', expected '$expected'." }
            'ok'
            """, new Dictionary<string, string>
        {
            ["PODWIN_KEYBOARD_ENTRY"] = entry,
            ["PODWIN_KEYBOARD_EXPECTED"] = expected
        });

        Assert.True(result.ExitCode == 0, $"{entry}: {result.Failure}");
        Assert.EndsWith("ok", result.Output.Trim(), StringComparison.Ordinal);
    }

    private static async Task<PowerShellResult> RunPowerShellAsync(
        string script, IReadOnlyDictionary<string, string>? environment = null)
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
        foreach (var (name, value) in environment ?? new Dictionary<string, string>())
            start.Environment[name] = value;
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
