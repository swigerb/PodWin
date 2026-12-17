using System.Collections.Immutable;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using Microsoft.Extensions.Logging.Abstractions;
using PodWin.App;
using PodWin.App.DirectStartup;
using PodWin.Core;
using PodWin.Core.Contracts;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed partial class NativeSmokeRuntimeTests
{

    private static string ResourceValue(XDocument document, string name) =>
        Assert.Single(
            document.Descendants(),
            element =>
                element.Name.LocalName == "data" &&
                (string?)element.Attribute("name") == name)
            .Element("value")!
            .Value.Trim();

    private static string RepoFile(params string[] relative)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "PodWin.slnx")))
                return Path.Combine([directory.FullName, .. relative]);
        }

        throw new InvalidOperationException("PodWin.slnx was not found above the test output.");
    }

    private static Task<(int ExitCode, string Output, string Error)> RunExtractedPointerResetPointAsync(string body) =>
        RunExtractedHarnessFunctionsAsync(["Get-PointerResetPoint", "Get-WindowPointerResetPoint"], body);

    private static async Task<(int ExitCode, string Output, string Error)> RunExtractedHarnessFunctionsAsync(
        string[] functionNames, string body, bool injectHang = false, TimeSpan? completionBound = null,
        string? hostExecutable = null, string? harnessPath = null)
    {
        var names = string.Join(", ", functionNames.Select(name => $"'{name.Replace("'", "''")}'"));
        var script = $$"""
            [IO.File]::WriteAllText($env:PODWIN_EXTRACTED_HARNESS_STARTED, 'started')
            if ($env:PODWIN_EXTRACTED_HARNESS_HANG -eq 'true') { Start-Sleep -Seconds 60 }
            $ErrorActionPreference = 'Stop'
            Set-StrictMode -Version Latest
            Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $functionAsts = @()
            foreach ($name in {{names}}) {
                $functionAst = $ast.Find(
                    { param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ceq $name }, $true)
                if (-not $functionAst) {
                    throw "$name was not found in the harness."
                }
                $functionAsts += $functionAst
            }
            foreach ($functionAst in $functionAsts) {
                . ([scriptblock]::Create($functionAst.Extent.Text))
            }
            {{body}}
            """;
        var start = new System.Diagnostics.ProcessStartInfo(hostExecutable ?? Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        start.Environment["PODWIN_HARNESS"] = harnessPath ?? Path.Combine(
            HarnessSource.ExpandedOutputPath());
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-extracted-harness-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_EXTRACTED_HARNESS_STARTED"] = startedPath;
        if (injectHang)
            start.Environment["PODWIN_EXTRACTED_HARNESS_HANG"] = "true";
        foreach (var argument in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, completionBound ?? harnessHelperCompletionBound,
            "Extracted harness functions");
    }

    private static async Task<(int ExitCode, string Output, string Error)> AwaitStartedPowerShellAsync(
        System.Diagnostics.ProcessStartInfo start, string startedPath, TimeSpan completionBound,
        string operationName)
    {
        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        var exit = process.WaitForExitAsync();
        using var markerCancellation = new CancellationTokenSource();
        var marker = WaitForFileAsync(
            startedPath, harnessHelperStartupBound,
            $"{operationName} did not start within {harnessHelperStartupBound.TotalSeconds:0} seconds.",
            markerCancellation.Token);
        try
        {
            var startupWinner = await Task.WhenAny(marker, exit);
            if (ReferenceEquals(marker, startupWinner))
            {
                await marker;
                try
                {
                    await exit.WaitAsync(completionBound);
                }
                catch (TimeoutException)
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                    await exit;
                    throw new TimeoutException(
                        $"{operationName} did not finish within {completionBound.TotalSeconds:0} seconds after it started.");
                }
            }
            else
            {
                await exit;
            }

            return (process.ExitCode, await output, await error);
        }
        finally
        {
            markerCancellation.Cancel();
            try
            {
                await marker;
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
            }
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
                await exit;
            }
            File.Delete(startedPath);
        }
    }

    private static string CSharpMemberBody(string source, string signature)
    {
        var signatureStart = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureStart >= 0, signature);
        var bodyStart = source.IndexOf('{', signatureStart);
        Assert.True(bodyStart >= 0, signature);
        var depth = 0;
        for (var index = bodyStart; index < source.Length; index++)
        {
            if (source[index] == '{')
            {
                depth++;
            }
            else if (source[index] == '}' && --depth == 0)
            {
                return source[signatureStart..(index + 1)];
            }
        }

        throw new InvalidOperationException($"Unterminated C# member: {signature}");
    }

    private static string FunctionBody(string source, string signature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, signature);
        var end = source.IndexOf("\nfunction ", start + 1, StringComparison.Ordinal);
        if (end < 0)
        {
            end = source.Length;
        }

        return source[start..end];
    }

    private sealed class ScriptedDialogs(params bool[] answers) : IConnectionDialogs
    {
        public int Prompts { get; private set; }

        public Task<bool> ConfirmConnectionAsync(RuntimeSession session, CancellationToken cancellationToken) =>
            Task.FromResult(answers[Prompts++]);
    }
}
