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

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsRemovedOwnedElementCheck()
    {
        const string guardedFixture = """
            function Test-PodWinOwnedElement($Element) { return $true }
            function Probe-RemovedOwnedElementCheck {
                $focusedOwnerMutation = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (Test-PodWinOwnedElement $focusedOwnerMutation) {
                    Write-Host "OwnerMutation=$($focusedOwnerMutation.Current.Name)"
                }
            }
            """;
        var guardedRun = await RunFocusedElementDiagnosticAuditAsync(guardedFixture);
        Assert.True(guardedRun.ExitCode == 0,
            $"Guarded owner fixture failed: {guardedRun.Output}\n{guardedRun.Error}");
        using var guardedDocument = JsonDocument.Parse(guardedRun.Output.Trim());
        Assert.Empty(guardedDocument.RootElement.EnumerateArray());

        var mutatedFixture = guardedFixture.Replace(
            "if (Test-PodWinOwnedElement $focusedOwnerMutation)",
            "if ($focusedOwnerMutation)",
            StringComparison.Ordinal);
        Assert.NotEqual(guardedFixture, mutatedFixture);
        var mutatedRun = await RunFocusedElementDiagnosticAuditAsync(mutatedFixture);
        Assert.True(mutatedRun.ExitCode == 0,
            $"Removed owner-check fixture failed: {mutatedRun.Output}\n{mutatedRun.Error}");
        using var mutatedDocument = JsonDocument.Parse(mutatedRun.Output.Trim());
        Assert.Contains(
            mutatedDocument.RootElement.EnumerateArray().Select(finding => finding.GetString()!),
            finding => finding.Contains("Probe-RemovedOwnedElementCheck", StringComparison.Ordinal) &&
                finding.Contains("OwnerMutation=", StringComparison.Ordinal));
    }

    public static TheoryData<string, string, string, string> FocusedElementDiagnosticAuditMutations => new()
    {
        {
            "file Set-Content",
            """
            function Probe-FileSetContent {
                $focusedSetContent = [System.Windows.Automation.AutomationElement]::FocusedElement
                Set-Content -Path 'probe.txt' -Value "SetContent=$($focusedSetContent.Current.Name)"
            }
            """,
            "Probe-FileSetContent",
            "Set-Content"
        },
        {
            "file Out-File",
            """
            function Probe-FileOutFile {
                $focusedOutFile = [System.Windows.Automation.AutomationElement]::FocusedElement
                "OutFile=$($focusedOutFile.Current.Name)" | Out-File 'probe.txt'
            }
            """,
            "Probe-FileOutFile",
            "Out-File"
        },
        {
            "file Add-Content",
            """
            function Probe-FileAddContent {
                $focusedAddContent = [System.Windows.Automation.AutomationElement]::FocusedElement
                Add-Content -Path 'probe.txt' -Value "AddContent=$($focusedAddContent.Current.Name)"
            }
            """,
            "Probe-FileAddContent",
            "Add-Content"
        },
        {
            "script-scope output",
            """
            function Probe-ScriptOutput {
                $focusedScript = [System.Windows.Automation.AutomationElement]::FocusedElement
                $script:phase = "Script=$($focusedScript.Current.Name)"
            }
            """,
            "Probe-ScriptOutput",
            "$script:phase"
        },
        {
            "member flow",
            """
            function Probe-MemberFlow {
                $focusedMember = [System.Windows.Automation.AutomationElement]::FocusedElement
                $memberState = [pscustomobject]@{}
                $memberState.Focus = $focusedMember
                Write-Host "Member=$($memberState.Focus.Current.Name)"
            }
            """,
            "Probe-MemberFlow",
            "Member="
        },
        {
            "hashtable flow",
            """
            function Probe-HashtableFlow {
                $focusedHashtable = [System.Windows.Automation.AutomationElement]::FocusedElement
                $hashtableState = @{}
                $hashtableState['Focus'] = $focusedHashtable.Current.Name
                Write-Host "Hashtable=$($hashtableState['Focus'])"
            }
            """,
            "Probe-HashtableFlow",
            "Hashtable="
        },
        {
            "raw focused-element name through a literal hashtable key",
            """
            function Probe-RawFocusedElementHashtable {
                $fit = { param($Text) $Text }
                $focusedRawHashtable = [System.Windows.Automation.AutomationElement]::FocusedElement
                $state = @{ FocusedElement = & $fit $focusedRawHashtable.Current.Name }
                Write-Host "RawFocusedElement=$($state['FocusedElement'])"
            }
            """,
            "Probe-RawFocusedElementHashtable",
            "RawFocusedElement="
        },
        {
            "loop-variable flow",
            """
            function Probe-LoopFlow {
                $focusedLoop = [System.Windows.Automation.AutomationElement]::FocusedElement
                foreach ($loopItem in @($focusedLoop)) {
                    Write-Host "Loop=$($loopItem.Current.Name)"
                }
            }
            """,
            "Probe-LoopFlow",
            "Loop="
        },
        {
            "helper parameter",
            """
            function Write-ProbedFocus($FocusedParameter) {
                Write-Host "Helper=$($FocusedParameter.Current.Name)"
            }
            function Probe-HelperParameter {
                $focusedHelper = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-ProbedFocus $focusedHelper
            }
            """,
            "Write-ProbedFocus",
            "Helper="
        },
        {
            "helper return value",
            """
            function Get-ProbedFocusName {
                $focusedHelperReturn = [System.Windows.Automation.AutomationElement]::FocusedElement
                return $focusedHelperReturn.Current.Name
            }
            function Probe-HelperReturn {
                $returnedName = Get-ProbedFocusName
                Write-Host "HelperReturn=$returnedName"
            }
            """,
            "Probe-HelperReturn",
            "HelperReturn="
        },
        {
            "pipeline-bound parameter",
            """
            function Write-PipelineFocus {
                param([Parameter(ValueFromPipeline = $true)] $FocusedParameter)
                Write-Host "PipelineBound=$($FocusedParameter.Current.Name)"
            }
            function Probe-PipelineBoundParameter {
                $focusedPipeline = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedPipeline | Write-PipelineFocus
            }
            """,
            "Write-PipelineFocus",
            "PipelineBound="
        },
        {
            "ForEach-Object script block",
            """
            function Probe-ForEachObject {
                $focusedForEach = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedForEach | ForEach-Object {
                    Write-Host "ForEachObject=$($_.Current.Name)"
                }
            }
            """,
            "Probe-ForEachObject",
            "ForEachObject="
        },
        {
            "branch merge",
            """
            function Probe-BranchMerge {
                $focusedBranch = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($leftBranch) {
                    $branchValue = $focusedBranch.Current.Name
                }
                else {
                    $branchValue = 'safe'
                }
                Write-Host "BranchMerge=$branchValue"
            }
            """,
            "Probe-BranchMerge",
            "BranchMerge="
        },
        {
            "assigned process-ID comparison",
            """
            function Probe-AssignedProcessComparison {
                $comparisonDetails =
                    "Owned=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -eq $process.Id); " +
                    "Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
                Write-Host "ProcessComparison=$comparisonDetails"
            }
            """,
            "Probe-AssignedProcessComparison",
            "ProcessComparison="
        },
        {
            "Write-Progress",
            """
            function Probe-WriteProgress {
                $focusedProgress = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-Progress -Activity 'Probe' -Status "Progress=$($focusedProgress.Current.Name)"
            }
            """,
            "Probe-WriteProgress",
            "Progress="
        },
        {
            "Write-Information",
            """
            function Probe-WriteInformation {
                $focusedInformation = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-Information "Information=$($focusedInformation.Current.Name)"
            }
            """,
            "Probe-WriteInformation",
            "Information="
        },
        {
            "implicit pipeline output",
            """
            function Probe-ImplicitPipeline {
                $focusedImplicit = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedImplicit.Current.Name
            }
            """,
            "Probe-ImplicitPipeline",
            "$focusedImplicit.Current.Name"
        },
        {
            "top-level output",
            """
            $focusedTopLevel = [System.Windows.Automation.AutomationElement]::FocusedElement
            Write-Warning "TopLevel=$($focusedTopLevel.Current.Name)"
            """,
            "<script>",
            "TopLevel="
        },
        {
            "formatter beside raw detail",
            """
            function Probe-FormatterMixed {
                $focusedMixed = [System.Windows.Automation.AutomationElement]::FocusedElement
                throw "Mixed=$(Format-FocusedElementFailureDetails $focusedMixed) name=$($focusedMixed.Current.Name)"
            }
            """,
            "Probe-FormatterMixed",
            "Mixed="
        },
        {
            "guard on a different element",
            """
            function Probe-WrongGuard {
                $focusedWrongGuard = [System.Windows.Automation.AutomationElement]::FocusedElement
                $other = $null
                if ($other.Current.ProcessId -eq $process.Id) {
                    Write-Host "WrongGuard=$($focusedWrongGuard.Current.Name)"
                }
            }
            """,
            "Probe-WrongGuard",
            "WrongGuard="
        },
        {
            "inline equality comparison",
            """
            function Probe-InlineEqual {
                Write-Host "Ours=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -eq $process.Id); Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
            }
            """,
            "Probe-InlineEqual",
            "Name="
        },
        {
            "inline inequality comparison",
            """
            function Probe-InlineNotEqual {
                Write-Host "Other=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.ProcessId -ne $process.Id); Name=$([System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name)"
            }
            """,
            "Probe-InlineNotEqual",
            "Name="
        },
        {
            "two helper calls",
            """
            function Write-DeepFocus($Value) {
                Write-Host "Deep=$($Value.Current.Name)"
            }
            function Write-MidFocus($Value) {
                Write-DeepFocus $Value
            }
            function Probe-DeepChain {
                $focusedDeep = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-MidFocus $focusedDeep
            }
            """,
            "Write-DeepFocus",
            "Deep="
        },
        {
            "member write after member taint",
            """
            function Probe-MemberOverwrite {
                $focusedOverwrite = [System.Windows.Automation.AutomationElement]::FocusedElement
                $overwriteState = [pscustomobject]@{ Focus = $null; Count = 0 }
                $overwriteState.Focus = $focusedOverwrite
                $overwriteState.Count = 1
                Write-Host "MemberOverwrite=$($overwriteState.Focus.Current.Name)"
            }
            """,
            "Probe-MemberOverwrite",
            "MemberOverwrite="
        },
        {
            "hashtable write after index taint",
            """
            function Probe-HashtableOverwrite {
                $focusedHashOverwrite = [System.Windows.Automation.AutomationElement]::FocusedElement
                $hashOverwrite = @{}
                $hashOverwrite['Focus'] = $focusedHashOverwrite.Current.Name
                $hashOverwrite['Count'] = 1
                Write-Host "HashtableOverwrite=$($hashOverwrite['Focus'])"
            }
            """,
            "Probe-HashtableOverwrite",
            "HashtableOverwrite="
        },
        {
            "piped Write-Host",
            """
            function Probe-PipeHost {
                $focusedPipeHost = [System.Windows.Automation.AutomationElement]::FocusedElement
                "PipeHost=$($focusedPipeHost.Current.Name)" | Write-Host
            }
            """,
            "Probe-PipeHost",
            "PipeHost="
        },
        {
            "piped Out-Host",
            """
            function Probe-PipeOutHost {
                $focusedPipeOutHost = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedPipeOutHost.Current.Name | Out-Host
            }
            """,
            "Probe-PipeOutHost",
            "Out-Host"
        },
        {
            "negated process guard",
            """
            function Probe-NegatedGuard {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (-not ($f -and $f.Current.ProcessId -eq $process.Id)) {
                    throw "NegatedGuard=$($f.Current.Name)"
                }
            }
            """,
            "Probe-NegatedGuard",
            "NegatedGuard="
        },
        {
            "process guard with alternate condition",
            """
            function Probe-GuardWithAlternate {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($f -and $f.Current.ProcessId -eq $process.Id -or $flag) {
                    throw "GuardAlternate=$($f.Current.Name)"
                }
            }
            """,
            "Probe-GuardWithAlternate",
            "GuardAlternate="
        },
        {
            "guarded element beside unguarded element",
            """
            function Probe-MixedGuard {
                $window = [System.Windows.Automation.AutomationElement]::FocusedElement
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($window.Current.ProcessId -eq $process.Id) {
                    Write-Host "MixedGuard=$($window.Current.Name):$($f.Current.Name)"
                }
            }
            """,
            "Probe-MixedGuard",
            "MixedGuard="
        },
        {
            "focused element reacquired inside guarded block",
            """
            function Probe-GuardReacquire {
                $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($f.Current.ProcessId -eq $process.Id) {
                    $f = [System.Windows.Automation.AutomationElement]::FocusedElement
                    Write-Host "GuardReacquire=$($f.Current.Name)"
                }
            }
            """,
            "Probe-GuardReacquire",
            "GuardReacquire="
        },
        {
            "splatted variable argument",
            """
            function Show-Value { param($Value) Write-Host $Value }
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $values = @($focused.Current.Name)
            Show-Value @values
            """,
            "Show-Value",
            "Write-Host $Value"
        },
        {
            "empty foreach preserves intrinsic value",
            """
            function Get-FocusValue {
                $element = [System.Windows.Automation.AutomationElement]::FocusedElement
                foreach ($element in @()) { }
                $copy = $element
                return $copy
            }
            Write-Host (Get-FocusValue)
            """,
            "<script>",
            "Write-Host (Get-FocusValue)"
        },
        {
            "recursive call parameter discovery",
            """
            function Get-Echo {
                param($Value)
                if ($env:PODWIN_NEVER) { return 'ok' }
                Write-Host (Get-Echo $Value)
                return $Value
            }
            Get-Echo ([System.Windows.Automation.AutomationElement]::FocusedElement)
            """,
            "Get-Echo",
            "Write-Host (Get-Echo $Value)"
        },
        {
            "nested function reads foreach-object input",
            """
            Get-FocusNestedForEach | ForEach-Object {
                function Show-NestedForEach { Write-Host $_ }
                Show-NestedForEach
            }
            function Get-FocusNestedForEach {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "Show-NestedForEach",
            "Write-Host $_"
        },
        {
            "uncalled nested function reads late return summary",
            """
            Write-Host (& {
                function Hide-UncalledNestedSummary { Get-FocusUncalledNestedSummary }
            })
            function Get-FocusUncalledNestedSummary {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "<script>",
            "Write-Host (& {"
        },
        {
            "called nested function reads late return summary",
            """
            Write-Host (& {
                function Hide-CalledNestedSummary { Get-FocusCalledNestedSummary }
                Hide-CalledNestedSummary
            })
            function Get-FocusCalledNestedSummary {
                return [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            """,
            "<script>",
            "Write-Host (& {"
        }
    };

    public static TheoryData<string, string, string, string> FocusedElementDiagnosticAuditSourceEvasions => new()
    {
        {
            "concatenated dynamic static member",
            """
            function Probe-ConcatenatedDynamicStaticMember {
                $focusedDynamic = [System.Windows.Automation.AutomationElement]::('Focused'+'Element')
                Write-Host "ConcatenatedDynamic=$($focusedDynamic.Current.Name)"
            }
            """,
            "Probe-ConcatenatedDynamicStaticMember",
            "ConcatenatedDynamic="
        },
        {
            "formatted dynamic static member",
            """
            function Probe-FormattedDynamicStaticMember {
                $focusedDynamic = [System.Windows.Automation.AutomationElement]::('{0}Element' -f 'Focused')
                Write-Host "FormattedDynamic=$($focusedDynamic.Current.Name)"
            }
            """,
            "Probe-FormattedDynamicStaticMember",
            "FormattedDynamic="
        },
        {
            "variable dynamic static member",
            """
            function Probe-VariableDynamicStaticMember {
                $m='Focused'+'Element'
                $focusedDynamic = [System.Windows.Automation.AutomationElement]::$m
                Write-Host "VariableDynamic=$($focusedDynamic.Current.Name)"
            }
            """,
            "Probe-VariableDynamicStaticMember",
            "VariableDynamic="
        },
        {
            "single-quoted static member",
            """
            function Probe-SingleQuotedStaticMember {
                Write-Host "SingleQuoted=$([System.Windows.Automation.AutomationElement]::'FocusedElement'.Current.Name)"
            }
            """,
            "Probe-SingleQuotedStaticMember",
            "SingleQuoted="
        },
        {
            "double-quoted static member",
            """
            function Probe-DoubleQuotedStaticMember {
                Write-Host "DoubleQuoted=$([System.Windows.Automation.AutomationElement]::"FocusedElement".Current.Name)"
            }
            """,
            "Probe-DoubleQuotedStaticMember",
            "DoubleQuoted="
        },
        {
            "variable static member",
            """
            function Probe-VariableStaticMember {
                $member = 'FocusedElement'
                $focusedVariableMember = [System.Windows.Automation.AutomationElement]::$member
                Write-Host "VariableMember=$($focusedVariableMember.Current.Name)"
            }
            """,
            "Probe-VariableStaticMember",
            "VariableMember="
        },
        {
            "focused element read through fit scriptblock",
            """
            function Probe-FitScriptBlock {
                $fit = { param($Text) [System.Windows.Automation.AutomationElement]::FocusedElement.Current.Name }
                Write-Host "FitScriptBlock=$(& $fit 'x')"
            }
            """,
            "Probe-FitScriptBlock",
            "FitScriptBlock="
        },
        {
            "reflection member lookup",
            """
            function Probe-ReflectionMemberLookup {
                $focusedReflection = [System.Windows.Automation.AutomationElement].GetProperty(
                    'FocusedElement').GetValue($null)
                Write-Host "ReflectionMember=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ReflectionMemberLookup",
            "ReflectionMember="
        },
        {
            "reflection method lookup",
            """
            function Probe-ReflectionMethodLookup {
                $focusedMethod = [System.Windows.Automation.AutomationElement].GetMethod(
                    'get_FocusedElement').Invoke($null, $null)
                Write-Host "ReflectionMethod=$($focusedMethod.Current.Name)"
            }
            """,
            "Probe-ReflectionMethodLookup",
            "ReflectionMethod="
        },
        {
            "variable-held type dynamic static member",
            """
            function Probe-HeldTypeDynamicMember {
                $type = [System.Windows.Automation.AutomationElement]
                $m = 'Focused' + 'Element'
                $focusedHeld = $type::$m
                Write-Host "HeldTypeDynamic=$($focusedHeld.Current.Name)"
            }
            """,
            "Probe-HeldTypeDynamicMember",
            "HeldTypeDynamic="
        },
        {
            "variable-held type reflection lookup",
            """
            function Probe-HeldTypeReflection {
                $type = [System.Windows.Automation.AutomationElement]
                $focusedHeld = $type.GetProperty('FocusedElement').GetValue($null)
                Write-Host "HeldTypeReflection=$($focusedHeld.Current.Name)"
            }
            """,
            "Probe-HeldTypeReflection",
            "HeldTypeReflection="
        },
        {
            "branch-merged parameter dependency through a return",
            """
            function Get-BranchDependencyValue($Detail, $Flag) {
                if ($Flag) { $value = $Detail } else { $value = 'none' }
                return $value
            }
            function Probe-BranchDependency {
                $focusedBranch = [System.Windows.Automation.AutomationElement]::FocusedElement
                Write-Host "BranchDependency=$(Get-BranchDependencyValue $focusedBranch.Current.Name $true)"
            }
            """,
            "Probe-BranchDependency",
            "BranchDependency="
        },
        {
            "escaped constant static member",
            """
            function Probe-EscapedStaticMember {
                $focusedEscaped = [System.Windows.Automation.AutomationElement]::"Focused`Element"
                Write-Host "EscapedStatic=$($focusedEscaped.Current.Name)"
            }
            """,
            "Probe-EscapedStaticMember",
            "EscapedStatic="
        },
        {
            "runtime-built instance method name",
            """
            function Probe-InstanceDynamicMethod {
                $type = [System.Windows.Automation.AutomationElement]
                $lookup = 'Get' + 'Property'
                $focusedInstance = $type.$lookup('Focused' + 'Element').GetValue($null)
                Write-Host "InstanceDynamic=$($focusedInstance.Current.Name)"
            }
            """,
            "Probe-InstanceDynamicMethod",
            "InstanceDynamic="
        },
        {
            "computed GetMethod name",
            """
            function Probe-ComputedGetMethod {
                $type = [System.Windows.Automation.AutomationElement]
                $accessor = 'get_' + 'Focused' + 'Element'
                $focusedMethod = $type.GetMethod($accessor).Invoke($null, $null)
                Write-Host "ComputedGetMethod=$($focusedMethod.Current.Name)"
            }
            """,
            "Probe-ComputedGetMethod",
            "ComputedGetMethod="
        },
        {
            "runtime reflection extension lookup",
            """
            function Probe-RuntimeReflectionLookup {
                $type = [System.Windows.Automation.AutomationElement]
                $name = 'Focused' + 'Element'
                $focusedRuntime = $type.GetRuntimeProperty($name).GetValue($null)
                Write-Host "RuntimeReflection=$($focusedRuntime.Current.Name)"
            }
            """,
            "Probe-RuntimeReflectionLookup",
            "RuntimeReflection="
        },
        {
            "InvokeMember with a computed flag set",
            """
            function Probe-ComputedInvokeMember {
                $type = [System.Windows.Automation.AutomationElement]
                $name = 'Focused' + 'Element'
                $flags = 'Static,Public,' + 'Get' + 'Property'
                $focusedInvoke = $type.InvokeMember($name, $flags, $null, $null, $null)
                Write-Host "ComputedInvoke=$($focusedInvoke.Current.Name)"
            }
            """,
            "Probe-ComputedInvokeMember",
            "ComputedInvoke="
        },
        {
            "reflection property enumeration",
            """
            function Probe-PropertyEnumeration {
                $type = [System.Windows.Automation.AutomationElement]
                $name = 'Focused' + 'Element'
                $focusedEnum = $type.GetProperties() | Where-Object Name -eq $name | ForEach-Object { $_.GetValue($null) }
                Write-Host "PropertyEnumeration=$($focusedEnum.Current.Name)"
            }
            """,
            "Probe-PropertyEnumeration",
            "PropertyEnumeration="
        },
        {
            "declared property lookup",
            """
            function Probe-DeclaredPropertyLookup {
                $type = [System.Windows.Automation.AutomationElement]
                $name = 'Focused' + 'Element'
                $focusedDeclared = $type.GetDeclaredProperty($name).GetValue($null)
                Write-Host "DeclaredProperty=$($focusedDeclared.Current.Name)"
            }
            """,
            "Probe-DeclaredPropertyLookup",
            "DeclaredProperty="
        },
        {
            "escaped constant static member on a held type",
            """
            function Probe-HeldTypeEscapedMember {
                $type = [System.Windows.Automation.AutomationElement]
                $focusedHeldEscaped = $type::"Focused`Element"
                Write-Host "HeldTypeEscaped=$($focusedHeldEscaped.Current.Name)"
            }
            """,
            "Probe-HeldTypeEscapedMember",
            "HeldTypeEscaped="
        },
        {
            "PSObject method lookup",
            """
            function Probe-PSObjectMethodLookup {
                $focusedPsObject = [System.Windows.Automation.AutomationElement].PSObject.Methods['Get' + 'Property'].Invoke('Focused' + 'Element').GetValue($null)
                Write-Host "PSObjectLookup=$($focusedPsObject.Current.Name)"
            }
            """,
            "Probe-PSObjectMethodLookup",
            "PSObjectLookup="
        },
        {
            "ForEach method lookup",
            """
            function Probe-ForEachMethodLookup {
                $focusedForEach = ([System.Windows.Automation.AutomationElement]).ForEach('Get' + 'Property', 'Focused' + 'Element')
                Write-Host "ForEachLookup=$($focusedForEach.Current.Name)"
            }
            """,
            "Probe-ForEachMethodLookup",
            "ForEachLookup="
        },
        {
            "reflection field lookup",
            """
            function Probe-ReflectionFieldLookup {
                $focusedReflection = [System.Windows.Automation.AutomationElement].GetField(
                    'FocusedElement').GetValue($null)
                Write-Host "ReflectionField=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ReflectionFieldLookup",
            "ReflectionField="
        },
        {
            "reflection invoke member",
            """
            function Probe-ReflectionInvokeMember {
                $focusedReflection = [System.Windows.Automation.AutomationElement].InvokeMember(
                    'FocusedElement', [System.Reflection.BindingFlags]::Static -bor
                        [System.Reflection.BindingFlags]::GetProperty,
                    $null, $null, $null)
                Write-Host "ReflectionInvoke=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ReflectionInvokeMember",
            "ReflectionInvoke="
        },
        {
            "computed reflection property name",
            """
            function Probe-ComputedReflectionPropertyName {
                $name = 'Focused'+'Element'
                $focusedReflection = [System.Windows.Automation.AutomationElement].GetProperty(
                    $name).GetValue($null)
                Write-Host "ComputedReflectionProperty=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ComputedReflectionPropertyName",
            "ComputedReflectionProperty="
        },
        {
            "computed reflection field name",
            """
            function Probe-ComputedReflectionFieldName {
                $name = '{0}Element' -f 'Focused'
                $focusedReflection = [System.Windows.Automation.AutomationElement].GetField(
                    $name).GetValue($null)
                Write-Host "ComputedReflectionField=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ComputedReflectionFieldName",
            "ComputedReflectionField="
        },
        {
            "computed reflection invoke name",
            """
            function Probe-ComputedReflectionInvokeName {
                $name = 'Focused'+'Element'
                $focusedReflection = [System.Windows.Automation.AutomationElement].InvokeMember(
                    $name, [System.Reflection.BindingFlags]::Static -bor
                        [System.Reflection.BindingFlags]::GetProperty,
                    $null, $null, $null)
                Write-Host "ComputedReflectionInvoke=$($focusedReflection.Current.Name)"
            }
            """,
            "Probe-ComputedReflectionInvokeName",
            "ComputedReflectionInvoke="
        }
    };

    public static TheoryData<string, string> FocusedElementDiagnosticAuditSafeForms => new()
    {
        {
            "sanitized helper return",
            """
            function Get-SanitizedFocus($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SanitizedHelperReturn {
                $focusedSafeReturn = [System.Windows.Automation.AutomationElement]::FocusedElement
                $returnedSafeDetails = Get-SanitizedFocus $focusedSafeReturn
                Write-Host "SafeReturn=$returnedSafeDetails"
            }
            """
        },
        {
            "safe pipeline-bound parameter",
            """
            function Write-SafePipeline {
                param([Parameter(ValueFromPipeline = $true)] $Value)
                Write-Host "SafePipeline=$Value"
            }
            function Get-SafePipelineValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafePipelineBoundParameter {
                $focusedSafePipeline = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeDetails = Get-SafePipelineValue $focusedSafePipeline
                $safeDetails | Write-SafePipeline
            }
            """
        },
        {
            "sanitized ForEach-Object script block",
            """
            function Get-SafeForEachValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeForEachObject {
                $focusedSafeForEach = [System.Windows.Automation.AutomationElement]::FocusedElement
                $focusedSafeForEach | ForEach-Object {
                    $safeForEachDetails = Get-SafeForEachValue $_
                    Write-Host "SafeForEach=$safeForEachDetails"
                }
            }
            """
        },
        {
            "safe branch assignments",
            """
            function Get-SafeBranchValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeBranchMerge {
                $focusedSafeBranch = [System.Windows.Automation.AutomationElement]::FocusedElement
                if ($leftBranch) {
                    $safeBranchValue = Get-SafeBranchValue $focusedSafeBranch
                }
                else {
                    $safeBranchValue = 'Process=missing'
                }
                Write-Host "SafeBranch=$safeBranchValue"
            }
            """
        },
        {
            "safe assigned process comparison",
            """
            function Get-SafeComparisonValue($FocusedParameter) {
                return 'Process=other'
            }
            function Probe-SafeAssignedProcessComparison {
                $focusedSafeComparison = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeOwned = $focusedSafeComparison.Current.ProcessId -eq $process.Id
                if (-not $safeOwned) {
                    $safeComparisonDetails = Get-SafeComparisonValue $focusedSafeComparison
                    throw "SafeComparison=$safeComparisonDetails"
                }
            }
            """
        },
        {
            "safe Write-Progress",
            """
            function Get-SafeProgressValue($FocusedParameter) {
                return 'Process=sanitized'
            }
            function Probe-SafeWriteProgress {
                $focusedSafeProgress = [System.Windows.Automation.AutomationElement]::FocusedElement
                $safeProgress = Get-SafeProgressValue $focusedSafeProgress
                Write-Progress -Activity 'Probe' -Status "SafeProgress=$safeProgress"
            }
            """
        }
    };

    private static readonly Lazy<Task<(int ExitCode, string Output, string Error)>> sourceEvasionRun = new(() =>
        RunFocusedElementDiagnosticAuditAsync(string.Join(
            Environment.NewLine,
            FocusedElementDiagnosticAuditSourceEvasions.Select(row => (string)row[1]!))));

    [Theory]
    [MemberData(nameof(FocusedElementDiagnosticAuditSourceEvasions))]
    public async Task FocusedElementDiagnosticAuditRejectsSourceEvasion(
        string name, string source, string scope, string sink)
    {
        // Every row declares a unique Probe-* scope, so one audit of the combined source attributes each finding to its row.
        Assert.Single(
            FocusedElementDiagnosticAuditSourceEvasions, row => (string)row[2]! == scope);
        Assert.Contains(scope, source, StringComparison.Ordinal);
        var run = await sourceEvasionRun.Value;

        Assert.True(run.ExitCode == 0, $"{name}: focused-element audit failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var findings = document.RootElement.EnumerateArray()
            .Select(finding => finding.GetString()!).ToArray();
        Assert.Contains(findings, finding =>
            finding.Contains(scope, StringComparison.Ordinal) &&
            finding.Contains(sink, StringComparison.Ordinal));
    }

    private static readonly string[] quotedMemberHarnessFunctions = [
        "Write-LocalFailureRecord", "Test-PodWinOwnedElement", "Format-FocusedElementFailureDetails"];

    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsQuotedMemberInExpandedHarness()
    {
        // Audit only the failure-record function and its focus helpers; the whole harness is audited once by
        // FocusedElementDetailsPrintedByHarnessDoNotLeakForeignElements.
        var harness = await File.ReadAllTextAsync(HarnessSource.ExpandedOutputPath());
        var functions = string.Join(Environment.NewLine, quotedMemberHarnessFunctions
            .Select(name =>
            {
                var match = Regex.Match(
                    harness, $@"(?ms)^function {name}\b.*?^\}}[ \t]*\r?$");
                Assert.True(match.Success, $"{name} was not found in the expanded harness.");
                return match.Value;
            }));
        var mutated = functions.Replace(
            "'FocusedElement' = & $fit ([string] $ownedFocusDetails)",
            "'FocusedElement' = [string] " +
                "[System.Windows.Automation.AutomationElement]::'FocusedElement'.Current.Name",
            StringComparison.Ordinal);
        Assert.NotEqual(functions, mutated);

        var clean = await RunFocusedElementDiagnosticAuditAsync(functions);
        Assert.True(clean.ExitCode == 0,
            $"Unmutated function audit failed: {clean.Output}\n{clean.Error}");
        using var cleanDocument = JsonDocument.Parse(clean.Output.Trim());
        Assert.Empty(cleanDocument.RootElement.EnumerateArray());

        var run = await RunFocusedElementDiagnosticAuditAsync(mutated);
        Assert.True(run.ExitCode == 0,
            $"Quoted-member function audit failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var findings = document.RootElement.EnumerateArray()
            .Select(finding => finding.GetString()!).ToArray();
        Assert.Contains(findings, finding =>
            finding.Contains("Write-LocalFailureRecord", StringComparison.Ordinal) &&
            finding.Contains("FocusedElement", StringComparison.Ordinal));
    }
    [Fact]
    public async Task FocusedElementDiagnosticAuditRejectsMutation()
    {
        var mutations = FocusedElementDiagnosticAuditMutations
            .Select(row => (
                Name: (string)row[0]!,
                Source: (string)row[1]!,
                Scope: (string)row[2]!,
                Sink: (string)row[3]!))
            .ToArray();
        var run = await RunFocusedElementDiagnosticAuditAsync(
            string.Join(Environment.NewLine, mutations.Select(mutation => mutation.Source)));

        Assert.True(run.ExitCode == 0, $"Focused-element mutation audit failed: {run.Output}\n{run.Error}");
        using var document = JsonDocument.Parse(run.Output.Trim());
        var findings = document.RootElement.EnumerateArray()
            .Select(finding => finding.GetString()!).ToArray();
        foreach (var mutation in mutations)
        {
            Assert.True(
                findings.Any(finding =>
                    finding.Contains(mutation.Scope, StringComparison.Ordinal) &&
                    finding.Contains(mutation.Sink, StringComparison.Ordinal)),
                $"{mutation.Name}: the audit did not report {mutation.Scope} through {mutation.Sink}. " +
                $"Findings: {string.Join(Environment.NewLine, findings)}");
        }

        var crossScopeMutations = mutations.Where(mutation =>
            mutation.Name is
                "nested function reads foreach-object input" or
                "uncalled nested function reads late return summary" or
                "called nested function reads late return summary");
        foreach (var mutation in crossScopeMutations)
        {
            run = await RunFocusedElementDiagnosticAuditAsync(mutation.Source);
            Assert.True(run.ExitCode == 0,
                $"{mutation.Name}: isolated audit failed: {run.Output}\n{run.Error}");
            using var isolatedDocument = JsonDocument.Parse(run.Output.Trim());
            var isolatedFindings = isolatedDocument.RootElement.EnumerateArray()
                .Select(finding => finding.GetString()!)
                .ToArray();
            Assert.Contains(isolatedFindings, finding =>
                finding.StartsWith(
                    mutation.Scope == "Show-NestedForEach"
                        ? "Show-NestedForEach:2: "
                        : "<script>:1: ",
                    StringComparison.Ordinal) &&
                finding.Contains(mutation.Sink, StringComparison.Ordinal));
        }
    }

    [Theory]
    [MemberData(nameof(FocusedElementDiagnosticAuditSafeForms))]
    public async Task FocusedElementDiagnosticAuditAllowsSafeForm(string name, string source)
    {
        var harnessPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-safe-focus-harness-{Guid.NewGuid():N}.ps1");
        await File.WriteAllTextAsync(harnessPath, "$null");

        try
        {
            var run = await RunFocusedElementDiagnosticAuditAsync(source, harnessPath: harnessPath);

            Assert.True(run.ExitCode == 0,
                $"{name}: focused-element audit failed: {run.Output}\n{run.Error}");
            using var document = JsonDocument.Parse(run.Output.Trim());
            Assert.Empty(document.RootElement.EnumerateArray());
        }
        finally
        {
            File.Delete(harnessPath);
        }
    }

    private static readonly Lazy<string> probeHarnessPath = new(() =>
    {
        var path = Path.Combine(AppContext.BaseDirectory, $"PodWin-probe-harness-{Guid.NewGuid():N}.ps1");
        File.WriteAllText(path, "$null");
        return path;
    });

    private static async Task<(int ExitCode, string Output, string Error)> RunFocusedElementDiagnosticAuditAsync(
        string? input = null, bool injectHang = false, TimeSpan? completionBound = null,
        string? harnessPath = null)
    {
        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PSModulePath"] = Path.Combine(Path.GetDirectoryName(start.FileName)!, "Modules");
        // A probe audits only its own input; only a call without input audits the real harness.
        start.Environment["PODWIN_HARNESS"] = harnessPath ??
            (input is null ? HarnessSource.ExpandedOutputPath() : probeHarnessPath.Value);
        var startedPath = Path.Combine(
            AppContext.BaseDirectory, $"PodWin-focused-audit-{Guid.NewGuid():N}.started");
        start.Environment["PODWIN_FOCUSED_AUDIT_STARTED"] = startedPath;
        if (injectHang)
            start.Environment["PODWIN_FOCUSED_AUDIT_HANG"] = "true";
        if (input is not null)
            start.Environment["PODWIN_FOCUSED_INPUT"] = input;
        foreach (var argument in new[] {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-File",
            Path.Combine(AppContext.BaseDirectory, "NativeSmoke", "FocusedElementAudit.ps1") })
            start.ArgumentList.Add(argument);

        return await AwaitStartedPowerShellAsync(
            start, startedPath, completionBound ?? focusedElementAuditCompletionBound,
            "Focused-element diagnostic audit");
    }
}
