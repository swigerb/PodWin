<#
.SYNOPSIS
Runs native UIA checks against a compiled, fake-only NativeSmoke payload.
.DESCRIPTION
ContainerDetails selects a bounded Light-theme details check instead of the
general startup checks, including the exact three-tab set and visible text of
published-port rows.
ContainerActions selects a full-ID, running synthetic container in Dark theme,
opens and cancels Stop and Delete confirmations, verifies their exact target and
default-off Delete options, and requires zero container mutations.
ContainerStart selects a full-ID, exited synthetic container, verifies Start is
offered in row and details actions, accepts exact-target consent, and requires one
Start and a refresh that observes Running.
Copy buttons use a fixture-whitelisted in-memory sink; the Windows clipboard is
neither read nor changed. Close/reopen resets reveal.
EvidenceDirectory, when supplied, must already exist and receives only images
of this synthetic process via PrintWindow, never whole-desktop captures.
PrerequisiteRetry selects a separate fake-only scenario. Startup is ready and
disconnected; the harness selects the fake session, then an explicit Discover
reports PlatformMissing once. It verifies the checklist and its contextual
Microsoft WSL setup link (without the legacy single-cause NoticeHelpLink), Retry discovery
in the session flyout, blocked controls, Light and Dark captures, and keyboard
activation of Check again for prerequisites. Recovery adds exactly one discovery
dispatch, clears the checklist, and restores Discover without opening a help link.
While blocked, Containers, Images and Volumes omit their Connect action and keep
the prerequisite notice to page title spacing at least 12 DIP.
Disconnected mutation and refresh controls must remain disabled or absent.
OwnedSession drives the opt-in owned-session fixture through the create, check,
and terminate consent dialogs and asserts the exact per-operation dispatch. While
the owner runs detached it also opens Networks, declines the read confirmation with no
dispatch, then confirms and checks the synthetic owned network list. The endpoint button
opens a keyboard-focusable text flyout and returns focus on Escape. On x64 it then
connects, re-reads through the mutation-inventory path, and cancels the Delete dialog.
AgentSandboxes selects a populated fake MCP snapshot and checks the three
sandbox deadline captions, container-ID copy buttons, copy-button adjacency to
the container ID without overlapping the TTL pill or Kill Switch, and keyboard
tab order in Light and Dark without invoking Copy or Kill Switch.
RetainedStorage selects five fake retained-data cards. It checks the verified and
can't-verify inventory in Light and Dark, default-cancel consent, exact in-memory
removal dispatch, a registered refusal, and an honest partial result. It runs
alone at the minimum window size.
AgentSandboxKill drives the shipped row stop authority, its observable failure,
and its stop-only dispatch. AgentSandboxMcpEnable drives the shipped listener
consent dialog through decline, confirmation, serving, and disable.
AgentOperationConsent drives synthetic Create, Execute, and Destroy requests
through the shipped per-operation dialog and records only an accepted fake operation.
OwnedStartFailure drives the same fixture with a failing start and asserts the
unknown-state status, recovery text, and disabled follow-up controls, then that
declining the unknown-outcome close keeps PodWin running with no owner release.
The finalizer then confirms that same close and requires a clean exit.
LateTermination creates and checks the same fake owner, then confirms Terminate
and waits for the confirmation timeout to expire. It requires the unknown
outcome and recovery hint before an automatic background-thread Terminated event
closes the warning bar, changes the flyout state to Stopped, and removes the
hint. A confirmed Check state must reuse that authoritative stop without
another runtime dispatch.
These scenarios are fake-only, never touch real WSL or the clipboard, and cannot be
combined with ContainerDetails or PrerequisiteRetry.
The default connected Images journey opens the image-usage flyout by keyboard,
checks its exact text, and verifies Escape restores focus to the opener.
LargeInventory serves 1,000 synthetic containers and images on every read. It
times three filters as a UIA-observed upper bound, proves the pinned headers and
column bounds, checks compact unknown image usage, and verifies that an unchanged
refresh keeps the list scroll offset, keyboard focus, and selection on Containers
and Images. With -MinimumSize, the same retention check runs at the effective
900 x 640 minimum. It starts and stops only the process it launched.
SecondInstance launches the payload twice with the fixed smoke key and requires the
second process to exit without a visible window while the first window is restored,
ready, and foreground.
MinimumSize resizes the window to the app's 900 x 640 effective minimum, visits every destination with the default fake runtime, measures the page region with the WSLc session flyout closed, and checks that the flyout fits the window when opened.
Run with Windows PowerShell in a coordinator-approved exclusive desktop slot.
.PARAMETER CommandPalette
Drives the command palette by keyboard only, using SendInput into the PodWin window this script launched after verifying it is foreground
(if Windows declines the foreground request the scenario fails instead of injecting). Ctrl+K opens the palette, typing narrows
the seven available page results, Enter navigates to Volumes, then Ctrl+K and Escape close it and restore focus to the prior element. It also checks the
hidden Compose destination and verifies that Ctrl+5 selects Environment before checking the
Pages group header, the Ctrl+1 shortcut name on the first page result, the Ctrl+3 shortcut name on the filtered Volumes result, and that Down
moves keyboard focus to the Images result after reopening. The runtime trace must stay at the
startup trace with zero dispatch. It uses the default fake runtime, passes no launch argument, and cannot be combined with other scenarios.
.PARAMETER AccessKeyTips
Uses foreground-gated SendInput and Win32 EnumWindows to press Alt, identify the process's visible access-key popup windows, and require
their rectangles to stay inside PodWin. It checks every visible destination in Light and Dark at 1280 x 800, 900 x 640, and maximized,
dismisses each set with Esc, proves the stable C, I, V, N, E, 8, and S destination access keys, and requires zero runtime dispatch.
The scenario is run again by -TitleBar after its --native-smoke-rtl launch to check the mirrored Left placement.
.PARAMETER MinimumSize
Resizes the window to the app minimum (the app clamps the request) and, on every
destination, measures the page region from the bottom of the page header (PageDescription, or an open ShellActionNotices block) to the top of the status row (the Frame is not exposed to UIA). The session controls are in the title-bar **WSLc session** flyout, so the page region is measured with the flyout closed and must exceed half the window height. The script then opens the flyout and requires its bounds to lie inside the window and its picker and Connect button to fit. With the flyout closed, it also enumerates every enabled Button, ComboBox, Edit, CheckBox, Hyperlink, ListItem, DataItem andRadioButton (toggle buttons and switches surface as Button/CheckBox) and requires each to have nonzero bounds fully inside the window and every ancestor scroll viewport (an unreadable control or an enumeration above 5000 fails),
trying ScrollItemPattern.ScrollIntoView (no focus, no input) first; every failure prints its AutomationId, Name, ControlType and rectangles. -PseudoLocale runs the same check.
It uses the default fake runtime, passes no launch
argument, and can be combined with -LargeInventory or -Volumes but not with Maximize.
.PARAMETER DialogGeometry
Resizes the window to the app minimum, then in Light and again in Dark (chosen through Settings) opens every dialog the default fake runtime
reaches without mutation consent: the command palette (Ctrl+K, SendInput only after the launched window is verified foreground), the user guide three times per theme (initial selected-item focus, 500 ms stability, Tab, Shift+Tab, and Right),
the read-only connection consent, container details on Overview, Inspect, and Logs, View logs, and image details on all five tabs
(opened from the smoke row, with one image-inspect trace per open). Owned-session dialogs are measured by the OwnedSession, ImagePull and OwnedStartFailure scenarios, which run them in the Light and Dark themes they select. For each it asserts through UIA bounds that the dialog
root lies inside the window, that the primary/close buttons and key content (text boxes, tabs, lists, buttons) are on screen and horizontally inside the dialog
content area, that container and image detail headers remain pinned through a work-area-clamped resize and return, and that the external-session Pull unavailable warning is titled, disabled, cancelable, and dispatch-free. It then closes each dialog and confirms focus returns to the opener. It also samples the dialog's left padding strip from a PrintWindow capture of the launched
window only and requires a bright background in Light and a dark one in Dark. The same captures verify that the Container details, Image details,
and user guide footer Close fill differs from the command palette's accent Primary Open fill in each theme. The runtime trace must show only the expected reads. It uses the default fake runtime,
passes no launch argument, and cannot be combined with other scenarios or Maximize.
.PARAMETER PseudoLocale
Launches the NativeSmoke payload with --native-smoke-pseudo-locale, which applies the generated qps-ploc resources (accented, about 40 percent longer, bracketed)
before any UI. At the app minimum window size it visits every destination and requires bracketed pseudo navigation item and page title names (proof the
resources loaded), then reuses the page-layout and bounds helpers so the navigation item, status row, page sentinel and key controls stay visible inside the
window, with the session panel expanded and collapsed. The runtime trace must stay at the startup trace with zero dispatch. It uses the default fake runtime
and cannot be combined with other scenarios or Maximize.
.PARAMETER TitleBar
Proves the custom title bar natively. With PodWin foreground it captures the title text region through PrintWindow and records its contrast against the title bar
background, then activates a small harness-owned WinForms window (closed afterward), requires PodWin to lose the foreground, and requires the title contrast to drop
measurably (inactive dimming) and to return when PodWin is reactivated. After a clean close it launches a second run with --native-smoke-rtl (NativeSmoke only; sets the
window content FlowDirection to RightToLeft) and requires, through UI Automation, that the back button, pane toggle, icon and title mirror in order, that none overlaps
the system caption buttons, and that the measured geometry is reported. It uses the default fake runtime and cannot be combined with other scenarios or Maximize.
.PARAMETER ExpectHighContrast
Requires the native status line to report HighContrast=True. The harness never changes high contrast or text scale; set them in Windows Settings before running. Like -ExpectDisplayScale it does not apply to -CrashPreview. Under high contrast the theme luminance and caption glyph contrast checks are skipped and reported as SKIPPED.

.PARAMETER ExpectTextScale
Requires the native TextScale to match this value within 0.01 (for example 2.0 for the 200% text size). The harness never changes high contrast or text scale; set them in Windows Settings before running. It does not apply to -CrashPreview.

.PARAMETER ExpectDisplayScale
Requires the native window's RasterizationScale (from the PageTitle ItemStatus smoke line) to match this value within 0.01. It applies to every scenario except -CrashPreview (which ignores it), and it fails right after launch, before the scenario checks, when the scale differs. Owners record title bar and caption evidence at 1.0, 1.25, 1.5, 1.75 and 2.0, for example: tools\Test-Startup.ps1 -TitleBar -ExpectDisplayScale 1.5 -EvidenceDirectory <dir>.
.PARAMETER PrerequisiteRetry
Opts into prerequisite failure/recovery in an already compiled NativeSmoke
payload. The argument cannot enable the fixture in a production build; the
metadata-only preflight still rejects production payloads before launch.
.PARAMETER Arm64
Opts into the NativeSmoke-only UnsupportedArchitecture prerequisite result.
The journey visits every runtime page, verifies no Connect or MCP Enable action,
and opens the offline Limits guide with zero runtime dispatch. It is fake-only.
.PARAMETER RightToLeft
Launches the selected NativeSmoke journey with the test-only mirrored flow
direction. It runs standalone; combined scenarios are not covered by this
smoke contract.
The test-only switch mirrors content while system caption buttons remain unmirrored.
.PARAMETER CrashPreview
Shows the NativeSmoke-only Saved or Unavailable crash dialog before WinUI
startup, captures its guidance, dismisses Saved with Cancel so Explorer never
opens, and requires the synthetic crash to exit with code 1.
.PARAMETER CrashPreviewAppearance
Seeds the crash fixture with Dark (owner-drawn dialog) or Light (TaskDialog).
.PARAMETER OwnedSession
Opts into the owned-session lifecycle fixture in an already compiled
NativeSmoke payload. The argument cannot enable the fixture in a production
build; the metadata-only preflight still rejects production payloads before
launch. Its detached read keeps the production owned-network reader coverage.
On x64 it reconnects, re-reads through the production mutation-inventory path,
then opens the unused synthetic network's Dark Delete confirmation, verifies
Cancel is the default, and requires zero network mutations. Non-x64 hosts skip
the network read and Delete step with an explicit log line.
.PARAMETER EmptyPicker
Uses a NativeSmoke runtime with no external WSLc sessions. With -OwnedSession,
also verifies that the connected PodWin-owned session is excluded.
.PARAMETER AltF4Close
Starts without an owned session, opens and dismisses the session flyout with
Escape, then closes with SendInput Alt+F4 and requires a clean exit. It relaunches
with the owned-session fixture, drives it to Stopped, proves Alt+F4 opens the
release consent, cancels once while PodWin remains running, then accepts a
second Alt+F4 close and requires a clean exit.
.PARAMETER CloseWithDialog
Opens UserGuideDialog, ContainerDetailsDialog, ImageDetailsDialog, CommandPaletteDialog, or
ConsentDialog, then closes the window through WM_CLOSE, Alt+F4, or the UIA title-bar Close action.
-CloseDialog and -CloseDialogPath select one case or All. -CloseDialog ConsentDialog
requires -CloseDialogOwnedSession. -CloseDialogRepeatCount defaults to 1 and is set to 10
by the serialized acceptance gate. -CloseDialogOwnedSession creates an owned session before the close.
-CloseDialogFast closes before waiting for the opened dialog to become fully observable. ConsentDialog first creates a PodWin-owned session,
then opens its Terminate consent and closes PodWin while that consent is still visible. The
harness captures the fake runtime trace and proves that closing the pending consent dispatches
no new owner termination, owner release, or storage mutation.
.PARAMETER ImagePull
Drives the shipped Images pull journey against the owned-session fixture (it reuses the owned-session launch argument). It creates and observes the owner,
rediscovers and connects to the exact PodWin session, then on Images enters one synthetic reference and declines the pull confirmation with no dispatch. It confirms
the second attempt and requires the completion status, the exact fake dispatch (owned:image-pull), and, after the Refresh the status asks for, the synthetic pulled image
on screen inside the inventory list. It then pulls a synthetic failing reference (owned:image-pull-fail) and requires the single shell Operation failed notice with the exact failure message, no page failure banner, and no completion text, then pulls a synthetic cancelable reference, invokes Cancel pull, and requires the exact cancellation status (owned:image-pull-cancel). After a final Refresh neither reference may be listed. The owner is released by the normal-close consent. Fake-only; it never touches real WSL or a registry.
.PARAMETER Volumes
Launches --native-smoke-volumes, a fixture that never fails an inventory read
and can run alone or with -MinimumSize or -Maximize. It connects to the fake session, opens Volumes, proves
navigation performs no read, refreshes a scrollable fake inventory, proves the
pinned headers remain aligned, selects the smoke row, and opens volume details. It verifies list and inspect commands use
the production parsers, sensitive option, label, and status values are redacted
until the explicit Reveal action, and that a reopened dialog starts redacted.
It then disconnects, verifies the list and details clear, and reconnects
without accepting a stale row before Refresh. It is fake-only and dispatches no
mutation.
.PARAMETER AgentSandboxes
Uses the populated Agent Sandboxes NativeSmoke snapshot. The scenario never
creates, copies, kills, or dispatches; it verifies the three fixed cards,
including copy-button adjacency to the container ID and no overlap with the TTL
pill or Kill Switch, in Light and Dark.
.PARAMETER RetainedStorage
Launches the NativeSmoke-only retained sandbox storage fixture and checks the
read-only list, consent, exact fake dispatch, refusal, and partial-result journey.
It rejects Maximize and any other native-smoke fixture argument.
.PARAMETER AgentSandboxKill
Uses two fixed Agent Sandbox cards. It verifies that leaving the focused Kill
Switch uninvoked dispatches nothing, then confirms one exact stop by keyboard.
The stopped card disappears. A second synthetic stop fails visibly, leaves its
card in place, and never dispatches Destroy.
.PARAMETER AgentSandboxMcpEnable
Uses a fresh Disabled Agent Sandboxes listener snapshot. Light declines the
per-launch enable dialog without dispatch. Dark confirms it, requires the
synthetic client configuration, and then disables the listener again. A fresh
process always starts Disabled because this fake stores no consent across launches.
.PARAMETER AgentOperationConsent
Dispatches synthetic Create, Execute, and Destroy requests through the shipped
AgentSandboxConsent and WinUiSandboxConsent path. It cancels every request,
checks the exact command and sandbox summary, proves Close is the safe default,
then confirms one Create and requires exactly one fake operation. No sandbox,
listener, WSLc session, or network is created.
.PARAMETER OwnedStartFailure
Opts into the owned-session fixture with a failing start in an already
compiled NativeSmoke payload. The argument cannot enable the fixture in a
production build; the metadata-only preflight still rejects production
payloads before launch.
.PARAMETER LateTermination
Opts into the owned-session fixture with a Terminated event raised on a
background thread after the default termination confirmation wait. The harness
proves the transient unknown outcome, automatic Stopped transition, cleared
recovery hint, and a dispatch-free Check state. The argument cannot enable the
fixture in a production build.
.PARAMETER RetainedReusablePlainClose
Waits for the fake retained PodWin state, then closes without opening the session
flyout. It cannot be combined with Maximize.
.PARAMETER RetainedReusableClose
Mirrors the retained-session Alt+M and Alt+F paths, cancels reconnect, then
closes immediately. It cannot be combined with Maximize.
.PARAMETER RetainedReusableSettingsClose
Runs the retained-session reconnect/cancel journey from the minimum-size Settings
page after selecting Light. It cannot be combined with Maximize.
.PARAMETER RetainedReusableCancelRaceClose
Cancels the retained-session reconnect dialog and requests close immediately,
before that operation settles. The close must be remembered, resume after the
operation settles, and exit within 10 seconds. It cannot be combined with Maximize.
.PARAMETER OffscreenPlacement
Seeds the in-memory settings of an already compiled NativeSmoke payload with a
saved window placement on a nonexistent monitor at (20000, 15000), then
asserts through Win32 that the window opens fully inside one monitor's work
area at no less than the effective minimum size (900 x 640 at the window's
DPI). It simulates a monitor change without touching display settings. The
argument cannot enable the fixture in a production build; the metadata-only
preflight still rejects production payloads before launch.
.PARAMETER LargeInventory
Opts into the 1,000-row inventory fixture in an already compiled NativeSmoke
payload. It never fails a read. The argument cannot enable the fixture in a
production build; the metadata-only preflight still rejects production
payloads before launch.
.PARAMETER LongSessionName
Opts into the NativeSmoke-only long session name fixture (a session whose
unbroken name ends in TAIL). It launches alone, at minimum window size, and
opens the Connect consent for that session without confirming it. The harness
asserts the exact value wraps at character boundaries and that TAIL stays inside
the dialog content viewport, then cancels. Any runtime read against it throws.
.PARAMETER ConsentPreview
Opts into the NativeSmoke-only consent preview fixture. The fake update feed
reports version 1.2.3 and records only check and download calls. The harness
opens the update download, restart, and startup confirmations, checks their
labels, badges, and command text, then declines restart and startup. Only the
download is confirmed. It never applies an update, never writes the Windows Run
key, and never touches Velopack or the network. It launches alone and at
minimum window size.
.PARAMETER UpdateRestart
Opts into a synthetic pending Direct update and accepts "Restart and apply".
The NativeSmoke fake records one apply-on-exit request, while the production
close and shutdown path must exit with code zero, no crash dialog, and no
remaining top-level windows. It never runs Velopack or uses the network, runs
alone, and cannot be combined with Maximize.
.PARAMETER UpdateRestartFailure
Opts into the NativeSmoke-only Direct update apply failure after an accepted
restart. The harness reaches the dark restart-failed dialog, verifies its
resource text and close button, captures it through PrintWindow when evidence
is requested, and requires a clean exit after Close. It runs alone and cannot
be combined with Maximize.
.PARAMETER MissingGuide
Copies the already compiled NativeSmoke payload into a fresh, exclusively
acquired PodWinMissingGuide-<id> directory under the user's temporary folder,
deletes only the copy's docs\user-guide.rst, reruns the payload gate on the
copy, and launches the copy with no launch argument. In Light and Dark it opens
the user guide, requires the read-failure status inside the dialog, initial
keyboard focus on the footer Close button, and Tab and Shift+Tab stops that
stay inside the dialog and never land on the empty guide panes. It then closes
with Esc and requires focus back on the opener and no runtime dispatch. The
source payload is never modified; only the owned copy is removed afterward.
.EXAMPLE
powershell -NoProfile -File .\tools\Test-Startup.ps1 -Executable .\artifacts\native-smoke\PodWin.exe -PrerequisiteRetry -Maximize
.NOTES
The -Language parameter and Assert-LanguageResources are implemented in this script,
but they are not currently invoked by GitHub Actions or the native VM lane.
#>
[CmdletBinding(DefaultParameterSetName = 'Startup')]
# Scenario switches stay plain: add a switch for a new scenario, then add any
# allowed pair to Resolve-NativeSmokeScenario; unrelated pairs are rejected.
# Shared modifiers and scoped options belong in the resolver's exclusion list.
param(
    [Parameter(Mandatory)]
    [string] $Executable,
    [ValidateRange(5, 120)]
    [int] $TimeoutSeconds = 30,
    [ValidatePattern('^[A-Za-z]{2,3}(-[A-Za-z0-9]{2,8})*$')]
    [string] $Language,
    [switch] $Maximize,
    [switch] $ContainerDetails,
    [switch] $ContainerActions,
    [switch] $ContainerStart,
    [switch] $PrerequisiteRetry,
    [switch] $Arm64,
    [switch] $RightToLeft,
    [ValidateSet('Saved', 'Unavailable')]
    [string] $CrashPreview,
    [ValidateSet('Dark', 'Light')]
    [string] $CrashPreviewAppearance = 'Dark',
    [switch] $OwnedSession,
    [switch] $EmptyPicker,
    [switch] $Events,
    [switch] $AltF4Close,
    [switch] $CloseWithDialog,
    [ValidateSet('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog', 'All')]
    [string] $CloseDialog = 'All',
    [ValidateSet('WmClose', 'AltF4', 'TitleBar', 'All')]
    [string] $CloseDialogPath = 'All',
    [ValidateRange(1, 100)]
    [int] $CloseDialogRepeatCount = 1,
    [switch] $CloseDialogOwnedSession,
    [switch] $CloseDialogFast,
    [switch] $ImagePull,
    [switch] $ImageTag,
    [switch] $Volumes,
    [switch] $ImageRemove,
    [switch] $ImagePrune,
    [switch] $AgentSandboxes,
    [switch] $RetainedStorage,
    [switch] $AgentSandboxKill,
    [switch] $AgentSandboxMcpEnable,
    [switch] $AgentOperationConsent,
    [switch] $OwnedStartFailure,
    [switch] $LateTermination,
    [switch] $RetainedReusablePlainClose,
    [switch] $RetainedReusableClose,
    [switch] $RetainedReusableSettingsClose,
    [switch] $RetainedReusableCancelRaceClose,
    [switch] $LargeInventory,
    [switch] $LongSessionName,
    [switch] $SecondInstance,
    [switch] $MinimumSize,
    [switch] $CommandPalette,
    [switch] $AccessKeyTips,
    [switch] $DialogGeometry,
    [switch] $PseudoLocale,
    [switch] $OffscreenPlacement,
    [switch] $TitleBar,
    [ValidateRange(1.0, 4.0)]
    [double] $ExpectDisplayScale,
    [switch] $ExpectHighContrast,
    [ValidateRange(1.0, 4.0)]
    [double] $ExpectTextScale,
    [switch] $ConsentPreview,
    [switch] $UpdateRestart,
    [switch] $UpdateRestartFailure,
    [switch] $MissingGuide,
    [string] $EvidenceDirectory
)

function Resolve-NativeSmokeScenario([System.Collections.IDictionary] $BoundParameters) {
    $nonScenarioParameters = @(
        'Executable', 'TimeoutSeconds', 'Language', 'Maximize', 'Arm64', 'RightToLeft',
        'ExpectDisplayScale', 'ExpectHighContrast', 'ExpectTextScale', 'EvidenceDirectory',
        'CrashPreviewAppearance', 'CloseDialog', 'CloseDialogPath',
        'CloseDialogRepeatCount', 'CloseDialogOwnedSession', 'CloseDialogFast')
    $boundScenarios = @(
        $BoundParameters.Keys |
            Where-Object { $_ -notin $nonScenarioParameters } |
            Sort-Object)

    $closeOptions = @(
        'CloseDialog', 'CloseDialogPath', 'CloseDialogRepeatCount',
        'CloseDialogOwnedSession', 'CloseDialogFast')
    $boundCloseOptions = @(
        $closeOptions | Where-Object { $BoundParameters.ContainsKey($_) })
    if ($boundCloseOptions.Count -gt 0 -and
        -not $BoundParameters.ContainsKey('CloseWithDialog')) {
        throw ("-{0} requires -CloseWithDialog." -f ($boundCloseOptions -join ', -'))
    }
    if ($BoundParameters.ContainsKey('CrashPreviewAppearance') -and
        -not $BoundParameters.ContainsKey('CrashPreview')) {
        throw '-CrashPreviewAppearance requires -CrashPreview.'
    }

    $scenarioKey = $boundScenarios -join '+'
    $combinedScenarios = @{
        'AgentSandboxes+MinimumSize' = 'AgentSandboxesMinimumSize'
        'LargeInventory+MinimumSize' = 'LargeInventoryMinimumSize'
        'AgentSandboxes+PseudoLocale' = 'AgentSandboxesPseudoLocale'
        'CommandPalette+PseudoLocale' = 'CommandPalettePseudoLocale'
        'ContainerActions+PseudoLocale' = 'ContainerActions'
        'ContainerDetails+PseudoLocale' = 'ContainerDetailsPseudoLocale'
        'EmptyPicker+OwnedSession' = 'OwnedSessionEmptyPicker'
        'ImagePull+PseudoLocale' = 'ImagePull'
        'MinimumSize+Volumes' = 'Volumes'
        'PseudoLocale+Volumes' = 'Volumes'
    }
    if ($combinedScenarios.ContainsKey($scenarioKey)) {
        return $combinedScenarios[$scenarioKey]
    }
    if ($boundScenarios.Count -eq 0) {
        return 'Startup'
    }
    if ($boundScenarios.Count -eq 1) {
        return $boundScenarios[0]
    }
    throw ("Invalid native smoke scenario combination: -{0}." -f
        ($boundScenarios -join ' -'))
}

$resolvedScenario = Resolve-NativeSmokeScenario $PSBoundParameters
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
if ($Language -ieq 'qps-ploc') { $PseudoLocale = $true }
if ($Language -and $Language -ine 'qps-ploc') {
    [xml]$projectXml = Get-Content -LiteralPath (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\src\PodWin.App\PodWin.App.csproj')).Path -Raw
    $approvedLocales = @(
        ($projectXml.SelectNodes('/Project/PropertyGroup/PodWinApprovedLocales') |
            ForEach-Object InnerText) -join ';' -split ';' |
            ForEach-Object { $_.Trim() } |
            Where-Object { $_ }
    )
    if ($approvedLocales -notcontains $Language) {
        throw "-Language '$Language' is not approved by PodWinApprovedLocales."
    }
}
if ($EvidenceDirectory -and -not [IO.Directory]::Exists($EvidenceDirectory)) {
    [Console]::Error.WriteLine(
        "-EvidenceDirectory '$EvidenceDirectory' does not exist; create it before running the harness.")
    exit 1
}
. (Join-Path $PSScriptRoot 'StartupDiagnostics.ps1')
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes

$process = $null
$window = $null
$stderr = $null
$secondProcess = $null
$failed = $false
$phase = 'compiled runtime preflight'
$crashPreviewDirectory = $null
$crashPreviewOwned = $false
$missingGuideDirectory = $null
$missingGuideOwned = $false
function Assert-Running {
    $process.Refresh()
    if ($process.HasExited) {
        throw "PodWin exited during $phase (exit code $($process.ExitCode))."
    }
}

function Wait-ForUi([scriptblock] $Condition, [string] $Description, [scriptblock] $TimeoutDiagnostic = $null) {
    $waitDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    while ([DateTime]::UtcNow -lt $waitDeadline) {
        Assert-Running
        $probeResult = & $Condition
        if ($probeResult) { return $probeResult }
        Start-Sleep -Milliseconds 200
    }
    if ($TimeoutDiagnostic) { & $TimeoutDiagnostic }
    [Console]::Error.WriteLine("Timed out waiting for $Description during $phase.")
    throw 'Native UI assertion timed out.'
}

function Write-ConnectButtonMissDiagnostic {
    Initialize-ForegroundDiagnostics
    $foreground = [PodWinSmoke.ForegroundDiagnostics]::GetForegroundWindow()
    $podWinForeground = $foreground -eq $process.MainWindowHandle
    $flyoutOpen = [bool] (Find-VisibleSessionFlyoutElement 'SessionFlyout')
    $topLevelPopupCount = 0
    try {
        $topLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Children,
            [System.Windows.Automation.Condition]::TrueCondition))
        foreach ($element in $topLevel) {
            try {
                if ($element -ne $window -and (Test-PodWinOwnedElement $element)) {
                    $topLevelPopupCount++
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] { }
        }
    }
    catch [System.Windows.Automation.ElementNotAvailableException] { }
    $connectButton = By-Id 'ConnectButton'
    $connectFound = [bool] $connectButton
    $connectOffscreen = if ($connectFound) { [bool] $connectButton.Current.IsOffscreen } else { $true }
    $connectEnabled = if ($connectFound) { [bool] $connectButton.Current.IsEnabled } else { $false }
    $windowState = '<unavailable>'
    try {
        $windowState = [string] $window.GetCurrentPattern(
            [System.Windows.Automation.WindowPattern]::Pattern).Current.WindowVisualState
    }
    catch [System.Windows.Automation.ElementNotAvailableException] { }
    [Console]::Error.WriteLine(
        "ConnectButtonMiss; PodWinForeground=$podWinForeground; FlyoutOpen=$flyoutOpen; TopLevelPopupCount=$topLevelPopupCount; ConnectButtonFound=$connectFound; ConnectButtonOffscreen=$connectOffscreen; ConnectButtonEnabled=$connectEnabled; WindowState=$windowState")
}

function Get-FilterEdit([string] $HostId, [string] $Name) {
    $filterHost = By-Id $HostId
    if (-not $filterHost) { return }
    if ($filterHost.GetSupportedPatterns() -contains [System.Windows.Automation.ValuePattern]::Pattern) {
        return $filterHost
    }
    $editCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Edit)
    $filterHost.FindAll([System.Windows.Automation.TreeScope]::Descendants, $editCondition) |
        Where-Object {
            $_.Current.Name -eq $Name -and
            $_.GetSupportedPatterns() -contains [System.Windows.Automation.ValuePattern]::Pattern
        } | Select-Object -First 1
}

function Test-UiElementUnavailable([System.Exception] $Exception) {
    $current = $Exception
    while ($current) {
        if ($current -is [System.Windows.Automation.ElementNotAvailableException]) { return $true }
        $current = $current.InnerException
    }
    $false
}

function Get-UiWindowProcessId([long] $WindowHandle) {
    $ownerProcessId = 0
    [void] [PodWinSmoke.ElementOwner]::GetWindowThreadProcessId(
        [System.IntPtr]::new($WindowHandle), [ref] $ownerProcessId)
    $ownerProcessId
}

function Get-UiRootElement {
    [System.Windows.Automation.AutomationElement]::RootElement
}

function Get-UiParentElement($Element) {
    [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)
}

if ('PodWinSmoke.ElementOwner' -as [type]) { } else {
    Add-Type -Namespace PodWinSmoke -Name ElementOwner -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
'@
}

# Mirrors RuntimeCapabilities.wslc305OnlySdkWindowsBuilds.
$wslc305OnlySdkHostBuilds = @(26100, 26200)

function Get-EnvironmentCapabilityExpectations([int] $HostBuild, [System.Runtime.InteropServices.Architecture] $HostArchitecture) {
    $sdkOwnerNotQualified = $wslc305OnlySdkHostBuilds -contains $HostBuild
    $nonX64 = $HostArchitecture -ne [System.Runtime.InteropServices.Architecture]::X64
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_DiscoveryInventory', $(if ($nonX64) { 'Discovery and inventory. Not qualified.' } else { 'Discovery and inventory. Supported on this PC.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_Logs', $(if ($nonX64) { 'Container logs. Not qualified.' } else { 'Container logs. Supported on this PC.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_OwnedImagePull', $(if ($nonX64) { 'Owned-session image pull. Not qualified.' } elseif ($sdkOwnerNotQualified) { 'Owned-session image pull. Not qualified.' } else { 'Owned-session image pull. Needs a confirmed running owner.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_OrdinaryContainerActions', $(if ($nonX64 -or $sdkOwnerNotQualified) { 'Ordinary container actions. Not qualified.' } else { 'Ordinary container actions. Supported on this PC.' })))
    Write-Output -NoEnumerate ([object[]] @('EnvironmentCapability_AgentSandboxCreation', $(if ($nonX64 -or $sdkOwnerNotQualified) { 'Agent sandbox creation. Not qualified.' } else { 'Agent sandbox creation. Supported on this PC.' })))
}

function Write-UiOwnershipLookupFailure([string] $Stage, [System.Exception] $Exception) {
    $innermost = $Exception
    while ($innermost.InnerException) { $innermost = $innermost.InnerException }
    $type = [string] $Exception.GetType().FullName
    $innerType = [string] $innermost.GetType().FullName
    if ($type.Length -gt 160) { $type = $type.Substring(0, 160) }
    if ($innerType.Length -gt 160) { $innerType = $innerType.Substring(0, 160) }
    $hResult = $Exception.HResult.ToString(
        'X8', [System.Globalization.CultureInfo]::InvariantCulture)
    [Console]::Error.WriteLine(
        "OwnershipLookupFailed; Stage=$Stage; Type=$type; InnerType=$innerType; HResult=0x$hResult")
}

function Test-PodWinOwnedElement($Element) {
    if ($null -eq $Element -or $null -eq $process) { return $false }
    try {
        if ($null -eq $Element.Current) { return $false }
        $processId = $Element.Current.ProcessId
        $windowHandle = $Element.Current.NativeWindowHandle
    }
    catch [System.Management.Automation.PipelineStoppedException] { throw }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { return $false }
        Write-UiOwnershipLookupFailure 'element' $_.Exception
        return $false
    }
    if ($processId -ne 0) {
        return $processId -eq $process.Id
    }

    try {
        if ($windowHandle -ne 0) {
            $ownerProcessId = Get-UiWindowProcessId $windowHandle
            if ($ownerProcessId -ne 0) {
                return $ownerProcessId -eq $process.Id
            }
        }
        $ancestor = $Element
        $root = Get-UiRootElement
        for ($walk = 0; $walk -lt 32; $walk++) {
            $ancestor = Get-UiParentElement $ancestor
            if ($null -eq $ancestor -or $ancestor.Equals($root)) { return $false }
            $ancestorProcessId = $ancestor.Current.ProcessId
            if ($ancestorProcessId -ne 0) {
                return $ancestorProcessId -eq $process.Id
            }
            $ancestorHandle = $ancestor.Current.NativeWindowHandle
            if ($ancestorHandle -ne 0) {
                $ownerProcessId = Get-UiWindowProcessId $ancestorHandle
                if ($ownerProcessId -ne 0) {
                    return $ownerProcessId -eq $process.Id
                }
            }
        }
    }
    catch [System.Management.Automation.PipelineStoppedException] { throw }
    catch {
        if (Test-UiElementUnavailable $_.Exception) { return $false }
        Write-UiOwnershipLookupFailure 'ancestor' $_.Exception
        return $false
    }
    return $false
}

function Set-UiValue([string] $AutomationId, [string] $Value, [string] $Description) {
    # Composite controls such as AutoSuggestBox host their editable ValuePattern on a child.
    $null = Wait-ForUi {
        try {
            $root = By-Id $AutomationId
            if (-not $root) { return }
            $editCondition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Edit)
            $candidates = @($root) + @($root.FindAll(
                [System.Windows.Automation.TreeScope]::Descendants, $editCondition))
            foreach ($candidate in $candidates) {
                $pattern = $null
                if (-not $candidate.Current.IsEnabled -or
                    -not $candidate.TryGetCurrentPattern(
                        [System.Windows.Automation.ValuePattern]::Pattern, [ref] $pattern) -or
                    $pattern.Current.IsReadOnly) { continue }
                $pattern.SetValue($Value)
                if ($pattern.Current.Value -ceq $Value) { return $candidate }
            }

        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } "$Description editable value"
}

function Continue-DefaultSessionSetup([string] $Description) {
    $setupTitle = Get-ExpectedUiText (Get-ResourceValue 'SessionSetupDialog.Title')
    $null = Wait-ForUi { Visible-Name $setupTitle } "$Description session setup"
    $name = Wait-ForUi { By-Id 'SessionSetupName' } "$Description session name"
    if (-not $name) { throw "$Description session setup did not expose its name control." }
    $null = Wait-ForUi { By-Id 'SessionSetupCpu' } "$Description CPU control"
    $null = Wait-ForUi { By-Id 'SessionSetupMemory' } "$Description memory control"
    Invoke-Button 'PrimaryButton'
}

function Get-UiDiagnosticItemStatus([string] $Id = 'PageTitle') {
    try {
        $element = By-Id $Id
        if ($element) {
            $status = [string] $element.Current.ItemStatus
            if (-not [string]::IsNullOrWhiteSpace($status)) { return $status }
        }
    }
    catch { }
    '<unavailable>'
}

function Write-WindowCloseDiagnostics([string] $Label) {
    $status = Get-UiDiagnosticItemStatus
    $match = [regex]::Match(
        $status, '(?:^|;)Close=(?<State>[^;]*)', [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    $state = if ($match.Success) { $match.Groups['State'].Value } else { '<unavailable>' }
    [Console]::Error.WriteLine("WindowCloseDiagnostic; Label=$Label; State=$state; ItemStatus=$status")
}

function Get-UiDiagnosticValue([scriptblock] $Read, [string] $Placeholder = '<unavailable>') {
    try {
        $value = & $Read
        if ($null -ne $value) {
            $text = ([string] $value) -replace '[\x00-\x1F\x7F;]', ' '
            if (-not [string]::IsNullOrWhiteSpace($text)) { return $text }
        }
    }
    catch { }
    $Placeholder
}

function Write-RowAuditFailure($Row, $Visible, $List, [string] $Reason, $RowHeightThreshold) {
    $details = $null
    try {
        if ($Row -and $Visible -eq $true) {
            $details = Find-DescendantByIdPrefix $Row 'ContainerDetails_'
        }
        elseif ($Row) {
            $details = Find-DescendantByIdPrefix $Row 'ContainerDetails_' -IncludeOffscreen
        }
    }
    catch { }
    $rowSafe = Get-UiDiagnosticValue { if ($Row) { [string]$Row.Current.AutomationId } } '<unavailable>'
    $visibleSafe = Get-UiDiagnosticValue { if ($null -ne $Visible) { [bool]$Visible } } '<unavailable>'
    $rowBoundsSafe = Get-UiDiagnosticValue { if ($Row) { $Row.Current.BoundingRectangle } } '<unavailable>'
    $rowHeightThresholdSafe = Get-UiDiagnosticValue {
        if ($null -ne $RowHeightThreshold) {
            ([double]$RowHeightThreshold).ToString([Globalization.CultureInfo]::InvariantCulture)
        }
    } '<unavailable>'
    $detailsBoundsSafe = Get-UiDiagnosticValue { if ($details) { $details.Current.BoundingRectangle } } '<unavailable>'
    $detailsOffscreenSafe = Get-UiDiagnosticValue { if ($details) { [bool]$details.Current.IsOffscreen } } '<unavailable>'
    $viewportSafe = Get-UiDiagnosticValue { if ($List) { $List.Current.BoundingRectangle } } '<unavailable>'
    $reasonSafe = Get-UiDiagnosticValue { $Reason } '<unavailable>'
    [Console]::Error.WriteLine(
        "RowAuditFailed; Row=$rowSafe; Visible=$visibleSafe; RowBounds=$rowBoundsSafe; DetailsBounds=$detailsBoundsSafe; DetailsOffscreen=$detailsOffscreenSafe; ListViewport=$viewportSafe; Reason=$reasonSafe; RowHeightThreshold=$rowHeightThresholdSafe")
}

function Select-Navigation([string] $Id, [string] $Label) {
    $state = [pscustomobject]@{
        ItemSeen = $false; Selects = 0; LastSelectAt = $null; RetryNoted = $false
    }
    try {
        $null = Wait-ForUi {
            try {
                $item = By-Id $Id
                if (-not $item) { return }
                $state.ItemSeen = $true
                $selection = $item.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern)
                if ($state.Selects -gt 0 -and $selection.Current.IsSelected) { return $item }
                if ($state.Selects -ge 2) { return }
                if ($state.LastSelectAt -and
                    ([DateTime]::UtcNow - $state.LastSelectAt).TotalMilliseconds -lt 1000) {
                    return
                }
                if ($state.LastSelectAt -and -not $state.RetryNoted) {
                    $diagnosticId = $Id -replace '[\r\n;]', ' '
                    $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
                    Write-Host "NOTE: NavigationRetry; Id=$diagnosticId; Phase=$diagnosticPhase"
                    $state.RetryNoted = $true
                }
                $state.LastSelectAt = [DateTime]::UtcNow
                $selection.Select()
                $state.Selects++
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "$Label selected"
    }
    catch {
        $diagnosticId = $Id -replace '[\r\n;]', ' '
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        if ($state.ItemSeen) {
            [Console]::Error.WriteLine("NavigationSelectionFailed; Id=$diagnosticId; Phase=$diagnosticPhase; Selects=$($state.Selects)")
        } else {
            [Console]::Error.WriteLine("NavigationItemMissingFailed; Id=$diagnosticId; Phase=$diagnosticPhase")
        }
        throw
    }
}

function Wait-ForUiOptional([scriptblock] $Condition, [int] $Milliseconds) {
    $optionalDeadline = [DateTime]::UtcNow.AddMilliseconds($Milliseconds)
    while ([DateTime]::UtcNow -lt $optionalDeadline) {
        Assert-Running
        $optionalResult = & $Condition
        if ($optionalResult) { return $optionalResult }
        Start-Sleep -Milliseconds 200
    }
    $null
}

function Find-Element([System.Windows.Automation.AutomationProperty] $Property, [string] $Value) {
    $condition = [System.Windows.Automation.PropertyCondition]::new($Property, $Value)
    return $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

# Controls hosted in the session flyout. They resolve only while the flyout is open (see Open-SessionFlyout).
$SessionFlyoutControlIds = @(
    'SessionPicker', 'DiscoverButton', 'ConnectButton', 'SwitchSessionButton', 'DisconnectButton', 'SessionFlyoutStatusBadge',
    'SessionCapabilityText', 'SessionFlyoutGuidance', 'OwnedSessionStatusText', 'OwnedSessionRecoveryText',
    'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton',
    'ObserveOwnedSessionButton', 'TerminateOwnedSessionButton', 'RemoveEmptySessionRoot', 'RuntimeText'
)

function By-Id([string] $Id) {
    if ($SessionFlyoutControlIds -contains $Id) {
        $flyoutElement = Find-VisibleSessionFlyoutElement $Id
        if ($flyoutElement) { return $flyoutElement }
    }
    Find-Element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) $Id
}

function InfoBar-Message([string] $Id, [string] $ExpectedName) {
    $bar = By-Id $Id
    if (-not $bar) { return $null }
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    @($bar.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition)) |
        Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -ceq $ExpectedName } |
        Select-Object -First 1
}

function By-Name([string] $Name) {
    Find-Element ([System.Windows.Automation.AutomationElement]::NameProperty) $Name
}

# Per-row Containers ids are "<prefix>_<full container id>" for valid hex ids, or "<prefix>_id-<hash>" otherwise (see ContainersViewModel.RowAutomationId), so rows match by prefix.
function Find-DescendantByIdPrefix($Root, [string] $Prefix, [switch] $IncludeOffscreen) {
    try {
        $all = @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition))
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        return
    }
    foreach ($element in $all) {
        try {
            $id = $element.Current.AutomationId
            if ($id -and $id.StartsWith($Prefix, [System.StringComparison]::Ordinal) -and
                ($IncludeOffscreen -or -not $element.Current.IsOffscreen)) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $null
}

function By-IdPrefix([string] $Prefix) {
    Find-DescendantByIdPrefix $window $Prefix
}

function Visible-Name([string] $Name) {
    $element = By-Name $Name
    if ($element -and -not $element.Current.IsOffscreen) { $element }
}

# The session flyout is a separate top-level popup owned by the PodWin process, so it is outside $window's subtree.
function Find-SessionFlyoutCondition([System.Windows.Automation.Condition] $Condition,
        [object[]] $TopLevel = $null) {
    try {
        $element = $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $Condition)
        if ($element) { return $element }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            return
        }
    }
    foreach ($popup in $topLevel) {
        try {
            if (-not (Test-PodWinOwnedElement $popup)) { continue }
            $element = $popup.FindFirst([System.Windows.Automation.TreeScope]::Subtree, $Condition)
            if ($element) { return $element }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    return $null
}

function Find-SessionFlyoutElement([string] $Id) {
    Find-SessionFlyoutCondition ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id))
}

function Find-SessionFlyoutByName([string] $Name) {
    Find-SessionFlyoutCondition ([System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name))
}

function Find-VisibleSessionFlyoutElement([string] $Id) {
    $element = Find-SessionFlyoutElement $Id
    if ($element -and -not $element.Current.IsOffscreen) { $element }
}

function Wait-ConsentPrimaryWithoutSessionFlyout([string] $Description) {
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } "$Description PrimaryButton"
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') {
        throw "$Description exposed SessionFlyout when its PrimaryButton first became available."
    }
    $primary
}

function Assert-StoppedOwnedSessionExitConsent([string] $Description) {
    $expected = Get-ResourceValue 'OwnedSessionExitStoppedExplanation'
    $explanation = Wait-ForUi {
        $element = By-Id 'ConsentExplanation'
        if ($element -and $element.Current.Name -ceq $expected) { $element }
    } "$Description stopped-session explanation"
    if ($explanation.Current.Name -clike '*may interrupt its workloads*') {
        throw "$Description claimed that releasing a stopped session may interrupt workloads."
    }
}

function Open-SessionFlyout {
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') { return }
    $button = Wait-ForUi {
        $element = By-Id 'SessionStatusButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled SessionStatusButton'
    Show-Element $button
    $invoke = $null
    $expand = $null
    $hasExpand = $button.TryGetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand)
    $hasInvoke = -not $hasExpand -and $button.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)
    if (-not $hasExpand -and -not $hasInvoke) {
        throw 'SessionStatusButton exposes neither ExpandCollapsePattern nor InvokePattern.'
    }
    # Expand can be dropped when the title bar has not yet taken focus, so retry while the button still reads Collapsed.
    $opened = $false
    for ($attempt = 1; $attempt -le 3 -and -not $opened; $attempt++) {
        try { $button.SetFocus() } catch { }
        if ($hasExpand) {
            if ($expand.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) { $expand.Expand() }
        } elseif ($attempt -eq 1) {
            $invoke.Invoke()
        }
        $opened = [bool] (Wait-ForUiOptional { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 2000)
    }
    try {
        $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'SessionFlyout after opening SessionStatusButton'
    } catch {
        $state = $button.Current.IsEnabled
        [Console]::Error.WriteLine("SessionStatusButton IsEnabled=$state; ExpandCollapseState=$(if ($expand) { $expand.Current.ExpandCollapseState } else { 'n/a' })")
        throw
    }
}

# The expanded session picker list is a popup outside $window's subtree, so search the window and PodWin's top-level popups.
function Find-PodWinPickerItem([object[]] $TopLevel = $null) {
    $roots = @($window)
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            return
        }
    }
    foreach ($popup in $topLevel) {
        try {
            if (Test-PodWinOwnedElement $popup) { $roots += $popup }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $listItems = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    foreach ($root in $roots) {
        try {
            $items = @($root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $listItems))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            continue
        }
        foreach ($item in $items) {
            try {
                if ($item.Current.Name.StartsWith('PodWin', [StringComparison]::Ordinal)) { return $item }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        }
    }
    $null
}

function Open-SessionPickerReady {
    Open-SessionFlyout
    $picker = By-Id 'SessionPicker'
    if (-not $picker) { throw 'The session picker is not present in the open flyout.' }
    if (-not $picker.Current.IsEnabled) {
        throw "The session picker is disabled: $($picker.Current.Name)."
    }
    $picker
}

function Assert-EmptySessionPicker(
    [string] $Description,
    [string] $TextResourceKey = 'SessionPickerNoExternalSessions',
    [switch] $CaptureDarkTheme
) {
    Open-SessionFlyout
    $resourceLanguage = if ($Language -and $Language -ine 'qps-ploc') { $Language } else { 'en-US' }
    $expected = Get-ExpectedUiText (Get-ResourceValue $TextResourceKey -Language $resourceLanguage)
    $expectedHeader = Get-ExpectedUiText (
        Get-ResourceValue 'SessionPickerHeaderText' -Language $resourceLanguage)
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Description SessionPicker"
    if ($picker.Current.IsEnabled) { throw "$Description SessionPicker must be disabled." }
    if ($picker.Current.Name -cne $expected) {
        throw "$Description SessionPicker name was '$($picker.Current.Name)', expected '$expected'."
    }
    if ($picker.Current.HelpText -cne $expected) {
        throw "$Description SessionPicker help was '$($picker.Current.HelpText)', expected '$expected'."
    }
    $pickerRect = $picker.Current.BoundingRectangle
    if ($pickerRect.IsEmpty) {
        throw "$Description SessionPicker is not visibly rendered."
    }
    $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Description SessionFlyout"
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $expected)
    $pickerIdentity = $picker.GetRuntimeId() -join ','
    $visibleText = @($picker)
    $visibleText += @($flyout.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $textCondition) | Where-Object {
            -not $_.Current.IsOffscreen -and
            -not $_.Current.BoundingRectangle.IsEmpty -and
            (($_.GetRuntimeId() -join ',') -ne $pickerIdentity)
        })
    if ($visibleText.Count -ne 1) {
        throw "$Description SessionPicker renders $($visibleText.Count) visible copies of '$expected', expected exactly one."
    }
    $header = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPickerHeader' } `
        "$Description SessionPicker header"
    if ($header.Current.Name -cne $expectedHeader -or
        $header.Current.BoundingRectangle.IsEmpty) {
        throw "$Description SessionPicker header is not visibly rendered."
    }
    $headerRect = $header.Current.BoundingRectangle
    if ($pickerRect.IntersectsWith($headerRect) -or $pickerRect.Top -lt $headerRect.Bottom) {
        throw "$Description SessionPicker box intersects its header."
    }
    $items = $picker.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))
    if ($items -and $items.Count -gt 0) {
        throw "$Description SessionPicker unexpectedly lists $($items.Count) sessions."
    }
    $appearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    } else {
        'Light'
    }
    $slug = ($Description -replace '[^A-Za-z0-9]+', '-').Trim('-').ToLowerInvariant()
    if ($EvidenceDirectory) {
        Save-DetailsScreenshot "session-picker-$slug-$($appearance.ToLowerInvariant())"
    }
    Write-Host "PASS: $Description SessionPicker shows one visible disabled placeholder inside the box and lists no owned session."

    if ($CaptureDarkTheme -and $EvidenceDirectory) {
        Close-SessionFlyout
        Set-DialogAppearance 'Dark'
        Assert-EmptySessionPicker "$Description Dark" -TextResourceKey $TextResourceKey
        Close-SessionFlyout
        Set-DialogAppearance $appearance
        Assert-EmptySessionPicker "$Description $appearance restored" -TextResourceKey $TextResourceKey
    }
}

function Close-SessionFlyout {
    $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
    if (-not $flyout) { return }
    Initialize-KeyboardInput
    $button = By-Id 'SessionStatusButton'
    $expand = $null
    $canCollapse = $button -and $button.TryGetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $expand) -and
        $expand.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed
    if ($canCollapse) {
        try {
            $expand.Collapse()
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    for ($i = 0; $i -lt 15 -and (Find-VisibleSessionFlyoutElement 'SessionFlyout'); $i++) {
        Start-Sleep -Milliseconds 200
    }
    if (Find-VisibleSessionFlyoutElement 'SessionFlyout') {
        # A stale UIA expand state may require the user's normal light-dismiss input as a fallback.
        try { $flyout.SetFocus() } catch { }
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    }
    $null = Wait-ForUi {
        $trigger = By-Id 'SessionStatusButton'
        $triggerExpand = $null
        $collapsed = -not $trigger -or
            -not $trigger.TryGetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern, [ref] $triggerExpand) -or
            $triggerExpand.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        if (-not (Find-VisibleSessionFlyoutElement 'SessionFlyout') -and $collapsed) { $true }
    } 'SessionFlyout closed after Escape and its trigger collapsed'
    $null = Wait-ForUi {
        $button = By-Id 'SessionStatusButton'
        $button -and $button.Current.IsEnabled
    } 'SessionStatusButton focusable after closing the flyout'
}

function Assert-SessionFlyoutFit([string] $Label) {
    $flyoutReopened = $false
    while ($true) {
        $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Label SessionFlyout visible"
        # The popup animates into place after UIA reports it; compare children only against a settled rectangle.
        $flyoutRect = $flyout.Current.BoundingRectangle
        $settleDeadline = [DateTime]::UtcNow.AddSeconds(5)
        do {
            Start-Sleep -Milliseconds 400
            $previousRect = $flyoutRect
            $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
            if (-not $flyout) { break }
            $flyoutRect = $flyout.Current.BoundingRectangle
        } while (($flyoutRect -ne $previousRect) -and [DateTime]::UtcNow -lt $settleDeadline)
        if ($flyout) { break }

        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        $foreground = [PodWinSmoke.Keyboard]::GetForegroundWindow()
        $foregroundClass = try {
            $foregroundElement = [System.Windows.Automation.AutomationElement]::FromHandle($foreground)
            if ($foregroundElement) { [string] $foregroundElement.Current.ClassName } else { '' }
        } catch { '' }
        $foregroundClass = $foregroundClass -replace '[\x00-\x1F\x7F;]', '_'
        if ([string]::IsNullOrWhiteSpace($foregroundClass)) { $foregroundClass = '<unavailable>' }
        if ($foreground -eq $process.MainWindowHandle) {
            [Console]::Error.WriteLine(
                "SessionFlyoutClosedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened")
            throw "$Label SessionFlyout closed while measuring."
        }
        [Console]::Error.WriteLine(
            "FlyoutDismissedFailed; ForegroundClass=$foregroundClass; ReopenAlreadyUsed=$flyoutReopened")
        if ($flyoutReopened) { throw "$Label SessionFlyout closed while measuring." }

        $flyoutReopened = $true
        Restore-PodWinForeground
        Open-SessionFlyout
    }
    if ($flyoutRect.IsEmpty -or $flyoutRect.Width -le 0 -or $flyoutRect.Height -le 0) {
        throw "$Label SessionFlyout has no positive bounds."
    }
    $windowRect = $window.Current.BoundingRectangle
    if (-not (Test-RectInside $flyoutRect $windowRect)) {
        throw "$Label SessionFlyout is outside the window bounds."
    }
    $scale = Get-NativeScale
    $captions = @('Minimize', 'Maximize', 'Restore', 'Close' | ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and -not $_.Current.BoundingRectangle.IsEmpty })
    if (-not $captions) { throw "$Label cannot measure the title-bar caption buttons." }
    $captionLeft = ($captions | ForEach-Object { $_.Current.BoundingRectangle.Left } |
        Measure-Object -Minimum).Minimum
    $captionRight = ($captions | ForEach-Object { $_.Current.BoundingRectangle.Right } |
        Measure-Object -Maximum).Maximum
    $captionGapDip = ($captionLeft - $flyoutRect.Right) / $scale.Rasterization
    $windowRightGapDip = ($windowRect.Right - $flyoutRect.Right) / $scale.Rasterization
    # $window is the outer Win32 rectangle; the native caption buttons end before its invisible resize border.
    $windowCaptionInsetDip = ($windowRect.Right - $captionRight) / $scale.Rasterization
    $expectedWindowRightGapDip =
        (($captionRight - $captionLeft) / $scale.Rasterization) + 16 + $windowCaptionInsetDip
    $captionPlacementInvalid = if ($RightToLeft) {
        $captionGapDip -lt 0
    }
    else {
        [Math]::Abs($captionGapDip - 16) -gt 2 -or
            [Math]::Abs($windowRightGapDip - $expectedWindowRightGapDip) -gt 2
    }
    if ($captionPlacementInvalid) {
        [Console]::Error.WriteLine(
            "SessionFlyoutPlacementFailed; Label=$Label; CaptionGapDip=$captionGapDip; WindowRightGapDip=$windowRightGapDip; ExpectedWindowRightGapDip=$expectedWindowRightGapDip")
        throw "$Label SessionFlyout is not docked 16 DIP before the caption buttons."
    }
    if ($RightToLeft) {
        $sessionButton = By-Id 'SessionStatusButton'
        if (-not $sessionButton) {
            [Console]::Error.WriteLine(
                "SessionFlyoutAnchorFailed; Label=$Label; SessionButton=missing; FlyoutRect=$flyoutRect")
            throw "$Label cannot measure the Session button for the right-to-left flyout anchor."
        }
        $sessionRect = $sessionButton.Current.BoundingRectangle
        $rtlExpectedLeadingGapDip = 16
        $rtlAnchorToleranceDip = 2
        $rtlVerticalToleranceDip = 16
        $rtlLeadingGapDip = ($sessionRect.Left - $flyoutRect.Left) / $scale.Rasterization
        $rtlVerticalGapDip = ($flyoutRect.Top - $sessionRect.Bottom) / $scale.Rasterization
        $leadingEdgeAligned =
            [Math]::Abs($rtlLeadingGapDip - $rtlExpectedLeadingGapDip) -le $rtlAnchorToleranceDip
        $belowSessionButton =
            $rtlVerticalGapDip -ge 0 -and $rtlVerticalGapDip -le $rtlVerticalToleranceDip
        if (-not ($leadingEdgeAligned -and $belowSessionButton)) {
            [Console]::Error.WriteLine(
                "SessionFlyoutAnchorFailed; Label=$Label; LeadingGapDip=$rtlLeadingGapDip; ExpectedLeadingGapDip=$rtlExpectedLeadingGapDip; LeadingToleranceDip=$rtlAnchorToleranceDip; VerticalGapDip=$rtlVerticalGapDip; VerticalToleranceDip=$rtlVerticalToleranceDip; FlyoutRect=$flyoutRect; SessionRect=$sessionRect")
            throw "$Label SessionFlyout is not anchored to the Session button in right-to-left."
        }
        Write-Host "PASS: $Label SessionFlyout is anchored to the Session button in right-to-left (LeadingGapDip=$rtlLeadingGapDip; ExpectedLeadingGapDip=$rtlExpectedLeadingGapDip; LeadingToleranceDip=$rtlAnchorToleranceDip; VerticalGapDip=$rtlVerticalGapDip; VerticalToleranceDip=$rtlVerticalToleranceDip; FlyoutRect=$flyoutRect; SessionRect=$sessionRect)."
    }
    Write-Host "PASS: $Label SessionFlyout is inside the window and its right edge clears the caption buttons by $captionGapDip DIP."
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Label SessionPicker inside SessionFlyout"
    # Flyout actions are collapsed (absent from UIA) when inapplicable, so each one is checked only when it is shown in this state.
    $actionIds = 'ConnectButton', 'SwitchSessionButton', 'ObserveOwnedSessionButton', 'DisconnectButton', 'CreateOwnedSessionButton',
        'ReconnectOwnedSessionButton', 'DiscoverButton', 'TerminateOwnedSessionButton',
        'SessionCapabilityText', 'SessionFlyoutGuidance'
    $checked = @{ SessionPicker = $picker }
    $actionTimeoutSeconds = $TimeoutSeconds
    try {
        $TimeoutSeconds = 5
        $null = Wait-ForUi {
            $checked.Clear()
            $checked['SessionPicker'] = $picker
            foreach ($actionId in $actionIds) {
                $action = Find-VisibleSessionFlyoutElement $actionId
                if ($action) { $checked[$actionId] = $action }
            }
            $checked.Count -gt 1
        } "$Label SessionFlyout action button visible"
    }
    catch {
        if ($_.Exception.Message -cne 'Native UI assertion timed out.') { throw }
        $foundActionIds = @($checked.Keys | Where-Object { $_ -ne 'SessionPicker' })
        $foundActionIdsText = if ($foundActionIds.Count -gt 0) { $foundActionIds -join ', ' } else { '<none>' }
        [Console]::Error.WriteLine(
            "SessionFlyoutActionsFailed; Looked=$($actionIds -join ', '); Found=$foundActionIdsText")
        throw "$Label SessionFlyout shows no action button to measure; expected at least one of (looked for): $($actionIds -join ', '); found: $foundActionIdsText."
    }
    finally {
        $TimeoutSeconds = $actionTimeoutSeconds
    }
    foreach ($id in $checked.Keys) {
        $element = $checked[$id]
        $bounds = $element.Current.BoundingRectangle
        if (-not (Test-RectInside $bounds $flyoutRect)) {
            Write-Host "MEASURED: $Label $id bounds=$($bounds.X),$($bounds.Y),$($bounds.Width),$($bounds.Height); flyout=$($flyoutRect.X),$($flyoutRect.Y),$($flyoutRect.Width),$($flyoutRect.Height)"
            throw "$Label $id bounds $bounds are not inside SessionFlyout bounds $flyoutRect."
        }
        # The flyout content scrolls within its MaxHeight; the control must be inside the nearest scroll viewer too.
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $viewer = $walker.GetParent($element)
        $viewerPattern = $null
        while ($viewer -and -not $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $viewerPattern)) {
            $viewer = $walker.GetParent($viewer)
        }
        if ($viewer -and -not (Test-RectInside $bounds $viewer.Current.BoundingRectangle)) {
            throw "$Label $id bounds $bounds are clipped by its scroll viewport $($viewer.Current.BoundingRectangle)."
        }
        Write-Host "PASS: $Label $id is fully inside SessionFlyout (bounds $bounds, flyout $flyoutRect)."
    }
    Assert-SessionFlyoutContentWidth $Label
}

# Panels and Borders have no UI Automation peer, so the content Grid is unreachable. Measure three reachable controls:
# the SessionFlyout presenter, the direct-child SessionFlyoutScroll that spans the content Grid, and the SessionPicker for its own cap.
function Assert-SessionFlyoutContentWidth([string] $Label) {
    if (-not ('PodWinSmoke.FlyoutDpi' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name FlyoutDpi -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr window);
'@
    }
    $contentCapDip = 420.0
    # Half a DIP of measurement tolerance on each stretched control.
    $contentMeasuredCapDip = $contentCapDip + 0.5
    $pickerCapDip = $contentCapDip + 0.5
    $presenterChromeMinPerSideDip = 16.0
    $presenterChromeMaxPerSideDip = 20.0
    $presenterChromeSymmetryToleranceDip = 1.0

    $presenter = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } "$Label SessionFlyout presenter visible"
    $content = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyoutScroll' } "$Label SessionFlyout content visible for width"
    $picker = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionPicker' } "$Label SessionPicker visible for width"
    $scale = [PodWinSmoke.FlyoutDpi]::GetDpiForWindow($process.MainWindowHandle) / 96.0
    $presenterRect = $presenter.Current.BoundingRectangle
    $contentRect = $content.Current.BoundingRectangle
    $presenterDip = $presenterRect.Width / $scale
    $contentDip = $contentRect.Width / $scale
    $pickerDip = $picker.Current.BoundingRectangle.Width / $scale
    $presenterBorderPaddingLeftDip = ($contentRect.Left - $presenterRect.Left) / $scale
    $presenterBorderPaddingRightDip = ($presenterRect.Right - $contentRect.Right) / $scale
    $presenterBorderPaddingDip = $presenterBorderPaddingLeftDip + $presenterBorderPaddingRightDip
    $presenterAllowanceDip = $contentCapDip + $presenterBorderPaddingDip
    $widthToleranceDip = 1.0
    $widthDetails = "Label=$Label; PresenterDip=$presenterDip; ContentDip=$contentDip; PickerDip=$pickerDip; BorderPaddingLeftDip=$presenterBorderPaddingLeftDip; BorderPaddingRightDip=$presenterBorderPaddingRightDip; BorderPaddingDip=$presenterBorderPaddingDip; ContentCapDip=$contentCapDip; PresenterAllowanceDip=$presenterAllowanceDip; ToleranceDip=$widthToleranceDip; Scale=$scale"
    if ($contentDip -gt $contentMeasuredCapDip) {
        [Console]::Error.WriteLine("SessionFlyoutContentWidthFailed; $widthDetails")
        throw "$Label SessionFlyout content is $contentDip DIP wide; the content cap is $contentCapDip DIP."
    }
    if ($pickerDip -gt $pickerCapDip) {
        [Console]::Error.WriteLine("SessionFlyoutPickerWidthFailed; $widthDetails")
        throw "$Label SessionPicker is $pickerDip DIP wide; the picker cap is $contentCapDip DIP."
    }
    if ($presenterBorderPaddingLeftDip -lt $presenterChromeMinPerSideDip -or
        $presenterBorderPaddingRightDip -lt $presenterChromeMinPerSideDip -or
        $presenterBorderPaddingLeftDip -gt $presenterChromeMaxPerSideDip -or
        $presenterBorderPaddingRightDip -gt $presenterChromeMaxPerSideDip -or
        [Math]::Abs($presenterBorderPaddingLeftDip - $presenterBorderPaddingRightDip) -gt $presenterChromeSymmetryToleranceDip) {
        [Console]::Error.WriteLine("SessionFlyoutChromeWidthFailed; $widthDetails")
        throw "$Label SessionFlyout presenter chrome is implausible: left $presenterBorderPaddingLeftDip DIP, right $presenterBorderPaddingRightDip DIP; expected $presenterChromeMinPerSideDip-$presenterChromeMaxPerSideDip DIP per side and at most $presenterChromeSymmetryToleranceDip DIP asymmetry."
    }
    if ($presenterDip -gt ($presenterAllowanceDip + $widthToleranceDip)) {
        [Console]::Error.WriteLine("SessionFlyoutPresenterWidthFailed; $widthDetails")
        throw "$Label SessionFlyout presenter is $presenterDip DIP wide; the measured border/padding is $presenterBorderPaddingDip DIP and the allowance is $presenterAllowanceDip DIP."
    }
    Write-Host "PASS: $Label SessionFlyout presenter is $presenterDip DIP wide (measured border/padding $presenterBorderPaddingDip DIP, allowance $presenterAllowanceDip + $widthToleranceDip DIP); content is $contentDip DIP wide and SessionPicker is $pickerDip DIP wide (cap $contentCapDip DIP, scale $scale)."
}

function Test-VisibleBounds(
    [System.Windows.Automation.AutomationElement] $Element,
    [System.Windows.Rect] $ViewportRect,
    [switch] $UseRoundingTolerance) {
    if (-not $Element -or $Element.Current.IsOffscreen -or $ViewportRect.IsEmpty) { return $false }
    $bounds = $Element.Current.BoundingRectangle
    return Test-BoundsInViewport $bounds $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance
}

function Test-BoundsInViewport(
    [System.Windows.Rect] $Bounds,
    [System.Windows.Rect] $Viewport,
    [switch] $UseRoundingTolerance) {
    if ($UseRoundingTolerance) { return Test-RectInside $Bounds $Viewport }
    -not $Bounds.IsEmpty -and $Bounds.Width -gt 0 -and $Bounds.Height -gt 0 -and
        $Bounds.Left -ge $Viewport.Left -and $Bounds.Top -ge $Viewport.Top -and
        $Bounds.Right -le $Viewport.Right -and $Bounds.Bottom -le $Viewport.Bottom
}

function Get-InventoryRowHeightThreshold([object[]] $Rows) {
    $maximumHeight = 0.0
    foreach ($row in $Rows) {
        $maximumHeight = [Math]::Max($maximumHeight, [double]$row.Current.BoundingRectangle.Height)
    }
    $maximumHeight
}

function Assert-VisibleBounds(
    [System.Windows.Automation.AutomationElement] $Element,
    [System.Windows.Rect] $ViewportRect,
    [string] $Description,
    [switch] $UseRoundingTolerance) {
    if (Test-VisibleBounds $Element $ViewportRect -UseRoundingTolerance:$UseRoundingTolerance) { return }
    $bounds = if ($Element) { $Element.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    $offscreen = if ($Element) { $Element.Current.IsOffscreen } else { $true }
    [Console]::Error.WriteLine("VisibleBoundsFailed; IsOffscreen=$offscreen; Bounds=$bounds; Viewport=$ViewportRect")
    throw "$Description must have positive, on-screen bounds wholly inside its viewport."
}

function Wait-VisiblePageContent([string] $Destination, [string] $Sentinel, [string] $Description) {
    $element = $null
    $discoveryDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $sentinelDeadline = $discoveryDeadline
    $cardDeadline = $discoveryDeadline
    while ([DateTime]::UtcNow -lt $sentinelDeadline) {
        Assert-Running
        $pageReady = By-Id $Sentinel
        if ($pageReady) {
            Scroll-ElementIntoView $pageReady "$Description sentinel"
            $pageReady = By-Id $Sentinel
            if ($pageReady) {
                $chain = Get-ViewportChain $pageReady { By-Id $Sentinel } $Description
                $candidate = $chain.Element
                $candidateBounds = $candidate.Current.BoundingRectangle
                if (-not $candidate.Current.IsOffscreen -and (Test-RectInside $candidateBounds $chain.Rect)) {
                    $element = $candidate
                    break
                }
            }
        }
        if (-not $element -and $Destination -eq 'Containers' -and
            [DateTime]::UtcNow -lt $cardDeadline) {
            foreach ($shellCardId in 'FirstRunSetupCard', 'RuntimeUnavailableActions') {
                $shellCard = By-Id $shellCardId
                if ($shellCard) {
                    Scroll-ElementIntoView $shellCard "$Description $shellCardId"
                    $shellCard = By-Id $shellCardId
                    if ($shellCard) {
                        $chain = Get-ViewportChain $shellCard { By-Id $shellCardId } "$Description $shellCardId"
                        $candidate = $chain.Element
                        $candidateBounds = $candidate.Current.BoundingRectangle
                        if (-not $candidate.Current.IsOffscreen -and (Test-RectInside $candidateBounds $chain.Rect)) {
                            $element = $candidate
                            break
                        }
                    }
                }
            }
        }
        if ($element) { break }
        Start-Sleep -Milliseconds 100
    }

    $source = if ($element) { $element.Current.AutomationId } else { $null }
    $bounds = if ($element) { $element.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    if (-not $element) {
        [Console]::Error.WriteLine("VisiblePageContentFailed; Destination=$Destination; Sentinel=$Sentinel; Bounds=$bounds")
        throw "$Description did not become visible after its bounded scroll attempt."
    }

    $source = if ($source) { $source } else { $Sentinel }
    $result = [pscustomobject]@{
        Element = $element
        Source = if ($source) { $source } else { $Sentinel }
        Bounds = $bounds
    }

    if ($Destination -eq 'Containers' -and $result.Source -ne $Sentinel) {
        if (By-Id 'ContainersConnectSession') {
            throw "Shell-gated Containers content exposed Connect action ContainersConnectSession."
        }
        foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
            if (By-Id $toolbarId) {
                throw "Shell-gated Containers content exposed toolbar control $toolbarId."
            }
        }
    }

    Write-Host "MEASURED: $Description satisfied by $($result.Source) bounds=$($result.Bounds)."
    $result.Element
}

function Get-InitialShellSnapshot {
    try {
        $title = By-Id 'PageTitle'
        if (-not $title -or $title.Current.IsOffscreen) { return }
        $windowBounds = $window.Current.BoundingRectangle
        if ($windowBounds.IsEmpty -or $windowBounds.Width -le 0 -or $windowBounds.Height -le 0) { return }
        if (-not (Test-VisibleBounds $title $windowBounds)) { return }
        $status = [string] $title.Current.ItemStatus
        $frame = [regex]::Match(
            $status, '(?:^|;)Frame=(?<Width>[0-9]+(?:\.[0-9]+)?)x(?<Height>[0-9]+(?:\.[0-9]+)?)',
            [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
        if (-not $frame.Success) { return }
        $frameWidth = [double]::Parse(
            $frame.Groups['Width'].Value, [Globalization.CultureInfo]::InvariantCulture)
        $frameHeight = [double]::Parse(
            $frame.Groups['Height'].Value, [Globalization.CultureInfo]::InvariantCulture)
        if ($frameWidth -le 0 -or $frameHeight -le 0) { return }
        $titleBounds = $title.Current.BoundingRectangle
        $values = @(
            $titleBounds.Left, $titleBounds.Top, $titleBounds.Width, $titleBounds.Height,
            $windowBounds.Left, $windowBounds.Top, $windowBounds.Width, $windowBounds.Height,
            $frameWidth, $frameHeight)
        $signature = ($values | ForEach-Object {
            [Math]::Round([double] $_, 2).ToString('0.##', [Globalization.CultureInfo]::InvariantCulture)
        }) -join ','
        [pscustomobject]@{
            Signature = $signature
            Title = $titleBounds
            Window = $windowBounds
            FrameWidth = $frameWidth
            FrameHeight = $frameHeight
            Status = $status
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
    }
}

function Wait-ForInitialShellReadiness {
    $state = [pscustomobject]@{
        LastSignature = $null
        StableSince = $null
        Last = $null
    }
    $ready = Wait-ForUi {
        $snapshot = Get-InitialShellSnapshot
        if (-not $snapshot) { return }
        $state.Last = $snapshot
        if ($snapshot.Signature -ne $state.LastSignature) {
            $state.LastSignature = $snapshot.Signature
            $state.StableSince = [DateTime]::UtcNow
            return
        }
        if (([DateTime]::UtcNow - $state.StableSince).TotalMilliseconds -ge 500) { $snapshot }
    } 'the PageTitle bounds, window bounds, and Frame status to remain stable after Root.Loaded'
    Write-Host "PASS: initial shell ready; PageTitle=$($ready.Title); Window=$($ready.Window); Frame=$($ready.FrameWidth)x$($ready.FrameHeight)"
    return $ready
}

function Get-InventoryViewport([string] $ItemStatus, [string] $Id) {
    $escapedId = [regex]::Escape($Id)
    $pattern = "(?:\||;Scrolls=)$escapedId/ScrollViewer:Viewport=(?<Width>[0-9]+(?:\.[0-9]+)?)x(?<Height>[0-9]+(?:\.[0-9]+)?),"
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return }
    $width = [double]::Parse($match.Groups['Width'].Value, [Globalization.CultureInfo]::InvariantCulture)
    $height = [double]::Parse($match.Groups['Height'].Value, [Globalization.CultureInfo]::InvariantCulture)
    if ($width -le 0 -or $height -le 0) { return }
    [pscustomobject]@{ Width = $width; Height = $height }
}

function Get-InventoryOffset([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:[^|;]*?,Offset=(?<H>[^x,]+)x(?<V>[^,]+),Scrollable="
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $offset = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $offset)) { return $offset }
    return $null
}

function Get-InventoryScrollableHeight([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:[^|;]*?,Offset=[^x,]+x[^,]+,Scrollable=[^x,]+x(?<V>[^|;]+)"
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $scrollable = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $scrollable)) { return $scrollable }
    return $null
}

function Get-InventoryExtentHeight([string] $ItemStatus, [string] $Id) {
    $pattern = "$([regex]::Escape($Id))/ScrollViewer:Viewport=[^,]+,Extent=[^x,]+x(?<V>[^,]+),Offset="
    $match = [regex]::Match($ItemStatus, $pattern, [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $extent = 0.0
    if ([double]::TryParse($match.Groups['V'].Value, [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture, [ref] $extent)) { return $extent }
    return $null
}

function Assert-InventoryViewport([string] $Id) {
    $list = Wait-ForUi { By-Id $Id } "$Id inventory list"
    Assert-VisibleBounds $list $window.Current.BoundingRectangle "$Id list"
    $inventoryState = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title) {
            $status = $title.Current.ItemStatus
            $viewport = Get-InventoryViewport $status $Id
            if ($viewport) { [pscustomobject]@{ Status = $status; Viewport = $viewport } }
        }
    } "positive inventory viewport for $Id"
    $status = $inventoryState.Status
    $viewport = $inventoryState.Viewport
    Assert-VisibleBounds $list $window.Current.BoundingRectangle "$Id list"
    Write-Host "PASS: $Id scroll viewport=$($viewport.Width)x$($viewport.Height); $status"
    return $list
}

# Before a session is connected the inventory ListView is collapsed and its EmptyStateView host is shown instead.
function Assert-InventoryOrEmptyState([string] $ListId, [string] $EmptyStateId) {
    $inventoryMode = Wait-ForUi {
        if (By-Id $ListId) { 'list' }
        elseif (By-Id $EmptyStateId) { 'empty' }
    } "$ListId list or $EmptyStateId empty state"
    if ($inventoryMode -eq 'list') { return Assert-InventoryViewport $ListId }
    Write-Host "PASS: $EmptyStateId is shown while $ListId has no items."
    return $null
}

function Assert-RowAccessibleName($List, [string] $ChildName, [string] $Expected, [string] $RecordType, [string] $Description) {
    # The row's UIA Name must be the formatted summary, not the record ToString() that the ListView fell back to.
    $row = Wait-ForUi {
        $childCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $ChildName)
        Get-ListItems $List |
            Where-Object { $_.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $childCondition) } |
            Select-Object -First 1
    } "$Description list item containing '$ChildName'"
    $actual = $row.Current.Name
    if ($actual.StartsWith($RecordType, [StringComparison]::Ordinal) -or $actual -cne $Expected) {
        throw "$Description name was '$actual', expected '$Expected'."
    }
    Write-Host "PASS: $Description name='$actual'"
}

function Show-Element($Element) {
    if ($Element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $Element.SetFocus()
}

function Scroll-ElementIntoView($Element, [string] $Description) {
    if ($null -eq $Element) { throw "$Description could not be realized before scrolling." }
    $supported = @($Element.GetSupportedPatterns())
    $scrollPattern = $supported | Where-Object {
        $_ -and (($_.ToString() -match 'ScrollItem') -or ($_.ProgrammaticName -match 'ScrollItem'))
    } | Select-Object -First 1
    if ($scrollPattern) {
        try {
            $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
            return
        }
        catch {
            try {
                $Element.GetCurrentPattern($scrollPattern).ScrollIntoView()
                return
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        }
    }
    Write-Host "$Description has no ScrollItemPattern; bounds=$($Element.Current.BoundingRectangle)"
}

function Assert-RawIso8601Timestamp([string] $Raw, [string] $Expected) {
    if ($Raw -notmatch '^\d{4}-\d{2}-\d{2}T\d{2}:\d{2}:\d{2}(?:\.\d+)?(?:Z|[+-]\d{2}:\d{2})$') {
        throw "Container Created raw value was '$Raw', not an ISO-8601 timestamp."
    }
    if ($Raw -cne $Expected) {
        throw "Container Created raw value was '$Raw', expected '$Expected'."
    }
}

function Resolve-OverviewElement([scriptblock] $Find, $Card, [string] $Description) {
    Scroll-ElementIntoView $Card $Description
    $element = & $Find
    if ($element) {
        Scroll-ElementIntoView $element $Description
        $element = & $Find
        if ($null -ne $element) { return $element }
        throw "$Description disappeared after scrolling it into the viewport."
    }
    $parent = $Card
    for ($depth = 0; $depth -lt 12 -and $parent; $depth++) {
        try {
            $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($parent)
        } catch { break }
        $scroll = $null
        if ($parent -and $parent.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
                $scroll.Current.VerticallyScrollable) {
            $positions = if ($Description -like 'Runtime*' -or $Description -like '*Runtime*') {
                @(0)
            } else {
                @(0, 10, 20, 30, 40, 50, 60, 70, 80, 90, 100)
            }
            foreach ($position in $positions) {
                $scroll.SetScrollPercent(
                    [System.Windows.Automation.ScrollPattern]::NoScroll,
                    $position)
                Start-Sleep -Milliseconds 75
                $element = & $Find
                if ($element) { break }
            }
            break
        }
    }
    if ($null -eq $element) {
        $element = & $Find
    }
    if ($null -eq $element) {
        throw "$Description was not realized while stepping through its overview card."
    }
    Scroll-ElementIntoView $element $Description
    $element = & $Find
    if ($null -eq $element) {
        throw "$Description disappeared after scrolling it into the viewport."
    }
    return $element
}

function Assert-StatusText($Element, [System.Windows.Rect] $Viewport, [string] $Description) {
    if ($Element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $Element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        $null = Wait-ForUi { Test-VisibleBounds $Element $Viewport } "visible $Description"
        Assert-VisibleBounds $Element $Viewport $Description
    } else {
        Write-Host "$Description has no ScrollItemPattern; text='$($Element.Current.Name)'; bounds=$($Element.Current.BoundingRectangle)"
    }
}

function By-NamePrefix([string] $Prefix) {
    $exact = By-Name $Prefix
    if ($exact) { return $exact }
    $text = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text) |
        Where-Object { $_.Current.Name.StartsWith($Prefix, [StringComparison]::Ordinal) } |
        Select-Object -First 1
}

function Assert-SessionStatusName([string] $Expected) {
    # Exact match: a prefix would also accept "Connected to X; inventory not current" or an appended attention sentence.
    # The status summary is the UIA Name of SessionStatusButton in the title bar; the flyout does not need to be open.
    $name = (Get-ExpectedUiText (Get-ResourceValue 'ShellSessionStatusName')) -f $Expected
    $observed = '<missing>'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        Assert-Running
        $statusButton = By-Id 'SessionStatusButton'
        if ($statusButton) {
            $observed = $statusButton.Current.Name
            if ([string]::Equals($observed, $name, [StringComparison]::Ordinal)) {
                Write-Host "PASS: session status button name is '$name' during $phase."
                return
            }
        }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Write-Host "OBSERVED: session status button name '$observed' during $phase; expected '$name'."
    throw "Session status button expected the name '$name' during $phase, but observed '$observed'."
}

function Save-ShellStatusScreenshots([string] $Name, [string] $Expected) {
    if (-not $EvidenceDirectory) { return }
    $returnPhase = $phase
    $priorAppearance = if (Test-Path variable:script:dialogAppearance) { $script:dialogAppearance } else { $null }
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        $script:phase = "$returnPhase ($($theme.ToLowerInvariant()) status capture)"
        (Wait-ForUi { By-Id 'NavigateContainers' } "Containers navigation ($theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-SessionStatusName $Expected
        $containersTitle = Get-ExpectedUiText (Get-ResourceValue 'ShellNavContainers.Content')
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq $containersTitle
        } "Containers title ($theme)"
        Close-SessionFlyout
        $null = Wait-InViewport { By-Id 'SessionStatusButton' } "the session status button ($theme)"
        # The theme and page transitions animate after UIA settles; capture only the finished frame.
        Start-Sleep -Milliseconds 1200
        Save-DetailsScreenshot "$Name-$($theme.ToLowerInvariant())"
    }
    # Later journey steps (for example themed dialog geometry) depend on the appearance chosen before the captures.
    if ($priorAppearance -and $priorAppearance -ne 'Dark') {
        Set-DialogAppearance $priorAppearance
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation after status captures').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-SessionStatusName $Expected
    }
    $script:phase = $returnPhase
}

function Invoke-Button([string] $Id, [switch] $Popup, [switch] $DialogFooter, [switch] $Prefix) {
    $lookup = {
        if ($Prefix) { By-IdPrefix $Id; return }
        if (-not $DialogFooter) { By-Id $Id; return }
        $tabs = By-Id 'ContainerDetailsTabs'
        if (-not $tabs) { $tabs = By-Id 'ImageDetailsTabs' }
        if ($tabs) {
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
            try {
                $tabsBottom = $tabs.Current.BoundingRectangle.Bottom
                $candidates = @($window.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $condition))
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                return
            }
            foreach ($candidate in $candidates) {
                try {
                    if ($candidate.Current.ControlType -eq [System.Windows.Automation.ControlType]::Button -and
                        (Test-VisibleBounds $candidate $window.Current.BoundingRectangle) -and
                        $candidate.Current.BoundingRectangle.Top -ge $tabsBottom) { return $candidate }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            }
        }
    }
    # Flyout-hosted controls live in a separate popup window, so they follow the popup bounds rules.
    $isPopup = $Popup -or ($SessionFlyoutControlIds -contains $Id)
    $button = Wait-ForUi { $element = & $lookup; if ($element -and $element.Current.IsEnabled) { $element } } $Id
    if ($isPopup) {
        if ($button.Current.ControlType -ne [System.Windows.Automation.ControlType]::MenuItem) {
            Show-Element $button
        }
        $button = Wait-ForUi {
            $element = & $lookup
            if ($element) {
                $bounds = $element.Current.BoundingRectangle
                # Native flyouts may extend outside their owner window.
                if ((Test-PodWinOwnedElement $element) -and -not $element.Current.IsOffscreen -and
                    $bounds.Width -gt 0 -and $bounds.Height -gt 0) { $element }
            }
        } "$Id visible after focus request"
        Write-Host "Popup $Id bounds=$($button.Current.BoundingRectangle); owner=$($window.Current.BoundingRectangle)"
    }
    else {
        Show-Element $button
        if ($button.Current.ControlType -eq [System.Windows.Automation.ControlType]::Hyperlink) {
            # Reacquire and retry the owning ScrollViewer while the expanded About section settles. HyperlinkButton
            # does not expose ScrollItemPattern, so one SetFocus call can leave it clipped after an expander animation.
            $button = Wait-InViewport {
                $element = & $lookup
                if ($element -and $element.Current.IsEnabled) { $element }
            } "$Id visible after focus request"
        }
        else {
            $button = Wait-ForUi {
                $element = & $lookup
                if ($element -and (Test-VisibleBounds $element $window.Current.BoundingRectangle)) { $element }
            } "$Id visible after focus request"
        }
        Assert-VisibleBounds $button $window.Current.BoundingRectangle "$Id button"
    }
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Invoke-NamedButton([string] $Name) {
    $button = Wait-ForUi {
        $element = By-Name $Name
        if ($element -and $element.Current.IsEnabled) { $element }
    } "enabled $Name"
    Show-Element $button
    $null = Wait-ForUi { Test-VisibleBounds $button $window.Current.BoundingRectangle } "visible $Name"
    $button.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Assert-Calls([int] $Count, [string] $Trace) {
    # Exact ordered fake gate/runtime calls, stable for a settle window.
    $prefix = "NativeSmoke;Reads=$Count;Trace=$Trace;Theme="
    $state = [pscustomobject]@{ LastActual = $null }
    try {
        $null = Wait-ForUi {
            try {
                $title = By-Id 'PageTitle'
                if ($title) {
                    $state.LastActual = $title.Current.ItemStatus
                    if ($state.LastActual.StartsWith($prefix, [StringComparison]::Ordinal)) { $title }
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "exactly $Count fake inventory calls after trace $Trace"
        Start-Sleep -Milliseconds 1000
        Assert-Running
        $status = Wait-ForUi {
            try {
                $title = By-Id 'PageTitle'
                if ($title) {
                    $state.LastActual = $title.Current.ItemStatus
                    $state.LastActual
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "exactly $Count fake inventory calls to remain settled after trace $Trace"
        if (-not $status.StartsWith($prefix, [StringComparison]::Ordinal)) {
            throw 'Fake runtime calls changed after the expected state settled.'
        }
    } catch {
        [Console]::Error.WriteLine("Expected=$prefix; Actual=$($state.LastActual)")
        throw
    }
}

function Wait-ForAboutRevealElement(
    [string] $Id,
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [string] $Description,
    [int] $MaximumMilliseconds = 1000) {
    $previousBounds = $null
    $stableCount = 0
    do {
        Assert-Running
        $candidate = By-Id $Id
        if ($candidate) {
            $chain = Get-ViewportChain $candidate
            if ((Test-VisibleBounds $candidate $chain.Rect) -and
                ($ExpandedObserved.ElapsedMilliseconds -le $MaximumMilliseconds)) {
                $bounds = $candidate.Current.BoundingRectangle
                if ($null -ne $previousBounds -and $previousBounds.Equals($bounds)) {
                    $stableCount++
                }
                else {
                    $stableCount = 1
                }
                $previousBounds = $bounds
                if ($stableCount -ge 3) { return $candidate }
            }
            else {
                $previousBounds = $null
                $stableCount = 0
            }
        }
        else {
            $previousBounds = $null
            $stableCount = 0
        }
        $remaining = $MaximumMilliseconds - $ExpandedObserved.ElapsedMilliseconds
        if ($remaining -le 0) { break }
        Start-Sleep -Milliseconds ([int][Math]::Min(50, $remaining))
    } while ($ExpandedObserved.ElapsedMilliseconds -le $MaximumMilliseconds)
    throw "$Description was not visible within $MaximumMilliseconds ms of Expanded being observed " +
        "(elapsed=$($ExpandedObserved.ElapsedMilliseconds) ms)."
}

function Save-AboutScreenshotAtHead([string] $Name) {
    if (-not $EvidenceDirectory) { return }
    $root = Join-Path $PSScriptRoot '..'
    $stagedHeadFile = Join-Path $root 'podwin-smoke-head.txt'
    $command = Get-Command git.exe -ErrorAction SilentlyContinue
    if ($command) {
        Push-Location -LiteralPath $root
        try {
            $resolvedHead = (& $command.Source rev-parse HEAD 2>$null).Trim()
            if ($LASTEXITCODE -ne 0 -or $resolvedHead -cnotmatch '^[0-9a-f]{40}$') {
                throw 'Could not identify the committed head for the About screenshot.'
            }
        }
        finally { Pop-Location }
    }
    else {
        if (-not (Test-Path -LiteralPath $stagedHeadFile -PathType Leaf)) {
            throw 'Could not identify the committed head for the About screenshot.'
        }
        $fileHead = Get-Content -LiteralPath $stagedHeadFile -Raw
        $resolvedHead = if ($null -eq $fileHead) { $null } else { $fileHead.Trim() }
        if (-not $resolvedHead -or $resolvedHead -cnotmatch '^[0-9a-f]{40}$') {
            throw 'Could not identify the committed head for the About screenshot.'
        }
    }
    $headSha = $resolvedHead.Substring(0, 12)
    Save-DetailsScreenshot "settings-about-expanded-$headSha-$Name"
}

function Assert-AboutPublisherAttributionVisible(
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [int] $MaximumMilliseconds = 1000) {
    $attribution = Wait-ForAboutRevealElement 'AboutPublisherAttribution' `
        $ExpandedObserved 'About MightyB publisher attribution' $MaximumMilliseconds
    $chain = Get-ViewportChain $attribution
    Assert-VisibleBounds $attribution $chain.Rect 'About MightyB publisher attribution'
    $resourcePath = Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw'
    $resources = [xml](Get-Content -LiteralPath $resourcePath -Raw)
    $expectedText = $resources.SelectSingleNode(
        "/root/data[@name='AboutPublisherAttribution.Text']/value").InnerText
    $actualText = $attribution.Current.Name
    if ([string]::IsNullOrWhiteSpace($expectedText)) {
        throw 'About publisher attribution resource text is empty.'
    }
    if (-not [string]::Equals($actualText, $expectedText, [StringComparison]::Ordinal)) {
        throw "About publisher attribution text was '$actualText'; expected '$expectedText'."
    }
    Write-Host ("PASS: AboutPublisherAttribution is visible within the Settings viewport: " +
        "'$actualText' ($($ExpandedObserved.ElapsedMilliseconds) ms after Expanded observed).")
}

function Assert-AboutSetupVisibleWithoutScroll(
    [string] $Theme,
    [Diagnostics.Stopwatch] $ExpandedObserved,
    [int] $MaximumMilliseconds = 1000) {
    if (-not $ExpandedObserved) { $ExpandedObserved = [Diagnostics.Stopwatch]::StartNew() }
    $link = Wait-ForAboutRevealElement 'AboutWslcSetupLink' $ExpandedObserved `
        "$Theme About Official Microsoft WSLc setup link" $MaximumMilliseconds
    $chain = Get-ViewportChain $link
    Assert-VisibleBounds $link $chain.Rect "$Theme About Official Microsoft WSLc setup link"
    $linkId = Get-UiDiagnosticValue { $link.Current.AutomationId }
    Write-Host ("PASS: $Theme About expansion brought $linkId wholly into view without scrolling it " +
        "in $($ExpandedObserved.ElapsedMilliseconds) ms after Expanded observed " +
        "(bound=$MaximumMilliseconds ms).")
}

function Assert-AboutSetupVisibleWithReleaseNotesOpen {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander for S4'
    $sectionPattern = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    $notes = Wait-ForUi { By-Id 'AboutReleaseNotes' } 'About Release notes expander for S4'
    $notesPattern = $notes.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    try {
        $notesPattern.Expand()
        $null = Wait-ForUi {
            $notesPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Expanded
        } 'About Release notes expanded for S4'
        $sectionPattern.Collapse()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        } 'Settings About collapsed for S4'
        Set-SettingsScrollTop
        $sectionPattern.Expand()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Expanded
        } 'Settings About re-expanded for S4'
        $expandedObserved = [Diagnostics.Stopwatch]::StartNew()
        Assert-AboutSetupVisibleWithoutScroll 'S4 Release notes open' $expandedObserved 2000
    }
    finally {
        if ($notesPattern.Current.ExpandCollapseState -eq
            [System.Windows.Automation.ExpandCollapseState]::Expanded) {
            $notesPattern.Collapse()
            $null = Wait-ForUi {
                $notesPattern.Current.ExpandCollapseState -eq
                    [System.Windows.Automation.ExpandCollapseState]::Collapsed
            } 'About Release notes collapsed after S4'
        }
    }
}

function Assert-AboutRevealHonorsUserScrollWithinOneSecond {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander for user-scroll check'
    $sectionPattern = $section.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($sectionPattern.Current.ExpandCollapseState -ne
        [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        $sectionPattern.Collapse()
        $null = Wait-ForUi {
            $sectionPattern.Current.ExpandCollapseState -eq
                [System.Windows.Automation.ExpandCollapseState]::Collapsed
        } 'Settings About collapsed for user-scroll check'
    }
    Set-SettingsScrollTop
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $sectionPattern.Expand()
    Start-Sleep -Milliseconds 750
    $from = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    if ($from -lt 0.1) {
        throw "Settings About expansion did not scroll enough for the user-scroll check; percent=$from%."
    }
    $scroll = Get-SettingsScrollPattern
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi {
        $percent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
        $percent -lt $from - 0.1
    } 'the Settings scroller to move up during About expansion'
    $to = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    $stableUntil = $timer.ElapsedMilliseconds + 2000
    while ($timer.ElapsedMilliseconds -lt $stableUntil) {
        $percent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
        if ([Math]::Abs($percent - $to) -gt 0.25) {
            throw "Settings reveal snapped back after user scroll: from=$from%; to=$to%; later=$percent%."
        }
        Start-Sleep -Milliseconds 50
    }
    Write-Host ("PASS: Settings honored user scroll within 1 s of About expansion " +
        ('({0:F2}% -> {1:F2}%, stable).' -f $from, $to))
}

function Get-SettingsScrollPattern {
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'Settings About expander'
    foreach ($viewer in (Get-ViewportChain $section).Viewers) {
        $scroll = $null
        if ($viewer.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
            return $scroll
        }
    }
    throw 'Settings About expander has no ScrollViewer ancestor.'
}

function Get-SettingsScrollPercent($Scroll) {
    if ($Scroll.Current.VerticallyScrollable) {
        return $Scroll.Current.VerticalScrollPercent
    }
    return 0
}

function Assert-AboutRevealHasNoCompetingAnimation {
    $settingsPath = Join-Path $PSScriptRoot '..\src\PodWin.App\SettingsPage.xaml.cs'
    $settings = Get-Content -LiteralPath $settingsPath -Raw
    $aboutBranch = $settings.IndexOf(
        'if (ReferenceEquals(section, SettingsAboutDetails))', [StringComparison]::Ordinal)
    $genericQueue = $settings.IndexOf(
        'QueueExpandedSectionIntoView(section, 4);', $aboutBranch, [StringComparison]::Ordinal)
    if ($aboutBranch -lt 0 -or $genericQueue -le $aboutBranch -or
        $settings.Substring($aboutBranch, $genericQueue - $aboutBranch).Contains('StartBringIntoView')) {
        throw 'The About expander reveal competes with StartBringIntoView.'
    }
    if ($settings.Contains('bringExpandedAboutIntoView') -or
        $settings.Contains('AboutContent_SizeChanged')) {
        throw 'The About expander reveal retained a stale SizeChanged flag.'
    }
    if (-not $settings.Substring(
        $aboutBranch, $genericQueue - $aboutBranch).Contains('return;')) {
        throw 'The About expander reveal must bypass the generic animated bring-into-view path.'
    }
    $aboutRevealStart = $settings.IndexOf(
        'private void QueueAboutExpansionTargetIntoView', [StringComparison]::Ordinal)
    $genericMethod = $settings.IndexOf(
        'private void QueueExpandedSectionIntoView', $aboutRevealStart, [StringComparison]::Ordinal)
    if ($aboutRevealStart -lt 0 -or $genericMethod -le $aboutRevealStart -or
        $settings.Substring($aboutRevealStart, $genericMethod - $aboutRevealStart).
            Contains('StartBringIntoView')) {
        throw 'The About reveal contains a competing StartBringIntoView call.'
    }
}

function Set-SettingsScrollTop {
    $scroll = Get-SettingsScrollPattern
    if ($scroll.Current.VerticallyScrollable) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    }
    $null = Wait-ForUi {
        [Math]::Abs((Get-SettingsScrollPercent (Get-SettingsScrollPattern))) -lt 0.1
    } 'the Settings scroller at 0%'
}

function Wait-ForSettingsLayoutToSettle(
    [string] $Description,
    [int] $MinimumStableMilliseconds = 250,
    [int] $MaximumMilliseconds = 3000,
    [scriptblock] $Clock = $null) {
    $textScale = [Math]::Max(1.0, (Get-NativeScale).Text)
    $MaximumMilliseconds = [int][Math]::Min(
        10000, [Math]::Ceiling($MaximumMilliseconds * $textScale))
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $startMilliseconds = if ($null -ne $Clock) {
        [int64](& $Clock)
    } else {
        $timer.ElapsedMilliseconds
    }
    $stableTimer = $null
    $previousAboutBounds = $null
    $previousPickerBounds = $null
    $previousScrollPercent = $null
    $lastSnapshot = '<none>'
    do {
        $about = By-Id 'SettingsAboutDetails'
        $picker = By-Id 'SettingsAppearancePicker'
        $scroll = Get-SettingsScrollPattern
        if ($about -and $picker -and $scroll) {
            $aboutBounds = $about.Current.BoundingRectangle
            $pickerBounds = $picker.Current.BoundingRectangle
            $scrollPercent = Get-SettingsScrollPercent $scroll
            if (-not $aboutBounds.IsEmpty -or -not $pickerBounds.IsEmpty) {
                $lastSnapshot = "{0}|{1}|{2:F3}" -f
                    $aboutBounds, $pickerBounds, $scrollPercent
                $stableBounds = $previousAboutBounds -and
                    $previousPickerBounds -and
                    $previousAboutBounds.Equals($aboutBounds) -and
                    $previousPickerBounds.Equals($pickerBounds) -and
                    [Math]::Abs($scrollPercent - $previousScrollPercent) -le 0.01
            }
            else {
                $lastSnapshot = "<empty bounds>|{0:F3}" -f $scrollPercent
                $stableBounds = $false
            }
            $previousAboutBounds = $aboutBounds
            $previousPickerBounds = $pickerBounds
            $previousScrollPercent = $scrollPercent
            if ($stableBounds) {
                if ($null -eq $stableTimer) {
                    $stableTimer = if ($null -ne $Clock) {
                        [int64](& $Clock)
                    } else {
                        [Diagnostics.Stopwatch]::StartNew()
                    }
                }
                $stableElapsedMilliseconds = if ($null -ne $Clock) {
                    [int64](& $Clock) - [int64]$stableTimer
                } else {
                    $stableTimer.ElapsedMilliseconds
                }
                if ($stableElapsedMilliseconds -ge $MinimumStableMilliseconds) {
                    return
                }
            }
            else {
                $stableTimer = $null
            }
        }
        else {
            $lastSnapshot = '<missing element>'
            $previousAboutBounds = $null
            $previousPickerBounds = $null
            $previousScrollPercent = $null
            $stableTimer = $null
        }
        Start-Sleep -Milliseconds 50
        $elapsedMilliseconds = if ($null -ne $Clock) {
            [int64](& $Clock) - $startMilliseconds
        } else {
            $timer.ElapsedMilliseconds
        }
    } while ($elapsedMilliseconds -lt $MaximumMilliseconds)
    [Console]::Error.WriteLine(
        "SettingsLayoutSettleFailed; Last=$lastSnapshot")
    throw "$Description did not finish laying out within $MaximumMilliseconds ms."
}

function Assert-SettingsScrollUnchangedAfterResize {
    $before = Get-SettingsScrollPattern
    $beforePercent = Get-SettingsScrollPercent $before
    $bounds = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    $transform.Resize($bounds.Width + 96, $bounds.Height + 32)
    $null = Wait-ForUi {
        $now = $window.Current.BoundingRectangle
        $now.Width -ge $bounds.Width + 95 -and $now.Height -ge $bounds.Height + 31
    } 'the Settings window to grow after About collapse'
    Start-Sleep -Milliseconds 500
    $afterPercent = Get-SettingsScrollPercent (Get-SettingsScrollPattern)
    if ([Math]::Abs($afterPercent - $beforePercent) -ge 0.1) {
        throw "Settings scrolled after resize: before=$beforePercent%; after=$afterPercent%."
    }
    Write-Host ('PASS: Settings scroll stayed at {0:F2}% after resizing with About collapsed.' -f
        $afterPercent)
}

function Assert-SecondarySections([string] $Destination) {
    $sections = switch ($Destination) {
        'Settings' { @('SettingsDistributionDetails', 'SettingsSandboxDetails', 'SettingsPrivacyDetails', 'SettingsAboutDetails') }
        default { @() }
    }
    $requiredChildren = @{
        SettingsDistributionDetails = @('DirectStartupToggle')
        SettingsSandboxDetails = @('SettingsSandboxCpuBox', 'SettingsSandboxMemoryBox')
        SettingsPrivacyDetails = @('SettingsOpenLogsFolderButton')
        SettingsAboutDetails = @(
            'AboutCopyVersion', 'AboutHelpGroup', 'AboutResourcesGroup', 'AboutLegalGroup',
            'AboutLicenseButton', 'AboutNoticeButton', 'AboutThirdPartyNoticesButton', 'AboutWslcSetupLink')
    }
    foreach ($id in $sections) {
        $section = Wait-ForUi { By-Id $id } "$id expander"
        $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            throw "$id did not start collapsed."
        }
        if ([string]::IsNullOrWhiteSpace($section.Current.Name)) { throw "$id has no accessible name." }
        if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
            Assert-AboutRevealHasNoCompetingAnimation
            Set-DialogAppearance 'Light'
            $section = Wait-ForUi { By-Id $id } "$id expander before first expand"
            $pattern = $section.GetCurrentPattern(
                [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
            Set-SettingsScrollTop
        }
        $pattern.Expand()
        try {
            $null = Wait-ForUi {
                $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded
            } "$id expanded"
            $aboutExpandedObserved = $null
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                $aboutExpandedObserved = [Diagnostics.Stopwatch]::StartNew()
            }
            if ($requiredChildren.ContainsKey($id)) {
                foreach ($childId in $requiredChildren[$id]) {
                    if ($id -eq 'SettingsPrivacyDetails') {
                        $child = Wait-InViewport {
                            By-Id $childId
                        } "$id child $childId" -PreserveFocus
                    }
                    else {
                        $child = Wait-ForUi { By-Id $childId } "$id child $childId"
                    }
                    if ([string]::IsNullOrWhiteSpace($child.Current.Name)) { throw "$childId has no accessible name." }
                }
            }
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                Assert-AboutSetupVisibleWithoutScroll 'Light first' $aboutExpandedObserved
                Assert-AboutPublisherAttributionVisible $aboutExpandedObserved
                Save-AboutScreenshotAtHead 'Light-first'
                Assert-AboutSetupVisibleWithReleaseNotesOpen
                Assert-AboutRevealHonorsUserScrollWithinOneSecond
                foreach ($theme in 'Light', 'Dark') {
                    Set-DialogAppearance $theme
                    $section = Wait-ForUi { By-Id $id } "$id expander in $theme"
                    $pattern = $section.GetCurrentPattern(
                        [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                    if ($pattern.Current.ExpandCollapseState -eq
                        [System.Windows.Automation.ExpandCollapseState]::Expanded) {
                        $pattern.Collapse()
                        $null = Wait-ForUi {
                            $pattern.Current.ExpandCollapseState -eq
                                [System.Windows.Automation.ExpandCollapseState]::Collapsed
                        } "$id collapsed before $theme bring-into-view check"
                    }
                    Set-SettingsScrollTop
                    $pattern.Expand()
                    $null = Wait-ForUi {
                        $pattern.Current.ExpandCollapseState -eq
                            [System.Windows.Automation.ExpandCollapseState]::Expanded
                    } "$id expanded in $theme"
                    $expandedObserved = [Diagnostics.Stopwatch]::StartNew()
                    Assert-AboutSetupVisibleWithoutScroll $theme $expandedObserved
                    Save-DetailsScreenshot "settings-about-expanded-$theme"
                }
                Set-DialogAppearance 'Light'
                $section = Wait-ForUi { By-Id $id } "$id expander after minimum-size theme checks"
                $pattern = $section.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                if ($pattern.Current.ExpandCollapseState -ne
                    [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
                    $pattern.Collapse()
                    $null = Wait-ForUi {
                        $pattern.Current.ExpandCollapseState -eq
                            [System.Windows.Automation.ExpandCollapseState]::Collapsed
                    } "$id collapsed before resize stability check"
                }
                Set-SettingsScrollTop
                Assert-SettingsScrollUnchangedAfterResize
                Set-MinimumWindow
                $section = Wait-ForUi { By-Id $id } "$id expander after resize stability check"
                $pattern = $section.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $pattern.Expand()
                $null = Wait-ForUi {
                    $pattern.Current.ExpandCollapseState -eq
                        [System.Windows.Automation.ExpandCollapseState]::Expanded
                } "$id re-expanded after resize stability check"
                $postResizeExpandedObserved = [Diagnostics.Stopwatch]::StartNew()
            }
            if ($id -eq 'SettingsAboutDetails' -and $MinimumSize) {
                Assert-AboutSetupVisibleWithoutScroll 'post-resize' $postResizeExpandedObserved
            }
            Start-Sleep -Milliseconds 300
            Assert-ControlReachability $Destination "$id expanded" $section
        }
        finally { $pattern.Collapse() }
        Write-Host "PASS: $id starts collapsed, opens, and its controls remain reachable."
    }
}

function Assert-EnvironmentContent {
    foreach ($name in @(
        'Inventory connection',
        'External WSLc sessions',
        'Session manager version',
        'WSL version',
        'Not reported',
        'WSLc version',
        '3.0.4'
    )) {
        $null = Wait-InViewport { By-Name $name } "visible Environment content: $name"
    }
}

function Assert-EnvironmentActions {
    $hostBuild = [Environment]::OSVersion.Version.Build
    $hostArchitecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture
    $capabilityExpectations = Get-EnvironmentCapabilityExpectations $hostBuild $hostArchitecture
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $keyboardAnchor = Wait-InViewport {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Environment keyboard focus anchor'
    $keyboardAnchor.SetFocus()
    $null = Wait-ForUi {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentDiscoverButton') { $focused }
    } 'Environment keyboard focus anchor'

    $capabilityRow = $null
    for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
        Send-Chord ([uint16[]] @()) ([uint16] 0x09)
        Start-Sleep -Milliseconds 120
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
            $capabilityRow = $focused
            break
        }
    }
    if (-not $capabilityRow) {
        for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
            Send-Chord ([uint16[]] ([uint16] 0x10)) ([uint16] 0x09)
            Start-Sleep -Milliseconds 120
            $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
            if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
                $capabilityRow = $focused
                break
            }
        }
    }
    if (-not $capabilityRow) {
        throw 'Keyboard Tab/Shift+Tab traversal did not reach EnvironmentCapability_DiscoveryInventory within 30 Tab presses.'
    }
    if (-not $capabilityRow.Current.IsKeyboardFocusable) {
        throw 'EnvironmentCapability_DiscoveryInventory was reached by UIA but is not keyboard-focusable.'
    }
    if ($capabilityRow.Current.IsOffscreen) {
        throw 'EnvironmentCapability_DiscoveryInventory is keyboard-focused but offscreen.'
    }
    $capabilityRow = Wait-InViewport {
        $element = By-Id 'EnvironmentCapability_DiscoveryInventory'
        if ($element -and $element.Current.HasKeyboardFocus -and -not $element.Current.IsOffscreen) { $element }
    } 'focused Environment capability row'

    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $rect = $capabilityRow.Current.BoundingRectangle
    $left = [int][Math]::Max(0, [Math]::Floor($rect.Left - $outer.Left))
    $top = [int][Math]::Max(0, [Math]::Floor($rect.Top - $outer.Top))
    $right = [int][Math]::Min([int]$outer.Width, [Math]::Ceiling($rect.Right - $outer.Left))
    $bottom = [int][Math]::Min([int]$outer.Height, [Math]::Ceiling($rect.Bottom - $outer.Top))
    $baselinePath = Join-Path $PSScriptRoot '..\artifacts\environment-capability-focus-before.png'
    $null = [System.IO.Directory]::CreateDirectory((Split-Path -Parent $baselinePath))
    Remove-Item -LiteralPath $baselinePath -Force -ErrorAction SilentlyContinue

    $keyboardAnchor.SetFocus()
    $null = Wait-ForUi {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentDiscoverButton') { $focused }
    } 'Environment keyboard anchor for focus-visual baseline'
    Start-Sleep -Milliseconds 180
    $scale = Get-NativeScale
    $baseline = [PodWinSmoke.Capture]::BorderPixelDifference(
        $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
        $left, $top, $right, $bottom, $scale.Rasterization, $baselinePath)
    if ($baseline -ne -1) {
        throw 'Environment capability focus baseline capture did not initialize.'
    }

    $returnTabCount = 0
    $focusedAgain = $false
    for ($tabCount = 1; $tabCount -le 30; $tabCount++) {
        Send-Chord ([uint16[]] @()) ([uint16] 0x09)
        Start-Sleep -Milliseconds 120
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        if ($focused -and $focused.Current.AutomationId -eq 'EnvironmentCapability_DiscoveryInventory') {
            $returnTabCount = $tabCount
            $focusedAgain = $true
            break
        }
    }
    if (-not $focusedAgain) {
        throw 'Keyboard Tab traversal could not return to EnvironmentCapability_DiscoveryInventory within 30 Tab presses.'
    }
    $afterRect = Wait-InViewport {
        $element = By-Id 'EnvironmentCapability_DiscoveryInventory'
        if ($element -and $element.Current.HasKeyboardFocus -and -not $element.Current.IsOffscreen) { $element }
    } 'refocused Environment capability row'
    $after = $afterRect.Current.BoundingRectangle
    $left = [int][Math]::Max(0, [Math]::Floor($after.Left - $outer.Left))
    $top = [int][Math]::Max(0, [Math]::Floor($after.Top - $outer.Top))
    $right = [int][Math]::Min([int]$outer.Width, [Math]::Ceiling($after.Right - $outer.Left))
    $bottom = [int][Math]::Min([int]$outer.Height, [Math]::Ceiling($after.Bottom - $outer.Top))
    $changedBorderPixels = [PodWinSmoke.Capture]::BorderPixelDifference(
        $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
        $left, $top, $right, $bottom, $scale.Rasterization, $baselinePath)
    Remove-Item -LiteralPath $baselinePath -Force -ErrorAction SilentlyContinue
    if ($changedBorderPixels -lt 20) {
        throw "EnvironmentCapability_DiscoveryInventory gained keyboard focus but showed no measurable focus border change (changed=$changedBorderPixels)."
    }
    Write-Host "PASS: Keyboard Tab reached EnvironmentCapability_DiscoveryInventory within $returnTabCount Tab press(es) and drew a visible focus border (changed=$changedBorderPixels border pixels)."

    foreach ($expectation in $capabilityExpectations) {
        $row = Wait-InViewport { By-Id $expectation[0] } "$($expectation[0]) capability row"
        if (-not $row.Current.Name.StartsWith($expectation[1], [System.StringComparison]::Ordinal)) {
            throw "$($expectation[0]) exposed '$($row.Current.Name)' instead of '$($expectation[1])'."
        }
    }
    Invoke-Button 'EnvironmentCopyDiagnosticsButton'
    Assert-Calls 0 $startupTrace
    $discover = Wait-InViewport { By-Id 'EnvironmentDiscoverButton' } 'Environment Discover action'
    if ($discover.Current.Name -ne 'Retry discovery' -or -not $discover.Current.IsEnabled) {
        throw "Environment Retry discovery action was '$($discover.Current.Name)' or disabled."
    }
    $connect = Wait-InViewport { By-Id 'EnvironmentSessionConnect_69' } 'Environment session Connect action'
    if ($connect.Current.Name -ne 'Connect to UI smoke' -or -not $connect.Current.IsEnabled) {
        throw "Environment Connect action was '$($connect.Current.Name)' or disabled."
    }
    $viewport = $window.Current.BoundingRectangle
    Assert-VisibleBounds $connect $viewport 'EnvironmentSessionConnect_69'
    $row = $null
    try {
        $walk = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $parent = $walk.GetParent($connect)
        for ($depth = 0; $depth -lt 16 -and $parent; $depth++) {
            if ($parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::DataItem -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Group -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Pane -or
                $parent.Current.ControlType -eq [System.Windows.Automation.ControlType]::Custom) {
                $row = $parent
                break
            }
            $parent = $walk.GetParent($parent)
        }
    } catch {}
    if (-not $row) {
        throw 'The environment session Connect action was not contained by a discoverable session row.'
    }
    Assert-VisibleBounds $row $viewport 'environment-session-row'
    Save-DetailsScreenshot 'environment-session-row'
    Write-Host 'PASS: environment-session-row capture is visible and Connect is inside the viewport and unclipped.'

    Invoke-Button 'EnvironmentSessionConnect_69'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'Environment connection consent title'
    Assert-Calls 0 $startupTrace
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        if (-not (Visible-Name 'Connect to UI smoke?') -and -not (By-Id 'CloseButton')) { $true }
    } 'Environment connection consent to close'
    $null = Wait-ForUi {
        $button = By-Id 'EnvironmentSessionConnect_69'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'Environment Connect action after declining consent'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Environment capability rows and Copy diagnostics use existing observations; opening/copying dispatches nothing.'
    Write-Host 'PASS: Environment Discover and per-session Connect are explicit; declining consent dispatches nothing.'
}

function Assert-ToolbarControlHeight(
    [string] $Id,
    $Element,
    [double] $RasterizationScale,
    [double] $TextScale
) {
    $heightDip = $Element.Current.BoundingRectangle.Height / $RasterizationScale
    $limitDip = 48 * [Math]::Max(1, $TextScale)
    if ($heightDip -gt $limitDip) {
        throw (
            "Toolbar control $Id is $([Math]::Round($heightDip, 1)) DIP tall; " +
            "the header band must not return (limit $([Math]::Round($limitDip, 1))).")
    }
    $heightDip
}

function Assert-ContainerRowHeight(
    $Element,
    [double] $RasterizationScale,
    [double] $TextScale,
    [string] $State,
    [string] $Theme
) {
    $heightDip = $Element.Current.BoundingRectangle.Height / $RasterizationScale
    $limitDip = 80 * [Math]::Max(1, $TextScale)
    if ($heightDip -gt $limitDip) {
        throw (
            "Container row is $([Math]::Round($heightDip, 1)) DIP tall; the row template " +
            "targets MinHeight 72 DIP and must stay at or under " +
            "$([Math]::Round($limitDip, 1)) DIP ($State, $Theme).")
    }
    $heightDip
}

function Test-ContainerRowFitDecision(
    [double] $RowHeightPx,
    [double] $CombinedIntersectionHeightPx,
    [double] $InnerViewportHeightDip,
    [double] $InnerExtentHeightDip,
    [double] $InnerScrollableHeightDip,
    [bool] $HasScrollPattern,
    [bool] $InnerVerticallyScrollable,
    [double] $RowHeightDip
) {
    foreach ($value in @(
        $RowHeightPx, $CombinedIntersectionHeightPx, $InnerViewportHeightDip,
        $InnerExtentHeightDip, $InnerScrollableHeightDip, $RowHeightDip)) {
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { return $false }
    }
    if ($RowHeightPx -le 0 -or $CombinedIntersectionHeightPx -le 0 -or
        $InnerViewportHeightDip -le 0 -or $InnerExtentHeightDip -lt 0 -or
        $InnerScrollableHeightDip -lt 0 -or $RowHeightDip -le 0 -or
        -not $HasScrollPattern -or $InnerVerticallyScrollable) {
        return $false
    }
    if ($CombinedIntersectionHeightPx -lt $RowHeightPx - 1) {
        return $false
    }
    if ($InnerViewportHeightDip -lt [Math]::Max($RowHeightDip, 92)) {
        return $false
    }
    if ($InnerExtentHeightDip -gt $InnerViewportHeightDip) { return $false }
    $InnerScrollableHeightDip -eq 0
}

function Get-ContainerInventoryScrollEvidence([string] $ItemStatus) {
    if ([string]::IsNullOrWhiteSpace($ItemStatus)) { return $null }
    $pattern = '(?:^|[;|])(?:Scrolls=)?ContainerInventory/ScrollViewer:(?<Entry>[^;|]+)'
    $entryMatches = [regex]::Matches(
        $ItemStatus,
        $pattern,
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if ($entryMatches.Count -ne 1) { return $null }

    $entryPattern = '^Viewport=(?<ViewportWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ViewportHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Extent=(?<ExtentWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ExtentHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Offset=(?<OffsetWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<OffsetHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?),Scrollable=(?<ScrollableWidth>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)x(?<ScrollableHeight>(?:-?(?:\d+(?:\.\d*)?|\.\d+))(?:[eE][+-]?\d+)?)$'
    $entryMatch = [regex]::Match(
        $entryMatches[0].Groups['Entry'].Value,
        $entryPattern,
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $entryMatch.Success) { return $null }

    $values = [ordered]@{}
    foreach ($name in @(
        'ViewportWidth', 'ViewportHeight', 'ExtentWidth', 'ExtentHeight',
        'OffsetWidth', 'OffsetHeight', 'ScrollableWidth', 'ScrollableHeight')) {
        $value = 0.0
        if (-not [double]::TryParse(
            $entryMatch.Groups[$name].Value,
            [Globalization.NumberStyles]::Float,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref] $value)) {
            return $null
        }
        if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { return $null }
        $values[$name] = $value
    }
    [pscustomobject]@{
        ViewportWidth = $values.ViewportWidth
        ViewportHeight = $values.ViewportHeight
        ExtentWidth = $values.ExtentWidth
        ExtentHeight = $values.ExtentHeight
        OffsetWidth = $values.OffsetWidth
        OffsetHeight = $values.OffsetHeight
        ScrollableWidth = $values.ScrollableWidth
        ScrollableHeight = $values.ScrollableHeight
    }
}

function Assert-DisabledButton([string] $Id, [string] $FailureMessage) {
    # Refresh is declared on ContainersPage, not hidden when disconnected.
    $button = Wait-ForUi { By-Id $Id } "$Id before checking disabled state"
    if ($button.Current.IsEnabled) { throw $FailureMessage }
}

# Inapplicable flyout actions are collapsed (absent from UIA), not disabled. Accept either state.
function Assert-ButtonAbsentOrDisabled([string] $Id, [string] $FailureMessage) {
    $button = By-Id $Id
    if ($button -and $button.Current.IsEnabled) { throw $FailureMessage }
}

function Assert-PrerequisiteRetry {
    $failureTitle = 'Prerequisites need attention'
    $failureMessage = 'The prerequisite check reported 1 item that blocks discovery. PodWin has not changed Windows, WSL, or WSLc.'
    $checklistRow = 'Virtual Machine Platform is missing'
    Open-SessionFlyout
    try {
        $readyState = Wait-ForUi {
            $badge = By-Id 'SessionFlyoutStatusBadge'
            $picker = By-Id 'SessionPicker'
            $discover = By-Id 'DiscoverButton'
            if ($badge -and $badge.Current.Name -eq 'Disconnected' -and
                $picker -and $picker.Current.IsEnabled -and $picker.Current.Name -eq 'Existing WSLc session' -and
                $discover -and $discover.Current.IsEnabled -and $discover.Current.Name -eq 'Retry discovery' -and
                -not (By-Name $failureTitle)) {
                [pscustomobject]@{ Badge = $badge; Picker = $picker; Discover = $discover }
            }
        } 'the ready disconnected session flyout before the explicit failure attempt'
    }
    catch {
        $readyBadge = By-Id 'SessionFlyoutStatusBadge'
        $readyPicker = By-Id 'SessionPicker'
        $readyDiscover = By-Id 'DiscoverButton'
        $badgeName = if ($readyBadge) { $readyBadge.Current.Name } else { '<missing>' }
        $pickerName = if ($readyPicker) { $readyPicker.Current.Name } else { '<missing>' }
        $discoverName = if ($readyDiscover) { $readyDiscover.Current.Name } else { '<missing>' }
        [Console]::Error.WriteLine("PrerequisiteReadyFailed; Badge=$badgeName; Picker=$pickerName; Discover=$discoverName; FailureVisible=$([bool](By-Name $failureTitle))")
        throw
    }
    $readyState.Picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'startup fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $button = By-Id 'ConnectButton'
        $button -and $button.Current.IsEnabled
    } 'startup session selected without connecting'
    Assert-Calls 0 $startupTrace

    Invoke-Button 'DiscoverButton'
    Close-SessionFlyout
    $blockedTrace = "$startupTrace,gate:Discover,prerequisite:PlatformMissing"
    Assert-Calls 0 $blockedTrace
    foreach ($name in @($failureTitle, $failureMessage)) {
        $null = Wait-InViewport { Visible-Name $name } "prerequisite notice: $name"
    }
    $null = Wait-ForUi {
        $element = Visible-Name $checklistRow
        if ($element -and (Visible-Name 'Needs attention')) { $element }
    } 'visible PlatformMissing checklist row with Needs attention status'
    $null = Wait-InViewport { Visible-Name $checklistRow } 'prerequisite checklist row'
    $help = Wait-InViewport {
        $element = By-Id 'PrerequisiteHelpPlatformMissing'
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -eq 'Microsoft WSL setup') { $element }
    } 'contextual Microsoft WSL setup help link'
    $noticeHelp = By-Id 'NoticeHelpLink'
    if ($noticeHelp -and -not $noticeHelp.Current.IsOffscreen) {
        throw 'The checklist notice still exposed the single-cause NoticeHelpLink.'
    }
    $null = Wait-InViewport {
        $element = By-Id 'PrerequisiteCheckAgain'
        if ($element -and $element.Current.IsEnabled -and $element.Current.Name -eq 'Check again for prerequisites') { $element }
    } 'Check again for prerequisites button'
    Assert-ButtonAbsentOrDisabled 'FirstRunCheckAgain' 'The prerequisite panel left the step-1 Check again action enabled.'
    $accentRetryActions = @(@('PrerequisiteCheckAgain', 'FirstRunCheckAgain') |
        ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and $_.Current.IsEnabled -and -not $_.Current.IsOffscreen })
    if ($accentRetryActions.Count -ne 1) {
        throw "PrerequisiteRetry exposed $($accentRetryActions.Count) Check again accent actions; expected exactly one."
    }
    if (By-Id 'ContainersEmptyStateTitle') {
        throw 'The prerequisite panel left the redundant Containers blocked empty-state block visible.'
    }
    if (By-Id 'ContainersConnectSession') {
        throw 'Blocked prerequisites still exposed ContainersConnectSession.'
    }
    foreach ($destination in @(
            @('NavigateImages', 'ImagesPageReady', 'ImagesConnectSession'),
            @('NavigateVolumes', 'VolumesPageReady', 'VolumesConnectSession'))) {
        Select-Navigation $destination[0] "blocked $($destination[0]) destination"
        $null = Wait-ForUi { By-Id $destination[1] } "blocked $($destination[1]) destination ready"
        if (By-Id $destination[2]) {
            throw "Blocked prerequisites still exposed $($destination[2])."
        }
        $null = Wait-ForUi { Visible-Name "Can't look for sessions yet" } "blocked $($destination[0]) empty state"
        Assert-Calls 0 $blockedTrace
    }
    Select-Navigation 'NavigateContainers' 'Containers navigation after blocked destination checks'
    Open-SessionFlyout
    Assert-EmptySessionPicker 'PrerequisiteRetry failed discovery' -TextResourceKey 'SessionPickerDiscoveryFailed'
    $null = Wait-ForUi {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        $button = By-Id 'DiscoverButton'
        $badge -and $badge.Current.Name -eq 'WSLc unavailable' -and
            $button -and $button.Current.IsEnabled -and $button.Current.Name -eq 'Retry discovery'
    } 'the WSLc-unavailable flyout state with Retry discovery'
    # Disconnected setup replaces the page toolbar; inapplicable actions are absent from UIA.
    Assert-ButtonAbsentOrDisabled 'ConnectButton' 'Blocked prerequisites enabled ConnectButton.'
    Assert-ButtonAbsentOrDisabled 'CreateOwnedSessionButton' 'Blocked prerequisites enabled CreateOwnedSessionButton.'
    Assert-ButtonAbsentOrDisabled 'ReconnectOwnedSessionButton' 'Blocked prerequisites enabled ReconnectOwnedSessionButton.'
    if (By-Id 'RefreshButton') {
        throw 'Blocked prerequisites exposed RefreshButton.'
    }
    Close-SessionFlyout
    Assert-Calls 0 $blockedTrace
    $captureCases = @()
    foreach ($theme in @('Light', 'Dark')) {
        $themeSuffix = $Theme.ToLowerInvariant()
        Set-DialogAppearance $theme
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation after prerequisite theme change').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $checklist = Wait-InViewport { By-Id 'PrerequisiteChecklist' } "prerequisite checklist in $Theme theme"
        $pendingAction = By-Id 'PrerequisiteCheckAgain'
        $actionInViewport = [bool]($pendingAction -and -not $pendingAction.Current.IsOffscreen -and
            (Test-RectInside $pendingAction.Current.BoundingRectangle (Get-ViewportChain $pendingAction).Rect))
        Save-DetailsScreenshot "prerequisite-checklist-$($Theme.ToLowerInvariant())"
        $null = Wait-InViewport { By-Id 'PrerequisiteCheckAgain' } "Check again in $Theme theme"
        $gapLink = Wait-InViewport { By-Id 'PrerequisiteHelpPlatformMissing' } "prerequisite help in $Theme theme"
        $gapAction = Wait-InViewport { By-Id 'PrerequisiteCheckAgain' } "prerequisite action in $Theme theme"
        $scale = Get-NativeScale
        $gapDip = ($gapAction.Current.BoundingRectangle.Top -
            $gapLink.Current.BoundingRectangle.Bottom) / $scale.Rasterization
        if ($gapDip -lt 11.9) {
            throw "Prerequisite help-to-action gap was $([Math]::Round($gapDip, 2)) DIP in $Theme theme; expected at least 12 DIP."
        }
        Save-DetailsScreenshot "prerequisite-actions-$($Theme.ToLowerInvariant())"
        if ($EvidenceDirectory) {
            $evidence = (Resolve-Path -LiteralPath $EvidenceDirectory).Path
            $checklistHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $evidence "prerequisite-checklist-$themeSuffix.png")).Hash
            $actionsHash = (Get-FileHash -Algorithm SHA256 -LiteralPath (Join-Path $evidence "prerequisite-actions-$themeSuffix.png")).Hash
            if (-not $actionInViewport -and $checklistHash -eq $actionsHash) {
                throw "prerequisite-actions-$themeSuffix.png is identical to prerequisite-checklist-$themeSuffix.png although Check again was clipped at checklist capture."
            }
            $captureCases += if ($actionInViewport) { "$Theme=action already in viewport (identical allowed)" } else { "$Theme=action clipped at checklist capture (distinct)" }
        }
        Assert-Calls 0 $blockedTrace
    }
    $captureSummary = if ($EvidenceDirectory) { $captureCases -join '; ' } else { 'not compared (no EvidenceDirectory)' }
    Write-Host "PASS: PlatformMissing checklist row, contextual help, Retry discovery and one Check again for prerequisites are visible in Light and Dark; capture distinctness: $captureSummary; redundant step-1 and blocked empty-state surfaces are absent; blocked attempt dispatched no info or inventory; $blockedTrace"

    $keyboardTarget = Wait-InViewport {
        $element = By-Id 'PrerequisiteCheckAgain'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Check again for prerequisites keyboard target'
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $keyboardTarget.SetFocus()
    $null = Wait-ForUi {
        $focused = By-Id 'PrerequisiteCheckAgain'
        if ($focused -and $focused.Current.HasKeyboardFocus) { $focused }
    } 'Check again for prerequisites keyboard focus'
    Send-Chord ([uint16[]] @()) ([uint16] 0x20)
    $recoveredTrace = "$blockedTrace,gate:Discover,info"
    Assert-Calls 0 $recoveredTrace
    Open-SessionFlyout
    $null = Wait-ForUi {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        $button = By-Id 'DiscoverButton'
        $checkAgain = By-Id 'PrerequisiteCheckAgain'
        $picker = By-Id 'SessionPicker'
        $badge -and $badge.Current.Name -eq 'Disconnected' -and
            $picker -and $picker.Current.IsEnabled -and $picker.Current.Name -eq 'Existing WSLc session' -and
            $button -and $button.Current.IsEnabled -and $button.Current.Name -eq 'Retry discovery' -and
            -not (By-Name $failureTitle) -and
            (-not $checkAgain -or $checkAgain.Current.IsOffscreen)
    } 'recovered notice and action replacing the prerequisite checklist'
    $recoveredPicker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled recovered session picker'
    $recoveredPicker.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'rediscovered fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $button = By-Id 'ConnectButton'
        $button -and $button.Current.IsEnabled
    } 'recovered session available to connect'
    $recoveredCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the recovered first-run setup card'
    Assert-VisibleBounds $recoveredCard $window.Current.BoundingRectangle 'recovered first-run setup card'
    $null = Wait-ForUi {
        if (-not (By-Id 'ContainersConnectSession')) { $true }
    } 'the recovered setup card replacing the Containers Connect action'
    if (By-Id 'RefreshButton') {
        throw 'Discovery recovery exposed the disconnected Containers RefreshButton.'
    }
    Close-SessionFlyout
    Assert-Calls 0 $recoveredTrace
    Write-Host "PASS: Check again for prerequisites recovered with exactly one new info dispatch and zero inventory reads; the checklist and its actions cleared; $recoveredTrace"
}

function Assert-RuntimeUnavailableGuide([string] $LinkId) {
    $link = Wait-InViewport { By-Id $LinkId } "the $LinkId Arm64 support link"
    $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'UserGuideSections' } "the Limits guide opened from $LinkId"
    $selected = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name -ceq 'Limits' -and -not $focused.Current.IsOffscreen) { $focused }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } "the Limits section selected from $LinkId"
    $null = Wait-ForUi {
        $text = By-Id 'UserGuideText'
        if ($text -and (Read-ElementText $text).IndexOf(
                'On Arm64 PCs', [StringComparison]::Ordinal) -ge 0) { $text }
    } "the Arm64 Limits text opened from $LinkId"
    Assert-Calls 0 $startupTrace
    Close-Dialog 'Arm64 support guide' $LinkId -Escape -GoneId 'UserGuideSections'
    Assert-FocusedId $LinkId "focus restored to $LinkId"
    Assert-Calls 0 $startupTrace
}

function Assert-Arm64Journey {
    Initialize-KeyboardInput
    $null = Wait-InViewport { By-Id 'RuntimeUnavailableActions' } 'the Arm64 support card actions'
    if (By-Id 'FirstRunSetupCard') {
        throw 'Arm64 exposed the four-step first-run setup card.'
    }
    foreach ($setupAction in @('FirstRunSessionAction', 'FirstRunStorageAction', 'FirstRunCheckAgain')) {
        if (By-Id $setupAction) {
            throw "Arm64 exposed the first-run action $setupAction."
        }
    }
    if (-not $PseudoLocale) {
        $null = Wait-InViewport {
            Visible-Name 'Container features aren''t available on this PC'
        } 'the informational Arm64 unavailable notice'
    }
    if (By-Id 'PrerequisiteCheckAgain') {
        throw 'Arm64 exposed the non-retryable Check again action.'
    }
    $pages = @(
        @('NavigateContainers', 'ContainersPageReady', 'ContainersConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateImages', 'ImagesPageReady', 'ImagesConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateVolumes', 'VolumesPageReady', 'VolumesConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateNetworks', 'NetworksPageReady', 'NetworksConnectSession',
            'Arm64LearnAboutSupport'),
        @('NavigateAgentSandboxes', 'AgentSandboxesPageReady', 'AgentMcpEnable',
            'Arm64LearnAboutSupport'))
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        foreach ($page in $pages) {
            Select-Navigation $page[0] "Arm64 $($page[0]) destination in $theme"
            $pageName = $page[0].Substring('Navigate'.Length)
            $null = Wait-VisiblePageContent $pageName $page[1] `
                "Arm64 $($page[1]) page ready and visible in $theme"
            if ($page[0] -in 'NavigateContainers', 'NavigateImages', 'NavigateVolumes', 'NavigateNetworks') {
                $toolbarIds = switch ($page[0]) {
                    'NavigateContainers' { @('ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') }
                    'NavigateImages' { @('ImagesSearch', 'ImagesRefreshButton', 'ImagesSort', 'ImagesDangling') }
                    'NavigateVolumes' { @('VolumesSearch', 'VolumesSort', 'VolumesRefreshButton', 'VolumesDetails') }
                    'NavigateNetworks' { @('NetworksSearch', 'NetworksSort', 'NetworksRead') }
                }
                foreach ($toolbarId in $toolbarIds) {
                    if (By-Id $toolbarId) {
                        throw "Arm64 exposed toolbar control $toolbarId in $theme."
                    }
                }
            }
            Assert-ButtonAbsentOrDisabled $page[2] "Arm64 exposed $($page[2]) in $theme."
            if (By-Id $page[2]) { throw "Arm64 still exposed $($page[2]) in $theme." }
            Assert-RuntimeUnavailableGuide $page[3]
        }
    }
    Select-Navigation 'NavigateEnvironment' 'Arm64 Environment destination'
    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'Arm64 Environment page ready'
    Assert-RuntimeUnavailableGuide 'Arm64LearnAboutSupport'
    if (-not $PseudoLocale) {
        $nameCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty,
            'Unavailable (Arm64)')
        $unavailableValues = @(Wait-ForUi {
            try {
                $values = @($window.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $nameCondition))
                if ($values.Count -ge 4) { $values }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } 'Arm64 Environment unavailable values')
        if (Visible-Name 'Unavailable on Arm64 PCs in this version') {
            throw 'Environment still displayed the verbose Arm64 value.'
        }
        if (Visible-Name 'Unknown; runtime discovery failed or was canceled.') {
            throw 'Environment still displayed a discovery-failed warning on Arm64.'
        }
    }
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Arm64 exposed one shell-level unavailable card, no setup card or Connect/MCP Enable actions, and the offline Limits link on every destination; $startupTrace"
}

# Reconnect and Create decline with the same text, which also stays in the shell notice, so a window-wide
# name match can pass on the earlier action. Read only OwnedSessionStatusText (UIA AutomationId from x:Name).
# The modal hides the page from tree searches, so the awaiting read uses the element found before the dialog.
function Wait-OwnedStatusText($Status, [string] $Text, [string] $Description) {
    Wait-ForUi {
        $current = try { $Status.Current.Name } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
        if ($current -ceq $Text) { $Status }
    } $Description
}

# Consent dialogs hide the session flyout, so flyout state is read only after reopening it.
function Read-OwnedStatus([string] $Text, [string] $Description) {
    Open-SessionFlyout
    $status = Wait-ForUi { By-Id 'OwnedSessionStatusText' } "$Description status element"
    Wait-OwnedStatusText $status $Text $Description
}

function Invoke-LateTerminationUnknownPhaseCheck(
    [DateTime] $Deadline, [string] $Description, [scriptblock] $Check) {
    $remaining = $Deadline - [DateTime]::UtcNow
    if ($remaining -le [TimeSpan]::Zero) {
        [Console]::Error.WriteLine(
            "LateTerminationUnknownWindowFailed; Step=$Description; RemainingSeconds=$($remaining.TotalSeconds)")
        throw "The late-termination unknown-phase check exceeded its window during $Description."
    }

    $previousTimeoutSeconds = $TimeoutSeconds
    try {
        $boundedSeconds = [Math]::Ceiling([Math]::Min($TimeoutSeconds, $remaining.TotalSeconds))
        $TimeoutSeconds = [Math]::Max(1, $boundedSeconds)
        $result = & $Check
    }
    finally {
        $TimeoutSeconds = $previousTimeoutSeconds
    }

    $remaining = $Deadline - [DateTime]::UtcNow
    if ($remaining -le [TimeSpan]::Zero) {
        [Console]::Error.WriteLine(
            "LateTerminationUnknownWindowFailed; Step=$Description; RemainingSeconds=$($remaining.TotalSeconds)")
        throw "The late-termination unknown-phase check exceeded its window during $Description."
    }
    if ($null -ne $result) { $result }
}

function Get-SessionFlyoutRect {
    Open-SessionFlyout
    (Find-VisibleSessionFlyoutElement 'SessionFlyout').Current.BoundingRectangle
}

function Test-EndpointActionOrder($RenderedIdBounds, $CopyBounds, $ViewBounds, [bool] $IsRightToLeft) {
    if ($IsRightToLeft) {
        return $RenderedIdBounds.Right -gt $CopyBounds.Right -and
            $CopyBounds.Right -gt $ViewBounds.Right
    }

    return $RenderedIdBounds.Left -lt $CopyBounds.Left -and
        $CopyBounds.Left -lt $ViewBounds.Left
}

function Assert-OwnedNetworkEndpoints($NetworkList, [string] $Theme, [string] $Trace) {
    $resolvableId = 'aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa'
    $missingId = 'bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb'
    $rows = @(Get-ListItems $NetworkList | Where-Object {
        Find-DescendantByExactName $_ 'podwin-smoke'
    })
    $row = if ($rows.Count -gt 0) { $rows[0] } else { $null }
    $endpointId = 'NetworkEndpoints_0123456789ab'
    $copyId = 'NetworkCopyId_0123456789ab'
    $resolvableCopyId = "NetworkEndpointCopyId_0123456789ab_$($resolvableId.Substring(0, 12))"
    $resolvableViewId = "NetworkEndpointViewContainer_0123456789ab_$($resolvableId.Substring(0, 12))"
    $missingCopyId = "NetworkEndpointCopyId_0123456789ab_$($missingId.Substring(0, 12))"
    $missingViewId = "NetworkEndpointViewContainer_0123456789ab_$($missingId.Substring(0, 12))"
    $endpoint = Wait-ForUiOptional { By-Id $endpointId } ($TimeoutSeconds * 1000)
    $copyButton = Wait-ForUiOptional { By-Id $copyId } ($TimeoutSeconds * 1000)
    if (-not $row -or -not $endpoint -or -not $copyButton) {
        [Console]::Error.WriteLine("NetworkEndpointsReachabilityFailed; Theme=$Theme; Row=$([bool]$row); Endpoint=$([bool]$endpoint); Copy=$([bool]$copyButton)")
        throw 'The owned network row did not expose its endpoints and Copy ID buttons.'
    }
    Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle "$Theme network endpoints button"
    Assert-VisibleBounds $endpoint $NetworkList.Current.BoundingRectangle "$Theme network endpoints button in results list"
    $endpointsLabel = Wait-InViewport {
        Find-DescendantByIdPrefix $endpoint 'NetworksEndpointsLabel'
    } "$Theme network endpoints label"
    $copyIdLabel = Wait-InViewport {
        Find-DescendantByIdPrefix $copyButton 'NetworksCopyIdLabel'
    } "$Theme network Copy ID label"
    Assert-NativeSmokeTextElementFits $endpointsLabel "$Theme network endpoints label"
    Assert-NativeSmokeTextElementFits $copyIdLabel "$Theme network Copy ID label"
    $endpointsMeasurement = Get-UiDiagnosticValue { $endpointsLabel.Current.ItemStatus }
    $copyIdMeasurement = Get-UiDiagnosticValue { $copyIdLabel.Current.ItemStatus }
    Write-Host "MEASURED: $Theme network endpoints label $endpointsMeasurement"
    Write-Host "MEASURED: $Theme network Copy ID label $copyIdMeasurement"

    $row.SetFocus()
    $rowFocused = Wait-ForUiOptional {
        try { if ($row.Current.HasKeyboardFocus) { $row } } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $rowFocused) {
        [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowFocus; Expected=podwin-smoke")
        throw 'The network row could not take keyboard focus for the Tab-order check.'
    }
    try { Send-Chord ([uint16[]] @()) ([uint16] 0x09) }
    catch {
        [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=RowToEndpoints; Expected=$endpointId")
        throw
    }
    Assert-FocusedId $endpointId "$Theme network endpoints button after Tab from the row"
    try { Send-Chord ([uint16[]] @()) ([uint16] 0x09) }
    catch {
        [Console]::Error.WriteLine("NetworkEndpointsTabFailed; Theme=$Theme; Step=EndpointsToCopy; Expected=$copyId")
        throw
    }
    Assert-FocusedId $copyId "$Theme network Copy ID button after Tab from endpoints"

    Assert-InfoFlyoutKeyboard $endpointId '2 endpoints on network podwin-smoke' @(
        ((Get-ResourceValue 'NetworksEndpointsTitle') -f 'podwin-smoke'),
        (Get-ResourceValue 'NetworksEndpointsHelp'),
        'smoke-endpoint', 'missing-endpoint'
    ) "$Theme network endpoints"
    Assert-Calls 0 $Trace

    $endpoint.SetFocus()
    Assert-FocusedId $endpointId "$Theme network endpoints button before endpoint actions"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableCopy = Wait-ForUi { By-Id $resolvableCopyId } "$Theme resolvable endpoint Copy ID"
    $resolvableView = Wait-ForUi { By-Id $resolvableViewId } "$Theme resolvable endpoint View in Containers"
    $missingCopy = Wait-ForUi { By-Id $missingCopyId } "$Theme missing endpoint Copy ID"
    $missingView = Wait-ForUi { By-Id $missingViewId } "$Theme missing endpoint View in Containers"

    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $findRenderedId = {
        param([string] $FullId)
        $presenter = Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout'
        if (-not $presenter) { return }
        foreach ($candidate in @($presenter.FindAll(
                [System.Windows.Automation.TreeScope]::Descendants, $textCondition))) {
            $rendered = try { Read-ElementText $candidate } catch { '' }
            if ($rendered -ceq $FullId.Substring(0, 12) -and
                $candidate.Current.Name.Contains($FullId)) { return $candidate }
        }
    }
    $resolvableRenderedId = Wait-ForUi {
        & $findRenderedId $resolvableId
    } "$Theme resolvable endpoint 12-character ID"
    $missingRenderedId = Wait-ForUi {
        & $findRenderedId $missingId
    } "$Theme missing endpoint 12-character ID"
    if ((Read-ElementText $resolvableRenderedId).Length -ne 12 -or
        (Read-ElementText $missingRenderedId).Length -ne 12 -or
        (Read-ElementText $resolvableRenderedId) -eq $resolvableId -or
        (Read-ElementText $missingRenderedId) -eq $missingId) {
        throw "$Theme endpoint rows rendered a full container ID instead of exactly 12 characters."
    }
    if (-not $resolvableRenderedId.Current.Name.Contains($resolvableId) -or
        -not $missingRenderedId.Current.Name.Contains($missingId) -or
        -not $resolvableCopy.Current.Name.Contains($resolvableId)) {
        throw "$Theme endpoint row did not retain its full ID in the accessible name and Copy ID target."
    }
    Write-Host "PASS: $Theme endpoint rows render exactly 12-character monospace IDs with full IDs retained for accessibility; no 64-character row text."

    if (-not $resolvableCopy.Current.IsEnabled -or -not $resolvableView.Current.IsEnabled) {
        throw "NetworkEndpointTabBlocked; Theme=$Theme; CopyEnabled=$($resolvableCopy.Current.IsEnabled); ViewEnabled=$($resolvableView.Current.IsEnabled); CopyId=$resolvableId"
    }
    $resolvableCopy.SetFocus()
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID focus before Tab"
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId $resolvableViewId "$Theme endpoint View in Containers after Copy ID"
    Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID after Shift+Tab from View in Containers"
    if (-not (Test-EndpointActionOrder `
            $resolvableRenderedId.Current.BoundingRectangle `
            $resolvableCopy.Current.BoundingRectangle `
            $resolvableView.Current.BoundingRectangle `
            $RightToLeft)) {
        $direction = if ($RightToLeft) { 'right to left' } else { 'left to right' }
        throw "$Theme endpoint row did not order name, Copy ID, and View in Containers $direction."
    }
    Write-Host "PASS: $Theme endpoint keyboard order is name, Copy ID, then View in Containers; Shift+Tab reverses from View in Containers to Copy ID."

    if (-not $missingCopy.Current.IsEnabled -or $missingView.Current.IsEnabled) {
        [Console]::Error.WriteLine("NetworkEndpointMissingContainerFailed; Theme=$Theme; CopyEnabled=$($missingCopy.Current.IsEnabled); ViewEnabled=$($missingView.Current.IsEnabled)")
        throw "$Theme missing-container endpoint did not keep Copy ID enabled and View in Containers disabled."
    }
    try { $missingView.SetFocus() } catch { }
    if ($missingView.Current.HasKeyboardFocus) {
        throw "$Theme disabled missing-container endpoint unexpectedly accepted keyboard focus."
    }
    $missingInvoke = $null
    if ($missingView.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $missingInvoke)) {
        try { $missingInvoke.Invoke() } catch { }
    }
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Theme missing-container View in Containers is disabled; focus and invocation attempts made zero runtime calls."

    $missingCopy.SetFocus()
    Assert-FocusedId $missingCopyId "$Theme last endpoint control before Tab leaves the repeater"
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    $focusAfterEndpointRepeater = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and
                $focused.Current.AutomationId -eq 'PodWinInfoFlyout') { $focused }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $focusAfterEndpointRepeater) {
        $focused = try {
            [System.Windows.Automation.AutomationElement]::FocusedElement
        }
        catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused
        [Console]::Error.WriteLine(
            "NetworkEndpointsTabExitFailed; Theme=$Theme; $focusedDetails; LastControl=$missingCopyId")
        throw "$Theme Tab from the last endpoint control did not leave the endpoint repeater."
    }
    Write-Host "PASS: $Theme Tab from the last endpoint control left the endpoint repeater."

    $revisitedEndpoint = Wait-ForUiOptional { By-Id $endpointId } ($TimeoutSeconds * 1000)
    if (-not $revisitedEndpoint) { throw "$Theme network endpoint button disappeared after the Tab-out check." }
    $revisitedEndpoint.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableView = Wait-ForUi { By-Id $resolvableViewId } "$Theme reopened endpoint View in Containers"
    $resolvableView.SetFocus()
    Assert-FocusedId $resolvableViewId "$Theme endpoint View in Containers before keyboard activation"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -ceq 'Containers' -and (By-Id 'ContainersPageReady')) { $title }
    } "$Theme endpoint View in Containers destination"
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } `
        "$Theme Containers filter after endpoint navigation"
    $filterValue = $filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
    if ($filterValue -cne $resolvableId) {
        throw "$Theme endpoint navigation filtered Containers to '$filterValue' instead of '$resolvableId'."
    }
    $containerList = Wait-ForUi { By-Id 'ContainerInventory' } "$Theme endpoint container inventory"
    $containerRow = Wait-ForUi { Find-RowByText $containerList 'smoke-endpoint' } `
        "$Theme endpoint container row"
    $selection = $containerRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
    if (-not $selection.Current.IsSelected) {
        throw "$Theme endpoint View in Containers did not select the resolved container row."
    }
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Theme endpoint View in Containers filtered to the full ID, selected the row, and made zero runtime calls."

    (Wait-ForUi { By-Id 'NavigateNetworks' } "$Theme Networks navigation after endpoint View in Containers").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $freshEndpoint = Wait-ForUi { By-Id $endpointId } "$Theme fresh endpoint flyout button after navigation"
    $freshEndpoint.SetFocus()
    Assert-FocusedId $endpointId "$Theme fresh network endpoint button"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $resolvableCopy = Wait-ForUi { By-Id $resolvableCopyId } "$Theme fresh endpoint Copy ID"
    $beforeClipboard = Get-UiDiagnosticItemStatus
    $beforeClipboardMatch = [regex]::Match(
        $beforeClipboard, '(?:^|;)EndpointClipboardWrites=(?<Writes>\d+)(?:;|$)')
    $beforeClipboardWrites = if ($beforeClipboardMatch.Success) {
        [int]$beforeClipboardMatch.Groups['Writes'].Value
    } else { throw "$Theme endpoint clipboard write count was missing before Copy ID." }
    $resolvableCopy.SetFocus()
    Assert-FocusedId $resolvableCopyId "$Theme endpoint Copy ID focus"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi {
        $status = Get-UiDiagnosticItemStatus
        $clipboardMatch = [regex]::Match(
            $status, '(?:^|;)EndpointClipboard=(?<Id>[0-9a-f]{64});EndpointClipboardWrites=(?<Writes>\d+)(?:;|$)')
        if ($clipboardMatch.Success -and $clipboardMatch.Groups['Id'].Value -ceq $resolvableId -and
            [int]$clipboardMatch.Groups['Writes'].Value -eq $beforeClipboardWrites + 1) { $resolvableCopy }
    } "$Theme endpoint Copy ID full clipboard projection"
    Assert-Calls 0 $Trace
    Write-Host "PASS: $Theme endpoint Copy ID projected the full 64-character ID through the fake clipboard seam with zero runtime calls."

}

function Assert-NetworkColumnAlignment($NetworkList) {
    $cells = @(
        @{ Header = 'NetworksColumnName'; GetCell = { By-Name 'podwin-smoke' }; Label = 'Name' },
        @{ Header = 'NetworksColumnDriverScope'; GetCell = { By-Name 'bridge / local' }; Label = 'Driver / Scope' },
        @{ Header = 'NetworksColumnId'; GetCell = { By-Name '0123456789ab' }; Label = 'ID' },
        @{ Header = 'NetworksColumnEndpoints'; GetCell = { By-Id 'NetworkEndpoints_0123456789ab' }; Label = 'Endpoints' },
        @{ Header = 'NetworksColumnActions'; GetCell = { By-Id 'NetworkCopyId_0123456789ab' }; Label = 'Actions' }
    )
    $alignmentTolerance = 2 * (Get-NativeScale).Rasterization
    foreach ($column in $cells) {
        $header = Wait-ForUi { By-Id $column.Header } "$($column.Label) network column header"
        $cell = Wait-ForUi $column.GetCell "$($column.Label) network row cell"
        Assert-VisibleBounds $header $window.Current.BoundingRectangle "$($column.Label) network column header"
        Assert-VisibleBounds $cell $NetworkList.Current.BoundingRectangle "$($column.Label) network row cell"
        if ($header.Current.BoundingRectangle.Bottom -gt $NetworkList.Current.BoundingRectangle.Top + 2) {
            throw "$($column.Label) network header overlaps the scrolling results list."
        }
        $delta = if ($RightToLeft) {
            [Math]::Abs($header.Current.BoundingRectangle.Right - $cell.Current.BoundingRectangle.Right)
        } else {
            [Math]::Abs($header.Current.BoundingRectangle.Left - $cell.Current.BoundingRectangle.Left)
        }
        if ($delta -gt $alignmentTolerance) {
            $deltaDip = $delta / (Get-NativeScale).Rasterization
            [Console]::Error.WriteLine("NetworkColumnAlignmentFailed; Column=$($column.Label); Delta=$deltaDip; Header=$($header.Current.BoundingRectangle); Cell=$($cell.Current.BoundingRectangle); List=$($NetworkList.Current.BoundingRectangle)")
            throw "$($column.Label) network header and row are misaligned by $deltaDip DIP."
        }
    }
    Write-Host 'PASS: Networks column headers are pinned outside the list and align with every row cell within 2 DIP.'
}

function Assert-ImagesUsageInfo([string] $Theme, [int] $Calls, [string] $Trace) {
    Initialize-KeyboardInput
    Assert-InfoFlyoutKeyboard 'ImagesUsageInfo' 'About image usage counts' @(
        (Get-ResourceValue 'ImagesUsageNote')
    ) "$Theme image usage counts"
    Assert-Calls $Calls $Trace
    Write-Host "PASS: $Theme About image usage counts opened by Enter and preserved the runtime trace."
}

function Get-SelectionItemFromAncestor(
    [System.Windows.Automation.AutomationElement] $Element,
    [string] $Description) {
    $selectionItem = $null
    while ($Element -and -not $Element.TryGetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selectionItem)) {
        $Element = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element)
    }
    if (-not $selectionItem) { throw "$Description does not expose a selectable ancestor." }
    return $selectionItem
}

function Prepare-CloseWithDialogOwnedSession {
    $script:phase = 'close-with-owned-dialog fixture setup'
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'close with owned dialog create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'close with owned dialog create consent'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'close with owned dialog created and connected session' `
        'Connected · PodWin session'

    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    Open-SessionFlyout
    Invoke-Button 'DiscoverButton'
    Open-SessionFlyout
    $picker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'close with owned dialog session picker after Discover'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'close with owned dialog external UI smoke session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'close with owned dialog external connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · UI smoke'
}

function Prepare-CloseWithDialogConsentOwner {
    $script:phase = 'close-with-consent owner fixture setup'
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'close with consent owner create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'close with consent owner create consent'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'close with consent owner created and connected session' `
        'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
}

function Open-CloseWithDialog([string] $DialogKind, [switch] $Fast, [switch] $OwnedSession) {
    Initialize-KeyboardInput
    switch ($DialogKind) {
        'UserGuideDialog' {
            Open-AboutUserGuide
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'UserGuideSections' } 'UserGuideDialog for close-with-dialog'
            }
        }
        'ContainerDetailsDialog' {
            if (-not $OwnedSession) {
                $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'Containers before close-with-dialog'
                $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
                (Wait-ForUi { By-Name 'UI smoke' } 'close-with-dialog fake session').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Invoke-Button 'ConnectButton'
                Invoke-Button 'PrimaryButton'
            }
            (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers for close-with-dialog').
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $null = Wait-ForUi { By-IdPrefix 'ContainerDetails_' } 'container details opener'
            Invoke-Button 'ContainerDetails_' -Prefix
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'ContainerDetailsTabs' } 'ContainerDetailsDialog for close-with-dialog'
            }
        }
        'ImageDetailsDialog' {
            if (-not $OwnedSession) {
                $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'Containers before image close-with-dialog'
                $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
                (Wait-ForUi { By-Name 'UI smoke' } 'close-with-dialog fake session for image').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                Invoke-Button 'ConnectButton'
                Invoke-Button 'PrimaryButton'
            }
            Select-Navigation 'NavigateImages' 'Images before close-with-dialog'
            $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'image inventory before close-with-dialog'
            $smokeImage = Wait-ForUi {
                $row = Find-RowByText $imageList 'smoke'
                if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
            } 'smoke image before close-with-dialog'
            (Get-SelectionItemFromAncestor $smokeImage 'The smoke image row').Select()
            Invoke-Button 'ImagesRowActions_' -Prefix
            Invoke-Button 'ImageDetailsAction_' -Prefix -Popup
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'ImageDetailsDialog for close-with-dialog'
            }
        }
        'CommandPaletteDialog' {
            $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'close-with-dialog focus anchor'
            $anchor.SetFocus()
            Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
            if (-not $Fast) {
                $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'CommandPaletteDialog for close-with-dialog'
            }
        }
        'ConsentDialog' {
            if (-not $OwnedSession) {
                throw 'ConsentDialog requires -CloseDialogOwnedSession.'
            }
            Open-SessionFlyout
            Invoke-Button 'TerminateOwnedSessionButton'
            $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'ConsentDialog for close-with-dialog'
            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'ConsentDialog for close-with-dialog'
        }
        default { throw "Unknown close-with-dialog kind '$DialogKind'." }
    }
}

function Start-CloseWithDialogWatchdog {
    $entryPointArguments = [Environment]::GetCommandLineArgs()
    $isFileEntryPoint = $false
    for ($argumentIndex = 0; $argumentIndex -lt $entryPointArguments.Length - 1; $argumentIndex++) {
        if ($entryPointArguments[$argumentIndex] -ieq '-File') {
            $entryPointPath = [IO.Path]::GetFullPath($entryPointArguments[$argumentIndex + 1])
            $scriptPath = [IO.Path]::GetFullPath($PSCommandPath)
            $isFileEntryPoint = [StringComparer]::OrdinalIgnoreCase.Equals($entryPointPath, $scriptPath)
            break
        }
    }
    if (-not $isFileEntryPoint) {
        Write-Warning 'Close-with-dialog watchdog not armed because the smoke script is not the PowerShell -File entry point.'
        return
    }

    $dialogCount = if ($CloseDialog -ne 'All') { 1 }
    elseif ($Arm64) { 2 }
    elseif ($CloseDialogOwnedSession) { 5 }
    else { 4 }
    $pathCount = if ($CloseDialogPath -eq 'All') { 3 } else { 1 }
    $runCount = $dialogCount * $pathCount * $CloseDialogRepeatCount
    $watchdogSeconds = [Math]::Max($TimeoutSeconds * 2, $TimeoutSeconds * ($runCount + 2))
    if (-not ('PodWinNativeSmoke.CloseWithDialogWatchdog' -as [type])) {
        $watchdogTypeDefinition = @'
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;

namespace PodWinNativeSmoke
{
    public sealed class CloseWithDialogWatchdog : IDisposable
    {
        private sealed class Target
        {
            internal Target(Process process, Target parent)
            {
                Process = process;
                Id = process.Id;
                StartTime = process.StartTime;
                Parent = parent;
            }

            internal Process Process;
            internal int Id;
            internal DateTime StartTime;
            internal Target Parent;
        }

        private readonly object sync = new object();
        private readonly int seconds;
        private readonly Timer timer;
        private Target current;
        private bool disposed;
        private bool expired;

        public CloseWithDialogWatchdog(Process process, int seconds)
        {
            this.seconds = seconds;
            current = new Target(process, null);
            timer = new Timer(OnElapsed, null, TimeSpan.FromSeconds(seconds), Timeout.InfiniteTimeSpan);
        }

        public void SetTarget(Process process)
        {
            Target replacement = new Target(process, null);
            bool killReplacement = false;
            lock (sync)
            {
                if (disposed)
                {
                    throw new ObjectDisposedException(GetType().Name);
                }

                if (expired)
                {
                    killReplacement = true;
                }
                else
                {
                    current = replacement;
                }
            }

            if (killReplacement)
            {
                KillProcessTree(replacement);
                throw new InvalidOperationException("The close-with-dialog watchdog expired before the replacement process could be registered.");
            }
        }

        private void OnElapsed(object state)
        {
            Target target;
            lock (sync)
            {
                if (disposed || expired)
                {
                    return;
                }

                expired = true;
                target = current;
            }

            Console.Error.WriteLine(
                "Native smoke failed: watchdog expired after " + seconds + " seconds.");
            Console.Error.Flush();
            try
            {
                if (IsCurrent(target))
                {
                    KillProcessTree(target);
                }
            }
            catch
            {
            }

            Environment.Exit(1);
        }

        private static bool IsCurrent(Target target)
        {
            try
            {
                Process process = target.Process;
                process.Refresh();
                return process.Id == target.Id &&
                    process.StartTime == target.StartTime &&
                    !process.HasExited;
            }
            catch
            {
                return false;
            }
        }

        private static void KillProcessTree(Target target)
        {
            MethodInfo killTree = typeof(Process).GetMethod("Kill", new[] { typeof(bool) });
            if (killTree != null)
            {
                if (IsCurrent(target))
                {
                    killTree.Invoke(target.Process, new object[] { true });
                }

                return;
            }

            List<Target> descendants = FindDescendants(target);
            for (int index = descendants.Count - 1; index >= 0; index--)
            {
                KillIfCurrent(descendants[index]);
            }

            KillIfCurrent(target);
        }

        private static List<Target> FindDescendants(Target root)
        {
            Dictionary<int, int> parents = new Dictionary<int, int>();
            IntPtr snapshot = CreateToolhelp32Snapshot(ToolhelpSnapshotProcess, 0);
            if (snapshot == new IntPtr(-1))
            {
                return new List<Target>();
            }

            try
            {
                ProcessEntry entry = new ProcessEntry
                {
                    Size = (uint)Marshal.SizeOf(typeof(ProcessEntry))
                };
                if (Process32First(snapshot, ref entry))
                {
                    do
                    {
                        parents[(int)entry.ProcessId] = (int)entry.ParentProcessId;
                    }
                    while (Process32Next(snapshot, ref entry));
                }
            }
            finally
            {
                CloseHandle(snapshot);
            }

            List<Target> descendants = new List<Target>();
            Dictionary<int, Target> targetsById = new Dictionary<int, Target>();
            targetsById.Add(root.Id, root);
            bool found;
            do
            {
                found = false;
                foreach (KeyValuePair<int, int> relation in parents)
                {
                    if (relation.Key != root.Id &&
                        !targetsById.ContainsKey(relation.Key) &&
                        targetsById.ContainsKey(relation.Value))
                    {
                        try
                        {
                            Target parent = targetsById[relation.Value];
                            Target child = new Target(Process.GetProcessById(relation.Key), parent);
                            if (child.StartTime <= parent.StartTime)
                            {
                                continue;
                            }

                            descendants.Add(child);
                            targetsById.Add(relation.Key, child);
                            found = true;
                        }
                        catch
                        {
                        }
                    }
                }
            }
            while (found);

            return descendants;
        }

        private const uint ToolhelpSnapshotProcess = 2;

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private struct ProcessEntry
        {
            internal uint Size;
            internal uint Usage;
            internal uint ProcessId;
            internal UIntPtr DefaultHeapId;
            internal uint ModuleId;
            internal uint Threads;
            internal uint ParentProcessId;
            internal int PriorityClassBase;
            internal uint Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            internal string ExeFile;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry entry);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        private static void KillIfCurrent(Target target)
        {
            try
            {
                Process process = target.Process;
                process.Refresh();
                if (process.Id == target.Id &&
                    process.StartTime == target.StartTime &&
                    !process.HasExited &&
                    (target.Parent == null ||
                        (IsCurrent(target.Parent) &&
                            process.StartTime > target.Parent.StartTime)))
                {
                    process.Kill();
                }
            }
            catch
            {
            }
        }

        public void Dispose()
        {
            lock (sync)
            {
                disposed = true;
            }

            timer.Dispose();
        }
    }
}
'@
        Add-Type -TypeDefinition $watchdogTypeDefinition
    }
    $script:closeWithDialogWatchdog =
        [PodWinNativeSmoke.CloseWithDialogWatchdog]::new($script:process, $watchdogSeconds)
}

function Stop-CloseWithDialogWatchdog {
    if (-not $script:closeWithDialogWatchdog) { return }
    try {
        $script:closeWithDialogWatchdog.Dispose()
    }
    finally {
        $script:closeWithDialogWatchdog = $null
    }
}

function Restart-CloseWithDialogProcess {
    if ($script:stderr) { $null = $script:stderr.GetAwaiter().GetResult() }
    if ($script:process) { $script:process.Dispose() }
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    $startInfo.Arguments = $script:closeWithDialogArguments
    $script:process = Invoke-StartupProcess $startInfo
    if ($script:closeWithDialogWatchdog) {
        $script:closeWithDialogWatchdog.SetTarget($script:process)
    }
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'close-with-dialog native window'
    $null = Wait-ForInitialShellReadiness
}

function Request-CloseWithDialog([string] $ClosePath) {
    switch ($ClosePath) {
        'WmClose' {
            if (-not $process.CloseMainWindow()) {
                throw 'Native smoke could not send WM_CLOSE while a dialog was open.'
            }
        }
        'AltF4' { Send-Chord @([uint16] 0x12) ([uint16] 0x73) }
        'TitleBar' {
            $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
        }
        default { throw "Unknown close-with-dialog path '$ClosePath'." }
    }
}

function Get-CloseConsentOwnerTrace {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'native fake trace for pending consent close'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=(?<Reads>\d+);Trace=(?<Trace>.*);Theme=',
        [Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) {
        throw "Native smoke did not expose the owned-session trace: $($title.Current.ItemStatus)"
    }
    return [pscustomobject]@{
        Reads = [int] $match.Groups['Reads'].Value
        Trace = $match.Groups['Trace'].Value
    }
}

function Assert-CloseConsentOwnerExists([string] $Trace) {
    foreach ($token in @('storage:create', 'owner:create', 'owner:start')) {
        if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -lt 0) {
            throw "The pending-consent close fixture has no synthetic owned-session $token call: $Trace"
        }
    }
    foreach ($token in @('owner:terminate', 'owner:release', 'storage:release')) {
        if ($Trace.IndexOf($token, [StringComparison]::Ordinal) -ge 0) {
            throw "The pending-consent close fixture was already mutated by ${token}: $Trace"
        }
    }
}

function Assert-CloseConsentWhileVisible([string] $ClosePath) {
    $consentTitle = 'Terminate PodWin (ID 70)?'
    $consent = Wait-ForUi { Visible-Name $consentTitle } 'ConsentDialog still visible at close time'
    if ($consent.Current.IsOffscreen) {
        throw 'ConsentDialog was not visible immediately before the main-window close request.'
    }
    $ownerSnapshot = Get-CloseConsentOwnerTrace
    Assert-CloseConsentOwnerExists $ownerSnapshot.Trace
    Write-Host "PASS: ConsentDialog is VISIBLE immediately before the $ClosePath close request; owner exists; Trace=$($ownerSnapshot.Trace)"
    Request-CloseWithDialog $ClosePath

    $exitConsent = 'Close PodWin and release its session?'
    $null = Wait-ForUi { Visible-Name $exitConsent } 'exit consent after closing the pending ConsentDialog'
    Assert-Running
    Assert-Calls $ownerSnapshot.Reads $ownerSnapshot.Trace
    if (Visible-Name $consentTitle) {
        throw 'The action consent remained open after the main-window close request.'
    }
    Write-Host "PASS: closing the visible ConsentDialog performed no consent dispatch; owner trace unchanged: $($ownerSnapshot.Trace)"
    Invoke-NamedButton 'Release and close'
}

function Assert-CloseWithDialogJourney {
    $connectDependentDialogs = @('ContainerDetailsDialog', 'ImageDetailsDialog')
    if ($Arm64 -and $CloseDialog -ne 'All' -and $CloseDialog -in $connectDependentDialogs) {
        throw "CloseDialog '$CloseDialog' requires session connection and is not supported with -Arm64."
    }
    $dialogs = if ($CloseDialog -eq 'All' -and $Arm64) {
        @('UserGuideDialog', 'CommandPaletteDialog')
    } elseif ($CloseDialog -eq 'All' -and $CloseDialogOwnedSession) {
        @('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog', 'ConsentDialog')
    } elseif ($CloseDialog -eq 'All') {
        @('UserGuideDialog', 'ContainerDetailsDialog', 'ImageDetailsDialog', 'CommandPaletteDialog')
    } else { @($CloseDialog) }
    $closePaths = if ($CloseDialogPath -eq 'All') {
        @('WmClose', 'AltF4', 'TitleBar')
    } else { @($CloseDialogPath) }
    $first = $true
    foreach ($dialogKind in $dialogs) {
        foreach ($closePath in $closePaths) {
            for ($run = 1; $run -le $CloseDialogRepeatCount; $run++) {
                if (-not $first) { Restart-CloseWithDialogProcess }
                $first = $false
                if ($CloseDialogOwnedSession) {
                    if ($dialogKind -eq 'ConsentDialog') {
                        Prepare-CloseWithDialogConsentOwner
                    }
                    else {
                        Prepare-CloseWithDialogOwnedSession
                    }
                }
                $script:phase = "$dialogKind $closePath close-with-dialog run $run"
                Open-CloseWithDialog $dialogKind -Fast:$CloseDialogFast -OwnedSession:$CloseDialogOwnedSession
                if ($CloseDialogFast) {
                    Start-Sleep -Milliseconds 10
                }
                if ($dialogKind -eq 'ConsentDialog') {
                    Assert-CloseConsentWhileVisible $closePath
                }
                else {
                    Request-CloseWithDialog $closePath
                }
                if ($CloseDialogOwnedSession -and $dialogKind -ne 'ConsentDialog') {
                    $exitConsent = 'Close PodWin and release its session?'
                    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session close-with-dialog exit consent'
                    Assert-Running
                    Invoke-NamedButton 'Cancel'
                    $null = Wait-ForUi { -not (Visible-Name $exitConsent) } 'owned-session close-with-dialog after Cancel'
                    Request-CloseWithDialog $closePath
                    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session close-with-dialog release consent'
                    Invoke-NamedButton 'Release and close'
                }
                $null = $process.WaitForExit($TimeoutSeconds * 1000)
                $hasExited = $process.HasExited
                $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
                $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
                Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
                Write-Host "PASS: $dialogKind closed by $closePath with exit code 0 (run $run/$CloseDialogRepeatCount)."
            }
        }
    }
}

function Assert-AltF4CloseJourney {
    Initialize-KeyboardInput
    $vkMenu = [uint16] 0x12
    $vkF4 = [uint16] 0x73
    $exitConsent = 'Close PodWin and release its session?'

    $script:phase = 'Alt+F4 close without an owned session'
    $initialAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'initial Alt+F4 focus anchor'
    Show-Element $initialAnchor
    Assert-ForegroundWindow
    Open-SessionFlyout
    $flyout = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'Alt+F4 session flyout before Escape'
    try { $flyout.SetFocus() } catch { }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi {
        -not (Find-VisibleSessionFlyoutElement 'SessionFlyout')
    } 'Alt+F4 session flyout dismissed by Escape'
    Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after closing the session flyout'
    Assert-ForegroundWindow
    Send-Chord @($vkMenu) $vkF4
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
    Write-Host 'PASS: Alt+F4 closed PodWin with no owned session, exit code zero, and no remaining windows.'

    $script:phase = 'Alt+F4 owned-session relaunch'
    $null = $script:stderr.GetAwaiter().GetResult()
    $script:process.Dispose()
    $script:process = $null
    $script:stderr = $null
    $ownedStart = [System.Diagnostics.ProcessStartInfo]::new()
    $ownedStart.FileName = $path
    $ownedStart.WorkingDirectory = Split-Path -Parent $path
    $ownedStart.UseShellExecute = $false
    $ownedStart.RedirectStandardError = $true
    $ownedStart.Arguments = '--native-smoke-owned-session'
    $script:process = Invoke-StartupProcess $ownedStart
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the owned-session Alt+F4 native window'
    $ownedAnchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'owned-session Alt+F4 focus anchor'
    Show-Element $ownedAnchor
    Assert-ForegroundWindow
    Assert-Calls 0 $startupTrace

    $script:phase = 'Alt+F4 owned-session create and observe'
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $terminateTrace = "$observeTrace,owner:terminate"
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Alt+F4 create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'Alt+F4 create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'Alt+F4 connected owned session' 'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 0 $observeTrace

    $script:phase = 'Alt+F4 owned-session terminate'
    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'Alt+F4 terminate consent title'
    Invoke-Button 'PrimaryButton'
    Assert-StoppedOwnedSessionFlyout 'Alt+F4 stopped owned session' $true
    Assert-SessionStatusName 'Session stopped (connection stale)'
    Assert-Calls 0 $terminateTrace
    Open-SessionFlyout
    $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'Alt+F4 owned-session flyout before exit'
    Assert-ForegroundWindow

    $script:phase = 'Alt+F4 owned-session cancel'
    Send-Chord @($vkMenu) $vkF4
    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session Alt+F4 exit consent'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Alt+F4 owned-session exit consent (cancel)'
    Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (cancel)'
    Assert-Running
    Invoke-NamedButton 'Cancel'
    $null = Wait-ForUi { -not (Visible-Name $exitConsent) } 'owned-session Alt+F4 exit consent after Cancel'
    Assert-Running
    Assert-SessionStatusName 'Session stopped (connection stale)'
    Assert-FocusedId 'SessionStatusButton' 'focus restored inside PodWin after canceling Alt+F4'
    Assert-ForegroundWindow

    $script:phase = 'Alt+F4 owned-session accept'
    Open-SessionFlyout
    Send-Chord @($vkMenu) $vkF4
    $null = Wait-ForUi { Visible-Name $exitConsent } 'owned-session Alt+F4 exit consent (accept)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Alt+F4 owned-session exit consent (accept)'
    Assert-StoppedOwnedSessionExitConsent 'Alt+F4 owned-session exit consent (accept)'
    Assert-Running
    Invoke-NamedButton 'Release and close'
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
    Write-Host 'PASS: Alt+F4 reached owned-session release consent; Cancel kept PodWin running and Release and close exited cleanly.'
}

function Assert-OwnedSessionJourney {
    Initialize-KeyboardInput
    $viewport = $window.Current.BoundingRectangle
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info"
    $ownedConnectTrace = "$observeTrace,gate:Inventory,info,owned:containers,owned:images"
    $rediscoveredTrace = "$ownedConnectTrace,gate:Discover,info"
    $detachedNetworkTrace = "$rediscoveredTrace,owned:networks,owned:network-inspect"
    $ownedReconnectTrace = "$detachedNetworkTrace,gate:Inventory,info,owned:containers,owned:images"
    $networkTrace = "$ownedReconnectTrace,gate:NetworkInspect,info,owned:networks,owned:network-inspect,owned:network-inspect,owned:containers,owned:container-inspect"
    $terminateTrace = "$networkTrace,owner:terminate"

    Open-SessionFlyout
    $create = Wait-ForUi {
        $element = By-Id 'CreateOwnedSessionButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled CreateOwnedSessionButton'
    Set-DialogAppearance 'Light'
    Open-SessionFlyout
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Show-Element $create
    $null = Wait-ForUi { Test-VisibleBounds $create $viewport } 'visible CreateOwnedSessionButton'
    Assert-VisibleBounds $create $viewport 'CreateOwnedSessionButton'

    Open-SessionFlyout
    Invoke-Button 'ReconnectOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name "Reconnect & connect to 'PodWin'?" } 'reconnect and connect consent title'
    $null = Wait-ForUi {
        $text = By-Id 'ConsentExplanation'
        if ($text -and (Read-ElementText $text).IndexOf('1. reopen', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('2. verify', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('3. read', [StringComparison]::Ordinal) -ge 0) { $text }
    } 'reconnect consent enumerates all authorized steps'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Reconnect consent'
    Assert-FocusedId 'CloseButton' 'initial keyboard focus on the Reconnect consent Close button'
    Assert-ConsentTone 'Reconnect consent'
    Assert-ConsentLayout 'Reconnect consent' 'PodWin'
    Assert-DialogGeometry 'Reconnect consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    $reconnectMemory = Wait-ForUi { By-Id 'ConsentFieldValue2' } 'reconnect consent memory value'
    $reconnectMemoryText = $reconnectMemory.Current.Name
    if ($reconnectMemoryText -ne '2048 MiB') { throw "Reconnect consent memory value was '$reconnectMemoryText', expected '2048 MiB'." }
    Invoke-Button 'CloseButton'
    $declinedMessage = 'Confirmation declined. PodWin did not start, read, or stop anything.'
    Open-SessionFlyout
    $status = Wait-ForUi { By-Id 'OwnedSessionStatusText' } 'owned session status after the reconnect decline'
    $declined = Wait-OwnedStatusText $status $declinedMessage 'reconnect declined status'
    Assert-StatusText $declined $viewport 'reconnect declined status'
    Assert-Calls 0 $startupTrace

    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Create consent (decline)'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'create and connect consent title'
    $null = Wait-ForUi {
        $text = By-Id 'ConsentExplanation'
        if ($text -and (Read-ElementText $text).IndexOf('1. create', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('2. verify', [StringComparison]::Ordinal) -ge 0 -and
            (Read-ElementText $text).IndexOf('3. read', [StringComparison]::Ordinal) -ge 0) { $text }
    } 'create consent enumerates all authorized steps'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Create consent (decline)'
    Assert-ConsentTone 'Create consent'
    $null = Wait-OwnedStatusText $status 'Waiting for your confirmation. Nothing has started.' `
        'create awaiting-consent status replacing the reconnect decline'
    Assert-ConsentLayout 'Create consent' 'PodWin'
    $createMemory = Wait-ForUi { By-Id 'ConsentFieldValue2' } 'create consent memory value'
    $createMemoryText = $createMemory.Current.Name
    if ($createMemoryText -ne '2048 MiB') { throw "Create consent memory value was '$createMemoryText', expected '2048 MiB'." }
    Assert-DialogGeometry 'Create consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    # Consent dialogs hide the flyout, so the status element must be resolved again after reopening it.
    $declined = Read-OwnedStatus $declinedMessage 'create declined status'
    Assert-StatusText $declined $viewport 'create declined status'
    Assert-Calls 0 $startupTrace

    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Create consent (confirm)'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'create and connect consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Create consent (confirm)'
    Invoke-Button 'PrimaryButton'
    Assert-SessionStatusName 'Connected · PodWin session'
    Open-SessionFlyout
    Assert-RunningOwnedSessionFlyout 'created, verified, and connected session' 'Connected · PodWin session'
    if ($EmptyPicker) {
        Assert-EmptySessionPicker 'Connected owned session with no external sessions' -CaptureDarkTheme
        Assert-Calls 0 $ownedConnectTrace
        Invoke-Button 'TerminateOwnedSessionButton'
        $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'empty-picker owned termination title'
        Invoke-Button 'PrimaryButton'
        Assert-StoppedOwnedSessionFlyout 'empty-picker owned session stopped' $true
        Assert-Calls 0 "$ownedConnectTrace,owner:terminate"
        Write-Host 'PASS: connected owned session remained connected while its excluded picker showed the disabled empty state.'
        return
    }
    Assert-FooterSnapshotText 'Owned'
    Close-SessionFlyout
    (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation while owned session is connected').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $connectedDiscover = Wait-InViewport { By-Id 'EnvironmentDiscoverButton' } 'connected Environment Retry discovery action'
    if ($connectedDiscover.Current.Name -cne 'Retry discovery' -or $connectedDiscover.Current.IsEnabled) {
        throw "Connected Environment Retry discovery action was '$($connectedDiscover.Current.Name)', enabled=$($connectedDiscover.Current.IsEnabled)."
    }
    if ($connectedDiscover.Current.HelpText -cne 'Disconnect before re-running discovery') {
        throw "Connected Environment Retry discovery HelpText was '$($connectedDiscover.Current.HelpText)'."
    }
    $connectedCaption = Wait-InViewport {
        By-Id 'EnvironmentDiscoverConnectedCaption'
    } 'connected Environment Retry explanation'
    if ((Read-ElementText $connectedCaption) -cne 'Disconnect before re-running discovery.') {
        throw "Connected Environment Retry explanation was '$(Read-ElementText $connectedCaption)'."
    }
    $null = Wait-InViewport { By-Name 'External WSLc sessions' } 'connected external sessions card title'
    $null = Wait-InViewport { By-Name 'UI smoke' } 'connected external session row'
    $externalSessions = Wait-ForUi { By-Id 'EnvironmentSessionsList' } 'external sessions list'
    $ownerName = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin')
    if ($externalSessions.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants, $ownerName)) {
        throw 'Environment listed the managed PodWin session in external sessions.'
    }
    if (Visible-Name 'No existing sessions were discovered.') {
        throw 'Connected Environment still says that no sessions exist.'
    }
    $connectedDiscoverBounds = $connectedDiscover.Current.BoundingRectangle
    Initialize-KeyboardInput
    Assert-ForegroundWindow
    $discoverCenterX = [int]($connectedDiscoverBounds.Left + $connectedDiscoverBounds.Width / 2)
    $discoverCenterY = [int]($connectedDiscoverBounds.Top + $connectedDiscoverBounds.Height / 2)
    Set-PointerPosition $discoverCenterX $discoverCenterY
    $discoverTooltip = Wait-ForUiOptional {
        Find-PodWinToolTip 'Disconnect before re-running discovery'
    } 5000
    if (-not $discoverTooltip) {
        $reset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
        Set-PointerPosition $reset.X $reset.Y
        $null = Wait-ForUi { -not (Find-PodWinToolTip 'Disconnect before re-running discovery') } 'disabled Environment tooltip dismissed before retry'
        Set-PointerPosition $discoverCenterX $discoverCenterY
        $discoverTooltip = Wait-ForUiOptional {
            Find-PodWinToolTip 'Disconnect before re-running discovery'
        } 5000
    }
    if (-not $discoverTooltip) {
        throw 'The disabled Environment Retry discovery tooltip was not reachable.'
    }
    Write-Host 'PASS: connected Environment Retry discovery is present, disabled, and exposes its tooltip.'
    $tooltipReset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
    Set-PointerPosition $tooltipReset.X $tooltipReset.Y
    $null = Wait-ForUi { -not (Find-PodWinToolTip 'Disconnect before re-running discovery') } 'disabled Environment tooltip dismissed'
    Assert-Calls 0 $ownedConnectTrace
    Assert-SessionFlyoutCapability `
        'Connected · PodWin session' `
        (Get-ResourceValue 'SessionCapabilityOwned') `
        '' `
        'owned connection from OwnedSession'
    Close-SessionFlyout
    Assert-SessionFlyoutCapabilityInLight `
        'Connected · PodWin session' `
        (Get-ResourceValue 'SessionCapabilityOwned') `
        '' `
        'owned connection from OwnedSession' `
        'session-flyout-capability-owned-light' `
        'NavigateEnvironment'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    $disconnectedDiscover = Wait-ForUi {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and -not $element.Current.IsOffscreen) { $element }
    } 'disconnected Environment Retry discovery action without changing scroll'
    if ($disconnectedDiscover.Current.Name -cne 'Retry discovery' -or -not $disconnectedDiscover.Current.IsEnabled) {
        throw "Disconnected Environment Retry discovery action was '$($disconnectedDiscover.Current.Name)', enabled=$($disconnectedDiscover.Current.IsEnabled)."
    }
    $disconnectedDiscoverBounds = $disconnectedDiscover.Current.BoundingRectangle
    if ([Math]::Abs($connectedDiscoverBounds.X - $disconnectedDiscoverBounds.X) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Y - $disconnectedDiscoverBounds.Y) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Width - $disconnectedDiscoverBounds.Width) -gt 0.1 -or
        [Math]::Abs($connectedDiscoverBounds.Height - $disconnectedDiscoverBounds.Height) -gt 0.1) {
        throw "Environment Retry discovery moved after disconnect: connected=$connectedDiscoverBounds disconnected=$disconnectedDiscoverBounds."
    }
    foreach ($staleConnectedText in 'Connected to PodWin', '0 containers', '0 images') {
        $staleConnected = $window.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $staleConnectedText))
        if ($staleConnected) {
            throw "Disconnected Environment exposed stale hidden layout text '$staleConnectedText' to UIA."
        }
    }
    Write-Host 'PASS: Environment Retry discovery kept its bounds after disconnect and stale connected metrics stayed out of UIA.'
    Assert-Calls 0 $ownedConnectTrace

    Invoke-Button 'EnvironmentDiscoverButton'
    Assert-Calls 0 $rediscoveredTrace
    $null = Wait-ForUi {
        $element = By-Id 'EnvironmentDiscoverButton'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Environment Retry discovery completed'
    $externalSessions = Wait-ForUi { By-Id 'EnvironmentSessionsList' } 're-discovered external sessions list'
    if ($externalSessions.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants, $ownerName)) {
        throw 'Environment listed the managed PodWin session after disconnected re-discovery.'
    }

    if ([System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture -eq
        [System.Runtime.InteropServices.Architecture]::X64) {
    $script:phase = 'owned network read'
    $showNetworks = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        $script:phase = "owned network read ($Theme)"
        $item = Wait-ForUi { By-Id 'NavigateNetworks' } 'the Networks navigation item'
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { By-Id 'NetworksPageReady' } 'networks page'
        $null = Wait-ForUi { By-Id 'NetworksRead' } 'the owned Networks Read button'
        $null = Wait-ForUi { By-Id 'NetworksEmptyStateRead' } 'the owned Networks empty-state Read button'
        foreach ($filterId in 'NetworksSearch', 'NetworksSort') {
            $filter = Wait-ForUi { By-Id $filterId } "$filterId before a successful network read"
            if ($filter.Current.IsEnabled) { throw "$filterId is enabled before a successful network read." }
        }
        Assert-Calls 0 $rediscoveredTrace
    }
    # Light declines and Dark confirms, so each appearance's dialog is measured without changing the dispatch sequence.
    & $showNetworks 'Light'
    Invoke-Button 'NetworksEmptyStateRead'
    $null = Wait-ForUi { Visible-Name 'Read owned session networks?' } 'network read consent title'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Network read consent (Light)'
    Assert-ConsentLayout 'Network read consent' 'PodWin'
    Assert-DialogGeometry 'Network read consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { By-Name 'Network read canceled. No current network inventory is available.' } 'network read canceled status'
    Assert-Calls 0 $rediscoveredTrace
    & $showNetworks 'Dark'
    Invoke-NamedButton 'Read networks of the owned session'
    $null = Wait-ForUi { Visible-Name 'Read owned session networks?' } 'network read consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Network read consent (Dark)'
    Assert-ConsentLayout 'Network read consent' 'PodWin'
    Assert-DialogGeometry 'Network read consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 2 of 2 networks · ') { $status }
    } 'the singular network snapshot caption with time'
    $networkRead = Wait-ForUi {
        $button = By-Id 'NetworksRead'
        if ($button -and $button.Current.Name -ceq 'Refresh networks of the owned session') { $button }
    } 'the populated Networks Refresh button'
    $networkFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'NetworksSearch.AutomationProperties.Name')
    $networkFilter = Wait-ForUi { Get-FilterEdit 'NetworksSearch' $networkFilterName } `
        'the Networks filter edit for Clear filters'
    $networkFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-network-matches-this')
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 0 of 2 networks · ') { $status }
    } 'the network snapshot caption after filtering out the only row'
    $null = Wait-ForUi { By-Id 'NetworksClearFilters' } 'the Networks Clear filters action'
    Invoke-Button 'NetworksClearFilters'
    $null = Wait-ForUi { By-Id 'NetworkInventory' } 'network rows after Clear filters'
    Assert-FocusWithin 'NetworksSearch' 'focus returned to the Networks filter after Clear filters'
    Assert-Calls 0 $detachedNetworkTrace
    # NetworksList has no AutomationId, so the results viewport is the List-type ancestor of each result.
    $networkViewport = {
        param($Element)
        $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
        $ancestor = if ($Element) { $walker.GetParent($Element) }
        while ($ancestor -and $ancestor.Current.ControlType -ne [System.Windows.Automation.ControlType]::List) {
            $ancestor = $walker.GetParent($ancestor)
        }
        $ancestor
    }
    $networkResults = foreach ($resultName in 'podwin-smoke', 'bridge / local') {
        $text = $resultName
        $result = Wait-ForUi {
            $element = By-Name $text
            $list = & $networkViewport $element
            if ($element -and $list -and (Test-VisibleBounds $list $window.Current.BoundingRectangle) -and
                (Test-VisibleBounds $element $window.Current.BoundingRectangle) -and
                (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
        } "on-screen network result '$text' inside the Networks results list"
        $list = & $networkViewport $result
        Assert-VisibleBounds $result $window.Current.BoundingRectangle "network result '$text'"
        Assert-VisibleBounds $result $list.Current.BoundingRectangle "network result '$text' in results list"
        $result
    }
    Assert-Calls 0 $detachedNetworkTrace
    $networkList = & $networkViewport $networkResults[0]
    $networkSearch = Wait-ForUi { By-Id 'NetworksSearch' } 'enabled Networks search after the read'
    $networkSort = Wait-ForUi { By-Id 'NetworksSort' } 'enabled Networks sort after the read'
    if (-not $networkSearch.Current.IsEnabled -or -not $networkSort.Current.IsEnabled) {
        throw 'Networks filter or sort stayed disabled after the successful read.'
    }
    Set-UiValue 'NetworksSearch' 'podwin-smoke' 'owned network search filter'
    $null = Wait-ForUi {
        $element = By-Name 'podwin-smoke'
        $list = & $networkViewport $element
        if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'filtered owned network row inside the results list'
    Assert-Calls 0 $detachedNetworkTrace
    Set-UiValue 'NetworksSearch' '' 'cleared owned network search filter'
    $null = Wait-ForUi {
        $element = By-Name 'podwin-smoke'
        $list = & $networkViewport $element
        if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'restored owned network row inside the results list after clearing the filter'
    $ownedNetworkAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue
    $ownedNetworkOriginalAppearance = if ($ownedNetworkAppearance -and $ownedNetworkAppearance.Value) {
        $ownedNetworkAppearance.Value
    } else {
        'Light'
    }
    try {
        Assert-NetworkColumnAlignment $networkList
        Save-DetailsScreenshot 'networks-inventory-dark'
        $ownedNetworkOriginalBounds = $window.Current.BoundingRectangle
        Set-MinimumWindow
        $networkList = & $networkViewport (Wait-ForUi {
            By-Name 'podwin-smoke'
        } 'Dark owned network row at 900 x 640')
        Assert-NetworkColumnAlignment $networkList
        Save-DetailsScreenshot 'networks-inventory-minimum-dark'
        $ownedNetworkTransform = $window.GetCurrentPattern(
            [System.Windows.Automation.TransformPattern]::Pattern)
        $ownedNetworkTransform.Resize(
            $ownedNetworkOriginalBounds.Width, $ownedNetworkOriginalBounds.Height)
        $null = Wait-ForUi {
            $bounds = $window.Current.BoundingRectangle
            if ([Math]::Abs($bounds.Width - $ownedNetworkOriginalBounds.Width) -le 2 -and
                [Math]::Abs($bounds.Height - $ownedNetworkOriginalBounds.Height) -le 2) {
                $bounds
            }
        } 'owned network window restored from 900 x 640'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cNetworksDarkMinimumLayoutFailed; Error=$($_.Exception.Message)")
        throw
    }
    Set-DialogAppearance $ownedNetworkOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateNetworks' } 'Networks navigation after Dark evidence').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $networkList = & $networkViewport (Wait-ForUi {
        By-Name 'podwin-smoke'
    } 'Light owned network row after restoring appearance')
    Assert-NetworkColumnAlignment $networkList
    Assert-RowAccessibleName $networkList 'podwin-smoke' 'podwin-smoke, bridge / local' 'NetworkListItem' 'owned network row'
    Write-Host "PASS: detached owned network read declined without dispatch, then confirmed and shown; $detachedNetworkTrace"

    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to PodWin?' } 'owned reconnect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 0 $ownedReconnectTrace
    Assert-SessionStatusName 'Connected · PodWin session'
    Invoke-NamedButton 'Refresh networks of the owned session'
    $null = Wait-ForUi { Visible-Name 'Read owned session networks?' } 'connected network re-read consent title'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Connected network re-read consent'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name -match '^Snapshot · 2 of 2 networks · ') { $status }
    } 'connected network re-read snapshot caption'
    Assert-Calls 0 $networkTrace

    foreach ($endpointTheme in 'Light', 'Dark') {
        Set-DialogAppearance $endpointTheme
        (Wait-ForUi { By-Id 'NavigateContainers' } "Containers navigation before $endpointTheme endpoint inventory binding").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { By-Id 'ContainersPageReady' } "Containers page before $endpointTheme endpoints"
        (Wait-ForUi { By-Id 'NavigateNetworks' } "Networks navigation for $endpointTheme endpoints").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $revisitedRow = Wait-ForUi {
            $element = By-Name 'podwin-smoke'
            $list = & $networkViewport $element
            if ($element -and $list -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
        } "$endpointTheme connected owned network row"
        $revisitedList = & $networkViewport $revisitedRow
        Assert-OwnedNetworkEndpoints $revisitedList $endpointTheme $networkTrace
    }

    $script:phase = 'endpoint-bearing network delete disabled'
    $networkActions = Wait-ForUi { By-Id 'NetworkActions_0123456789ab' } `
        'enabled endpoint-bearing owned network Actions button'
    $networkActions.GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deleteId = $networkActions.Current.AutomationId.Replace(
        'NetworkActions_', 'NetworkDelete_')
    $deleteAction = Wait-ForUi { By-Id $deleteId } 'owned network Delete action'
    if ($deleteAction.Current.IsEnabled -or [string]::IsNullOrWhiteSpace($deleteAction.Current.HelpText)) {
        throw 'Network Delete was not disabled with a reason for the endpoint-bearing synthetic network.'
    }
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-Id $deleteId) } 'endpoint-bearing network action menu closed'
    Assert-Calls 0 $networkTrace
    Write-Host "PASS: endpoint-bearing owned network read used the mutation inventory path and kept Delete disabled with zero mutations; $networkTrace"

    $script:phase = 'endpoint-free network delete confirmation'
    $networkActions = Wait-ForUi { By-Id 'NetworkActions_cccccccccccc' } `
        'enabled endpoint-free owned network Actions button'
    $networkActions.GetCurrentPattern(
        [System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $deleteAction = Wait-ForUi { By-Id 'NetworkDelete_cccccccccccc' } `
        'endpoint-free owned network Delete action'
    if (-not $deleteAction.Current.IsEnabled) {
        throw 'Network Delete was disabled for the endpoint-free connected synthetic network.'
    }
    Invoke-Button 'NetworkDelete_cccccccccccc' -Popup
    $null = Wait-ForUi {
        Visible-Name 'Delete network podwin-empty?'
    } 'specific endpoint-free synthetic network Delete confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default endpoint-free network Delete action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'podwin-empty' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'cccccccccccc' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'bridge' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'PodWin') {
        throw 'The network Delete confirmation did not name the exact target, ID, driver, and session.'
    }
    Save-DetailsScreenshot 'network-delete-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        -not (Visible-Name 'Delete network podwin-empty?')
    } 'endpoint-free network Delete confirmation to close after Cancel'
    Assert-Calls 0 $networkTrace
    Write-Host "PASS: endpoint-free owned network Delete confirmation named podwin-empty, cccccccccccc, bridge, and PodWin; Cancel was default and recorded zero mutations; $networkTrace"

    $script:phase = 'owned resource usage snapshot'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation for resource usage').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $resourceUsage = Wait-ForUi {
        $element = By-Id 'ContainerReadResourceUsage'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled resource usage action'
    Assert-Calls 0 $networkTrace
    Invoke-Button 'ContainerReadResourceUsage'
    $null = Wait-ForUi { Visible-Name "Read resource usage for 'PodWin' (ID 70)?" } 'resource usage consent title'
    Assert-FocusedId 'CloseButton' 'Cancel is the default resource usage action'
    Assert-ConsentLayout 'Resource usage consent' 'PodWin'
    Invoke-Button 'CloseButton'
    Assert-Calls 0 $networkTrace
    Invoke-Button 'ContainerReadResourceUsage'
    Invoke-Button 'PrimaryButton'
    $capture = Wait-ForUi { By-Id 'ContainerResourceUsageCapture' } 'completed resource usage capture time'
    $captureText = Read-ElementText $capture
    $capturedAt = [DateTime]::MinValue
    if ($captureText -notmatch '^Captured ' -or
        -not [DateTime]::TryParse($captureText.Substring('Captured '.Length),
            [Globalization.CultureInfo]::CurrentCulture,
            [Globalization.DateTimeStyles]::AllowWhiteSpaces,
            [ref]$capturedAt) -or
        [Math]::Abs(((Get-Date) - $capturedAt).TotalMinutes) -gt 5) {
        throw "The completed resource usage capture text did not show the current local time: '$captureText'."
    }
    $null = Wait-ForUi { Visible-Name 'Resource usage' } 'resource usage dialog title'
    $null = Wait-ForUi { By-Name 'Not reported' } 'not reported resource metric'
    $null = Wait-ForUi { By-Name '0.00%' } 'reported zero CPU metric'
    $null = Wait-ForUi { By-Name '0 B / 1 GiB' } 'reported zero memory metric'
    Save-DetailsScreenshot 'resource-usage-light'
    $statsTrace = "$networkTrace,owned:stats"
    Assert-Calls 0 $statsTrace
    Invoke-Button 'ContainerResourceUsageRefresh'
    $null = Wait-ForUi { Visible-Name "Read resource usage for 'PodWin' (ID 70)?" } 'resource usage refresh consent title'
    Assert-FocusedId 'CloseButton' 'Cancel is the default resource usage refresh action'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ContainerResourceUsageCapture' } 'refreshed resource usage capture time'
    $statsTrace = "$statsTrace,owned:stats"
    Assert-Calls 0 $statsTrace
    Invoke-Button 'ContainerResourceUsageClose'
    $networkTrace = $statsTrace
    $terminateTrace = "$networkTrace,owner:terminate"
    Write-Host "PASS: resource usage opened without a sample; Cancel dispatched zero; each confirmed read dispatched exactly once; $statsTrace"

    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName 'Session running (detached)'
    Assert-Calls 0 $networkTrace
    }
    else {
        Write-Host 'SKIP: owned network read and Delete dialog are x64-only on this host.'
        $networkTrace = $rediscoveredTrace
        $terminateTrace = "$rediscoveredTrace,owner:terminate"
    }
    $script:phase = 'owned-session terminate'
    $terminatePriorAppearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    }
    else {
        $status = (Wait-ForUi { By-Id 'PageTitle' } 'terminate consent current appearance').Current.ItemStatus
        $appearance = [regex]::Match($status, ';Theme=([^;]+);')
        if (-not $appearance.Success) {
            throw "Terminate consent current appearance could not be read from PageTitle ItemStatus '$status'."
        }
        $appearance.Groups[1].Value
    }
    try {
        Set-DialogAppearance 'Dark'
        $darkStatus = (Wait-ForUi { By-Id 'PageTitle' } 'terminate consent Dark appearance').Current.ItemStatus
        if ($darkStatus -notmatch ';Theme=Dark;' -or $script:dialogAppearance -cne 'Dark') {
            throw "Terminate consent did not apply the Dark appearance; PageTitle ItemStatus='$darkStatus'."
        }

        Open-SessionFlyout
        Invoke-Button 'TerminateOwnedSessionButton'
        $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'terminate consent title'
        $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Terminate consent (decline)'
        Assert-ConsentTone 'Terminate consent' -Caution
        Assert-ConsentLayout 'Terminate consent' 'PodWin'
        Assert-DialogGeometry 'Terminate consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Invoke-Button 'CloseButton'
        Assert-Calls 0 $networkTrace
    }
    finally {
        if ($terminatePriorAppearance -cne 'Dark') {
            Set-DialogAppearance $terminatePriorAppearance
        }
    }
    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name 'Terminate PodWin (ID 70)?' } 'terminate consent title (confirm)'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Terminate consent (confirm)'
    Invoke-Button 'PrimaryButton'
    Assert-StoppedOwnedSessionFlyout 'confirmed stopped owned session'
    Assert-Calls 0 $terminateTrace
    Write-Host "PASS: owned-session create/observe/terminate consent journeys with exact dispatch; $terminateTrace"
}

function Assert-LateTermination {
    $viewport = $window.Current.BoundingRectangle
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $terminateTrace = "$observeTrace,owner:terminate"
    $noticeTitle = Get-ResourceValue 'OwnedSessionStateNotice'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $observeTitle = (Get-ResourceValue 'OwnedSessionObserveTitle') -f 'PodWin', 70
    $terminateTitle = (Get-ResourceValue 'SessionLaunchTerminateTitle') -f 'PodWin', 70
    $createConfirm = Get-ResourceValue 'SessionLaunchCreateConnectConfirm'
    $observeConfirm = Get-ResourceValue 'OwnedSessionObserveConfirm'
    $terminateConfirm = Get-ResourceValue 'SessionLaunchTerminateConfirm'
    $unknownText = Get-ResourceValue 'SessionLaunchOutcomeUnknown'
    $recoveryText = Get-ResourceValue 'SessionLaunchOutcomeUnknownRecovery'
    $stoppedText = Get-ResourceValue 'OwnedSessionStateStopped'
    $stoppedGuidance = Get-ResourceValue 'OwnedSessionStoppedGuidance'
    $unknownStatus = (Get-ResourceValue 'SessionStatusConnectedUnknown') -f 'PodWin session'
    $stoppedStatus = Get-ResourceValue 'SessionStatusStoppedStale'
    $stoppedBadge = Get-ResourceValue 'SessionStatusStoppedStale'
    $stoppedBadgeName = (Get-ResourceValue 'SessionCapabilityBadgeName') -f $stoppedBadge, (Get-ResourceValue 'SessionCapabilityOwned')

    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Late-termination create'
    $null = Wait-ForUi { Visible-Name $createTitle } 'late-termination create consent title'
    Invoke-NamedButton $createConfirm
    Assert-RunningOwnedSessionFlyout 'late-termination connected session' 'Connected · PodWin session'
    Assert-SessionStatusName 'Connected · PodWin session'
    Assert-Calls 0 $observeTrace

    Open-SessionFlyout
    Invoke-Button 'TerminateOwnedSessionButton'
    $null = Wait-ForUi { Visible-Name $terminateTitle } 'late-termination terminate consent title'
    $unknownPhaseDeadline = [DateTime]::UtcNow.AddSeconds(20)
    Invoke-NamedButton $terminateConfirm

    try {
        $null = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown-outcome notice' {
            Wait-ForUi { Test-ShellNotice $noticeTitle $unknownText } `
                'late-termination unknown-outcome notice after the confirmation wait'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown session status' {
            Assert-SessionStatusName $unknownStatus
        }
        $unknown = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown owned-session status' {
            Read-OwnedStatus $unknownText 'late-termination unknown-outcome status'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'unknown owned-session status bounds' {
            Assert-StatusText $unknown $viewport 'late-termination unknown-outcome status'
        }
        $recovery = Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery hint' {
            Wait-ForUi { Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText' } `
                'late-termination Check-state recovery hint'
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery text' {
            if ($recovery.Current.Name -cne $recoveryText) {
                throw 'The late-termination recovery hint did not match its resource text.'
            }
        }
        Invoke-LateTerminationUnknownPhaseCheck $unknownPhaseDeadline 'Check-state recovery hint bounds' {
            Assert-StatusText $recovery $viewport 'late-termination Check-state recovery hint'
        }
    }
    catch {
        $noticePresent = [bool](Test-ShellNotice $noticeTitle $unknownText)
        $statusElement = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
        $statusPresent = $statusElement -and $statusElement.Current.Name -ceq $unknownText
        $recoveryPresent = [bool](Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
        [Console]::Error.WriteLine(
            "LateTerminationUnknownFailed; Notice=$noticePresent; Status=$statusPresent; Recovery=$recoveryPresent")
        throw
    }

    try {
        $lateStopped = Wait-ForUi {
            $status = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
            $notice = By-Id 'Notice'
            $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
            $noticeClosed = -not $noticeOpen
            if ($status -and $status.Current.Name -ceq $stoppedGuidance -and
                $noticeClosed -and
                -not (Test-ShellNotice $noticeTitle $unknownText) -and
                -not (Test-ShellNotice $noticeTitle $stoppedText) -and
                -not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')) {
                $status
            }
        } 'late-termination closed warning, Stopped state, and cleared recovery hint'
        $badge = Wait-ForUi {
            $element = Find-VisibleSessionFlyoutElement 'SessionFlyoutStatusBadge'
            if ($element -and $element.Current.Name -ceq $stoppedBadgeName) { $element }
        } 'late-termination connected-stale Stopped flyout badge'
        Assert-StatusText $lateStopped $viewport 'late-termination Stopped status'
        Assert-SessionStatusName $stoppedStatus
        Assert-StatusText $badge $viewport 'late-termination connected-stale Stopped badge'
        if (By-Id 'TerminateOwnedSessionButton') {
            throw 'Terminate remained in the flyout after the late stop.'
        }
    }
    catch {
        $notice = By-Id 'Notice'
        $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
        $noticeSeverity = if (Test-ShellNotice $noticeTitle $unknownText) { 'Warning' }
            elseif (Test-ShellNotice $noticeTitle $stoppedText) { 'Informational' }
            else { 'None' }
        $statusElement = Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText'
        $statusStopped = $statusElement -and $statusElement.Current.Name -ceq $stoppedGuidance
        $terminateVisible = [bool](Find-VisibleSessionFlyoutElement 'TerminateOwnedSessionButton')
        $recoveryPresent = [bool](Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
        [Console]::Error.WriteLine(
            "LateTerminationStoppedFailed; NoticeOpen=$noticeOpen; NoticeSeverity=$noticeSeverity; Status=$statusStopped; TerminateVisible=$terminateVisible; Recovery=$recoveryPresent")
        throw
    }

    Close-SessionFlyout
    $longStaleName = 'smoke-web-0000-with-a-deliberately-long-name-for-stale-inspector-wrapping'
    Select-Navigation 'NavigateContainers' 'Containers after late owned-session termination'
    $staleWarning = Wait-ForUi {
        $warning = By-Id 'ContainersStaleSnapshotWarning'
        if ($warning -and -not $warning.Current.IsOffscreen -and
            $warning.Current.Name.StartsWith(
                'Session stopped — showing last-known snapshot from ',
                [StringComparison]::Ordinal) -and
            $warning.Current.Name.EndsWith(
                'Container states may no longer be active.',
                [StringComparison]::Ordinal)) {
            $warning
        }
    } 'stale Containers snapshot warning after late owned-session termination'
    Save-DetailsScreenshot 'containers-stale-banner'
    $staleList = Wait-ForUi { By-Id 'ContainerInventory' } 'populated stale container inventory'
    $staleScroll = $staleList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForStableOffset 'ContainerInventory'
    $longStaleRow = Wait-ForUi { Find-RowByText $staleList $longStaleName } 'long stale container row'
    if ($longStaleRow.Current.Name -notlike '*last-known snapshot; stale*') {
        throw "The stale container row accessible name omitted its snapshot context: '$($longStaleRow.Current.Name)'."
    }
    $longStaleRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $inspectorName = Wait-ForUi {
        $name = By-Id 'ContainerInspectorName'
        if ($name -and $name.Current.Name -ceq $longStaleName) { $name }
    } 'long stale inspector name'
    if ($inspectorName.Current.Name -cne $longStaleName) {
        throw "The stale inspector name was '$($inspectorName.Current.Name)' instead of '$longStaleName'."
    }
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "stale Containers in $theme"
        $null = Wait-ForUi { By-Id 'ContainersStaleSnapshotWarning' } "stale warning in $theme"
        $staleList = Wait-ForUi { By-Id 'ContainerInventory' } "stale inventory in $theme"
        $staleScroll = $staleList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
        $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $null = Wait-ForStableOffset 'ContainerInventory'
        $longStaleRow = Wait-ForUi { Find-RowByText $staleList $longStaleName } "long stale row in $theme"
        if ($longStaleRow.Current.Name -notlike '*last-known snapshot; stale*') {
            throw "The $theme stale row accessible name omitted its snapshot context."
        }
        $longStaleRow.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $inspectorName = Wait-ForUi {
            $name = By-Id 'ContainerInspectorName'
            if ($name -and $name.Current.Name -ceq $longStaleName) { $name }
        } "long stale inspector in $theme"
        if ($inspectorName.Current.Name -cne $longStaleName) {
            throw "The $theme stale inspector name did not retain the long container name."
        }
        Start-Sleep -Milliseconds 500
        Save-DetailsScreenshot "containers-stale-selected-$($theme.ToLowerInvariant())"
        $staleScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
        $null = Wait-ForStableOffset 'ContainerInventory'
        Save-DetailsScreenshot "containers-stale-recycled-$($theme.ToLowerInvariant())"
    }
    Set-DialogAppearance 'Light'
    Assert-Calls 0 $terminateTrace
    Write-Host 'PASS: late termination showed the stale Containers warning without a runtime read.'

    Open-SessionFlyout
    Invoke-Button 'ObserveOwnedSessionButton'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'
    $null = Wait-ForUi { Visible-Name $observeTitle } 'late-termination Check-state confirmation after Stopped'
    Invoke-NamedButton $observeConfirm
    Assert-StoppedOwnedSessionFlyout 'late-termination checked stopped session' $true
    Assert-SessionStatusName $stoppedStatus
    $null = Wait-ForUi {
        $notice = By-Id 'Notice'
        $noticeOpen = [bool]($notice -and -not $notice.Current.IsOffscreen)
        $noticeClosed = -not $noticeOpen
        $noticeClosed -and
            -not (Test-ShellNotice $noticeTitle $unknownText) -and
            -not (Test-ShellNotice $noticeTitle $stoppedText) -and
            -not (Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText')
    } 'late-termination closed warning and cleared hint after Check state'
    try {
        Assert-Calls 0 $terminateTrace
    }
    catch {
        $actual = Get-UiDiagnosticItemStatus
        [Console]::Error.WriteLine("LateTerminationCheckStateFailed; ExpectedTrace=$terminateTrace; Actual=$actual")
        throw
    }
    Write-Host "PASS: late Terminated changed the unknown outcome to Stopped without input; Check state made no runtime dispatch; $terminateTrace"
}

function Assert-EventsJourney {
    $createTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70"
    $observeTrace = "$createTrace,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Events create'
    $null = Wait-ForUi { Visible-Name "Create & connect 'PodWin'?" } 'events create consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 0 $observeTrace
    Assert-SessionStatusName 'Connected · PodWin session'

    Open-SessionFlyout
    Invoke-Button 'WatchSessionEventsButton'
    $dialog = Wait-ForUi { By-Id 'SessionEventsDialog' } 'session events dialog'
    Assert-FocusedId 'SessionEventsList' 'event watch starts with deterministic list focus'
    $idle = Wait-ForUi { By-Id 'SessionEventsStatus' } 'idle event status'
    if ((Read-ElementText $idle) -ne 'Not watching. Choose Start watching to consent.') {
        throw "Unexpected idle event status: '$(Read-ElementText $idle)'."
    }
    if (-not (Visible-Name 'No events are available yet. Events before Start are not shown.')) {
        throw 'The idle event view did not disclose that pre-Start events are unavailable.'
    }
    Invoke-Button 'PrimaryButton'
    $notice = Wait-ForUi { By-Id 'SessionEventsCapNotice' } 'bounded event cap notice'
    if ((Read-ElementText $notice) -ne
        'The 100 most recent events are shown. Older events were discarded from this open view.') {
        throw "Unexpected event cap notice: '$(Read-ElementText $notice)'."
    }
    $list = Wait-ForUi { By-Id 'SessionEventsList' } 'session events list'
    if (-not $list.Current.IsKeyboardFocusable -or
        $list.Current.Name -ne 'Session lifecycle event timeline') {
        throw "The event list was not named or keyboard reachable: '$($list.Current.Name)'."
    }
    $list.SetFocus()
    Assert-FocusWithin 'SessionEventsList' 'keyboard focus can enter the event timeline'
    Save-DetailsScreenshot 'session-events-watch'
    $ended = Wait-ForUi {
        $warning = By-Id 'SessionEventsStreamWarning'
        if ($warning -and $warning.Current.Name.StartsWith('Event watch disconnected: the stream ended.')) { $warning }
    } 'honest stream-ended status'
    if ($ended.Current.Name -notlike '*incomplete*') {
        throw 'EOF was presented as a complete or empty event result.'
    }
    Invoke-Button 'PrimaryButton'
    $stopped = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Watching this exact session.')) { $status }
    } 'fresh Start after the disconnected watch'
    if (-not $stopped) { throw 'A fresh watch did not Start explicitly.' }
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Watch stopped.')) { $status }
    } 'explicitly stopped event watch'
    Invoke-Button 'CloseButton'
    Open-SessionFlyout
    Invoke-Button 'WatchSessionEventsButton'
    $null = Wait-ForUi {
        $status = By-Id 'SessionEventsStatus'
        if ($status -and (Read-ElementText $status).StartsWith('Not watching.')) { $status }
    } 'fresh idle event dialog'
    if (By-Id 'SessionEventsCapNotice') {
        throw 'A reopened event dialog retained rows or the discarded-row notice.'
    }
    Invoke-Button 'PrimaryButton'
    $ownerLost = Wait-ForUi {
        $warning = By-Id 'SessionEventsStreamWarning'
        if ($warning -and $warning.Current.Name.StartsWith(
                'Event watch disconnected: the session or owner changed.')) { $warning }
    } 'owner-loss event status'
    if ($ownerLost.Current.Name -notlike '*incomplete*') {
        throw 'Owner loss was not presented as a disconnected, incomplete event watch.'
    }
    Save-DetailsScreenshot 'session-events-owner-loss'
    Invoke-Button 'CloseButton'
    Write-Host 'PASS: event watch required exact-owner Start, bounded the burst, supported keyboard focus, reported EOF and owner loss incomplete, and reopened idle after Stop.'
}

function Assert-OwnedStartFailure {
    $viewport = $window.Current.BoundingRectangle
    $startFailureTrace = "$startupTrace,info,storage:create,owner:create,owner:start-fail"

    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Owned-start failure'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    $failed = Wait-ForUi { By-Name 'PodWin could not confirm the outcome. The session state is unknown.' } 'start failure status'
    Assert-StatusText $failed $viewport 'start failure status'
    Assert-SessionStatusName 'Session state unknown'
    Save-ShellStatusScreenshots 'shell-status-unknown' 'Session state unknown'
    # The recovery text is inside the session flyout popup, which is outside $window's subtree.
    Open-SessionFlyout
    $recovery = Wait-ForUi { Find-VisibleSessionFlyoutElement 'OwnedSessionRecoveryText' } 'recovery text'
    Assert-StatusText $recovery $viewport 'recovery text'
    Assert-Calls 0 $startFailureTrace
    Open-SessionFlyout
    Assert-ButtonAbsentOrDisabled 'ObserveOwnedSessionButton' 'Observe enabled after an unknown start outcome.'
    Assert-ButtonAbsentOrDisabled 'TerminateOwnedSessionButton' 'Terminate enabled after an unknown start outcome.'
    Write-Host "PASS: owned-session start failure shows unknown state, recovery text, and disabled follow-up; $startFailureTrace"

    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request close after the unknown start outcome.' }
    $null = Wait-ForUi { Visible-Name 'Close PodWin and release its session after an unknown outcome?' } 'unknown-outcome close title'
    $null = Wait-ForUi { By-NamePrefix 'PodWin could not confirm the runtime identity or state of its requested session' } 'unknown-outcome close warning'
    Assert-ConsentLayout 'Unknown exit consent' 'PodWin'
    $null = Wait-ForUi {
        $value = By-Id 'ConsentFieldValue1'
        if ($value -and $value.Current.Name -eq 'Not confirmed') { $value }
    } "the unconfirmed Session ID value in the unknown-outcome close dialog"
    Assert-DialogGeometry 'Unknown exit consent' 'Light' -Ids @('ConsentFieldValue1', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    Assert-Running
    Assert-Calls 0 $startFailureTrace
    Write-Host "PASS: declining the unknown-outcome close keeps PodWin running with no owner release; $startFailureTrace"
}

function Test-ElementText($element, [string] $text) {
    if ($null -eq $element) { return $false }
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $text)
    return $null -ne $element.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

# Asserts that the title and the full message are both descendants of the outcome element itself.
function Assert-OutcomeText([string] $title, [string] $message, [string] $label) {
    $null = Wait-ForUi {
        $outcome = By-Id 'ImagePullOutcome'
        (Test-ElementText $outcome $title) -and (Test-ElementText $outcome $message)
    } "the $label title and message inside ImagePullOutcome"
}

# Search only inside the shell Notice InfoBar (UIA AutomationId from x:Name); StatusText elsewhere can repeat the message.
function Test-ShellNotice([string] $title, [string] $message) {
    $notice = By-Id 'Notice'
    (Test-ElementText $notice $title) -and (Test-ElementText $notice $message)
}

function Open-SessionContext {
    Open-SessionFlyout
    $null = Wait-ForUi { By-Id 'ObserveOwnedSessionButton' } 'the Check state button in the session flyout'
}

function Assert-SessionFlyoutActions([string[]] $Present, [string[]] $Absent, [string] $Description) {
    # Inapplicable actions are collapsed, so an absent action must not be in the UIA tree at all.
    Open-SessionFlyout
    foreach ($id in $Present) {
        $null = Wait-ForUi { By-Id $id } "$Description action $id"
    }
    foreach ($id in $Absent) {
        if (By-Id $id) { throw "$Description must collapse $id, but it is still in the UIA tree." }
    }
}

function Assert-SessionFlyoutBadge([string] $Expected, [string] $Description) {
    Open-SessionFlyout
    $observed = '<missing>'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        $badge = By-Id 'SessionFlyoutStatusBadge'
        if ($badge) {
            $observed = $badge.Current.Name
            if ($observed -ceq $Expected -or
                $observed.StartsWith("$Expected. ", [StringComparison]::Ordinal)) { return }
            if ($PseudoLocale) {
                    $pseudoBadge = Get-ExpectedUiText $Expected
                    $connectedOwned = (
                        Get-ResourceValue 'SessionStatusConnected') -f (
                        Get-ResourceValue 'SessionStatusOwnedName')
                    if ($Expected -ceq $connectedOwned) {
                        $pseudoBadge = (
                            Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f
                            (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusOwnedName'))
                    }
                    if ($observed -ceq $pseudoBadge) { return }
                $pseudoExpected = (
                    Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityBadgeName')) -f
                        $pseudoBadge,
                    (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityOwned'))
                if ($observed -ceq $pseudoExpected) { return }
            }
        }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    [Console]::Error.WriteLine(
        "SessionFlyoutBadgeFailed; Description=$Description; Expected=$Expected; Observed=$observed")
    throw "$Description expected badge '$Expected' but observed '$observed'."
}

function Assert-SessionFlyoutCapability(
        [string] $Badge, [string] $Capability, [string] $Guidance, [string] $Description) {
    Open-SessionFlyout
    $expectedBadgeName = (Get-ExpectedUiText (
        Get-ResourceValue 'SessionCapabilityBadgeName')) -f $Badge, $Capability
    $observedBadge = Wait-ForUi {
        $element = By-Id 'SessionFlyoutStatusBadge'
        if ($element -and $element.Current.Name -ceq $expectedBadgeName) { $element }
    } "$Description accessible badge"
    $capabilityPill = Wait-ForUi {
        $element = By-Id 'SessionCapabilityText'
        if ($element -and $element.Current.Name -ceq $Capability) { $element }
    } "$Description capability pill"
    Assert-VisibleBounds $capabilityPill $window.Current.BoundingRectangle "$Description capability pill"
    if ($Guidance) {
        $guidanceText = Wait-ForUi {
            $element = By-Id 'SessionFlyoutGuidance'
            if ($element -and $element.Current.Name -ceq $Guidance) { $element }
        } "$Description guidance"
        Assert-VisibleBounds $guidanceText $window.Current.BoundingRectangle "$Description guidance"
    }
    elseif (Find-VisibleSessionFlyoutElement 'SessionFlyoutGuidance') {
        throw "$Description must not show session capability guidance."
    }
    Write-Host "PASS: $Description exposed the capability '$Capability' and its expected guidance."
}

function Wait-ForSessionFlyoutToSettle(
        [string] $Description,
        [int] $MinimumStableMilliseconds = 250,
        [int] $MaximumMilliseconds = 3000) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $stableTimer = $null
    $previous = $null
    do {
        $flyout = Find-VisibleSessionFlyoutElement 'SessionFlyout'
        if ($flyout) {
            try {
                $bounds = $flyout.Current.BoundingRectangle
                $snapshot = if ($bounds.IsEmpty -or
                    -not (Test-VisibleBounds $flyout $window.Current.BoundingRectangle)) {
                    $null
                }
                else {
                    $bounds.ToString()
                }
                if ($snapshot) {
                    if ($previous -ceq $snapshot) {
                        if ($null -eq $stableTimer) {
                            $stableTimer = [Diagnostics.Stopwatch]::StartNew()
                        }
                        if ($stableTimer.ElapsedMilliseconds -ge $MinimumStableMilliseconds) {
                            return $flyout
                        }
                    }
                    else {
                        $previous = $snapshot
                        $stableTimer = [Diagnostics.Stopwatch]::StartNew()
                    }
                }
                else {
                    $previous = $null
                    $stableTimer = $null
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                $previous = $null
                $stableTimer = $null
            }
        }
        else {
            $previous = $null
            $stableTimer = $null
        }
        Start-Sleep -Milliseconds 50
    } while ($timer.ElapsedMilliseconds -lt $MaximumMilliseconds)
    throw "$Description did not become visible with stable bounds within $MaximumMilliseconds ms."
}

function Assert-SessionFlyoutCapabilityInLight(
        [string] $Badge, [string] $Capability, [string] $Guidance, [string] $Description,
        [string] $ScreenshotName, [string] $ReturnNavigationId) {
    $priorAppearance = if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
        $script:dialogAppearance
    }
    else {
        $status = (Wait-ForUi { By-Id 'PageTitle' } "$Description current appearance").Current.ItemStatus
        $appearance = [regex]::Match($status, ';Theme=([^;]+);')
        if (-not $appearance.Success) {
            throw "$Description current appearance could not be read from PageTitle ItemStatus '$status'."
        }
        $appearance.Groups[1].Value
    }
    try {
        Set-DialogAppearance 'Light'
        Assert-SessionFlyoutCapability $Badge $Capability $Guidance "$Description in Light"
        $flyout = Wait-ForSessionFlyoutToSettle "$Description Light SessionFlyout"
        Save-HoverTooltipScreenshot $ScreenshotName ($flyout.Current.BoundingRectangle)
        $captureSummary = 'screen capture was not requested'
        if ($EvidenceDirectory) {
            $screenshot = Join-Path $EvidenceDirectory "$ScreenshotName.png"
            if (-not (Test-Path -LiteralPath $screenshot -PathType Leaf)) {
                throw "$Description Light SessionFlyout screenshot was not written to '$screenshot'."
            }
            $captureSummary = "open flyout screen capture was saved to '$screenshot'"
        }
        Write-Host "PASS: $Description capability and guidance were asserted in Light; $captureSummary."
    }
    finally {
        Close-SessionFlyout
        if ($priorAppearance -ne 'Light') {
            Set-DialogAppearance $priorAppearance
        }
    }
    (Wait-ForUi { By-Id $ReturnNavigationId } "$Description navigation after Light proof").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Assert-RunningOwnedSessionFlyout(
    [string] $Description,
    [string] $ExpectedBadge = 'Detached · Running') {
    Assert-SessionFlyoutBadge $ExpectedBadge $Description
    if (Find-VisibleSessionFlyoutElement 'OwnedSessionStatusText') {
        throw "$Description repeated the bare Running state below its Detached Running badge."
    }
    $null = Wait-ForUi { By-Id 'TerminateOwnedSessionButton' } "$Description Terminate action"
}

function Assert-StoppedOwnedSessionFlyout(
    [string] $Description,
    [bool] $ConnectedStale = $false) {
    $badge = if ($ConnectedStale) {
        Get-ResourceValue 'SessionStatusStoppedStale'
    }
    else {
        'Detached · Stopped'
    }
    Assert-SessionFlyoutBadge $badge $Description
    $expected = Get-ResourceValue 'OwnedSessionStoppedGuidance'
    $guidance = Wait-ForUi {
        $element = By-Id 'OwnedSessionStatusText'
        if ($element -and $element.Current.Name -ceq $expected) { $element }
    } "$Description stopped-session guidance"
    Assert-VisibleBounds $guidance $window.Current.BoundingRectangle "$Description stopped-session guidance"
    if ($ConnectedStale) {
        Assert-SessionFlyoutActions `
            -Present 'ObserveOwnedSessionButton', 'DisconnectButton' `
            -Absent 'TerminateOwnedSessionButton', 'DiscoverButton' `
            $Description
    }
    else {
        Assert-SessionFlyoutActions `
            -Present 'ObserveOwnedSessionButton', 'DiscoverButton' `
            -Absent 'TerminateOwnedSessionButton' `
            $Description
    }
}

function Initialize-WindowProbe {
    if (-not ('PodWinSmoke.WindowProbe' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name WindowProbe -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindow(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindowVisible(System.IntPtr window);
'@
    }
}

function Write-RetainedReusableCloseFailure(
    [string] $Variant, [IntPtr] $LaunchHandle, [string] $Reason) {
    $diagnosticVariant = $Variant -replace '[\r\n;]', ' '
    $diagnosticReason = $Reason -replace '[\r\n;]', ' '
    $isWindow = 'unavailable'
    $isWindowVisible = 'unavailable'
    try {
        Initialize-WindowProbe
        $isWindow = [PodWinSmoke.WindowProbe]::IsWindow($LaunchHandle)
        $isWindowVisible = [PodWinSmoke.WindowProbe]::IsWindowVisible($LaunchHandle)
    }
    catch { }
    $itemStatus = Get-UiDiagnosticValue { Get-UiDiagnosticItemStatus }
    $noticeName = 'missing'
    $noticeText = 'missing'
    try {
        $notice = By-Id 'Notice'
        if ($notice) {
            $noticeName = Get-UiDiagnosticValue { $notice.Current.Name }
            $noticeText = Get-UiDiagnosticValue {
                $textCondition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Text)
                @($notice.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                    ForEach-Object { $_.Current.Name }) -join ' | '
            }
        }
    }
    catch { }
    [Console]::Error.WriteLine(
        "RetainedReusableCloseFailed; Variant=$diagnosticVariant; Reason=$diagnosticReason; IsWindow=$isWindow; IsWindowVisible=$isWindowVisible; ItemStatus=$itemStatus; NoticeName=$noticeName; NoticeText=$noticeText")
}

function Assert-RetainedReusableClose(
        [ValidateSet('Plain', 'AltF', 'Settings', 'CancelRace')] [string] $Variant) {
    $script:phase = "retained reusable $Variant close fixture"
    $launchHandle = [IntPtr]::Zero
    $failureReason = 'launch window handle'
    try {
        $launchHandle = [IntPtr] $window.Current.NativeWindowHandle
        if ($Variant -eq 'Plain') {
            $failureReason = 'Retained status did not settle'
            Assert-SessionStatusName 'Retained PodWin session available'
        }
        else {
            if ($Variant -eq 'Settings') {
                Set-MinimumWindow
                Set-DialogAppearance 'Light'
                $script:phase = "retained reusable $Variant Settings"
            }
            $failureReason = 'Retained session flyout state'
            Assert-SessionFlyoutBadge 'Retained PodWin session available' 'retained reusable flyout'
            Assert-SessionFlyoutActions @('ReconnectOwnedSessionButton', 'DiscoverButton') `
                @('CreateOwnedSessionButton') 'retained reusable flyout'
            $retainedText = Get-ResourceValue 'SessionFlyoutRetainedSession'
            $null = Wait-ForUi {
                $text = Find-VisibleSessionFlyoutElement 'RetainedSessionStatusText'
                if ($text -and $text.Current.Name -ceq $retainedText) { $text }
            } 'exact retained session status text'

            Initialize-KeyboardInput
            $reconnect = Wait-ForUi {
                $element = Find-VisibleSessionFlyoutElement 'ReconnectOwnedSessionButton'
                if ($element -and $element.Current.IsEnabled) { $element }
            } 'enabled retained-session reconnect button'
            $reconnect.SetFocus()
            $failureReason = 'Alt+M opened create consent'
            Send-Chord @([uint16] 0x12) ([uint16] 0x4D)
            Start-Sleep -Milliseconds 1500
            $createTitle = $null
            try {
                $createTitle = Visible-Name ((Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin')
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            if ($createTitle) { throw 'Alt+M opened retained-session create consent.' }

            Open-SessionFlyout
            $reconnect = Wait-ForUi {
                $element = Find-VisibleSessionFlyoutElement 'ReconnectOwnedSessionButton'
                if ($element -and $element.Current.IsEnabled) { $element }
            } 'enabled retained-session reconnect button after Alt+M'
            $reconnect.SetFocus()
            $failureReason = 'Alt+F reconnect consent did not open'
            Send-Chord @([uint16] 0x12) ([uint16] 0x46)
            $null = Wait-ForUi {
                Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin')
            } 'retained-session reconnect consent title'

            if ($Variant -eq 'CancelRace') {
                $failureReason = 'cancel-race close target integrity'
                $process.Refresh()
                if ($process.MainWindowHandle -ne $launchHandle) {
                    throw 'CloseMainWindow would target a different top-level window than the launched main window.'
                }
                $failureReason = 'cancel-race CloseMainWindow request'
                $closeWatch = [Diagnostics.Stopwatch]::StartNew()
                Invoke-Button 'CloseButton'
                if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request retained-session close.' }
            }
            else {
                $failureReason = 'cancel reconnect consent'
                Invoke-Button 'CloseButton'
                $null = Wait-ForUi {
                    -not (Visible-Name ((Get-ResourceValue 'SessionLaunchReconnectConnectTitle') -f 'PodWin'))
                } 'retained-session reconnect consent dismissed'
                $failureReason = 'post-cancel close target integrity'
                $process.Refresh()
                if ($process.MainWindowHandle -ne $launchHandle) {
                    throw 'CloseMainWindow would target a different top-level window than the launched main window.'
                }
                $failureReason = 'CloseMainWindow request'
                $closeWatch = [Diagnostics.Stopwatch]::StartNew()
                if (-not $process.CloseMainWindow()) {
                    throw 'Native smoke could not request retained-session close.'
                }
            }
        }

        if ($Variant -eq 'Plain') {
            $failureReason = 'plain close target integrity'
            $process.Refresh()
            if ($process.MainWindowHandle -ne $launchHandle) {
                throw 'CloseMainWindow would target a different top-level window than the launched main window.'
            }
            $failureReason = 'plain CloseMainWindow request'
            $closeWatch = [Diagnostics.Stopwatch]::StartNew()
            if (-not $process.CloseMainWindow()) {
                throw 'Native smoke could not request retained-session close.'
            }
        }

        $failureReason = 'unexpected owner release dialog'
        while (-not $process.WaitForExit(100)) {
            try {
                if ((Visible-Name 'Close PodWin and release its session?') -or
                    (Visible-Name 'Close PodWin and release its session after an unknown outcome?')) {
                    throw 'A release dialog appeared although PodWin owns no session.'
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            if ($closeWatch.ElapsedMilliseconds -ge 10000) {
                $failureReason = '10-second close deadline'
                throw "PodWin did not exit within 10 s after CloseMainWindow ($Variant)."
            }
        }
        Write-Host "MEASURED: retained reusable $Variant close exited in $($closeWatch.ElapsedMilliseconds) ms"
    }
    catch {
        try {
            Write-RetainedReusableCloseFailure $Variant $launchHandle $failureReason
        }
        catch {
            [Console]::Error.WriteLine(
                "RetainedReusableCloseFailed; Variant=$Variant; Reason=diagnostic collection unavailable")
        }
        throw
    }
}

function Open-ImagePullDialog([string]$reference) {
    Invoke-Button 'ImagesPullOpenButton'
    $box = Wait-ForUi { By-Id 'ImagePullReference' } 'the pull reference box in the Pull image dialog'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($reference)
    return $box
}

function Open-ImageTagDialog([string]$reference) {
    $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'the image inventory list'
    $row = Wait-ForUi {
        foreach ($item in Get-RealizedListItems $imageList) {
            if ((Get-RowTexts $item) -contains 'smoke') {
                Scroll-ElementIntoView $item 'the source image row'
                return $item
            }
        }
    } 'the source image row'
    $buttons = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
    $more = @($buttons | Where-Object {
        $_.Current.AutomationId.StartsWith('ImagesRowActions_', [StringComparison]::Ordinal)
    })[0]
    if (-not $more) { throw 'The source image row did not expose its More button.' }
    $more.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $addName = Get-ResourceValue 'ImageAddTagAction.AutomationProperties.Name'
    $add = Wait-ForUi { By-Name $addName } 'Add local tag menu item'
    $add.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $box = Wait-ForUi { By-Id 'ImageTagTarget' } 'the local tag target box'
    $box.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($reference)
    $id = Wait-ForUi { By-Id 'ImageTagSourceId' } 'the full source image ID'
    if ($id.Current.Name -cne 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210') {
        throw 'The local tag dialog did not expose the full source image ID.'
    }
    return $box
}

function Get-ImageTagMutationCount {
    $title = Wait-ForUi {
        $candidate = By-Id 'PageTitle'
        if ($candidate -and $candidate.Current.ItemStatus.StartsWith(
                'NativeSmoke;Reads=', [StringComparison]::Ordinal)) { $candidate }
    } 'native image-tag mutation trace'
    $match = [regex]::Match(
        $title.Current.ItemStatus,
        '^NativeSmoke;Reads=\d+;Trace=(?<Trace>.*);Theme=')
    if (-not $match.Success) {
        throw 'The native smoke state did not expose the image-tag trace.'
    }
    return @($match.Groups['Trace'].Value.Split(',') |
        Where-Object { $_ -ceq 'owned:image-tag' }).Count
}

function Assert-ImageTagMutationDelta(
    [int] $Before, [int] $ExpectedDelta, [string] $Description) {
    $expected = $Before + $ExpectedDelta
    $null = Wait-ForUi {
        if ((Get-ImageTagMutationCount) -eq $expected) { By-Id 'PageTitle' }
    } "$Description mutation count"
    Start-Sleep -Milliseconds 1000
    $settled = Get-ImageTagMutationCount
    if ($settled -ne $expected) {
        throw "$Description dispatched an unexpected image-tag mutation count: $settled (expected $expected)."
    }
}

function Assert-ImageTagStatusCleared([string] $Description) {
    $null = Wait-ForUi {
        $status = By-Id 'ImagesActionStatus'
        if ($status -and $status.Current.Name -ceq '') { $status }
    } "$Description cleared status"
}

function Assert-ImageTagStatus([string] $ResourceKey, [string] $Description) {
    $expected = Get-ResourceValue $ResourceKey
    $status = Wait-ForUi {
        $candidate = By-Id 'ImagesActionStatus'
        if ($candidate -and $candidate.Current.Name -ceq $expected) { $candidate }
    } "$Description exact resource status"
    Assert-StatusText $status $window.Current.BoundingRectangle $Description
}

function Assert-ImageTagJourney {
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image tag create'
    $createTitle = (Get-ResourceValue 'SessionLaunchCreateConnectTitle') -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'image tag create consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image-tag owned session' 'Connected · PodWin session'
    Close-SessionFlyout
    Select-Navigation 'NavigateImages' 'Images for local tag journey'
    $null = Wait-ForUi { By-Id 'ImageInventory' } 'local tag image inventory'

    $alias = 'example.invalid/podwin/alias:fixture'
    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $alias
    Assert-ImageTagStatusCleared 'cancel'
    Invoke-Button 'ImageTagReview'
    $consentTitle = Get-ResourceValue 'ImageTagConfirmationTitle'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'local tag consent'
    $sourceId = 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210'
    $consentMessage = (Get-ResourceValue 'ImageTagConfirmationMessage') -f $sourceId, $alias, 'PodWin'
    $null = Wait-ForUi { Visible-Name $consentMessage } 'consent exact source, destination, and session'
    Invoke-Button 'CloseButton'
    Assert-ImageTagStatus 'ImageTagCanceled' 'cancel'
    Assert-ImageTagMutationDelta $before 0 'cancel'

    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog 'example.invalid/podwin/collision:fixture'
    Assert-ImageTagStatusCleared 'collision'
    Invoke-Button 'ImageTagReview'
    $null = Wait-ForUi { By-Id 'ImageTagValidation' } 'collision validation'
    $null = Wait-ForUi {
        By-Name (Get-ResourceValue 'ImageTagInvalidReference')
    } 'collision exact validation resource'
    if (Visible-Name $consentTitle) { throw 'A colliding local tag opened confirmation.' }
    Assert-ImageTagMutationDelta $before 0 'collision'
    Invoke-Button 'CloseButton'

    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog 'example.invalid/podwin/existing:fixture'
    Assert-ImageTagStatusCleared 'already-tagged'
    Invoke-Button 'ImageTagReview'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'already-tagged confirmation'
    Invoke-Button 'PrimaryButton'
    Assert-ImageTagStatus 'ImageTagAlreadyTagged' 'already-tagged'
    Assert-ImageTagMutationDelta $before 0 'already-tagged'

    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog $alias
    Assert-ImageTagStatusCleared 'alias success'
    Invoke-Button 'ImageTagReview'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'alias success confirmation'
    Invoke-Button 'PrimaryButton'
    Assert-ImageTagStatus 'ImageTagSucceeded' 'alias success'
    Assert-ImageTagMutationDelta $before 1 'alias success'

    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog 'example.invalid/podwin/stale:fixture'
    Assert-ImageTagStatusCleared 'stale-plan'
    Invoke-Button 'ImageTagReview'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'stale-plan confirmation'
    Invoke-Button 'PrimaryButton'
    Assert-ImageTagStatus 'ImageTagPlanStale' 'stale-plan'
    Assert-ImageTagMutationDelta $before 0 'stale-plan'

    $before = Get-ImageTagMutationCount
    $null = Open-ImageTagDialog 'example.invalid/podwin/uncertain:fixture'
    Assert-ImageTagStatusCleared 'uncertain outcome'
    Invoke-Button 'ImageTagReview'
    $null = Wait-ForUi { Visible-Name $consentTitle } 'uncertain outcome confirmation'
    Invoke-Button 'PrimaryButton'
    Assert-ImageTagStatus 'ImageTagUnknownOutcome' 'uncertain outcome'
    Assert-ImageTagMutationDelta $before 1 'uncertain outcome'
    Write-Host 'PASS: local tag cancel, collision, already-present, alias, stale-plan, and uncertain-outcome journeys completed.'
}

function Assert-ImagePullSignpostNoOverlap(
    [System.Windows.Rect] $SignpostBounds,
    [System.Windows.Rect] $ReferenceBounds,
    [System.Windows.Rect] $ReviewBounds,
    [System.Windows.Rect] $CloseBounds) {
    foreach ($rect in @(
        @{ Name = 'signpost'; Bounds = $SignpostBounds },
        @{ Name = 'reference'; Bounds = $ReferenceBounds },
        @{ Name = 'review'; Bounds = $ReviewBounds },
        @{ Name = 'close'; Bounds = $CloseBounds })) {
        if ($rect.Bounds.IsEmpty -or $rect.Bounds.Width -le 0 -or $rect.Bounds.Height -le 0) {
            throw "Image pull signpost overlap check requires positive $($rect.Name) bounds."
        }
    }
    $referenceOverlap = $SignpostBounds.IntersectsWith($ReferenceBounds)
    $reviewOverlap = $SignpostBounds.IntersectsWith($ReviewBounds)
    $closeOverlap = $SignpostBounds.IntersectsWith($CloseBounds)
    if ($referenceOverlap -or $reviewOverlap -or $closeOverlap) {
        throw "Image pull signpost overlaps dialog content: reference=$referenceOverlap; review=$reviewOverlap; close=$closeOverlap."
    }
    [pscustomobject]@{
        Reference = $referenceOverlap
        Review = $reviewOverlap
        Close = $closeOverlap
    }
}

function Assert-ImagePullJourney {
    $viewport = $window.Current.BoundingRectangle
    $observeTrace = "$startupTrace,info,storage:create,owner:create,owner:start,info,storage:ready:70,info,owned:containers,owned:images,info,gate:Inventory,info,owned:containers,owned:images"
    $discoveredTrace = "$observeTrace,gate:Discover,info"
    $externalConnectTrace = "$discoveredTrace,gate:Inventory,info,containers,images"
    $switchTrace = "$externalConnectTrace,gate:Inventory,info,owned:containers,owned:images"
    $connectTrace = "$switchTrace,gate:Inventory,info,owned:containers,owned:images"
    $pullTrace = "$connectTrace,owned:image-pull"
    $refreshTrace = "$pullTrace,gate:Inventory,info,owned:containers,owned:images"
    $reference = 'example.invalid/podwin/pulled:fixture'
    $idlePullName = Get-ExpectedUiText (Get-ResourceValue 'ImagesPullOpenIdleLabel')
    $pullingPullName = Get-ExpectedUiText (Get-ResourceValue 'ImagesPullOpenPullingLabel')
    $ownedSessionBaseName = Get-ResourceValue 'SessionStatusOwnedName'
    $ownedConnectedBaseName = (Get-ResourceValue 'SessionStatusConnected') -f `
        $ownedSessionBaseName
    $ownedSessionName = Get-ExpectedUiText $ownedSessionBaseName
    $ownedConnectedName = (
        Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f $ownedSessionName
    Open-SessionFlyout
    Invoke-Button 'CreateOwnedSessionButton'
    Continue-DefaultSessionSetup 'Image pull create'
    $createTitle = (Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchCreateConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $createTitle } 'create and connect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-RunningOwnedSessionFlyout 'image-pull created and connected session' $ownedConnectedBaseName
    Assert-Calls 0 $observeTrace

    $script:phase = 'connect to the external session before switching'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusRunningDetached'))
    Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning') 'image-pull owner disconnected before discovery'
    Open-SessionFlyout
    Invoke-Button 'DiscoverButton'
    Open-SessionFlyout
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker after Discover'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'the external UI smoke session in the picker').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $externalConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $null = Wait-ForUi { Visible-Name $externalConnectTitle } 'external connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $externalConnectTrace
    Assert-SessionStatusName ((Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f 'UI smoke')
    $externalRow = Wait-ForUi { Visible-Name 'smoke-web' } 'external session container row'
    $externalFooter = (Wait-ForUi { By-Id 'SnapshotText' } 'external session footer').Current.Name
    Assert-SessionFlyoutCapability `
        ((Get-ExpectedUiText (Get-ResourceValue 'SessionStatusConnected')) -f 'UI smoke') `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityExternal')) `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionFlyoutGuidanceOwned')) `
        'external connection with a held PodWin owner'

    $script:phase = 'disconnect the external session before connecting PodWin'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionStatusName (Get-ExpectedUiText (Get-ResourceValue 'SessionStatusRunningDetached'))
    Assert-Calls 2 $externalConnectTrace
    Open-SessionFlyout
    $null = Wait-ForUi {
        $picker = Find-VisibleSessionFlyoutElement 'SessionPicker'
        $picker -and $picker.GetCurrentPattern(
            [System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection().Count -eq 0
    } 'external picker selection cleared by Disconnect'
    Write-Host 'PASS: ImagePull Disconnect cleared the external picker selection.'

    $script:phase = 'connect the owned session after Disconnect'
    Invoke-Button 'ConnectButton'
    $ownedConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'PodWin'
    $null = Wait-ForUi { Visible-Name $ownedConnectTitle } 'owned connection consent after external disconnect'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'owned connection consent after external disconnect'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $switchTrace
    Assert-SessionStatusName $ownedConnectedName
    Write-Host 'PASS: ImagePull Disconnect -> Connect switched external to the owned PodWin session.'
    Assert-SessionFlyoutCapability `
        $ownedConnectedName `
        (Get-ExpectedUiText (Get-ResourceValue 'SessionCapabilityOwned')) `
        '' `
        'owned connection'
    Save-ShellStatusScreenshots 'shell-status-owned' (
        $ownedConnectedName)
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'DisconnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'connected owned flyout'
    Assert-SessionFlyoutBadge (
        $ownedConnectedBaseName) 'connected owned flyout'
    Close-SessionFlyout

    # Disconnect only clears the connection: the owned session is retained, so no runtime call or termination follows.
    $script:phase = 'disconnect the owned session'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    Assert-SessionFlyoutBadge (Get-ResourceValue 'SessionFlyoutBadgeDetachedRunning') 'disconnected owned flyout'
    Assert-SessionFlyoutActions -Present 'ObserveOwnedSessionButton', 'ConnectButton', 'TerminateOwnedSessionButton' `
        -Absent 'DisconnectButton', 'CreateOwnedSessionButton', 'ReconnectOwnedSessionButton' 'disconnected owned flyout'
    Assert-Calls 2 $switchTrace
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name $ownedConnectTitle } 'reconnect consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectTrace
    Assert-SessionStatusName $ownedConnectedName

    $script:phase = 'owned image pull'
    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor').SetFocus()
    Select-Navigation 'NavigateImages' 'Images navigation for owned image pull'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        if ($open -and $open.Current.Name -ceq $idlePullName) { $open }
    } "the Pull image button named '$idlePullName' while idle"
    $lightAccentFill = Measure-CommandPaletteAccentFill 'Light'
    if (By-Id 'ImagePullReference') {
        throw 'The Pull image dialog must stay closed until the Pull image button is invoked.'
    }
    $pullReference = Open-ImagePullDialog $reference
    $review = Wait-ForUi { By-Id 'ImagePullStart' } 'the image pull review button'
    $expectedReviewName = Get-ExpectedUiText (Get-ResourceValue 'ImagePullDialog.PrimaryButtonText')
    if ($review.Current.Name -ne $expectedReviewName) {
        throw "The image pull review button read '$($review.Current.Name)'."
    }
    $expectedPullHelp = Get-ExpectedUiText (
        Get-ResourceValue 'ImagePullReference.AutomationProperties.HelpText')
    if ($pullReference.Current.HelpText -ne $expectedPullHelp) {
        throw 'The image reference field did not announce the separate confirmation.'
    }
    $script:phase = 'image pull signpost'
    $signpost = Wait-ForUi { By-Id 'ImagePullSignpost' } 'the image pull signpost'
    $dialogParts = Wait-ForUi { Get-DialogParts } 'the Pull image dialog card'
    $dialogCardBounds = $dialogParts.Host.Current.BoundingRectangle
    $referenceBounds = $pullReference.Current.BoundingRectangle
    $signpostBounds = $signpost.Current.BoundingRectangle
    $reviewBounds = $review.Current.BoundingRectangle
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'the Pull image dialog Close button'
    $closeBounds = $closeButton.Current.BoundingRectangle
    Assert-VisibleBounds $signpost $dialogCardBounds 'the image pull signpost in the dialog card' -UseRoundingTolerance
    $overlaps = Assert-ImagePullSignpostNoOverlap `
        $signpostBounds $referenceBounds $reviewBounds $closeBounds
    if ($PseudoLocale) {
        $textPattern = $signpost.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern)
        $lineRects = @($textPattern.DocumentRange.GetBoundingRectangles())
        $uniqueTops = @($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
        if ($uniqueTops.Count -lt 2) { throw "Pseudo-locale ImagePullSignpost wrapped to only $($uniqueTops.Count) line(s)." }
    }
    Write-Host "MEASURED: image pull signpost card=$dialogCardBounds; signpost=$signpostBounds; reference=$referenceBounds; review=$reviewBounds; close=$closeBounds; overlaps=$($overlaps.Reference),$($overlaps.Review),$($overlaps.Close)."
    Write-Host 'PASS: image pull signpost is fully inside the dialog card and does not overlap the reference box or dialog buttons.'
    Save-DetailsScreenshot 'image-pull-signpost'
    Assert-Calls 2 $connectTrace
    Invoke-Button 'ImagePullStart'
    $pullConsentTitle = Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationTitle')
    $pullConsentMessage = (Get-ExpectedUiText (Get-ResourceValue 'ImagePullConfirmationMessage')) -f `
        $reference, 'PodWin'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title'
    $null = Wait-ForUi { By-Name $pullConsentMessage } 'pull consent names the exact reference'
    Assert-FocusedId 'CloseButton' 'initial keyboard focus on the image-pull Close button'
    Assert-ConsentTone 'Image pull consent'
    Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Light' $lightAccentFill
    Invoke-Button 'CloseButton'
    Assert-Calls 2 $connectTrace
    $pullCompleted = Get-ExpectedUiText (Get-ResourceValue 'ImagePullSucceeded')
    if (By-Name $pullCompleted) { throw 'Declined pull reported completion.' }

    # Cancel on the Pull image dialog closes it without opening consent or dispatching anything.
    $null = Open-ImagePullDialog $reference
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ImagePullReference') } 'the Pull image dialog closed after Cancel'
    if (Visible-Name $pullConsentTitle) { throw 'Cancel on the Pull image dialog opened the consent dialog.' }
    Assert-Calls 2 $connectTrace

    # Declining Check state is zero-dispatch and leaves an unrelated shell notice that the next confirmed pull must not clear.
    $declinedMessage = Get-ExpectedUiText (Get-ResourceValue 'SessionLaunchConsentDeclined')
    Open-SessionContext
    Invoke-Button 'ObserveOwnedSessionButton'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Check state consent'
    $observeTitle = (Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionObserveTitle')) -f 'PodWin', 70
    $null = Wait-ForUi { Visible-Name $observeTitle } 'check-state consent title (decline)'
    Invoke-Button 'CloseButton'
    Assert-Calls 2 $connectTrace
    Write-Host 'PASS: Check state consent declined with no session flyout and no runtime dispatch.'
    # Owned-session state is Informational, so the shell Notice InfoBar (Warning/Error only) does not show it; read the flyout instead.
    $null = Read-OwnedStatus $declinedMessage 'declined check state (before the confirmed pull)'
    Close-SessionFlyout

    $null = Open-ImagePullDialog $reference
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (confirm)'
    Invoke-Button 'PrimaryButton'
    $done = Wait-ForUi { By-Name $pullCompleted } 'pull completion status'
    # The confirmed pull must leave the unrelated owned-session state message intact; close the flyout so it cannot obscure later checks.
    $null = Read-OwnedStatus $declinedMessage 'after the confirmed pull'
    Close-SessionFlyout
    Assert-StatusText $done $viewport 'pull completion status'
    $completedOutcome = Wait-InViewport { By-Id 'ImagePullOutcome' } 'the pull completed result notice'
    Assert-OutcomeText (Get-ExpectedUiText (Get-ResourceValue 'ImagePullOutcomeSucceededTitle')) `
        $pullCompleted 'completed pull'
    $null = Wait-InViewport { By-Id 'ImagePullRefresh' } 'the inline refresh in the completed result'
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the completed pull outcome'
    $failedOperation = Get-ExpectedUiText 'failed operation'
    $null = Wait-ForUi {
        $snapshot = By-Id 'SnapshotText'
        $staleAfterPull = Get-ExpectedUiText (Get-ResourceValue 'ShellSnapshotStaleAfterPull')
        $staleAfterPullParts = $staleAfterPull -split '\{0:g\}', 2
        $snapshot -and
            $snapshot.Current.Name.Contains($staleAfterPullParts[0]) -and
            $snapshot.Current.Name.Contains($staleAfterPullParts[1]) -and
            -not $snapshot.Current.Name.Contains($failedOperation)
    } 'the shell snapshot marked stale after the completed pull without claiming failure'
    # Scope self-checks: text present elsewhere in the window must not satisfy either matcher.
    if (Test-ElementText (By-Id 'ImagePullOutcome') $declinedMessage) { throw 'The outcome matcher accepted the shell notice message from outside ImagePullOutcome.' }
    if (Test-ShellNotice (Get-ExpectedUiText (Get-ResourceValue 'OwnedSessionStateNotice')) $pullCompleted) {
        throw 'The shell notice matcher accepted the pull status text from outside the notice.'
    }
    $null = Wait-InViewport { By-Id 'ImagesPullOpenButton' } 'the Pull image button in the completed framing'
    $null = Wait-InViewport { By-Id 'ImagePullOutcome' } 'the pull completed result notice in the completed framing'
    $null = Wait-ForUi {
        $chain = Get-ViewportChain (By-Id 'ImagePullOutcome')
        $inside = @('ImagesPullOpenButton', 'ImagePullOutcome') |
            Where-Object { Test-VisibleBounds (By-Id $_) $chain.Rect }
        @($inside).Count -eq 2
    } 'the Pull image button and result notice share one viewport'
    Save-DetailsScreenshot 'image-pull-completed'
    Assert-Calls 2 $pullTrace
    if (By-Name 'example.invalid/podwin/pulled') { throw 'The pulled image appeared before inventory was refreshed.' }
    Select-Navigation 'NavigateContainers' 'Containers after owned image pull'
    $pullStaleWarning = Wait-ForUi { By-Id 'ContainersStaleSnapshotWarning' } 'stale Containers warning after image pull'
    if ([string]::IsNullOrWhiteSpace($pullStaleWarning.Current.Name)) {
        throw 'The Containers warning became stale with an empty accessible message after image pull.'
    }
    $containersStale = Get-ExpectedUiText (Get-ResourceValue 'ContainersStaleSnapshotAfterPull')
    $containersStalePrefix = $containersStale.Substring(0, $containersStale.IndexOf('{0}'))
    if ($pullStaleWarning.Current.Name.StartsWith(
            (Get-ExpectedUiText 'Session stopped'), [StringComparison]::Ordinal) -or
        -not $pullStaleWarning.Current.Name.StartsWith($containersStalePrefix,
            [StringComparison]::Ordinal)) {
        throw "Image pull used an untruthful stale Containers warning: '$($pullStaleWarning.Current.Name)'."
    }
    Save-DetailsScreenshot 'containers-stale-after-image-pull'
    Assert-Calls 2 $pullTrace
    Select-Navigation 'NavigateImages' 'Images after stale container warning check'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        if ($open -and $open.Current.IsEnabled -and $open.Current.Name -ceq $idlePullName) { $open }
    } "the cached Pull image button restored its '$idlePullName' name"

    # The result refresh is explicit and uses the same one-read path as the Images toolbar.
    Invoke-Button 'ImagePullRefresh'
    Assert-Calls 2 $refreshTrace
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $row = Wait-ForUi {
        $element = By-Name 'example.invalid/podwin/pulled'
        if ($element -and (Test-VisibleBounds $element $imageList.Current.BoundingRectangle)) { $element }
    } 'pulled image row inside the image inventory'
    Assert-VisibleBounds $row $imageList.Current.BoundingRectangle 'pulled image row'
    Write-Host "PASS: image pull declined without dispatch, then confirmed, completed, and listed after refresh; $refreshTrace"

    $completed = $pullCompleted
    $failTrace = "$refreshTrace,owned:image-pull-fail"
    $cancelTrace = "$failTrace,owned:image-pull-cancel"
    $finalTrace = "$cancelTrace,gate:Inventory,info,owned:containers,owned:images"
    $failedNotice = Get-ExpectedUiText (Get-ResourceValue 'OperationFailedImagePull')
    $canceledStatus = Get-ExpectedUiText (Get-ResourceValue 'ImagePullCanceled')

    $script:phase = 'owned image pull failure'
    $null = Open-ImagePullDialog 'example.invalid/podwin/failing:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (failure)'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { By-Id 'ImagePullOutcome' } 'visible failure outcome'
    $operationFailedTitle = Get-ExpectedUiText (Get-ResourceValue 'OperationFailedTitle')
    $null = Wait-ForUi { Visible-Name $operationFailedTitle } 'visible failure outcome title'
    $null = Wait-ForUi { By-Name $failedNotice } 'the honest image pull failure message'
    $null = Wait-InViewport { By-Id 'ImagePullRefresh' } 'the failed pull refresh action'
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the failed pull outcome'
    Save-DetailsScreenshot 'image-pull-failed'
    Assert-Calls 2 $failTrace
    if (By-Name $completed) { throw 'A failed pull reported completion.' }

    $script:phase = 'owned image pull cancellation'
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for Dark pull consent'
    $darkAccentFill = Measure-CommandPaletteAccentFill 'Dark'
    $null = Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (decline before cancel)'
    Assert-ConfirmationCloseIsNeutral 'Image pull consent' 'Dark' $darkAccentFill
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi {
        -not (By-Id 'ImagePullOutcome') -and -not (By-Name $failedNotice)
    } 'the declined new pull draft leaves no stale outcome'
    Assert-Calls 2 $failTrace
    $null = Open-ImagePullDialog 'example.invalid/podwin/cancelable:fixture'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $pullConsentTitle } 'pull consent title (cancel)'
    Invoke-Button 'PrimaryButton'
    $progressFormat = Get-ExpectedUiText (Get-ResourceValue 'ImagePullProgressKnownFormatted')
    $progressStage = Get-ExpectedUiText (Get-ResourceValue 'ImagePullStageDownloading')
    $progressPrefix = ($progressFormat.Substring(0, $progressFormat.IndexOf('{1}'))) -f $progressStage
    $null = Wait-ForUi { By-NamePrefix $progressPrefix } 'the in-flight pull progress'
    $null = Wait-InViewport { By-Id 'ImagePullProgress' } 'the in-flight image pull progress bar'
    $null = Wait-ForUi {
        -not (By-Name $failedNotice) -and -not (Visible-Name $operationFailedTitle)
    } 'the previous pull failure notice cleared on the confirmed retry'
    Save-DetailsScreenshot 'image-pull-in-progress'
    $null = Wait-ForUi {
        $open = By-Id 'ImagesPullOpenButton'
        $open -and -not $open.Current.IsEnabled -and $open.Current.Name -ceq $pullingPullName
    } "Pull image disabled and named '$pullingPullName' while a pull is in flight"
    Invoke-Button 'ImagePullCancel'
    # The fake settles as soon as its token is cancelled and the activity strip then collapses Cancel, so the
    # one-request waiting state is pinned by unit tests rather than polled here.
    $null = Wait-ForUi { By-Name $canceledStatus } 'the shipped cancellation status'
    $canceledOutcome = Wait-InViewport { By-Id 'ImagePullOutcome' } 'the cancellation result notice'
    Assert-OutcomeText (Get-ExpectedUiText (Get-ResourceValue 'ImagePullOutcomeCanceledTitle')) `
        $canceledStatus 'canceled pull'
    $null = Wait-ForUi {
        $status = By-Id 'ImagesInventoryStatus'
        -not $status -or $status.Current.IsOffscreen
    } 'the duplicate stale inventory sentence hidden behind the canceled pull outcome'
    if ((Visible-Name $operationFailedTitle) -or (By-Name $failedNotice)) {
        throw 'The previous pull failure notice reappeared after the cancellation settled.'
    }
    Save-DetailsScreenshot 'image-pull-canceled'
    Assert-Calls 2 $cancelTrace
    if (By-Name $completed) { throw 'A canceled pull reported completion.' }

    Invoke-Button 'ImagesRefreshButton'
    Assert-Calls 2 $finalTrace
    $null = Assert-InventoryViewport 'ImageInventory'
    if ((By-Name 'example.invalid/podwin/failing') -or (By-Name 'example.invalid/podwin/cancelable')) {
        throw 'A failed or canceled pull appeared in the image inventory.'
    }
    Write-Host "PASS: failed pull showed the honest error and stayed unlisted; canceled pull showed the cancellation status and stayed unlisted; $finalTrace"

    $script:phase = 'themed canceled image pull result'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateImages' "Images navigation ($($theme.ToLowerInvariant()))"
        $null = Wait-ForUi { By-Id 'ImagesPullOpenButton' } "the Pull image button ($($theme.ToLowerInvariant()))"
        $null = Wait-InViewport { By-Id 'ImagePullOutcome' } "the canceled result notice ($theme)"
        Save-DetailsScreenshot "image-pull-canceled-$($theme.ToLowerInvariant())"
    }
}

function Initialize-ForegroundDiagnostics {
    if ('PodWinSmoke.ForegroundDiagnostics' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name ForegroundDiagnostics -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public static extern int GetClassName(System.IntPtr hWnd, System.Text.StringBuilder className, int maxCount);

private static string Sanitize(string value, string unavailable) {
    if (string.IsNullOrWhiteSpace(value)) { return unavailable; }
    var chars = value.ToCharArray();
    for (var i = 0; i < chars.Length; i++) {
        if (chars[i] <= 0x1f || chars[i] == 0x7f || chars[i] == ';') { chars[i] = '_'; }
    }
    var sanitized = new string(chars).Trim();
    return string.IsNullOrEmpty(sanitized) ? unavailable : sanitized;
}

public static string DescribeForeground(System.IntPtr handle) {
    if (handle == System.IntPtr.Zero) {
        return "ForegroundPid=0; ForegroundProcess=<none>; ForegroundClass=<none>";
    }
    uint processId = 0;
    var processName = "<unavailable>";
    var className = "<unavailable>";
    try {
        GetWindowThreadProcessId(handle, out processId);
    } catch {
        processId = 0;
    }
    if (processId != 0) {
        try {
            processName = Sanitize(
                System.Diagnostics.Process.GetProcessById((int)processId).ProcessName,
                "<unavailable>");
        } catch {
            processName = "<unavailable>";
        }
    } else {
        processName = "<unavailable>";
    }
    try {
        var buffer = new System.Text.StringBuilder(512);
        if (GetClassName(handle, buffer, buffer.Capacity) > 0) {
            className = Sanitize(buffer.ToString(), "<unavailable>");
        }
    } catch {
        className = "<unavailable>";
    }
    var processIdText = processId == 0
        ? "<unavailable>"
        : processId.ToString(System.Globalization.CultureInfo.InvariantCulture);
    return "ForegroundPid=" + processIdText +
        "; ForegroundProcess=" + processName +
        "; ForegroundClass=" + className;
}
'@
}

function Initialize-WindowOwnershipProbe {
    if ('PodWinSmoke.WindowOwnership' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name WindowOwnership -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct Rect {
    public int Left;
    public int Top;
    public int Right;
    public int Bottom;
}
public delegate bool EnumWindowsProc(System.IntPtr window, System.IntPtr parameter);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool EnumWindows(EnumWindowsProc callback, System.IntPtr parameter);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern uint GetWindowThreadProcessId(System.IntPtr window, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool IsWindowVisible(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool GetWindowRect(System.IntPtr window, out Rect bounds);

public static string[] VisibleBoundsForProcess(uint processId) {
    var visible = new System.Collections.Generic.List<string>();
    EnumWindows((window, parameter) => {
        uint owner;
        Rect bounds;
        GetWindowThreadProcessId(window, out owner);
        if (owner == processId && IsWindowVisible(window) && GetWindowRect(window, out bounds) &&
            bounds.Right > bounds.Left && bounds.Bottom > bounds.Top) {
            visible.Add(string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "0x{0:X}:{1},{2},{3}x{4}",
                window.ToInt64(), bounds.Left, bounds.Top,
                bounds.Right - bounds.Left, bounds.Bottom - bounds.Top));
        }
        return true;
    }, System.IntPtr.Zero);
    return visible.ToArray();
}
'@
}

function Assert-NoVisibleTopLevelWindow([uint32] $ProcessId) {
    $visible = @([PodWinSmoke.WindowOwnership]::VisibleBoundsForProcess($ProcessId))
    if ($visible.Count -ne 0) {
        throw "PodWin PID $ProcessId owns a visible top-level window: $($visible -join '; ')."
    }
}

function Assert-SecondInstance {
    Initialize-WindowOwnershipProbe
    $pattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    $pattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Minimized)
    $null = Wait-ForUi { $pattern.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Minimized } 'the first window minimized'

    $secondStartInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $secondStartInfo.FileName = $path
    $secondStartInfo.WorkingDirectory = Split-Path -Parent $path
    $secondStartInfo.UseShellExecute = $false
    $secondStartInfo.RedirectStandardError = $true
    $secondStartInfo.Arguments = '--native-smoke-single-instance'
    $script:secondProcess = Invoke-StartupProcess $secondStartInfo
    $secondStderr = $script:secondProcess.StandardError.ReadToEndAsync()
    $secondPid = $script:secondProcess.Id

    $script:phase = 'second launch exit'
    $secondExitDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $visibleWindowChecks = 0
    $secondExited = $false
    while ([DateTime]::UtcNow -lt $secondExitDeadline) {
        Assert-NoVisibleTopLevelWindow $secondPid
        $visibleWindowChecks++
        if ($script:secondProcess.WaitForExit(50)) {
            $secondExited = $true
            break
        }
    }
    if (-not $secondExited) {
        throw 'The second PodWin launch did not exit with code zero.'
    }
    Assert-NoVisibleTopLevelWindow $secondPid
    $visibleWindowChecks++
    $secondExitCode = $script:secondProcess.ExitCode
    Write-Host "SecondInstancePid=$secondPid; SecondInstanceExitCode=$secondExitCode; VisibleWindowChecks=$visibleWindowChecks"
    if ($secondExitCode -ne 0) { throw 'The second PodWin launch did not exit with code zero.' }

    $null = Wait-ForUi { $pattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Minimized } 'the existing window restored by the second launch'
    $null = Wait-ForInitialShellReadiness
    Assert-Running

    $instances = @(Get-Process -Name PodWin -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $path })
    if ($instances.Count -ne 1) { throw "Expected exactly one PodWin process for $path; found $($instances.Count)." }
    Assert-Calls 0 $startupTrace

    Initialize-ForegroundDiagnostics
    $foreground = [PodWinSmoke.ForegroundDiagnostics]::GetForegroundWindow()
    $foregroundIsPrimary = $foreground -eq $process.MainWindowHandle
    Write-Host "SecondInstanceForeground=$foregroundIsPrimary"
    if (-not $foregroundIsPrimary) {
        $foregroundDiagnostics = try {
            [PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)
        } catch {
            'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'
        }
        [Console]::Error.WriteLine(
            ("ForegroundDeclinedSecondInstance; Expected=$($process.MainWindowHandle); Foreground=$foreground; " +
                $foregroundDiagnostics))
        throw 'The second launch did not make the existing PodWin window foreground.'
    }
    $secondStderrText = $secondStderr.Result
    if ($secondStderrText) { Write-Host "SecondInstanceStderr=$secondStderrText" }

    Save-DetailsScreenshot 'second-launch-exit'
    Write-Host 'PASS: a second launch exited with code zero, restored the existing window, and started no second instance or runtime read.'
}

function Assert-OffscreenPlacement {
    Add-Type -Namespace PodWinSmoke -Name Placement -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
public struct MONITORINFOEX { public int Size; public RECT Monitor; public RECT Work; public uint Flags; [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 32)] public string Device; }
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr window, out RECT rect);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr MonitorFromWindow(System.IntPtr window, uint flags);
[System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] public static extern bool GetMonitorInfo(System.IntPtr monitor, ref MONITORINFOEX info);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern uint GetDpiForWindow(System.IntPtr window);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr context);
'@
    # Physical pixels regardless of this host's own DPI awareness.
    $previous = [PodWinSmoke.Placement]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $handle = $process.MainWindowHandle
        $rect = New-Object PodWinSmoke.Placement+RECT
        if (-not [PodWinSmoke.Placement]::GetWindowRect($handle, [ref]$rect)) { throw 'GetWindowRect failed.' }
        $info = New-Object PodWinSmoke.Placement+MONITORINFOEX
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf([type]'PodWinSmoke.Placement+MONITORINFOEX')
        $monitor = [PodWinSmoke.Placement]::MonitorFromWindow($handle, 2)
        if ($monitor -eq [IntPtr]::Zero -or -not [PodWinSmoke.Placement]::GetMonitorInfo($monitor, [ref]$info)) { throw 'No monitor owns the window.' }
        $scale = [PodWinSmoke.Placement]::GetDpiForWindow($handle) / 96.0
    }
    finally { $null = [PodWinSmoke.Placement]::SetThreadDpiAwarenessContext($previous) }

    # MONITOR_DEFAULTTONEAREST (2) keeps an off-screen window from yielding no monitor.
    $work = $info.Work
    $width = $rect.Right - $rect.Left
    $height = $rect.Bottom - $rect.Top
    $text = "saved=(20000,15000,1200x800 on \\.\DISPLAY99); resolved=($($rect.Left),$($rect.Top),${width}x${height}); work=($($work.Left),$($work.Top),$($work.Right),$($work.Bottom)); dpiScale=$scale"
    $inside = $rect.Left -ge $work.Left -and $rect.Top -ge $work.Top -and $rect.Right -le $work.Right -and $rect.Bottom -le $work.Bottom
    $minimum = $width -ge [Math]::Floor(900 * $scale) -and $height -ge [Math]::Floor(640 * $scale)
    if (-not $inside) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; window outside the work area; $text"); throw 'off-screen window' }
    if (-not $minimum) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; window below the effective minimum; $text"); throw 'undersized window' }
    # A discarded seed would fall back to the centered default instead of clamping to the bottom-right corner.
    if ($rect.Right -ne $work.Right -or $rect.Bottom -ne $work.Bottom) { [Console]::Error.WriteLine("OffscreenPlacement gate failed; seeded placement not applied and clamped to the work-area corner; $text"); throw 'unclamped placement' }
    Assert-Running
    Write-Host "PASS: an off-screen saved placement on a missing monitor opened fully inside a visible work area at least minimum size; $text"
}

function Read-ElementText($Element) {
    $pattern = $null
    if ($Element.TryGetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern, [ref]$pattern)) {
        return @($pattern.Current.Value) -join ''
    }
    return @($Element.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)) -join ''
}

function Save-DetailsScreenshot([string] $Name) {
    if (-not $EvidenceDirectory) { return }
    if (-not ('PodWinDetailsCapture' -as [type])) {
        Add-Type -AssemblyName System.Drawing
        $compiler = [CodeDom.Compiler.CompilerParameters]::new()
        $compiler.GenerateInMemory = $true
        $compiler.TempFiles = [CodeDom.Compiler.TempFileCollection]::new(
            (Resolve-Path -LiteralPath $EvidenceDirectory).Path, $false)
        Add-Type -CompilerParameters $compiler -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PodWinDetailsCapture {
    [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
}
'@
    }
    $bounds = $window.Current.BoundingRectangle
    $bitmap = [Drawing.Bitmap]::new([int]$bounds.Width, [int]$bounds.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    try {
        $dc = $graphics.GetHdc()
        try {
            if (-not [PodWinDetailsCapture]::PrintWindow($process.MainWindowHandle, $dc, 2)) {
                throw 'Could not capture the synthetic application window.'
            }
        }
        finally { $graphics.ReleaseHdc($dc) }
        $bitmap.Save((Join-Path $EvidenceDirectory "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}

function Initialize-PointerInput {
    if (-not ('PodWinSmoke.Pointer' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name Pointer -ReferencedAssemblies System.Drawing -MemberDefinition @'
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct RECT { public int Left, Top, Right, Bottom; }
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        public struct MONITORINFO { public int Size; public RECT Monitor; public RECT Work; public uint Flags; }
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetCursorPos(out System.Drawing.Point point);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern int GetSystemMetrics(int index);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern void mouse_event(uint flags, int dx, int dy, uint data, System.UIntPtr extra);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr MonitorFromWindow(System.IntPtr window, uint flags);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetMonitorInfo(System.IntPtr monitor, ref MONITORINFO info);
        [System.Runtime.InteropServices.DllImport("user32.dll")] public static extern System.IntPtr SetThreadDpiAwarenessContext(System.IntPtr context);
'@
    }
}

function Get-VirtualScreenRectangle {
    Initialize-PointerInput
    $left = [PodWinSmoke.Pointer]::GetSystemMetrics(76)
    $top = [PodWinSmoke.Pointer]::GetSystemMetrics(77)
    $width = [PodWinSmoke.Pointer]::GetSystemMetrics(78)
    $height = [PodWinSmoke.Pointer]::GetSystemMetrics(79)
    [pscustomobject]@{
        Left = $left
        Top = $top
        Right = $left + $width
        Bottom = $top + $height
        Width = $width
        Height = $height
    }
}

function Get-PointerResetPoint($WindowRectangle, $MonitorRectangle) {
    $left = [Math]::Max([double]$WindowRectangle.Left, [double]$MonitorRectangle.Left)
    $top = [Math]::Max([double]$WindowRectangle.Top, [double]$MonitorRectangle.Top)
    $right = [Math]::Min([double]$WindowRectangle.Right, [double]$MonitorRectangle.Right)
    $bottom = [Math]::Min([double]$WindowRectangle.Bottom, [double]$MonitorRectangle.Bottom)
    $inset = 8
    $sweepLead = 3
    $x = [int][Math]::Ceiling($left + $inset)
    $y = [int][Math]::Ceiling($top + $inset)
    if ($right - $left -le $inset -or $bottom - $top -le $inset -or
        $x - $sweepLead -lt $MonitorRectangle.Left -or $x -ge $right -or
        $y -lt $MonitorRectangle.Top -or $y -ge $bottom) {
        throw 'Cannot reset the pointer: the window and monitor intersection is too small for an 8-pixel inset and 3-pixel sweep.'
    }
    [pscustomobject]@{ X = $x; Y = $y }
}

function Get-WindowMonitorRectangle($WindowHandle) {
    Initialize-PointerInput
    $previous = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $info = New-Object PodWinSmoke.Pointer+MONITORINFO
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf(
            [type]'PodWinSmoke.Pointer+MONITORINFO')
        $monitor = [PodWinSmoke.Pointer]::MonitorFromWindow($WindowHandle, 2)
        if ($monitor -eq [IntPtr]::Zero -or
            -not [PodWinSmoke.Pointer]::GetMonitorInfo($monitor, [ref]$info)) {
            throw 'Cannot reset the pointer: no monitor owns the PodWin window.'
        }
        $rect = $info.Monitor
        [pscustomobject]@{
            Left = $rect.Left
            Top = $rect.Top
            Right = $rect.Right
            Bottom = $rect.Bottom
        }
    }
    finally {
        $null = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext($previous)
    }
}

function Assert-MinimumDisplay([string] $Scenario, [double] $RasterizationScale, $WindowHandle) {
    if ($RasterizationScale -le 0) { throw 'The rasterization scale must be positive for the display preflight.' }
    $monitor = Get-WindowMonitorRectangle $WindowHandle
    $physicalWidth = [double]($monitor.Right - $monitor.Left)
    $physicalHeight = [double]($monitor.Bottom - $monitor.Top)
    $effectiveWidth = [int][Math]::Floor($physicalWidth / $RasterizationScale)
    $effectiveHeight = [int][Math]::Floor($physicalHeight / $RasterizationScale)
    $diagnosticScenario = ([string] $Scenario) -replace '[\r\n;]', ' '
    if ($effectiveWidth -lt 1920 -or $effectiveHeight -lt 1080) {
        [Console]::Error.WriteLine(
            "DisplayTooSmall; Scenario=$diagnosticScenario; Required=1920x1080; Found=${effectiveWidth}x${effectiveHeight}")
        throw 'The PodWin display work area is too small for this NativeSmoke scenario.'
    }
    Write-Host "PASS: $diagnosticScenario display preflight found ${effectiveWidth}x${effectiveHeight} effective pixels (required 1920x1080)."
}

function Get-WindowMonitorWorkRectangle($WindowHandle) {
    Initialize-PointerInput
    $previous = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext([IntPtr]::new(-4))
    try {
        $info = New-Object PodWinSmoke.Pointer+MONITORINFO
        $info.Size = [System.Runtime.InteropServices.Marshal]::SizeOf(
            [type]'PodWinSmoke.Pointer+MONITORINFO')
        $monitor = [PodWinSmoke.Pointer]::MonitorFromWindow($WindowHandle, 2)
        if ($monitor -eq [IntPtr]::Zero -or
            -not [PodWinSmoke.Pointer]::GetMonitorInfo($monitor, [ref]$info)) {
            [Console]::Error.WriteLine("DialogResizeMonitorFailed; HandlePresent=$($WindowHandle -ne [IntPtr]::Zero)")
            throw 'Cannot resize for dialog geometry: no monitor owns the PodWin window.'
        }
        $rect = $info.Work
        [pscustomobject]@{
            Left = $rect.Left
            Top = $rect.Top
            Right = $rect.Right
            Bottom = $rect.Bottom
        }
    }
    finally {
        $null = [PodWinSmoke.Pointer]::SetThreadDpiAwarenessContext($previous)
    }
}

function Get-DialogGeometryResizeTarget(
    $WindowRectangle, $WorkRectangle, [double] $RasterizationScale) {
    if ($RasterizationScale -le 0) {
        throw 'The rasterization scale must be positive for dialog geometry.'
    }
    $workWidth = [double]($WorkRectangle.Right - $WorkRectangle.Left)
    $workHeight = [double]($WorkRectangle.Bottom - $WorkRectangle.Top)
    if ($workWidth -le 0 -or $workHeight -le 0) {
        throw 'The monitor work area must have positive dimensions for dialog geometry.'
    }
    $width = [int][Math]::Min([Math]::Ceiling(1280 * $RasterizationScale), $workWidth)
    $height = [int][Math]::Min([Math]::Ceiling(1000 * $RasterizationScale), $workHeight)
    [pscustomobject]@{
        Left = $WorkRectangle.Left
        Top = $WorkRectangle.Top
        Width = $width
        Height = $height
        CanExpand = $width -gt $WindowRectangle.Width -and $height -gt $WindowRectangle.Height
        WorkLeft = $WorkRectangle.Left
        WorkTop = $WorkRectangle.Top
        WorkRight = $WorkRectangle.Right
        WorkBottom = $WorkRectangle.Bottom
    }
}

function Get-WindowPointerResetPoint($WindowHandle, $WindowRectangle) {
    Get-PointerResetPoint $WindowRectangle (Get-WindowMonitorRectangle $WindowHandle)
}

function Set-PointerPosition([int] $X, [int] $Y) {
    $virtualScreen = Get-VirtualScreenRectangle
    # Coordinates use this thread's default space, the same one as the UIA bounding rectangles.
    if (-not [PodWinSmoke.Pointer]::SetCursorPos($X, $Y)) { throw "SetCursorPos($X, $Y) failed." }
    # SetCursorPos alone does not raise XAML pointer hover, so finish with a short real absolute-move sweep onto the point
    # (MOUSEEVENTF_MOVE | MOUSEEVENTF_VIRTUALDESK | MOUSEEVENTF_ABSOLUTE over the virtual screen).
    foreach ($offset in -3..0) {
        $sweepX = [Math]::Min([Math]::Max($X + $offset, $virtualScreen.Left), $virtualScreen.Right - 1)
        $sweepY = [Math]::Min([Math]::Max($Y, $virtualScreen.Top), $virtualScreen.Bottom - 1)
        $absoluteX = [int](($sweepX - $virtualScreen.Left) * 65535 / ($virtualScreen.Width - 1))
        $absoluteY = [int](($sweepY - $virtualScreen.Top) * 65535 / ($virtualScreen.Height - 1))
        [PodWinSmoke.Pointer]::mouse_event(0xC001, $absoluteX, $absoluteY, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
    }
    $point = New-Object System.Drawing.Point
    if (-not [PodWinSmoke.Pointer]::GetCursorPos([ref]$point) -or [Math]::Abs($point.X - $X) -gt 1 -or [Math]::Abs($point.Y - $Y) -gt 1) {
        throw "The pointer did not reach ($X, $Y)."
    }
}

function Invoke-PointerDoubleClick([int] $X, [int] $Y) {
    Assert-ForegroundWindow
    Set-PointerPosition $X $Y
    for ($click = 0; $click -lt 2; $click++) {
        [PodWinSmoke.Pointer]::mouse_event(0x0002, 0, 0, 0, [UIntPtr]::Zero)
        [PodWinSmoke.Pointer]::mouse_event(0x0004, 0, 0, 0, [UIntPtr]::Zero)
        Start-Sleep -Milliseconds 60
    }
}

function Get-RowBodyPointerPoint($Bounds) {
    # The trailing actions column mirrors to the visual left under RightToLeft, so aim at the leading edge.
    $x = if ($RightToLeft) { $Bounds.Left + $Bounds.Width - 12 } else { $Bounds.Left + 12 }
    [pscustomobject]@{ X = [int]$x; Y = [int]($Bounds.Top + $Bounds.Height / 2) }
}

function Get-PodWinToolTipText($ToolTip) {
    $text = $ToolTip.Current.Name
    if (-not $text) {
        # A string tooltip may expose its text only on a child text element.
        $text = (@($ToolTip.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text)) | ForEach-Object { $_.Current.Name }) -join '')
    }
    $text
}

function Find-PodWinToolTip([string] $Text, [object[]] $TopLevel = $null) {
    # Tooltips may be top-level popups (desktop children) or part of the PodWin window subtree. Match the exact text so a
    # different visible tooltip is never accepted by a tooltip assertion.
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ToolTip)
    if ($null -eq $TopLevel) {
        try {
            $TopLevel = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, $condition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            $TopLevel = @()
        }
    }
    try {
        $windowCandidates = @($window.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants, $condition))
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $windowCandidates = @()
    }
    $candidates = @($TopLevel) + $windowCandidates
    foreach ($candidate in $candidates) {
        try {
            if ($candidate -and (Test-PodWinOwnedElement $candidate) -and
                (Get-PodWinToolTipText $candidate) -ceq $Text) { return $candidate }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
}

function Save-HoverTooltipScreenshot([string] $Name, $ToolTipBounds) {
    # PrintWindow cannot capture a popup outside the window, so copy the screen over the window and tooltip union. Only
    # PodWin pixels are kept: everything outside the visible window frame and the tooltip is masked, so neighboring
    # windows never enter the evidence.
    if (-not $EvidenceDirectory) { return }
    Add-Type -AssemblyName System.Drawing
    if (-not ('PodWinSmoke.Frame' -as [type])) {
        Add-Type -Namespace PodWinSmoke -Name Frame -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct RECT { public int Left, Top, Right, Bottom; }
[System.Runtime.InteropServices.DllImport("dwmapi.dll")] public static extern int DwmGetWindowAttribute(System.IntPtr window, int attribute, out RECT value, int size);
'@
    }
    # DWMWA_EXTENDED_FRAME_BOUNDS (9) excludes the invisible resize borders included in the UIA window rectangle.
    $frame = New-Object PodWinSmoke.Frame+RECT
    if ([PodWinSmoke.Frame]::DwmGetWindowAttribute($process.MainWindowHandle, 9, [ref]$frame, 16) -ne 0) { throw 'DwmGetWindowAttribute failed.' }
    $frameRect = [Drawing.Rectangle]::FromLTRB($frame.Left, $frame.Top, $frame.Right, $frame.Bottom)
    $toolTipRect = [Drawing.Rectangle]::FromLTRB([int][Math]::Floor($ToolTipBounds.Left), [int][Math]::Floor($ToolTipBounds.Top),
        [int][Math]::Ceiling($ToolTipBounds.Right), [int][Math]::Ceiling($ToolTipBounds.Bottom))
    $union = [Drawing.Rectangle]::Union($frameRect, $toolTipRect)
    $bitmap = [Drawing.Bitmap]::new($union.Width, $union.Height)
    $graphics = [Drawing.Graphics]::FromImage($bitmap)
    $brush = [Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(128, 128, 128))
    try {
        $graphics.CopyFromScreen($union.Left, $union.Top, 0, 0, $bitmap.Size)
        $frameRect.Offset(-$union.Left, -$union.Top)
        $toolTipRect.Offset(-$union.Left, -$union.Top)
        $graphics.ExcludeClip($frameRect)
        $graphics.ExcludeClip($toolTipRect)
        $graphics.FillRectangle($brush, 0, 0, $bitmap.Width, $bitmap.Height)
        $bitmap.Save((Join-Path $EvidenceDirectory "$Name.png"), [Drawing.Imaging.ImageFormat]::Png)
    }
    finally { $brush.Dispose(); $graphics.Dispose(); $bitmap.Dispose() }
}

function Assert-CrashPreview {
    if (-not ('PodWinCrashPreviewNative' -as [type])) {
        Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class PodWinCrashPreviewNative {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct HighContrast {
        public uint Size;
        public uint Flags;
        public IntPtr DefaultScheme;
    }
    [DllImport("dwmapi.dll")]
    public static extern int DwmGetWindowAttribute(IntPtr window, uint attribute, out int value, int size);
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool SystemParametersInfoW(uint action, uint parameter, ref HighContrast contrast, uint init);
    [StructLayout(LayoutKind.Sequential)]
    public struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    public struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)]
    public struct GuiThreadInfo {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int CaretLeft, CaretTop, CaretRight, CaretBottom;
    }
    [DllImport("user32.dll")]
    public static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
    [DllImport("user32.dll")]
    public static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")]
    public static extern bool GetGUIThreadInfo(uint threadId, ref GuiThreadInfo info);
    [DllImport("user32.dll")]
    public static extern uint GetDpiForWindow(IntPtr window);
    public static IntPtr GetFocusedWindow(IntPtr window) {
        uint processId;
        uint threadId = GetWindowThreadProcessId(window, out processId);
        var info = new GuiThreadInfo { Size = (uint)Marshal.SizeOf<GuiThreadInfo>() };
        return threadId != 0 && GetGUIThreadInfo(threadId, ref info) ? info.Focus : IntPtr.Zero;
    }
    [DllImport("user32.dll")]
    public static extern bool GetClientRect(IntPtr window, out Rect rectangle);
    [DllImport("user32.dll")]
    public static extern bool ClientToScreen(IntPtr window, ref Point point);
    [DllImport("user32.dll")]
    public static extern IntPtr GetDC(IntPtr window);
    [DllImport("user32.dll")]
    public static extern int ReleaseDC(IntPtr window, IntPtr deviceContext);
    [DllImport("gdi32.dll")]
    public static extern IntPtr SelectObject(IntPtr deviceContext, IntPtr value);
    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)]
    public static extern bool GetTextExtentPoint32W(IntPtr deviceContext, string text, int length, out Size size);
    public static int MeasureText(IntPtr window, string text) {
        IntPtr deviceContext = GetDC(window);
        if (deviceContext == IntPtr.Zero) { return int.MaxValue; }
        try {
            IntPtr font = SendMessage(window, 0x0031, IntPtr.Zero, IntPtr.Zero);
            IntPtr previous = SelectObject(deviceContext, font);
            try { Size size; return GetTextExtentPoint32W(deviceContext, text, text.Length, out size) ? size.Width : int.MaxValue; }
            finally { SelectObject(deviceContext, previous); }
        }
        finally { ReleaseDC(window, deviceContext); }
    }
    [DllImport("user32.dll")]
    public static extern IntPtr SetFocus(IntPtr window);
    [DllImport("user32.dll")]
    public static extern bool OpenClipboard(IntPtr owner);
    [DllImport("user32.dll")]
    public static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")]
    public static extern bool CloseClipboard();
    [DllImport("kernel32.dll")]
    public static extern IntPtr GlobalLock(IntPtr memory);
    [DllImport("kernel32.dll")]
    public static extern bool GlobalUnlock(IntPtr memory);
    public static string ReadClipboardText() {
        if (!OpenClipboard(IntPtr.Zero)) { return null; }
        IntPtr memory = IntPtr.Zero;
        try {
            memory = GetClipboardData(13);
            IntPtr text = memory == IntPtr.Zero ? IntPtr.Zero : GlobalLock(memory);
            if (text == IntPtr.Zero) { return null; }
            try { return Marshal.PtrToStringUni(text); }
            finally { GlobalUnlock(memory); }
        }
        finally { CloseClipboard(); }
    }
}
'@
    }
    $dialog = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            $candidate = [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
            if ($candidate -and $candidate.Current.ClassName -eq '#32770' -and $candidate.Current.Name -eq 'PodWin') {
                $candidate
            }
        }
    } 'the PodWin crash dialog'
    $script:window = $dialog
    $message = Wait-ForUi {
        $candidate = @($dialog.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button } |
            ForEach-Object { $_.Current.Name }) -join "`n"
        if ($candidate.Contains('PodWin ran into an unexpected error and must close.')) { $candidate }
    } 'the crash dialog message text'
    $messageElement = @($dialog.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object {
            $_.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button -and
            $_.Current.Name -and
            $_.Current.Name.Contains('PodWin ran into an unexpected error and must close.') -and
            -not $_.Current.BoundingRectangle.IsEmpty
        } | Select-Object -First 1)
    if ($messageElement.Count -ne 1) {
        throw 'Could not identify the crash dialog text region for contrast measurement.'
    }
    $fixture = Join-Path (Split-Path -Parent $path) 'NativeSmokeCrashPreview'
    $commandButtons = @($dialog.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object {
            $_.Current.AutomationId -like 'CommandButton_*' -or
            ($_.Current.ClassName -eq 'Button' -and
                $_.Current.AutomationId -in @('100', '8'))
        })
    $buttonByName = {
        param([string] $Name)
        $buttonMatches = @($dialog.FindAll([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)) |
            Where-Object {
                $_.Current.AutomationId -like 'CommandButton_*' -or
                ($_.Current.ClassName -eq 'Button' -and
                    $_.Current.AutomationId -in @('100', '8'))
            })
        if ($buttonMatches.Count -gt 0) { $buttonMatches[0] }
    }
    $openFolder = & $buttonByName 'Open diagnostics folder'
    $close = & $buttonByName 'Close'
    $expectedButtonIds = if ($CrashPreview -eq 'Saved') {
        @('CommandButton_100', 'CommandButton_8')
    }
    else { @('CommandButton_8') }
    $actualButtonIds = @($commandButtons | ForEach-Object {
        if ($_.Current.AutomationId -in @('100', '8')) {
            "CommandButton_$($_.Current.AutomationId)"
        }
        else { $_.Current.AutomationId }
    } | Sort-Object)
    if (($actualButtonIds -join '|') -cne ($expectedButtonIds -join '|')) {
        [Console]::Error.WriteLine("CrashPreviewButtonsFailed; Expected=$($expectedButtonIds -join '|'); Actual=$($actualButtonIds -join '|')")
        throw 'The crash preview did not expose the expected TaskDialog command buttons.'
    }
    if (-not $close -or
        $close.Current.AutomationId -cne 'CommandButton_8' -and
        $close.Current.AutomationId -cne '8') {
        throw 'The crash preview has no native Close command button.'
    }

    if ($CrashPreview -eq 'Saved') {
        foreach ($text in @('A redacted diagnostic entry was saved to:', $fixture,
                'Press Ctrl+C to copy this message, including the path.')) {
            if (-not $message.Contains($text)) {
                throw "The Saved crash preview omitted: $text"
            }
        }
        if (-not $openFolder) { throw 'The Saved crash preview has no Open diagnostics folder button.' }
    }
    else {
        $fallback = 'A diagnostic entry could not be saved. Check disk space and folder permissions for local app data, then restart PodWin.'
        if (-not $message.Contains($fallback)) {
            throw 'The Unavailable crash preview omitted the unsaved fallback.'
        }
        if ($message.Contains('was saved')) {
            throw 'The Unavailable crash preview incorrectly reported a saved diagnostic.'
        }
        if ($openFolder) {
            throw 'The Unavailable crash preview unexpectedly has an Open diagnostics folder button.'
        }
    }

    $highContrast = New-Object PodWinCrashPreviewNative+HighContrast
    $highContrast.Size = [uint32][Runtime.InteropServices.Marshal]::SizeOf($highContrast)
    if (-not [PodWinCrashPreviewNative]::SystemParametersInfoW(
            0x004A, $highContrast.Size, [ref] $highContrast, 0)) {
        throw 'Could not read the system High Contrast state for the crash preview.'
    }
    try {
        $registryHighContrastFlags = (Get-ItemProperty `
            -LiteralPath 'HKCU:\Control Panel\Accessibility\HighContrast' `
            -ErrorAction Stop).Flags
        $highContrast.Flags = $highContrast.Flags -bor [uint32]$registryHighContrastFlags
    }
    catch { }
    $usesOwnerDrawnDarkPath = $close.Current.AutomationId -ceq '8'
    $usesTaskDialogPath = $close.Current.AutomationId -clike 'CommandButton_*'
    $pathTaken = $null
    if (($highContrast.Flags -band 1) -ne 0) {
        if (-not $usesTaskDialogPath) {
            throw 'The High Contrast crash preview did not bypass the owner-drawn dark path.'
        }
        $pathTaken = 'TaskDialog High Contrast fallback'
        Write-Host 'SKIPPED: crash preview dark override under High Contrast; system colors remain authoritative.'
    }
    else {
        $client = New-Object PodWinCrashPreviewNative+Rect
        $clientOrigin = New-Object PodWinCrashPreviewNative+Point
        if (-not [PodWinCrashPreviewNative]::GetClientRect($process.MainWindowHandle, [ref] $client) -or
            -not [PodWinCrashPreviewNative]::ClientToScreen($process.MainWindowHandle, [ref] $clientOrigin)) {
            throw 'Could not measure the crash dialog client area.'
        }
        $outer = $dialog.Current.BoundingRectangle
        $left = [int]($clientOrigin.X - $outer.Left)
        $top = [int]($clientOrigin.Y - $outer.Top)
        $right = $left + $client.Right - $client.Left
        $bottom = $top + $client.Bottom - $client.Top
        Initialize-DialogCapture
        $mean = [PodWinSmoke.Capture]::MeanLuminance(
            $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom, $null)
        if ($mean -lt 0) { throw 'Could not capture the crash dialog client area.' }
        Write-Host ('MEASURED: crash dialog client mean luminance={0:F3}' -f $mean)

        $immersiveDark = 0
        if ([PodWinCrashPreviewNative]::DwmGetWindowAttribute(
                $process.MainWindowHandle, 20, [ref] $immersiveDark, 4) -ne 0) {
            throw 'Could not read the crash dialog immersive-dark attribute.'
        }
        if ($CrashPreviewAppearance -eq 'Dark') {
            if (-not $usesOwnerDrawnDarkPath -or $usesTaskDialogPath) {
                throw 'The Dark crash preview did not use the owner-drawn dark path.'
            }
            if ($immersiveDark -ne 1 -or $mean -gt 0.25) {
                throw "The Dark crash preview did not render a dark client area (attribute=$immersiveDark, luminance=$mean)."
            }
            $pathTaken = 'owner-drawn dark dialog'
        }
        else {
            if ($usesOwnerDrawnDarkPath -or -not $usesTaskDialogPath) {
                throw 'The Light crash preview did not use the TaskDialog fallback.'
            }
            if ($immersiveDark -eq 1 -or $mean -lt 0.75) {
                throw "The Light crash preview did not remain light (attribute=$immersiveDark, luminance=$mean)."
            }
            $pathTaken = 'light TaskDialog fallback'
        }

        $textBounds = $messageElement[0].Current.BoundingRectangle
        $textContrast = [PodWinSmoke.Capture]::TextContrast(
            $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            [int][Math]::Floor($textBounds.Left - $outer.Left),
            [int][Math]::Floor($textBounds.Top - $outer.Top),
            [int][Math]::Ceiling($textBounds.Right - $outer.Left),
            [int][Math]::Ceiling($textBounds.Bottom - $outer.Top))
        if (-not $textContrast -or $textContrast.Length -ne 7) {
            throw 'Could not measure the crash dialog text contrast.'
        }
        $contrastRatio = $textContrast[0]
        Write-Host ('MEASURED: crash dialog text contrast={0:F2}:1 background=#{1:X2}{2:X2}{3:X2} foreground=#{4:X2}{5:X2}{6:X2}' -f
            $contrastRatio, [int]$textContrast[1], [int]$textContrast[2], [int]$textContrast[3],
            [int]$textContrast[4], [int]$textContrast[5], [int]$textContrast[6])
        if ($contrastRatio -lt 4.5) {
            throw "The crash dialog body text contrast is below 4.5:1 ($contrastRatio)."
        }
    }
    if ($ExpectHighContrast -and ($highContrast.Flags -band 1) -eq 0) {
        throw 'The crash preview did not observe High Contrast although -ExpectHighContrast was passed.'
    }

    if ($usesOwnerDrawnDarkPath) {
        $defaultResult = [PodWinCrashPreviewNative]::SendMessage(
            $process.MainWindowHandle, 0x0400, [IntPtr]::Zero, [IntPtr]::Zero)
        if (([int64]$defaultResult) -ne 0x534B0008) {
            throw "The crash preview default button was not Close (DM_GETDEFID=$defaultResult)."
        }
    }
    $focusedWindow = [PodWinCrashPreviewNative]::GetFocusedWindow($process.MainWindowHandle)
    if ($focusedWindow -ne [IntPtr]$close.Current.NativeWindowHandle) {
        throw "The crash preview did not initially focus Close (focused HWND=$focusedWindow)."
    }
    foreach ($button in @($openFolder, $close)) {
        if (-not $button) { continue }
        $measuredTextWidth = [PodWinCrashPreviewNative]::MeasureText(
            [IntPtr]$button.Current.NativeWindowHandle, $button.Current.Name)
        $buttonWidthPixels = $button.Current.BoundingRectangle.Width *
            [PodWinCrashPreviewNative]::GetDpiForWindow($process.MainWindowHandle) / 96.0
        $buttonName = $button.Current.Name
        Write-Host ('MEASURED: crash button {0} width={1:F1}px text={2}px' -f
            $buttonName, $buttonWidthPixels, $measuredTextWidth)
        if ($measuredTextWidth -eq [int]::MaxValue -or
            $buttonWidthPixels -lt $measuredTextWidth + 8) {
            throw "The '$($button.Current.Name)' crash button clips its measured text."
        }
    }

    Save-DetailsScreenshot "crash-preview-$($CrashPreview.ToLowerInvariant())-$($CrashPreviewAppearance.ToLowerInvariant())"
    if ($close.Current.AutomationId -eq '8') {
        [void][PodWinCrashPreviewNative]::SetFocus(
            [IntPtr]$close.Current.NativeWindowHandle)
    }
    else {
        $close.SetFocus()
    }
    if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
    Send-Chord @([uint16] 0x11) ([uint16] 0x43)
    $copied = $null
    for ($attempt = 0; $attempt -lt 20; $attempt++) {
        try { $copied = [PodWinCrashPreviewNative]::ReadClipboardText() } catch { }
        if ($copied -and $copied.Contains('PodWin ran into an unexpected error and must close.')) { break }
        Start-Sleep -Milliseconds 50
    }
    if (-not $copied -or
        -not $copied.Contains('PodWin ran into an unexpected error and must close.') -or
        -not $copied.Contains($(if ($CrashPreview -eq 'Saved') {
            'A redacted diagnostic entry was saved to:'
        } else {
            'A diagnostic entry could not be saved.'
        }))) {
        throw 'Ctrl+C did not copy the complete crash dialog text.'
    }
    if ($CrashPreview -eq 'Saved') {
        $invoke = $null
        if ($close.Current.AutomationId -eq '8') {
            [void][PodWinCrashPreviewNative]::SendMessage(
                $process.MainWindowHandle, 0x0111, [IntPtr] 8, [IntPtr]::Zero)
        }
        elseif ($close.TryGetCurrentPattern(
            [System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)) {
            Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
        }
        else {
            [void][PodWinCrashPreviewNative]::SendMessage(
                $process.MainWindowHandle, 0x0466, [IntPtr] 8, [IntPtr]::Zero)
        }
    }
    else {
        if ($close.Current.AutomationId -ne '8') { $close.SetFocus() }
        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    }
    if (-not $process.WaitForExit($TimeoutSeconds * 1000) -or $process.ExitCode -ne 1) {
        throw "The $CrashPreview crash preview did not exit with code 1."
    }
    if ($CrashPreview -eq 'Saved') {
        $log = Join-Path $fixture 'diagnostics.log'
        if (-not (Test-Path -LiteralPath $log -PathType Leaf) -or
            -not (Select-String -LiteralPath $log -SimpleMatch -Pattern 'StartupCrash' -Quiet)) {
            throw 'The Saved crash preview did not record StartupCrash.'
        }
    }
    Write-Host "PASS: $CrashPreview $CrashPreviewAppearance crash preview used $pathTaken, focused and defaulted Close, dismissed safely, and exited 1."
}

function Acquire-CrashPreviewFixture {
    param([Parameter(Mandatory)][string] $Path)
    $fresh = $Path + '.acquire-' + [Guid]::NewGuid().ToString('N')
    if (Test-Path -LiteralPath $fresh) { throw "Crash preview acquisition path unexpectedly exists: $fresh" }
    $created = $false
    try {
        [void][IO.Directory]::CreateDirectory($fresh)
        $created = $true
        # Move fails atomically when the destination exists as a directory, file, or junction.
        [IO.Directory]::Move($fresh, $Path)
        return $true
    }
    catch {
        if ($created) { try { [IO.Directory]::Delete($fresh) } catch { Write-Warning "Could not remove acquisition directory: $fresh" } }
        throw "Crash preview fixture path could not be acquired exclusively: $Path. Inspect it and remove it manually; the smoke never deletes a pre-existing path."
    }
}

# Removes only the exact files this run's app writes; anything else is left for the operator.
function Remove-OwnedCrashPreviewFixture {
    param([Parameter(Mandatory)][string] $Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $item) { return }
    $reparse = [IO.FileAttributes]::ReparsePoint
    if (-not $item.PSIsContainer -or ($item.Attributes -band $reparse)) {
        Write-Warning "Crash preview fixture is not a plain directory; leaving it in place: $Path"
        return
    }
    $allowed = @('diagnostics.log', '.writer.lock', 'settings.json')
    $children = @(Get-ChildItem -LiteralPath $Path -Force -ErrorAction Stop)
    foreach ($child in $children) {
        if ($child.PSIsContainer -or ($child.Attributes -band $reparse) -or ($allowed -cnotcontains $child.Name)) {
            Write-Warning "Crash preview fixture contains an unexpected entry '$($child.Name)'; leaving everything in place: $Path"
            return
        }
    }
    foreach ($child in $children) { Remove-Item -LiteralPath $child.FullName -Force }
    Remove-Item -LiteralPath $Path -Force
}

# Lists a directory tree without following links; any reparse point, including the root, is refused.
function Get-PlainTree {
    param([Parameter(Mandatory)][string] $Root)
    $reparse = [IO.FileAttributes]::ReparsePoint
    $rootInfo = [IO.DirectoryInfo]::new($Root)
    if (-not $rootInfo.Exists -or ($rootInfo.Attributes -band $reparse)) { throw "Not a plain directory: $Root" }
    $prefix = $rootInfo.FullName.TrimEnd('\') + '\'
    $pending = [System.Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $pending.Push($rootInfo)
    $entries = [System.Collections.Generic.List[object]]::new()
    while ($pending.Count -gt 0) {
        foreach ($entry in $pending.Pop().GetFileSystemInfos()) {
            if ($entry.Attributes -band $reparse) { throw "Refusing a link or reparse point: $($entry.FullName)" }
            $isDirectory = [bool]($entry.Attributes -band [IO.FileAttributes]::Directory)
            $entries.Add([pscustomobject]@{
                Relative = $entry.FullName.Substring($prefix.Length); FullName = $entry.FullName; IsDirectory = $isDirectory })
            if ($isDirectory) { $pending.Push([IO.DirectoryInfo] $entry) }
        }
    }
    $entries.ToArray()
}

# Copies the payload to an owned temporary directory without docs\user-guide.rst; the source is never modified.
function New-MissingGuidePayload {
    param([Parameter(Mandatory)][string] $SourceExecutable)
    $source = Split-Path -Parent $SourceExecutable
    $relativeGuide = 'docs\user-guide.rst'
    $sourceGuide = Join-Path $source $relativeGuide
    if (-not (Test-Path -LiteralPath $sourceGuide -PathType Leaf)) {
        throw "The source payload has no $relativeGuide, so a missing-guide run would prove nothing."
    }
    $tree = @(Get-PlainTree $source)
    $target = Join-Path ([IO.Path]::GetTempPath()) ('PodWinMissingGuide-' + [Guid]::NewGuid().ToString('N'))
    $fresh = $target + '.acquire-' + [Guid]::NewGuid().ToString('N')
    if (Test-Path -LiteralPath $fresh) { throw "Missing-guide acquisition path unexpectedly exists: $fresh" }
    [void][IO.Directory]::CreateDirectory($fresh)
    try {
        # Move fails atomically when the destination exists as a directory, file, or junction.
        [IO.Directory]::Move($fresh, $target)
    }
    catch {
        try { [IO.Directory]::Delete($fresh) } catch { Write-Warning "Could not remove acquisition directory: $fresh" }
        throw "Missing-guide payload directory could not be acquired exclusively: $target"
    }
    $script:missingGuideDirectory = $target
    $script:missingGuideOwned = $true

    foreach ($entry in $tree) {
        $destination = Join-Path $target $entry.Relative
        if ($entry.IsDirectory) { [void][IO.Directory]::CreateDirectory($destination); continue }
        [void][IO.Directory]::CreateDirectory((Split-Path -Parent $destination))
        [IO.File]::Copy($entry.FullName, $destination, $false)
    }
    $copyGuide = Join-Path $target $relativeGuide
    if (-not (Test-Path -LiteralPath $copyGuide -PathType Leaf)) { throw "The payload copy lacks $relativeGuide before its removal." }
    Remove-Item -LiteralPath $copyGuide -Force
    if (Test-Path -LiteralPath $copyGuide) { throw "The payload copy still has $relativeGuide." }
    if (-not (Test-Path -LiteralPath $sourceGuide -PathType Leaf)) { throw "The source payload lost $relativeGuide." }

    $executableName = Split-Path -Leaf $SourceExecutable
    foreach ($name in @('PodWin.dll', $executableName)) {
        $expected = (Get-FileHash -LiteralPath (Join-Path $source $name) -Algorithm SHA256).Hash
        $actual = (Get-FileHash -LiteralPath (Join-Path $target $name) -Algorithm SHA256).Hash
        if ($actual -ne $expected) { throw "The payload copy's $name differs from the source payload." }
    }
    $sourceFiles = @($tree | Where-Object { -not $_.IsDirectory }).Count
    $copyFiles = @(Get-PlainTree $target | Where-Object { -not $_.IsDirectory }).Count
    if ($copyFiles -ne $sourceFiles - 1) { throw "Expected $($sourceFiles - 1) files in the missing-guide copy; found $copyFiles." }
    & (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path $target 'PodWin.dll') -Mode NativeSmoke | Out-Host
    Write-Host "Missing-guide payload: $copyFiles of $sourceFiles files copied without $relativeGuide; PodWin.dll and $executableName hashes match the source."
    Join-Path $target $executableName
}

# Removes only this run's plain PodWinMissingGuide-<id> directory directly under the temporary folder.
function Remove-OwnedMissingGuidePayload {
    param([Parameter(Mandatory)][string] $Path)
    $item = Get-Item -LiteralPath $Path -Force -ErrorAction SilentlyContinue
    if (-not $item) { return }
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    $parent = [IO.Path]::GetDirectoryName($item.FullName.TrimEnd('\'))
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -or
        $parent -ne $tempRoot -or $item.Name -cnotmatch '^PodWinMissingGuide-[0-9a-f]{32}$') {
        Write-Warning "Missing-guide payload is not this run's plain temporary directory; leaving it in place: $Path"
        return
    }
    try { $null = Get-PlainTree $item.FullName }
    catch {
        Write-Warning "Missing-guide payload contains a link or reparse point; leaving it in place: $Path"
        return
    }
    # The exited app can hold image handles briefly; retry a few times before reporting.
    for ($attempt = 1; $attempt -le 5; $attempt++) {
        try { Remove-Item -LiteralPath $item.FullName -Recurse -Force -ErrorAction Stop; break }
        catch { if ($attempt -eq 5) { throw } else { Start-Sleep -Milliseconds 500 } }
    }
    if (Test-Path -LiteralPath $item.FullName) { throw "Missing-guide payload still exists after removal: $Path" }
    Write-Host "Removed the owned missing-guide payload: $Path"
}

function Assert-AgentSandboxesSetupGuideJourney {
    Initialize-KeyboardInput
    $expectedName = Get-ResourceValue 'AgentSandboxesMcpSetupGuideLink'
    $sectionName = 'Agent Sandboxes and opt-in MCP'
    $link = Wait-InViewport {
        By-Id 'AgentSandboxesMcpSetupGuideLink'
    } 'the Agent Sandboxes MCP setup guide link'
    if ($link.Current.Name -cne $expectedName -or $link.Current.IsOffscreen) {
        [Console]::Error.WriteLine("AgentSandboxesSetupGuideLinkFailed; Expected=$expectedName; Actual=$($link.Current.Name); Offscreen=$($link.Current.IsOffscreen)")
        throw 'The Agent Sandboxes MCP setup guide link is missing or below the fold.'
    }
    Assert-VisibleBounds $link $window.Current.BoundingRectangle 'AgentSandboxesMcpSetupGuideLink'
    $link.SetFocus()
    Assert-FocusedId 'AgentSandboxesMcpSetupGuideLink' 'MCP setup guide link before Enter'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $null = Wait-ForUi { By-Id 'UserGuideSections' } 'the Agent Sandboxes MCP setup guide dialog'
    $selected = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name -ceq $sectionName -and -not $focused.Current.IsOffscreen) { return $focused }
            $sections = By-Id 'UserGuideSections'
            if (-not $sections) { return }
            $condition = [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $sectionName)
            $candidate = $sections.FindFirst(
                [System.Windows.Automation.TreeScope]::Descendants, $condition)
            if ($candidate -and $candidate.Current.HasKeyboardFocus -and -not $candidate.Current.IsOffscreen) {
                $candidate
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 'the Agent Sandboxes section selected and focused in the guide'
    $guideText = Wait-ForUi {
        $element = By-Id 'UserGuideText'
        if ($element) {
            $value = (Read-ElementText $element) -join ''
            if ($value -like '*Open Agent Sandboxes*') { $element }
        }
    } 'the Agent Sandboxes section text'
    Assert-VisibleBounds $selected $window.Current.BoundingRectangle 'Agent Sandboxes guide section item'
    Assert-Calls 0 $startupTrace
    Close-Dialog 'Agent Sandboxes MCP setup guide' 'AgentSandboxesMcpSetupGuideLink' -Escape -GoneId 'UserGuideSections'
    Assert-Calls 0 $startupTrace
    if ($MinimumSize) {
        $null = Wait-InViewport { By-Id 'AgentSandboxesPageReady' } 'the Agent Sandboxes page sentinel after the guide'
    }
    Write-Host 'PASS: Agent Sandboxes MCP setup guide opened from the keyboard at its section and restored link focus with zero runtime dispatch.'
}

function Assert-AgentSandboxLogsShortcut([hashtable] $Sandbox, [string] $Theme, [string] $ExpectedTrace) {
    $logsId = "AgentSandboxLogs_$($Sandbox.MachineId)"
    $containerId = [string]::new([char] $Sandbox.ContainerCharacter, 64)
    $expectedContainerName = "sandbox-$($Sandbox.ContainerCharacter)"
    $logs = Wait-InViewport { By-Id $logsId } "$Theme Agent Sandboxes Logs shortcut"
    if (-not $logs.Current.IsEnabled -or -not $logs.Current.IsKeyboardFocusable) {
        throw "$Theme Agent Sandboxes did not expose a usable Logs shortcut for $containerId."
    }
    Show-Element $logs
    Assert-FocusedId $logsId "$Theme sandbox Logs focus"
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)

    $header = Wait-ForUi {
        $element = By-Id 'ContainerDetailsHeaderName'
        if ($element -and (Read-ElementText $element) -ceq $expectedContainerName) { $element }
    } "$expectedContainerName Logs dialog from the Agent Sandboxes shortcut"
    $logsTab = Wait-ForUi {
        $element = By-Id 'ContainerDetailsLogsTab'
        if ($element -and $element.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $element }
    } 'selected container Logs tab from the Agent Sandboxes shortcut'
    Assert-Calls 2 "$ExpectedTrace,gate:Inspect,info"
    Close-Dialog 'Agent Sandboxes Logs' $logsId -Escape -GoneId 'ContainerDetailsTabs'
    Write-Host "PASS: $Theme Agent Sandboxes Logs shortcut opened $expectedContainerName with filters cleared and the Logs tab selected."

    Select-Navigation 'NavigateContainers' "$Theme Containers after Agent Sandboxes Logs"
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } 'restored container filter after Logs'
    $onlyRunning = Wait-ForUi { By-Id 'ContainerOnlyRunning' } 'restored running-only filter after Logs'
    if ((Read-ElementText $filter) -cne 'filtered-away' -or
        $onlyRunning.GetCurrentPattern(
            [System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne
        [System.Windows.Automation.ToggleState]::On) {
        throw 'Agent Sandboxes Logs did not restore the Containers filters after close.'
    }
    Select-Navigation 'NavigateAgentSandboxes' "$Theme Agent Sandboxes after Logs"
}

function Assert-AgentSandboxesJourney {
    Initialize-KeyboardInput
    $expectedSandboxes = @(
        @{ MachineId = '12345678000000000000000000000001'; ContainerCharacter = 'a'; Stopping = $false },
        @{ MachineId = '12345678000000000000000000000002'; ContainerCharacter = 'b'; Stopping = $true },
        @{ MachineId = '9abcdef0000000000000000000000003'; ContainerCharacter = 'c'; Stopping = $false }
    )
    Assert-Calls 0 $startupTrace
    Select-Navigation 'NavigateContainers' 'Containers for the Agent Sandboxes Logs fixture'
    $sessionPicker = Open-SessionPickerReady
    $sessionPicker.GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'Agent Sandboxes Logs fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { By-Id 'ConnectButton' } 'Agent Sandboxes Logs connection action'
    $sessionPicker.SetFocus()
    Send-Chord ([uint16[]] @()) ([uint16] 0x09)
    Assert-FocusedId 'ConnectButton' 'Agent Sandboxes Logs connection focus'
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)
    $connectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $primary = Wait-ForUi {
        Visible-Name $connectTitle
        By-Id 'PrimaryButton'
    } 'Agent Sandboxes Logs connection consent'
    Assert-FocusedId 'CloseButton' 'Agent Sandboxes Logs consent default focus'
    Send-Chord ([uint16[]] @(0x10)) ([uint16] 0x09)
    Assert-FocusedId 'PrimaryButton' 'Agent Sandboxes Logs consent focus'
    Send-Chord ([uint16[]] @()) ([uint16] [ConsoleKey]::Enter)
    $connectedTrace = "$startupTrace,gate:Inventory,info,containers,images"
    Assert-Calls 2 $connectedTrace

    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "$theme Containers for Agent Sandboxes Logs filters"
        Set-UiValue 'ContainerFilter' 'filtered-away' "$theme Agent Sandboxes Logs filter"
        $onlyRunning = Wait-ForUi { By-Id 'ContainerOnlyRunning' } "$theme running-only filter"
        if ($onlyRunning.GetCurrentPattern(
                [System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq
            [System.Windows.Automation.ToggleState]::Off) {
            $onlyRunning.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        }
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $list = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $page = By-Id 'AgentSandboxesPageReady'
            $items = By-Id 'AgentSandboxesList'
            if ($title -and $title.Current.ItemStatus.Contains(";Theme=$theme;") -and
                $page -and -not $page.Current.IsOffscreen -and $items) { $items }
        } "$theme populated Agent Sandboxes page"

        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $captionFormat = Get-ExpectedUiText (Get-ResourceValue 'AgentSandboxCaptionDeadline')
        $captionPlaceholder = $captionFormat.IndexOf('{0}', [StringComparison]::Ordinal)
        if ($captionPlaceholder -lt 0) {
            throw 'The Agent Sandbox caption deadline resource must contain the {0} placeholder.'
        }
        $captionPrefix = $captionFormat.Substring(0, $captionPlaceholder)
        $captions = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object {
                $_.Current.Name.StartsWith($captionPrefix, [StringComparison]::Ordinal)
            })
        if ($captions.Count -ne $expectedSandboxes.Count) {
            $observed = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                ForEach-Object { $_.Current.Name })
            $sample = @($observed | Select-Object -First 3) -join ' | '
            [Console]::Error.WriteLine("AgentSandboxCaptionFailed; Theme=$theme; Expected=$($expectedSandboxes.Count); Actual=$($captions.Count); TextCount=$($observed.Count); TextSample=$sample")
            throw 'Every populated Agent Sandbox card must expose its localized TTL deadline caption.'
        }

        foreach ($sandbox in $expectedSandboxes) {
            $copySandboxId = "AgentSandboxCopyId_$($sandbox.MachineId)"
            $copyContainerId = "AgentSandboxCopyContainerId_$($sandbox.MachineId)"
            $killId = "AgentSandboxKill_$($sandbox.MachineId)"
            $containerId = [string]::new([char] $sandbox.ContainerCharacter, 64)
            $copyContainerNameFormat = Get-ExpectedUiText (
                Get-ResourceValue 'AgentSandboxCopyContainerIdName')
            $expectedName = $copyContainerNameFormat -f $containerId
            $copySandbox = Wait-ForUiOptional { By-Id $copySandboxId } 5000
            $copyContainer = Wait-ForUiOptional { By-Id $copyContainerId } 5000
            $kill = Wait-ForUiOptional { By-Id $killId } 5000
            if (-not $copySandbox -or -not $copyContainer -or -not $kill -or
                $copyContainer.Current.Name -cne $expectedName -or
                -not $copyContainer.Current.IsKeyboardFocusable) {
                $actualName = if ($copyContainer) { $copyContainer.Current.Name } else { '<missing>' }
                $focusable = if ($copyContainer) { $copyContainer.Current.IsKeyboardFocusable } else { $false }
                [Console]::Error.WriteLine("AgentSandboxCopyContainerFailed; Theme=$theme; Id=$copyContainerId; ExpectedName=$expectedName; ActualName=$actualName; KeyboardFocusable=$focusable")
                throw 'A populated sandbox did not expose its exact, focusable Copy container ID button.'
            }

            $kill = Wait-InViewport { By-Id $killId } 'the visible Kill Switch button'
            $expectedKillLabel = Get-ExpectedUiText (Get-ResourceValue $(
                    if ($sandbox.Stopping) { 'AgentSandboxKillStoppingLabel.Text' }
                    else { 'AgentSandboxKillLabel.Text' }))
            $killLabel = @( $kill.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                Where-Object { -not $_.Current.IsOffscreen -and $_.Current.Name -ceq $expectedKillLabel })
            if ($killLabel.Count -ne 1) {
                [Console]::Error.WriteLine("AgentSandboxKillLabelFailed; Theme=$theme; Id=$($sandbox.MachineId); Actual=$($killLabel.Count)")
                throw 'A populated sandbox did not expose its expected Kill Switch state label.'
            }
            if ($kill.Current.IsEnabled -eq $sandbox.Stopping) {
                [Console]::Error.WriteLine("AgentSandboxKillEnabledFailed; Theme=$theme; Id=$($sandbox.MachineId); Stopping=$($sandbox.Stopping); Enabled=$($kill.Current.IsEnabled)")
                throw 'A Stopping card did not disable Kill Switch, or a runnable card did not keep it enabled.'
            }

            Show-Element $copyContainer
            $copyContainer = Wait-ForUiOptional {
                $element = By-Id $copyContainerId
                if ($element -and -not $element.Current.IsOffscreen) { $element }
            } 5000
            $containerIdTextNameFormat = Get-ExpectedUiText (
                Get-ResourceValue 'AgentSandboxContainerIdName')
            $containerIdTextName = $containerIdTextNameFormat -f $containerId
            $containerIdText = Wait-ForUiOptional {
                $element = By-Name $containerIdTextName
                if ($element -and -not $element.Current.IsOffscreen) { $element }
            } 5000
            $killParent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($kill)
            $ttlFormatPatterns = @(
                (Get-ResourceValue 'AgentSandboxTtlMinutes'),
                (Get-ResourceValue 'AgentSandboxTtlHoursMinutes')
            ) | ForEach-Object {
                $format = Get-ExpectedUiText $_
                $pattern = [regex]::Escape($format)
                $pattern = $pattern.Replace('\{0}', '\d+').Replace('\{1:00}', '\d{2}')
                "^$pattern$"
            }
            $killBounds = $kill.Current.BoundingRectangle
            $killCenterY = $killBounds.Top + $killBounds.Height / 2
            $rasterizationScale = (Get-NativeScale).Rasterization
            $centerTolerance = 4 * $rasterizationScale
            $ttlText = if ($killParent) {
                @($killParent.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
                    Where-Object {
                        if ($_.Current.IsOffscreen) { return $false }
                        $name = $_.Current.Name
                        $matched = $false
                        foreach ($pattern in $ttlFormatPatterns) {
                            if ($name -match $pattern) { $matched = $true; break }
                        }
                        $matched
                    } |
                    Sort-Object {
                        $bounds = $_.Current.BoundingRectangle
                        [Math]::Abs(($bounds.Top + $bounds.Height / 2) - $killCenterY)
                    } |
                    Select-Object -First 1)
            } else { $null }
            $ttlBounds = if ($ttlText) { $ttlText.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
            $ttlCenterY = $ttlBounds.Top + $ttlBounds.Height / 2
            if (-not $ttlText -or [Math]::Abs($ttlCenterY - $killCenterY) -gt $centerTolerance) {
                [Console]::Error.WriteLine("AgentSandboxTtlFailed; Theme=$theme; Id=$($sandbox.MachineId); TtlFound=False")
                throw 'The populated sandbox card did not expose its TTL pill text.'
            }
            $idBounds = if ($containerIdText) { $containerIdText.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
            $containerIdTextPattern = $null
            if ($containerIdText -and $containerIdText.TryGetCurrentPattern(
                    [System.Windows.Automation.TextPattern]::Pattern, [ref] $containerIdTextPattern)) {
                $containerIdLineRects = @($containerIdTextPattern.DocumentRange.GetBoundingRectangles())
                if ($containerIdLineRects.Count -gt 0) {
                    $idBounds = $containerIdLineRects[0]
                    for ($lineIndex = 1; $lineIndex -lt $containerIdLineRects.Count; $lineIndex++) {
                        $idBounds.Union($containerIdLineRects[$lineIndex])
                    }
                }
            }
            $buttonBounds = $copyContainer.Current.BoundingRectangle
            $idCenterY = $idBounds.Top + $idBounds.Height / 2
            $buttonCenterY = $buttonBounds.Top + $buttonBounds.Height / 2
            $buttonGap = if ($RightToLeft) {
                $idBounds.Left - $buttonBounds.Right
            } else {
                $buttonBounds.Left - $idBounds.Right
            }
            $adjacencyLimit = 14 * $rasterizationScale
            $adjacent = $containerIdText -and $buttonGap -ge -1 -and $buttonGap -le $adjacencyLimit -and
                [Math]::Abs($buttonCenterY - $idCenterY) -le $centerTolerance
            $touchesTtl = $buttonBounds.IntersectsWith($ttlBounds)
            $touchesKill = $buttonBounds.IntersectsWith($killBounds)
            if (-not $adjacent -or $touchesTtl -or $touchesKill) {
                [Console]::Error.WriteLine("AgentSandboxCopyAdjacencyFailed; Theme=$theme; Id=$($sandbox.MachineId); IdBounds=$idBounds; ButtonBounds=$buttonBounds")
                throw 'The Copy container ID button is not immediately adjacent to the container ID or overlaps an adjacent action.'
            }

            Show-Element $copySandbox
            Assert-FocusedId $copySandboxId "$theme sandbox copy focus before Tab"
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId $copyContainerId "$theme container copy focus after Tab"
            if ($sandbox.Stopping) {
                Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                if (-not $focused -or $focused.Current.AutomationId -ceq $killId) {
                    throw 'Tab did not skip the disabled Stopping Kill Switch.'
                }
            } else {
                Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                Assert-FocusedId $killId "$theme Kill Switch focus after Tab"
            }
            if ($sandbox.ContainerCharacter -ceq 'a') {
                Assert-AgentSandboxLogsShortcut $sandbox $theme $connectedTrace
                $connectedTrace += ',gate:Inspect,info,details:closed'
            }
        }
        Assert-Calls 2 $connectedTrace
        Write-Host "PASS: $theme Agent Sandboxes exposed three TTL captions and the sandbox copy, container copy, and Kill Switch focus order; Stopping skipped Kill and no action was invoked."
    }
    Write-Host "PASS: populated Agent Sandboxes passed in Light and Dark with the bounded fixture inventory and Logs shortcut."
}

function Assert-RetainedStorageJourney {
    Initialize-KeyboardInput
    $ids = [ordered]@{
        C = '9a2b3c4d111142228333944455556666'
        A = '0f8fad5bd9cb469fa16570867728950e'
        B = '7c9e6679742540de944be07fc1f90ae7'
        D = 'b3d4e5f6222243339444a55566667777'
        E = 'c4d5e6f733334444a555b66677778888'
    }
    $expectedSummary = 'Verified retained data uses 4.00 GB on this PC.'
    $cancelTrace = "$startupTrace,gate:Discover,info"
    $removedTrace = "$cancelTrace,gate:Discover,info,retained:acquire:$($ids.A),gate:Discover,info,retained:delete:$($ids.A)"
    $registeredTrace = "$removedTrace,gate:Discover,info"
    $partialTrace = "$registeredTrace,gate:Discover,info,retained:acquire:$($ids.B),gate:Discover,info,retained:delete:$($ids.B)"

    $fail = {
        param([string] $Name, [string] $Detail)
        [Console]::Error.WriteLine("$Name $Detail")
        throw $Detail
    }
    $selectPage = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").GetCurrentPattern(
            [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $list = $null
        try {
            $list = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $candidate = By-Id 'AgentSandboxesRetainedList'
                if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;") -and $candidate) { $candidate }
            } "$Theme retained sandbox data list"
        }
        catch {
            $candidate = $null
            $listFound = $false
            $listOffscreen = 'unknown'
            $listBounds = 'unknown'
            $itemCount = 0
            try { $candidate = By-Id 'AgentSandboxesRetainedList' } catch { }
            if ($candidate) {
                $listFound = $true
                try {
                    $listOffscreen = $candidate.Current.IsOffscreen
                    $listBounds = [string] $candidate.Current.BoundingRectangle
                    $items = $candidate.FindAll(
                        [System.Windows.Automation.TreeScope]::Descendants,
                        [System.Windows.Automation.Condition]::TrueCondition)
                    $itemCount = @($items | Where-Object {
                        ([string] $_.Current.AutomationId).StartsWith(
                            'RetainedSandboxStatus_', [StringComparison]::Ordinal)
                    }).Count
                }
                catch { }
            }
            [Console]::Error.WriteLine(
                "RetainedStorageListWaitFailed; ListFound=$listFound; IsOffscreen=$listOffscreen; Bounds=$listBounds; ItemCount=$itemCount")
            throw
        }
        # The list is below the owned-sandbox content at the app minimum and can be offscreen.
        # Scroll to a small, focusable control rather than requiring the whole multi-card list to fit.
        $null = Wait-InViewport {
            By-Id 'AgentSandboxesRetainedRefresh'
        } "$Theme retained sandbox data refresh"
        $list
    }
    $verifyPage = {
        param([string] $Theme)
        $list = & $selectPage $Theme
        $summary = Wait-ForUi {
            $element = By-Id 'AgentSandboxesRetainedSummary'
            if ($element -and $element.Current.Name -ceq $expectedSummary) { $element }
        } "$Theme retained data summary"
        foreach ($entry in $ids.GetEnumerator()) {
            $machineId = $entry.Value
            $status = Wait-InViewport { By-Id "RetainedSandboxStatus_$machineId" } "$Theme retained status $machineId"
            $folder = Wait-ForUi { By-Id "RetainedSandboxFolder_$machineId" } "$Theme retained folder $machineId"
            $folderText = Read-ElementText $folder
            if ($folderText -cne "%LOCALAPPDATA%\PodWin.Sandboxes.Direct\$machineId") {
                & $fail 'RetainedStorageFolderFailed;' "$Theme folder for $machineId was '$folderText'."
            }
        }
        # The retained ItemsControl uses a StackPanel, so all five cards stay realized even below the fold.
        # UIA descendant order is the bound item order; offscreen coordinates are not a stable sort key.
        $statusElements = @($list.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) | Where-Object {
                ([string] $_.Current.AutomationId).StartsWith(
                    'RetainedSandboxStatus_', [StringComparison]::Ordinal)
            })
        $observedLetters = @($statusElements | ForEach-Object {
            $machineId = ([string] $_.Current.AutomationId).Substring('RetainedSandboxStatus_'.Length)
            $letter = '?'
            foreach ($known in $ids.GetEnumerator()) {
                if ($known.Value -ceq $machineId) {
                    $letter = $known.Key
                    break
                }
            }
            $letter
        })
        $observedOrder = $observedLetters -join ','
        $observedCount = $observedLetters.Count
        if ($observedCount -ne 5 -or $observedOrder -cne 'C,A,B,D,E') {
            & $fail 'RetainedStorageOrderFailed;' (
                "$Theme expected C,A,B,D,E; ObservedOrder=$observedOrder; CardCount=$observedCount.")
        }
        foreach ($entry in @('C', 'A', 'B')) {
            $button = Wait-ForUi { By-Id "RetainedSandboxRemove_$($ids[$entry])" } "$Theme remove button $entry"
            $fullId = [Guid]::ParseExact($ids[$entry], 'N').ToString('D')
            if ($button.Current.Name -cne "Remove retained data for sandbox $fullId") {
                & $fail 'RetainedStorageRemoveNameFailed;' "$Theme remove $entry was '$($button.Current.Name)'."
            }
            $null = Wait-InViewport { By-Id "RetainedSandboxRemove_$($ids[$entry])" } "$Theme remove $entry"
        }
        foreach ($entry in @('D', 'E')) {
            if (By-Id "RetainedSandboxRemove_$($ids[$entry])") {
                & $fail 'RetainedStorageUnsafeActionFailed;' "$Theme offered Remove for card $entry."
            }
        }
        $linkDetail = Wait-ForUi {
            $element = By-Id "RetainedSandboxDetail_$($ids.E)"
            if ($element -and $element.Current.Name.Contains('contains a link or junction')) { $element }
        } "$Theme can't-verify link detail"
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $captions = @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object { $_.Current.Name.StartsWith('Disk space ', [StringComparison]::Ordinal) })
        foreach ($prefix in @('Disk space 1.00 GB', 'Disk space 3.00 GB', 'Disk space 516 KB')) {
            if (-not ($captions.Current.Name | Where-Object {
                    $_.StartsWith($prefix, [StringComparison]::Ordinal) -and $_.Contains(' · Last used ')
                })) {
                & $fail 'RetainedStorageCaptionFailed;' "$Theme did not expose '$prefix' with Last used."
            }
        }
        foreach ($control in @(
            'AgentSandboxesRetainedRefresh',
            "RetainedSandboxStatus_$($ids.C)", "RetainedSandboxStatus_$($ids.A)",
            "RetainedSandboxStatus_$($ids.B)", "RetainedSandboxStatus_$($ids.D)", "RetainedSandboxStatus_$($ids.E)",
            "RetainedSandboxRemove_$($ids.C)", "RetainedSandboxRemove_$($ids.A)", "RetainedSandboxRemove_$($ids.B)",
            "RetainedSandboxFolder_$($ids.C)", "RetainedSandboxFolder_$($ids.A)",
            "RetainedSandboxFolder_$($ids.B)", "RetainedSandboxFolder_$($ids.D)", "RetainedSandboxFolder_$($ids.E)",
            "RetainedSandboxCopyPath_$($ids.C)", "RetainedSandboxCopyPath_$($ids.A)",
            "RetainedSandboxCopyPath_$($ids.B)", "RetainedSandboxCopyPath_$($ids.D)",
            "RetainedSandboxCopyPath_$($ids.E)")) {
            $element = Wait-InViewport { By-Id $control } "$Theme retained control $control"
            Assert-VisibleBounds $element $window.Current.BoundingRectangle "$Theme retained control $control"
            if ($element.Current.BoundingRectangle.Left -lt $window.Current.BoundingRectangle.Left -or
                $element.Current.BoundingRectangle.Right -gt $window.Current.BoundingRectangle.Right) {
                & $fail 'RetainedStorageBoundsFailed;' "$Theme control $control was horizontally outside the window."
            }
        }
        $refresh = Wait-InViewport { By-Id 'AgentSandboxesRetainedRefresh' } "$Theme retained Refresh"
        Show-Element $refresh
        Assert-FocusedId 'AgentSandboxesRetainedRefresh' "$Theme retained Refresh"
        foreach ($entry in @('C', 'A', 'B')) {
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId "RetainedSandboxRemove_$($ids[$entry])" "$Theme retained Remove $entry"
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId "RetainedSandboxCopyPath_$($ids[$entry])" "$Theme retained Copy path $entry"
        }
        Show-Element $refresh
        Save-DetailsScreenshot "retained-storage-$Theme"
        Write-Host "PASS: $Theme retained storage listed C, A, B, D, E in order; only verified cards had exact Remove actions and every retained control fit horizontally."
        $list
    }
    $openRemove = {
        param([string] $Entry)
        $buttonId = "RetainedSandboxRemove_$($ids[$Entry])"
        $button = Wait-InViewport { By-Id $buttonId } "retained Remove $Entry"
        Show-Element $button
        Assert-FocusedId $buttonId "retained Remove $Entry"
        Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    }

    $null = & $verifyPage 'Light'
    Assert-Calls 0 $startupTrace
    $null = & $verifyPage 'Dark'
    Assert-Calls 0 $startupTrace

    $null = & $selectPage 'Light'
    & $openRemove 'A'
    $title = "Permanently remove retained data for sandbox 0f8fad5b?"
    $null = Wait-ForUi { Visible-Name $title } 'Light retained removal title'
    Assert-ConsentTone 'Retained storage consent' -Caution
    Assert-DialogGeometry 'Retained storage consent' 'Light' `
        -Ids @('ConsentFieldValue0', 'ConsentFieldValue1', 'ConsentFieldValue2', 'ConsentFieldValue3',
            'ConsentFieldValue4', 'ConsentExplanation') -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    $expectedFields = @(
        '0f8fad5b-d9cb-469f-a165-70867728950e',
        "%LOCALAPPDATA%\PodWin.Sandboxes.Direct\$($ids.A)",
        "owner-v2.json`r`nstorage\storage.vhdx",
        '3.00 GB (3,221,225,472 bytes)'
    )
    for ($index = 0; $index -lt $expectedFields.Count; $index++) {
        $field = By-Id "ConsentFieldValue$index"
        if (-not $field -or $field.Current.Name -cne $expectedFields[$index]) {
            & $fail 'RetainedStorageConsentFieldFailed;' "Light field $index was not '$($expectedFields[$index])'."
        }
    }
    $lastUsed = By-Id 'ConsentFieldValue4'
    if (-not $lastUsed -or [string]::IsNullOrWhiteSpace($lastUsed.Current.Name)) {
        & $fail 'RetainedStorageConsentLastUsedFailed;' 'Light consent did not expose a last-used value.'
    }
    $primaryButton = Wait-ForUi { By-Id 'PrimaryButton' } 'Light retained PrimaryButton label'
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'Light retained CloseButton label'
    if ($primaryButton.Current.Name -cne 'Remove permanently' -or
        $closeButton.Current.Name -cne 'Cancel') {
        & $fail 'RetainedStorageConsentButtonsFailed;' 'Light consent buttons did not use the exact labels.'
    }
    Save-DetailsScreenshot 'retained-storage-consent-Light'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $canceled = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedNoticeText'
        if ($element -and $element.Current.Name -ceq 'Removal canceled. Nothing was removed.') { $element }
    } 'Light retained cancellation notice'
    Assert-FocusedId "RetainedSandboxRemove_$($ids.A)" 'A Remove focus after default Cancel'
    Assert-Calls 0 $cancelTrace
    Write-Host 'PASS: retained consent defaulted to Cancel in Light, showed the exact ID, folder, files, size, and last-used value, removed nothing, and restored A focus.'

    $null = & $selectPage 'Dark'
    & $openRemove 'A'
    $null = Wait-ForUi { Visible-Name $title } 'Dark retained removal title'
    Assert-ConsentTone 'Retained storage consent' -Caution
    Assert-DialogGeometry 'Retained storage consent' 'Dark' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Save-DetailsScreenshot 'retained-storage-consent-Dark'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'Dark retained PrimaryButton'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $success = 'Removed 3.00 GB of retained data for sandbox 0f8fad5b. PodWin verified that its folder no longer exists.'
    $notice = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedNoticeText'
        if ($element -and $element.Current.Name -ceq $success) { $element }
    } 'Dark retained removal success'
    if (By-Id "RetainedSandboxStatus_$($ids.A)") {
        & $fail 'RetainedStorageRemovedCardFailed;' 'Confirmed A remained after its verified removal.'
    }
    $summary = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedSummary'
        if ($element -and $element.Current.Name -ceq 'Verified retained data uses 1.00 GB on this PC.') { $element }
    } 'summary after removing A'
    Assert-FocusedId 'AgentSandboxesRetainedRefresh' 'retained Refresh focus after successful A removal'
    Assert-Calls 0 $removedTrace
    Write-Host 'PASS: retained A removed exactly 3.00 GB after Dark confirmation; its exact fake acquire/delete dispatch ran once and its card disappeared.'

    & $openRemove 'C'
    $registered = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedNoticeText'
        if ($element -and $element.Current.Name.StartsWith(
            'WSLc still lists sandbox 9a2b3c4d, so nothing was removed.', [StringComparison]::Ordinal)) { $element }
    } 'registered retained refusal'
    if (By-Id 'PrimaryButton') { & $fail 'RetainedStorageRegisteredDialogFailed;' 'Registered C opened a removal dialog.' }
    Assert-FocusedId "RetainedSandboxRemove_$($ids.C)" 'C Remove focus after registered refusal'
    Assert-Calls 0 $registeredTrace
    Write-Host 'PASS: registered retained C refused without a dialog or acquire dispatch.'

    & $openRemove 'B'
    $null = Wait-ForUi { Visible-Name 'Permanently remove retained data for sandbox 7c9e6679?' } 'B removal title'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'B retained PrimaryButton'
    Show-Element $primary
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $partial = "Removal of retained data for sandbox 7c9e6679 didn't finish (0x80070091). Verified removed: 512 KB. Still in its folder: 4.00 KB. Try again, or see Troubleshooting."
    $partialNotice = Wait-ForUi {
        $element = By-Id 'AgentSandboxesRetainedNoticeText'
        if ($element -and $element.Current.Name -ceq $partial) { $element }
    } 'partial retained removal notice'
    $statusB = Wait-ForUi { By-Id "RetainedSandboxStatus_$($ids.B)" } 'B status after partial removal'
    $statusBText = Read-ElementText $statusB
    if ($statusBText -cne 'Partially removed') {
        & $fail 'RetainedStoragePartialStatusFailed;' "B status was '$statusBText'."
    }
    Assert-FocusedId "RetainedSandboxRemove_$($ids.B)" 'B Remove focus after partial removal'
    Assert-Calls 0 $partialTrace
    Write-Host 'PASS: retained B reported verified 512 KB removed, 4.00 KB remaining, and stayed Partially removed.'
    Write-Host "PASS: retained storage finished with the exact fake dispatch and no other runtime trace: $partialTrace"
}

function Get-AgentOperationCount {
    $status = (Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the agent operation count').Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') {
        throw "Agent operation status has no trace: $status"
    }
    @($Matches[1].Split(',') | Where-Object {
        $_.StartsWith('agent:sandbox:', [StringComparison]::Ordinal)
    }).Count
}

function Assert-AgentOperationDialog(
    [string] $Title, [string] $Id, [string] $ContainerId, [string] $Primary,
    [string] $Command = '') {
    $null = Wait-ForUi { Visible-Name $Title } "$Title consent"
    $null = Wait-ForUi {
        $candidate = By-Id 'CloseButton'
        if ($candidate -and $candidate.Current.HasKeyboardFocus) { $candidate }
    } "$Title Close button before scrolling consent"
    Scroll-ConsentContentToEnd "$Title consent"
    $null = Wait-ForUi {
        $candidate = By-Id 'CloseButton'
        if ($candidate -and $candidate.Current.HasKeyboardFocus) { $candidate }
    } "$Title Close button after scrolling consent"
    $resources = (Get-ResourceValue 'AgentSandboxValueResources') -f `
        '2', (Get-ResourceValue 'ConsentFieldCpus'), ((Get-ResourceValue 'ConsentValueMemory') -f '1024')
    $allowedHost = (Get-ResourceValue 'AgentSandboxValueAllowedHost') -f 'api.github.com'
    $timeouts = (Get-ResourceValue 'AgentSandboxValueTimeouts') -f `
        ((Get-ResourceValue 'ConsentValueSeconds') -f '600'), ((Get-ResourceValue 'ConsentValueSeconds') -f '30')
    $output = (Get-ResourceValue 'AgentSandboxValueOutput') -f `
        ((Get-ResourceValue 'AgentSandboxValueBytes') -f '1024'), '2 KB'
    $expected = @(
        'A local agent over MCP',
        $Id,
        $ContainerId,
        'ubuntu:24.04',
        $resources,
        $allowedHost,
        $timeouts,
        $output,
        (Get-ResourceValue 'AgentSandboxTokenBudgetDisabled')
    )
    if ($Command) { $expected += $Command }
    for ($index = 0; $index -lt $expected.Count; $index++) {
        $value = Wait-ForUi { By-Id "ConsentFieldValue$index" } "$Title field $index"
        if ($value.Current.Name -cne $expected[$index]) {
            [Console]::Error.WriteLine(
                "AgentOperationConsentContentFailed; Title=$Title; Field=$index; Expected=$($expected[$index]); Actual=$($value.Current.Name)")
            throw "$Title field $index did not show the exact synthetic sandbox request."
        }
    }
    $primaryButton = Wait-ForUi { By-Id 'PrimaryButton' } "$Title primary action"
    if ($primaryButton.Current.Name -cne $Primary) {
        throw "$Title primary action was '$($primaryButton.Current.Name)', not '$Primary'."
    }
    $closeButton = Wait-ForUi { By-Id 'CloseButton' } "$Title default Close button"
    $null = Wait-ForUi {
        $candidate = By-Id 'CloseButton'
        if ($candidate -and $candidate.Current.HasKeyboardFocus) { $candidate }
    } "$Title Close button to receive default focus"
    if (-not $closeButton.Current.IsEnabled) {
        throw "$Title Cancel is not enabled."
    }
    Write-Host "PASS: $Title showed the exact synthetic sandbox summary and focused the Cancel default."
}

function Assert-AgentOperationConsentJourney {
    Initialize-KeyboardInput
    $createId = '95a95a95-0000-0000-0000-000000000001'
    $existingId = '95a95a95-0000-0000-0000-000000000002'
    $containerId = [string]::new([char] 'd', 64)
    $argv = '["/usr/bin/printf","%s","native-smoke-execute"]'
    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreateTitle') $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary')
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeExecuteTitle') $existingId $containerId `
        (Get-ResourceValue 'AgentSandboxAuthorizeExecutePrimary') $argv
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeDestroyTitle') $existingId $containerId `
        (Get-ResourceValue 'AgentSandboxAuthorizeDestroyPrimary')
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    Assert-AgentOperationDialog `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreateTitle') $createId 'not created' `
        (Get-ResourceValue 'AgentSandboxAuthorizeCreatePrimary')
    if ((Get-AgentOperationCount) -ne 0) {
        throw 'A canceled synthetic agent operation was recorded.'
    }
    Save-DetailsScreenshot 'agent-operation-consent'
    (Wait-ForUi { By-Id 'PrimaryButton' } 'accepted Create primary action').
        GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } 'accepted Create consent to close'
    $count = Wait-ForUi {
        $candidate = Get-AgentOperationCount
        if ($candidate -eq 1) { $candidate }
    } 'exactly one recorded agent operation'
    if ($count -ne 1) { throw "Expected one recorded agent operation, observed $count." }
    $status = (Wait-ForUi { By-Id 'PageTitle' } 'PageTitle after accepted Create').Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') { throw "Agent operation status has no trace: $status" }
    $operations = @($Matches[1].Split(',') | Where-Object { $_.StartsWith('agent:sandbox:', [StringComparison]::Ordinal) })
    if ($operations.Count -ne 1 -or $operations[0] -cne 'agent:sandbox:create') {
        throw "Expected only one fake Create operation, observed: $($operations -join ',')"
    }
    Write-Host 'PASS: canceled Create, Execute, and Destroy recorded zero operations; accepted Create recorded exactly one fake operation.'
}

function Assert-AgentSandboxKillJourney {
    Initialize-KeyboardInput
    $successId = 'AgentSandboxKill_12345678000000000000000000000001'
    $failureId = 'AgentSandboxKill_12345678000000000000000000000002'
    $successTrace = "$startupTrace,agent:sandbox:stop:12345678-0000-0000-0000-000000000001"
    $failureTrace = "$successTrace,agent:sandbox:stop-fail:12345678-0000-0000-0000-000000000002"

    $selectPage = {
        param([string] $Theme)
        Set-DialogAppearance $Theme
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $page = By-Id 'AgentSandboxesPageReady'
            $list = By-Id 'AgentSandboxesList'
            if ($page -and $list -and -not $page.Current.IsOffscreen) { $list }
        } "$Theme Agent Sandbox kill fixture"
    }

    & $selectPage 'Light'
    $success = Wait-ForUiOptional { By-Id $successId } 5000
    $failure = Wait-ForUiOptional { By-Id $failureId } 5000
    if (-not $success -or -not $failure -or -not $success.Current.IsKeyboardFocusable -or
        -not $failure.Current.IsEnabled -or -not $failure.Current.IsKeyboardFocusable) {
        [Console]::Error.WriteLine(
            "AgentSandboxKillStateFailed; Step=Initial; SuccessPresent=$([bool]$success); FailurePresent=$([bool]$failure)")
        throw 'The kill fixture did not expose both exact, keyboard-focusable Kill Switch rows.'
    }
    Show-Element $success
    Assert-FocusedId $successId 'Light Kill Switch focus before cancel'
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $canceled = Wait-ForUi {
        if ((By-Id $successId) -and (By-Id $failureId)) { $true }
    } 'both Kill Switch rows after cancel'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Agent Sandbox Kill Switch canceled without dispatch and kept both rows; $startupTrace"

    & $selectPage 'Dark'
    $success = Wait-ForUi { By-Id $successId } 'successful Agent Sandbox Kill Switch'
    Show-Element $success
    Assert-FocusedId $successId 'Dark Kill Switch focus before confirmation'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $remaining = Wait-ForUiOptional {
        $survivor = By-Id $failureId
        if ($survivor -and -not (By-Id $successId)) { $survivor }
    } 5000
    if (-not $remaining) {
        [Console]::Error.WriteLine(
            "AgentSandboxKillStateFailed; Step=Confirmed; SuccessPresent=$([bool](By-Id $successId)); FailurePresent=$([bool](By-Id $failureId))")
        throw 'Confirming the exact stop did not remove only the successful sandbox card.'
    }
    $stopRequested = Get-ResourceValue 'AgentSandboxesStopRequested'
    $action = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $stopRequested) { $element }
    } 5000
    if (-not $action) {
        [Console]::Error.WriteLine("AgentSandboxKillStatusFailed; Step=Confirmed; Expected=StopRequested")
        throw 'The confirmed stop did not show the shipped stop-only status.'
    }
    Assert-Calls 0 $successTrace
    Write-Host "PASS: Agent Sandbox Kill Switch confirmed one exact stop-only dispatch, removed its card, and dispatched no Destroy; $successTrace"

    Show-Element $remaining
    Assert-FocusedId $failureId 'Dark failing Kill Switch focus'
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)
    $expectedFailure = Get-ResourceValue 'AgentSandboxesStopFailed'
    $failedAction = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $expectedFailure) { $element }
    } 5000
    $detailExpander = Wait-ForUiOptional { By-Id 'AgentSandboxesActionErrorDetail' } 5000
    if ($detailExpander) {
        $detailExpander.GetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    }
    $detail = Wait-ForUiOptional { By-Id 'AgentSandboxesLastActionDetail' } 5000
    $expectedDetail = (Get-ResourceValue 'AgentSandboxesStopFailedDetail') -f `
        ([InvalidOperationException]::new().HResult)
    $stillPresent = By-Id $failureId
    if (-not $failedAction -or -not $detailExpander -or -not $detail -or
        $detail.Current.Name -cne $expectedDetail -or
        $failedAction.Current.ItemStatus -cne 'Error' -or -not $stillPresent) {
        [Console]::Error.WriteLine(
            "AgentSandboxKillStatusFailed; Step=Failure; ActionPresent=$([bool]$failedAction); Severity=$(if ($failedAction) { $failedAction.Current.ItemStatus } else { 'missing' }); DetailPresent=$([bool]$detail); CardPresent=$([bool]$stillPresent)")
        throw 'The synthetic stop failure did not show a human Error InfoBar with expandable raw detail while retaining its card.'
    }
    Assert-Calls 0 $failureTrace
    Write-Host "PASS: Agent Sandbox Kill Switch failure used the Error InfoBar detail, retained its card, and dispatched no Destroy; $failureTrace"
}

function Assert-AgentSandboxMcpEnableJourney {
    $enableTrace = "$startupTrace,agent:mcp:enable"
    $disabledTrace = "$enableTrace,agent:mcp:disable"
    $expectedEndpointText = (@'
{
  "command": "PodWin.McpServer.exe",
  "args": [
    "--pipe",
    "podwin-nativesmoke-synthetic-pipe",
    "--app-executable",
    "NativeSmoke:\\Synthetic\\PodWin.exe"
  ]
}
'@).Replace("`r`n", "`n")
    $expectedEndpointName = Get-ResourceValue `
        'AgentSandboxesClientConfiguration.AutomationProperties.Name'
    $expectedOff = Get-ResourceValue 'AgentSandboxesMcpBadgeOff'
    $expectedOn = Get-ResourceValue 'AgentSandboxesMcpBadgeOn'
    $scope = Get-ResourceValue 'AgentSandboxValueThisLaunch'
    $notAuthorized = Get-ResourceValue 'AgentSandboxesListenerNotAuthorized'

    $selectDisabledPage = {
        param([string] $Theme)
        $currentTitle = Wait-ForUi { By-Id 'PageTitle' } "title before selecting $Theme Agent MCP"
        if ($currentTitle.Current.ItemStatus -notlike "*;Theme=$Theme;*") {
            Set-DialogAppearance $Theme
        }
        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } "Agent Sandboxes navigation ($Theme)").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $enable = Wait-ForUi {
            $element = By-Id 'AgentMcpEnable'
            if ($element -and $element.Current.IsEnabled -and -not $element.Current.IsOffscreen) { $element }
        } "$Theme Agent MCP enable action"
        $badge = Wait-ForUi { By-Id 'AgentMcpBadge' } "$Theme Agent MCP disabled badge"
        if ($badge.Current.Name -cne $expectedOff) {
            [Console]::Error.WriteLine(
                "AgentSandboxMcpStateFailed; Theme=$Theme; Expected=$expectedOff; State=Other")
            throw 'The per-launch MCP listener did not start Disabled.'
        }
        $endpoint = By-Id 'AgentMcpEndpoint'
        if ($endpoint -and -not $endpoint.Current.IsOffscreen) {
            [Console]::Error.WriteLine(
                "AgentSandboxMcpStateFailed; Theme=$Theme; EndpointVisible=True")
            throw 'The Disabled listener exposed client configuration.'
        }
        $enable
    }

    $enable = & $selectDisabledPage 'Light'
    Assert-Calls 0 $startupTrace
    Open-SessionFlyout
    Invoke-Button 'AgentMcpEnable'
    $null = Wait-ForUi {
        Visible-Name (Get-ResourceValue 'AgentSandboxesEnableDialogTitle')
    } 'Light Agent MCP enable consent'
    $pendingEnable = By-Id 'AgentMcpEnable'
    $pendingDisable = By-Id 'AgentMcpDisable'
    $pendingBadge = By-Id 'AgentMcpBadge'
    $textCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $pendingLabel = if ($pendingEnable) {
        $pendingEnable.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $textCondition)
    } else { $null }
    if (-not $pendingEnable -or $pendingEnable.Current.IsEnabled -or
        -not $pendingLabel -or
        $pendingLabel.Current.Name -cne (Get-ResourceValue 'AgentSandboxesEnabling') -or
        $pendingDisable -or -not $pendingBadge -or $pendingBadge.Current.Name -cne $expectedOff) {
        [Console]::Error.WriteLine(
            "AgentSandboxMcpConsentFailed; Step=Pending; EnablePresent=$([bool]$pendingEnable); DisablePresent=$([bool]$pendingDisable); BadgeState=$(if ($pendingBadge) { $pendingBadge.Current.Name } else { 'missing' })")
        throw 'Opening enable consent did not keep Enable visible as disabled Enabling while MCP stayed off.'
    }
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Light Agent MCP enable consent'
    Assert-ConsentTone 'Agent MCP enable consent'
    Assert-ConsentLayout 'Agent MCP enable consent' $scope
    Assert-DialogGeometry 'Agent MCP enable consent' 'Light' `
        -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'CloseButton'
    $declined = Wait-ForUiOptional {
        $element = By-Id 'AgentSandboxesLastAction'
        if ($element -and $element.Current.Name -ceq $notAuthorized) { $element }
    } 5000
    $enable = By-Id 'AgentMcpEnable'
    if (-not $declined -or -not $enable -or -not $enable.Current.IsEnabled) {
        [Console]::Error.WriteLine(
            "AgentSandboxMcpConsentFailed; Step=Declined; StatusPresent=$([bool]$declined); EnablePresent=$([bool]$enable)")
        throw 'Declining listener enablement did not leave the page Disabled and actionable.'
    }
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Agent Sandboxes MCP enable declined in Light without dispatch and stayed Disabled; $startupTrace"

    $null = & $selectDisabledPage 'Dark'
    Open-SessionFlyout
    Invoke-Button 'AgentMcpEnable'
    $null = Wait-ForUi {
        Visible-Name (Get-ResourceValue 'AgentSandboxesEnableDialogTitle')
    } 'Dark Agent MCP enable consent'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Dark Agent MCP enable consent'
    Assert-ConsentTone 'Agent MCP enable consent'
    Assert-ConsentLayout 'Agent MCP enable consent' $scope
    Assert-DialogGeometry 'Agent MCP enable consent' 'Dark' `
        -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Invoke-Button 'PrimaryButton'
    $endpoint = Wait-ForUiOptional { By-Id 'AgentMcpEndpoint' } 5000
    $endpointInViewport = $false
    if ($endpoint) {
        try {
            $endpoint = Wait-InViewport { By-Id 'AgentMcpEndpoint' } `
                'serving Agent MCP client configuration'
            $endpointInViewport = $true
        }
        catch {
            # The viewport failure already reports geometry; retain the element for the sanitized match diagnostic.
            $endpoint = By-Id 'AgentMcpEndpoint'
        }
    }
    $endpointNameMatches = $endpoint -and $endpoint.Current.Name -ceq $expectedEndpointName
    $endpointText = if ($endpoint) { ConvertTo-LfText (Read-ElementText $endpoint) } else { $null }
    $endpointTextMatches = $endpoint -and
        $endpointText -ceq $expectedEndpointText
    $badge = Wait-ForUiOptional {
        $element = By-Id 'AgentMcpBadge'
        if ($element -and $element.Current.Name -ceq $expectedOn) { $element }
    } 5000
    if (-not $endpointInViewport -or -not $endpointNameMatches -or
        -not $endpointTextMatches -or -not $badge) {
        $nameShape = if (-not $endpoint) {
            'Missing'
        }
        elseif ($endpointNameMatches) {
            'Expected'
        }
        else {
            "Other:$($endpoint.Current.Name.Length)"
        }
        $textShape = if (-not $endpoint) {
            'Missing'
        }
        elseif ($endpointTextMatches) {
            'Expected'
        }
        else {
            "Other:$($endpointText.Length)"
        }
        [Console]::Error.WriteLine(
            "AgentSandboxMcpStateFailed; Step=Confirmed; EndpointPresent=$([bool]$endpoint); " +
            "EndpointInViewport=$endpointInViewport; " +
            "NameShape=$nameShape; TextShape=$textShape; " +
            "IsOffscreen=$(if ($endpoint) { $endpoint.Current.IsOffscreen } else { $true }); BadgePresent=$([bool]$badge)")
        throw 'Confirming listener enablement did not expose the exact synthetic serving state.'
    }
    Assert-VisibleBounds $endpoint $window.Current.BoundingRectangle 'synthetic MCP client configuration'
    $disable = Wait-ForUi { $element = By-Id 'AgentMcpDisable'; if ($element -and $element.Current.IsEnabled) { $element } } `
        'enabled Agent MCP Disable action'
    Assert-Calls 0 $enableTrace
    Write-Host "PASS: Agent Sandboxes MCP enable confirmed in Dark for this launch, exposed the synthetic client configuration, and dispatched exactly agent:mcp:enable; $enableTrace"

    Invoke-Button 'AgentMcpDisable'
    $null = & $selectDisabledPage 'Dark'
    Assert-Calls 0 $disabledTrace
    Write-Host "PASS: Agent Sandboxes MCP listener disabled again with exact per-launch dispatch and no persisted live authority; $disabledTrace"
}

function Get-ContainerLogTimerStatus([string] $Id) {
    try {
        $element = By-Id $Id
        if (-not $element) { return $null }
        $status = [string] $element.Current.ItemStatus
    }
    catch { return $null }
    $match = [regex]::Match(
        $status,
        '^LogTimerTicks=(?<Ticks>[0-9]+);LogTimerRunning=(?<Running>True|False)$',
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $match.Success) { return $null }
    $ticks = 0L
    if (-not [long]::TryParse(
            $match.Groups['Ticks'].Value,
            [Globalization.NumberStyles]::None,
            [Globalization.CultureInfo]::InvariantCulture,
            [ref] $ticks)) { return $null }
    [pscustomobject]@{
        Ticks = $ticks
        Running = [string]::Equals($match.Groups['Running'].Value, 'True', [StringComparison]::Ordinal)
    }
}

function Throw-LogTimerFailure(
    [string] $Step,
    [string] $Reason,
    [long] $ExpectedTicks = -1,
    [long] $ActualTicks = -1,
    [string] $ExpectedRunning = 'Unavailable',
    [string] $ActualRunning = 'Unavailable'
) {
    [Console]::Error.WriteLine(
        "LogTimerFailed; Step=$Step; Reason=$Reason; ExpectedTicks=$ExpectedTicks; " +
        "ActualTicks=$ActualTicks; ExpectedRunning=$ExpectedRunning; ActualRunning=$ActualRunning")
    throw "Container log timer assertion failed at $Step."
}

function Wait-ContainerLogTimerStatus([string] $Id, [string] $Step) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        $status = Get-ContainerLogTimerStatus $Id
        if ($status) { return $status }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Throw-LogTimerFailure $Step 'MissingOrMalformedStatus'
}

function Wait-ContainerLogStoppedStatus([string] $Step) {
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    do {
        try {
            $status = By-Name 'Log stream status'
            if ($status -and -not $status.Current.IsOffscreen -and
                (Read-ElementText $status).Trim() -ceq 'Log following stopped') { return $status }
        }
        catch { }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    Throw-LogTimerFailure $Step 'StoppedStateMissing'
}

function Assert-ContainerActions {
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake container-actions session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    Assert-SessionStatusName 'Connected · UI smoke'
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } `
        'connection confirmation to finish closing'
    Start-Sleep -Milliseconds 250

    foreach ($action in 'Stop', 'Delete') {
        Invoke-Button 'ContainerActions_' -Prefix
        $actionId = "Container${action}Action_"
        $actionButton = Wait-ForUi { By-IdPrefix $actionId } "enabled container $action action"
        if (-not $actionButton.Current.IsEnabled) {
            throw "Container $action action was disabled: $($actionButton.Current.HelpText)"
        }
        Invoke-Button $actionId -Prefix
        $confirmationField = Wait-ForUi { By-Id 'ConsentFieldValue0' } `
            "specific synthetic container $action confirmation"
        Start-Sleep -Milliseconds 250
        Assert-FocusedId 'CloseButton' "Cancel is the default container $action action"
        if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-web' -or
            (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'aaaaaaaaaaaa' -or
            (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke') {
            throw "The container $action confirmation did not name the exact target and session."
        }
        if ($action -eq 'Delete') {
            if ((Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'Yes') {
                throw 'The container Delete confirmation did not report the running state.'
            }
            foreach ($optionId in 'ContainerDeleteForce', 'ContainerDeleteVolumes') {
                $option = Wait-ForUi { By-Id $optionId } "$optionId option"
                if ($option.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).
                        Current.ToggleState -ne [System.Windows.Automation.ToggleState]::Off) {
                    throw "$optionId was not off by default."
                }
            }
            Save-HoverTooltipScreenshot 'container-delete-confirm-dark' `
                $confirmationField.Current.BoundingRectangle
        }
        Invoke-Button 'CloseButton'
        $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } `
            "container $action confirmation to close after Cancel"
        Assert-Calls 2 $trace
    }
    Write-Host "PASS: Stop and Delete dialogs canceled with zero container mutations; $trace"
}

function Test-TextFitDecision(
   [double] $ElementLeft = 0,
   [double] $ElementTop = 0,
   [double] $ElementRight = 0,
   [double] $ElementBottom = 0,
   [double] $RawLeft = 0,
   [double] $RawTop = 0,
   [double] $RawRight = 0,
   [double] $RawBottom = 0,
   [double] $TrimmedLeft = 0,
   [double] $TrimmedTop = 0,
   [double] $TrimmedRight = 0,
   [double] $TrimmedBottom = 0,
   [int] $TrailingWhitespaceCount = 0,
   [int] $ActualMovedCount = -1,
   [double] $TolerancePx = 8
) {
   $numericValues = @(
       $ElementLeft, $ElementTop, $ElementRight, $ElementBottom,
       $RawLeft, $RawTop, $RawRight, $RawBottom,
       $TrimmedLeft, $TrimmedTop, $TrimmedRight, $TrimmedBottom,
       $TolerancePx)
   foreach ($numericValue in $numericValues) {
       if ([double]::IsNaN([double] $numericValue) -or
           [double]::IsInfinity([double] $numericValue)) {
           return $false
       }
   }
   if ($ActualMovedCount -eq -1) {
       $ActualMovedCount = $TrailingWhitespaceCount
   }
   if ($TolerancePx -le 0 -or $TrailingWhitespaceCount -lt 0 -or $ActualMovedCount -lt 0 -or
       $ElementRight -le $ElementLeft -or $ElementBottom -le $ElementTop -or
       $RawRight -le $RawLeft -or $RawBottom -le $RawTop -or
       $TrimmedRight -le $TrimmedLeft -or $TrimmedBottom -le $TrimmedTop) {
       return $false
   }

   $trimmedPairingEpsilonPx = 1
   $trimmedOutsideOwnLine = ($TrimmedLeft -lt $RawLeft - $trimmedPairingEpsilonPx -or
       $TrimmedRight -gt $RawRight + $trimmedPairingEpsilonPx -or
       $TrimmedTop -lt $RawTop - $trimmedPairingEpsilonPx -or
       $TrimmedBottom -gt $RawBottom + $trimmedPairingEpsilonPx)
   if ($trimmedOutsideOwnLine) {
       return $false
   }

   $movedCountMatches = ($TrailingWhitespaceCount -eq 0 -and $ActualMovedCount -eq 0) -or
       ($TrailingWhitespaceCount -gt 0 -and $ActualMovedCount -eq $TrailingWhitespaceCount)
   if ($TrailingWhitespaceCount -gt 0 -and $movedCountMatches) {
       $trimmedOverflow = ($TrimmedLeft -lt $ElementLeft - $TolerancePx -or
           $TrimmedRight -gt $ElementRight + $TolerancePx -or
           $TrimmedTop -lt $ElementTop - $TolerancePx -or
           $TrimmedBottom -gt $ElementBottom + $TolerancePx)
       if ($trimmedOverflow) {
           return $false
       }
       return $true
   }

   $rawOverflow = ($RawLeft -lt $ElementLeft - $TolerancePx -or
       $RawRight -gt $ElementRight + $TolerancePx -or
       $RawTop -lt $ElementTop - $TolerancePx -or
       $RawBottom -gt $ElementBottom + $TolerancePx)
   return -not $rawOverflow
}

function Test-TextLineFitDecision(
   [double] $ElementLeft,
   [double] $ElementTop,
   [double] $ElementRight,
   [double] $ElementBottom,
   [double] $RawLeft,
   [double] $RawTop,
   [double] $RawRight,
   [double] $RawBottom,
   [double] $TrimmedLeft,
   [double] $TrimmedTop,
   [double] $TrimmedRight,
   [double] $TrimmedBottom,
   [string] $LineText,
   [string] $TrimmedLineText,
   [int] $ActualMovedCount,
   [double] $TolerancePx = 8
) {
   if ($null -eq $LineText) {
       return $false
   }
   $trimmedText = $LineText.TrimEnd()
   $trailingWhitespaceCount = [Math]::Max(0, $LineText.Length - $trimmedText.Length)
   if ($trailingWhitespaceCount -gt 0) {
       if ($ActualMovedCount -ne $trailingWhitespaceCount -or
           $null -eq $TrimmedLineText -or
           $TrimmedLineText -cne $trimmedText) {
           return $false
       }
   } elseif ($ActualMovedCount -ne 0 -or $TrimmedLineText -cne $LineText) {
       return $false
   }
   return Test-TextFitDecision `
       $ElementLeft $ElementTop $ElementRight $ElementBottom `
       $RawLeft $RawTop $RawRight $RawBottom `
       $TrimmedLeft $TrimmedTop $TrimmedRight $TrimmedBottom `
       $trailingWhitespaceCount $ActualMovedCount $TolerancePx
}

function Assert-TextElementFits($Element, [string] $Label) {
    $textFitDiagnosticLabel = 'TextLayoutHarness'
    $pattern = $null
    if ($null -eq $Element -or
        -not $Element.TryGetCurrentPattern(
            [System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern) -or
        $null -eq $pattern -or
        $null -eq $pattern.DocumentRange) {
        throw "Text layout element does not expose TextPattern."
    }
    $bounds = $null
    try { $bounds = $Element.Current.BoundingRectangle } catch { $bounds = $null }
    if ($null -eq $bounds -or $bounds.IsEmpty -or
        [double]::IsNaN([double] $bounds.Left) -or
        [double]::IsInfinity([double] $bounds.Left) -or
        [double]::IsNaN([double] $bounds.Top) -or
        [double]::IsInfinity([double] $bounds.Top) -or
        [double]::IsNaN([double] $bounds.Right) -or
        [double]::IsInfinity([double] $bounds.Right) -or
        [double]::IsNaN([double] $bounds.Bottom) -or
        [double]::IsInfinity([double] $bounds.Bottom) -or
        [double] $bounds.Right -le [double] $bounds.Left -or
        [double] $bounds.Bottom -le [double] $bounds.Top -or
        $Element.Current.IsOffscreen) {
        throw "Text layout element rendered no finite visible bounds."
    }
    $documentRange = $pattern.DocumentRange
    $documentText = $null
    try { $documentText = [string] $documentRange.GetText(-1) } catch { $documentText = $null }
    if ($null -eq $documentText) {
        throw "Text layout range text evidence is missing."
    }
    $rectangles = @()
    try { $rectangles = @($documentRange.GetBoundingRectangles()) } catch { $rectangles = @() }
    if ($documentText.Length -gt 0 -and $rectangles.Count -eq 0) {
        throw "Text layout element rendered no visible text lines."
    }
    if ($rectangles.Count -eq 0) {
        throw "Text layout line evidence is missing."
    }
    $invalidRectangleIndex = 0
    foreach ($rectangle in $rectangles) {
        if ($null -eq $rectangle -or $rectangle.IsEmpty -or
            [double]::IsNaN([double] $rectangle.Left) -or
            [double]::IsInfinity([double] $rectangle.Left) -or
            [double]::IsNaN([double] $rectangle.Top) -or
            [double]::IsInfinity([double] $rectangle.Top) -or
            [double]::IsNaN([double] $rectangle.Right) -or
            [double]::IsInfinity([double] $rectangle.Right) -or
            [double]::IsNaN([double] $rectangle.Bottom) -or
            [double]::IsInfinity([double] $rectangle.Bottom) -or
            [double] $rectangle.Right -le [double] $rectangle.Left -or
            [double] $rectangle.Bottom -le [double] $rectangle.Top) {
            try {
                $formatTextFitDouble = {
                    param($Value)
                    if ($null -eq $Value) { return 'null' }
                    try {
                        $numeric = [double] $Value
                        if ([double]::IsNaN($numeric)) { return 'NaN' }
                        if ([double]::IsPositiveInfinity($numeric)) { return 'Infinity' }
                        if ([double]::IsNegativeInfinity($numeric)) { return '-Infinity' }
                        return $numeric.ToString('F3', [Globalization.CultureInfo]::InvariantCulture)
                    } catch {
                        return 'NaN'
                    }
                }
                $rectangleParts = @()
                for ($reportedIndex = 0; $reportedIndex -lt $rectangles.Count; $reportedIndex++) {
                    $reportedRectangle = $rectangles[$reportedIndex]
                    if ($null -eq $reportedRectangle) {
                        $rectangleParts += [string]::Format(
                            [Globalization.CultureInfo]::InvariantCulture,
                            '{0}:null',
                            $reportedIndex)
                        continue
                    }
                    $left = 'NaN'
                    $top = 'NaN'
                    $right = 'NaN'
                    $bottom = 'NaN'
                    try { $left = & $formatTextFitDouble $reportedRectangle.Left } catch {}
                    try { $top = & $formatTextFitDouble $reportedRectangle.Top } catch {}
                    try { $right = & $formatTextFitDouble $reportedRectangle.Right } catch {}
                    try { $bottom = & $formatTextFitDouble $reportedRectangle.Bottom } catch {}
                    $rectangleParts += [string]::Format(
                        [Globalization.CultureInfo]::InvariantCulture,
                        '{0}:{1},{2},{3},{4}',
                        $reportedIndex,
                        $left,
                        $top,
                        $right,
                        $bottom)
                }
                [Console]::Error.WriteLine([string]::Format(
                    [Globalization.CultureInfo]::InvariantCulture,
                    'TextFitInvalidBounds; Label=<{0}>; ElementL={1}; ElementT={2}; ElementR={3}; ElementB={4}; RectIndex={5}; RectCount={6}; Rects=[{7}]',
                    $Label,
                    (& $formatTextFitDouble $bounds.Left),
                    (& $formatTextFitDouble $bounds.Top),
                    (& $formatTextFitDouble $bounds.Right),
                    (& $formatTextFitDouble $bounds.Bottom),
                    $invalidRectangleIndex,
                    $rectangles.Count,
                    ($rectangleParts -join '|')))
            } catch {}
            throw "Text layout range rendered invalid bounds."
        }
        $invalidRectangleIndex++
    }
    $documentClone = $null
    try { $documentClone = $documentRange.Clone() } catch { $documentClone = $null }
    if ($null -eq $documentClone) {
        throw "Text layout range clone evidence is missing."
    }
    try {
        $documentClone.MoveEndpointByRange(
            [System.Windows.Automation.Text.TextPatternRangeEndpoint]::Start,
            $documentRange,
            [System.Windows.Automation.Text.TextPatternRangeEndpoint]::Start)
        $documentClone.MoveEndpointByRange(
            [System.Windows.Automation.Text.TextPatternRangeEndpoint]::End,
            $documentRange,
            [System.Windows.Automation.Text.TextPatternRangeEndpoint]::Start)
    } catch {
        throw "Text layout range could not be normalized to document start."
    }

    $trimmedRectangles = @()
    $trailingWhitespaceCount = 0
    $actualMovedCount = 0
    $cursor = $documentClone
    for ($i = 0; $i -lt $rectangles.Count; $i++) {
        $lineRange = $cursor.Clone()
        if ($null -eq $lineRange) {
            throw "Text layout line range clone evidence is missing."
        }
        try {
            $lineRange.ExpandToEnclosingUnit(
                [System.Windows.Automation.Text.TextUnit]::Line)
        } catch {
            throw "Text layout line range could not be expanded."
        }
        $lineText = $null
        try { $lineText = [string] $lineRange.GetText(-1) } catch { $lineText = $null }
        if ($null -eq $lineText -or $lineText.Length -eq 0) {
            throw "Text layout line text evidence is missing."
        }
        $rawLineRectangles = @()
        try { $rawLineRectangles = @($lineRange.GetBoundingRectangles()) } catch { $rawLineRectangles = @() }
        if ($rawLineRectangles.Count -ne 1) {
            throw "Text layout line returned no unique matching raw rectangle."
        }
        $rectangle = $rawLineRectangles[0]
        if ($null -eq $rectangle -or $rectangle.IsEmpty -or
            [double]::IsNaN([double] $rectangle.Left) -or
            [double]::IsInfinity([double] $rectangle.Left) -or
            [double]::IsNaN([double] $rectangle.Top) -or
            [double]::IsInfinity([double] $rectangle.Top) -or
            [double]::IsNaN([double] $rectangle.Right) -or
            [double]::IsInfinity([double] $rectangle.Right) -or
            [double]::IsNaN([double] $rectangle.Bottom) -or
            [double]::IsInfinity([double] $rectangle.Bottom) -or
            [double] $rectangle.Right -le [double] $rectangle.Left -or
            [double] $rectangle.Bottom -le [double] $rectangle.Top) {
            throw "Text layout line rendered invalid bounds."
        }
        $documentRectangle = $rectangles[$i]
        if ([double] $rectangle.Left -ne [double] $documentRectangle.Left -or
            [double] $rectangle.Top -ne [double] $documentRectangle.Top -or
            [double] $rectangle.Right -ne [double] $documentRectangle.Right -or
            [double] $rectangle.Bottom -ne [double] $documentRectangle.Bottom) {
            throw "Text layout line rectangle does not match line index evidence."
        }
        $trimmedText = $lineText.TrimEnd()
        $trailingWhitespaceCount = [Math]::Max(0, $lineText.Length - $trimmedText.Length)
        $trimmedRange = $lineRange.Clone()
        if ($null -eq $trimmedRange) {
            throw "Text layout trimmed range clone evidence is missing."
        }
        $actualMovedCount = 0
        if ($trailingWhitespaceCount -gt 0) {
            $moveResult = $null
            try {
                $moveResult = $trimmedRange.MoveEndpointByUnit(
                    [System.Windows.Automation.Text.TextPatternRangeEndpoint]::End,
                    [System.Windows.Automation.Text.TextUnit]::Character,
                    -$trailingWhitespaceCount)
            } catch {
                throw "Text layout trailing whitespace move failed."
            }
            $actualMovedCount = [Math]::Abs([int] $moveResult)
            if ($actualMovedCount -ne $trailingWhitespaceCount) {
                throw "Text layout trailing whitespace move returned fewer units than expected."
            }
        }
        $lineTrimmedRectangles = @()
        try { $lineTrimmedRectangles = @($trimmedRange.GetBoundingRectangles()) } catch { $lineTrimmedRectangles = @() }
        if ($lineTrimmedRectangles.Count -ne 1) {
            throw "Text layout trimmed range returned no unique matching line rectangle."
        }
        $trimmedRectangle = $lineTrimmedRectangles[0]
        if ($null -eq $trimmedRectangle -or $trimmedRectangle.IsEmpty -or
            [double]::IsNaN([double] $trimmedRectangle.Left) -or
            [double]::IsInfinity([double] $trimmedRectangle.Left) -or
            [double]::IsNaN([double] $trimmedRectangle.Top) -or
            [double]::IsInfinity([double] $trimmedRectangle.Top) -or
            [double]::IsNaN([double] $trimmedRectangle.Right) -or
            [double]::IsInfinity([double] $trimmedRectangle.Right) -or
            [double]::IsNaN([double] $trimmedRectangle.Bottom) -or
            [double]::IsInfinity([double] $trimmedRectangle.Bottom) -or
            [double] $trimmedRectangle.Right -le [double] $trimmedRectangle.Left -or
            [double] $trimmedRectangle.Bottom -le [double] $trimmedRectangle.Top) {
            throw "Text layout trimmed range rendered invalid bounds."
        }
        $trimmedRectangles += $trimmedRectangle
        $trimmedLineText = $null
        try { $trimmedLineText = [string] $trimmedRange.GetText(-1) } catch { $trimmedLineText = $null }
        if ($null -eq $trimmedLineText -or $trimmedLineText -cne $trimmedText) {
            throw "Text layout trailing whitespace trim changed genuine text."
        }

        $fits = Test-TextLineFitDecision `
            $bounds.Left $bounds.Top $bounds.Right $bounds.Bottom `
            $rectangle.Left $rectangle.Top $rectangle.Right $rectangle.Bottom `
            $trimmedRectangle.Left $trimmedRectangle.Top `
            $trimmedRectangle.Right $trimmedRectangle.Bottom `
            $lineText $trimmedLineText $actualMovedCount 8
        Write-Host (("MEASURED: ElementLeft={0:0.000000};ElementTop={1:0.000000};ElementRight={2:0.000000};ElementBottom={3:0.000000};RawLeft={4:0.000000};RawTop={5:0.000000};RawRight={6:0.000000};RawBottom={7:0.000000};TrimmedLeft={8:0.000000};TrimmedTop={9:0.000000};TrimmedRight={10:0.000000};TrimmedBottom={11:0.000000};TrailingWhitespaceCount={12};ActualMovedCount={13}" -f
            [double] $bounds.Left, [double] $bounds.Top, [double] $bounds.Right, [double] $bounds.Bottom,
            [double] $rectangle.Left, [double] $rectangle.Top, [double] $rectangle.Right, [double] $rectangle.Bottom,
            [double] $trimmedRectangle.Left, [double] $trimmedRectangle.Top,
            [double] $trimmedRectangle.Right, [double] $trimmedRectangle.Bottom,
            $trailingWhitespaceCount, $actualMovedCount))
        if (-not $fits) {
            [Console]::Error.WriteLine((("TextFitFailed; ElementLeft={0:0.000000};ElementTop={1:0.000000};ElementRight={2:0.000000};ElementBottom={3:0.000000};RawLeft={4:0.000000};RawTop={5:0.000000};RawRight={6:0.000000};RawBottom={7:0.000000};TrimmedLeft={8:0.000000};TrimmedTop={9:0.000000};TrimmedRight={10:0.000000};TrimmedBottom={11:0.000000};TrailingWhitespaceCount={12};ActualMovedCount={13}" -f
                [double] $bounds.Left, [double] $bounds.Top, [double] $bounds.Right, [double] $bounds.Bottom,
                [double] $rectangle.Left, [double] $rectangle.Top, [double] $rectangle.Right, [double] $rectangle.Bottom,
                [double] $trimmedRectangle.Left, [double] $trimmedRectangle.Top,
                [double] $trimmedRectangle.Right, [double] $trimmedRectangle.Bottom,
                $trailingWhitespaceCount, $actualMovedCount)))
            throw "Text layout range exceeds the element bounds."
        }
        $cursor = $lineRange.Clone()
        if ($null -eq $cursor) {
            throw "Text layout visual line cursor clone evidence is missing."
        }
        $lineMoveCount = 0
        try {
            $lineMoveCount = [int] $cursor.Move(
                [System.Windows.Automation.Text.TextUnit]::Line, 1)
        } catch {
            throw "Text layout visual line move failed."
        }
        if ($i -lt $rectangles.Count - 1) {
            if ($lineMoveCount -ne 1) {
                throw "Text layout visual line move returned fewer units than expected."
            }
        } elseif ($lineMoveCount -ne 0) {
            throw "Text layout line and rectangle evidence mismatch."
        }
    }
    if ($trimmedRectangles.Count -ne $rectangles.Count) {
        throw "Text layout trimmed rectangle count does not match raw rectangle count."
    }
    Write-Host (("PASS: TextRange; Label={0}; Element={1}; RawRanges={2}; TrimmedRanges={3}; TrailingWhitespaceCount={4}; ActualMovedCount={5}" -f
        $textFitDiagnosticLabel, $bounds, $rectangles.Count, $trimmedRectangles.Count,
        $trailingWhitespaceCount, $actualMovedCount))
}

function Assert-NativeSmokeTextLayoutProbe(
    [string] $Status,
    [double] $UiWidthPixels,
    [int] $LineCount,
    [string] $Label,
    [string] $AutomationId = '',
    [string] $ElementName = '') {
    if (-not $Status.StartsWith(
        'NativeSmokeTextLayout;', [StringComparison]::Ordinal)) {
        throw "$Label did not publish the NativeSmoke text layout probe."
    }
    $values = @{}
    foreach ($field in $Status.Split(';') | Select-Object -Skip 1) {
        $pair = $field.Split('=', 2)
        if ($pair.Count -eq 2) { $values[$pair[0]] = $pair[1] }
    }
    foreach ($fieldName in 'NaturalWidth', 'RenderedWidth', 'IsTextTrimmed',
        'RasterizationScale') {
        if (-not $values.ContainsKey($fieldName)) {
            throw "$Label NativeSmoke text layout probe is missing $fieldName."
        }
    }
    $naturalWidth = [double]::Parse(
        $values['NaturalWidth'], [Globalization.CultureInfo]::InvariantCulture)
    $renderedWidth = [double]::Parse(
        $values['RenderedWidth'], [Globalization.CultureInfo]::InvariantCulture)
    $scale = [double]::Parse(
        $values['RasterizationScale'], [Globalization.CultureInfo]::InvariantCulture)
    if ($scale -le 0 -or $naturalWidth -le 0 -or $renderedWidth -le 0) {
        throw "$Label NativeSmoke text layout probe reported invalid dimensions."
    }
    $uiaWidthDip = $UiWidthPixels / $scale
    $delta = [Math]::Abs($uiaWidthDip - $renderedWidth)
    $tolerance = 2.0
    if ([Math]::Abs($uiaWidthDip - $renderedWidth) -gt 2) {
        [Console]::Error.WriteLine(
                [string]::Format(
                    [Globalization.CultureInfo]::InvariantCulture,
                    ("TextLayoutWidthFailed; " +
                     "UIAWidthPixels={0:F3}; UIAScale={1:F3}; UIAWidthDip={2:F3}; " +
                     "NaturalWidthDip={3:F3}; RenderedWidthDip={4:F3}; DeltaDip={5:F3}; " +
                     "ToleranceDip={6:F3}; UIASource=BoundingRectangle.Width; RenderedSource=NativeSmoke.ItemStatus"),
                    $UiWidthPixels, $scale, $uiaWidthDip, $naturalWidth, $renderedWidth,
                    $delta, $tolerance))
        throw "$Label UIA width $uiaWidthDip DIP does not match rendered width $renderedWidth DIP."
    }
    if ($values['IsTextTrimmed'] -ceq 'True') {
        throw "$Label reports trimmed text in the NativeSmoke layout probe."
    }
    if ($LineCount -le 1 -and $naturalWidth -gt ($renderedWidth + 1)) {
        [Console]::Error.WriteLine(
            "NativeSmokeTextClipped; Label=$Label; NaturalWidth=$naturalWidth; RenderedWidth=$renderedWidth; Lines=$LineCount")
        throw "$Label natural width $naturalWidth DIP exceeds rendered width $renderedWidth DIP on one line."
    }
    Write-Host ("MEASURED: {0} natural={1:F1} DIP rendered={2:F1} DIP UIA={3:F1} DIP lines={4} trimmed={5}." -f
        $Label, $naturalWidth, $renderedWidth, $uiaWidthDip, $LineCount,
        $values['IsTextTrimmed'])
}

function Assert-NativeSmokeTextElementFits($Element, [string] $Label) {
    $pattern = $Element.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern)
    $lineCount = @($pattern.DocumentRange.GetBoundingRectangles() |
        Where-Object { -not $_.IsEmpty }).Count
    if ($lineCount -eq 0) { $lineCount = 1 }
    Assert-NativeSmokeTextLayoutProbe `
        ([string] $Element.Current.ItemStatus) `
        $Element.Current.BoundingRectangle.Width `
        $lineCount `
        $Label `
        ([string] $Element.Current.AutomationId) `
        ([string] $Element.Current.Name)
}

function Assert-ContainerOverviewAlignment {
    $runtimeCard = Wait-InViewport { By-Id 'ContainerDetailsRuntimeImageCard' } 'Runtime and image overview card'
    $networkCard = Wait-InViewport { By-Id 'ContainerDetailsNetworkingMountsCard' } 'Networking and mounts overview card'
    $rows = [ordered]@{
        RuntimeName = @('ContainerDetailsRuntimeImageLabel_Name', 'ContainerDetailsRuntimeImageValue_Name')
        RuntimeId = @('ContainerDetailsRuntimeImageLabel_Id', 'ContainerDetailsRuntimeImageValue_Id')
        RuntimeImage = @('ContainerDetailsRuntimeImageLabel_Image', 'ContainerDetailsRuntimeImageValue_Image')
        RuntimeCreated = @('ContainerDetailsRuntimeImageLabel_Created', 'ContainerDetailsRuntimeImageValue_Created')
        NetworkingPorts = @('ContainerDetailsNetworkingMountsLabel_Ports', 'ContainerDetailsNetworkingMountsValue_Ports')
    }
    $labelLefts = [System.Collections.Generic.List[double]]::new()
    $valueLefts = [System.Collections.Generic.List[double]]::new()
    foreach ($row in $rows.Keys) {
        $card = if ($row -like 'Runtime*') { $runtimeCard } else { $networkCard }
        $label = Resolve-OverviewElement { By-Id $rows[$row][0] } $card "$row Overview label"
        $label = Wait-InViewport { By-Id $rows[$row][0] } "$row Overview label"
        $value = Resolve-OverviewElement { By-Id $rows[$row][1] } $card "$row Overview value"
        $value = Wait-InViewport { By-Id $rows[$row][1] } "$row Overview value"
        Assert-TextElementFits $label "$row label"
        Assert-TextElementFits $value "$row value"
        if ($RightToLeft) {
            $labelLefts.Add($label.Current.BoundingRectangle.Right)
            $valueLefts.Add($value.Current.BoundingRectangle.Right)
        } else {
            $labelLefts.Add($label.Current.BoundingRectangle.Left)
            $valueLefts.Add($value.Current.BoundingRectangle.Left)
        }
    }
    $labelSpread = $labelLefts | Measure-Object -Maximum -Minimum
    $valueSpread = $valueLefts | Measure-Object -Maximum -Minimum
    if ($labelSpread.Maximum - $labelSpread.Minimum -gt 1 -or
        $valueSpread.Maximum - $valueSpread.Minimum -gt 1) {
        [Console]::Error.WriteLine(
            "PropertyGridAlignmentFailed; Edges=$($labelLefts -join ','); Values=$($valueLefts -join ','); Direction=$(if ($RightToLeft) { 'RightToLeft' } else { 'LeftToRight' })")
        throw 'Container Overview property labels or values are not column-aligned across cards.'
    }
    Write-Host ("PASS: Container Overview labels x={0:F1} and values x={1:F1} align across Runtime and Networking cards." -f
        ($labelLefts | Select-Object -First 1), ($valueLefts | Select-Object -First 1))
}

function Assert-PseudoLocaleContainerDetails {
    (Wait-ForUi { By-Id 'NavigateContainers' } 'pseudo Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'pseudo fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    Invoke-Button 'ContainerDetails_' -Prefix
    $trace += ',gate:Inspect,info,inspect'
    Assert-Calls 2 $trace
    $overviewHeadings = [ordered]@{
        ContainerDetailsRuntimeImageCard = 'ContainerDetailsRuntimeImageHeading.Text'
        ContainerDetailsNetworkingMountsCard = 'ContainerDetailsNetworkingMountsHeading.Text'
    }
    foreach ($cardId in $overviewHeadings.Keys) {
        $card = Wait-InViewport { By-Id $cardId } "pseudo $cardId"
        $expected = Get-PseudoText (Get-ResourceValue $overviewHeadings[$cardId])
        $heading = Find-DescendantByExactName $card $expected
        if (-not $heading) {
            throw "$cardId did not render the pseudo-localized heading '$expected'."
        }
        Assert-TextElementFits $heading "pseudo $cardId heading"
        Assert-VisibleBounds $card $window.Current.BoundingRectangle "pseudo $cardId"
    }
    Assert-ContainerOverviewAlignment
    Save-DetailsScreenshot 'pseudo-details-overview'

    Select-DialogTab 'ContainerDetailsInspectTab'
    $inspectCards = [ordered]@{
        ContainerDetailsEnvironmentVariablesCard =
            'ContainerDetailsEnvironmentVariablesHeading.Text'
        ContainerDetailsRawInspectJsonCard =
            'ContainerDetailsRawInspectJsonHeading.Text'
    }
    foreach ($cardId in $inspectCards.Keys) {
        $card = Wait-InViewport { By-Id $cardId } "pseudo $cardId"
        $expected = Get-PseudoText (Get-ResourceValue $inspectCards[$cardId])
        $heading = Find-DescendantByExactName $card $expected
        if (-not $heading) {
            throw "$cardId did not render the pseudo-localized heading '$expected'."
        }
        Assert-TextElementFits $heading "pseudo $cardId heading"
        foreach ($actionId in $(if (
            $cardId -eq 'ContainerDetailsEnvironmentVariablesCard') {
            @('ContainerDetailsReveal', 'ContainerDetailsCopyAll',
                'ContainerDetailsCopyVariable')
        } else { @('ContainerDetailsCopyJson') })) {
            $action = Wait-InViewport { By-Id $actionId } "pseudo $actionId"
            Assert-VisibleBounds $action $window.Current.BoundingRectangle "pseudo $actionId"
        }
        if ($cardId -eq 'ContainerDetailsEnvironmentVariablesCard') {
            $revealLabel = Wait-InViewport {
                By-Id 'ContainerDetailsRevealLabel'
            } 'pseudo Reveal environment values label'
            Assert-TextElementFits $revealLabel 'pseudo Reveal environment values label'
            Assert-NativeSmokeTextElementFits $revealLabel 'pseudo Reveal environment values label'
            Assert-VisibleBounds $revealLabel $card.Current.BoundingRectangle `
                'pseudo Reveal environment values label'
            $labelRect = $revealLabel.Current.BoundingRectangle
            $cardRect = $card.Current.BoundingRectangle
            Write-Host ('MEASURED: Pseudo Container details Reveal label bounds={0}; environment card bounds={1}.' -f
                $labelRect, $cardRect)
            Save-DetailsScreenshot 'pseudo-details-inspect-environment'
        }
        Assert-VisibleBounds $card $window.Current.BoundingRectangle "pseudo $cardId"
    }
    $copyJsonCard = Wait-InViewport { By-Id 'ContainerDetailsRawInspectJsonCard' } 'pseudo raw inspect JSON card'
    $copyJsonLabel = Wait-InViewport {
        By-Id 'ContainerDetailsCopyJsonLabel'
    } 'pseudo Copy JSON label'
    Assert-NativeSmokeTextElementFits $copyJsonLabel 'pseudo Copy JSON label'
    $copyJsonMeasurement = Get-UiDiagnosticValue { $copyJsonLabel.Current.ItemStatus }
    Write-Host "MEASURED: Pseudo Container details Copy JSON label $copyJsonMeasurement"
    Assert-VisibleBounds $copyJsonLabel $copyJsonCard.Current.BoundingRectangle `
        'pseudo Copy JSON label'
    Assert-Calls 2 $trace
    Save-DetailsScreenshot 'pseudo-details-inspect'
    try {
        Select-DialogTab 'ContainerDetailsLogsTab'
        $tabResources = [ordered]@{
            ContainerDetailsOverviewTab =
                'ContainerDetailsOverviewTab.AutomationProperties.Name'
            ContainerDetailsInspectTab =
                'ContainerDetailsInspectTab.AutomationProperties.Name'
            ContainerDetailsLogsTab =
                'ContainerDetailsLogsTab.AutomationProperties.Name'
        }
        foreach ($tabId in $tabResources.Keys) {
            $tab = Wait-InViewport { By-Id $tabId } "pseudo-locale $tabId"
            $expected = Get-ExpectedUiText (Get-ResourceValue $tabResources[$tabId])
            if ($tab.Current.Name -cne $expected) {
                throw "$tabId name '$($tab.Current.Name)' did not equal '$expected'."
            }
        }
        $controlResources = [ordered]@{
            ContainerLogsFollowPrompt =
                'ContainerLogsFollowPrompt.AutomationProperties.Name'
            ContainerLogsSearch = 'ContainerLogsSearch.AutomationProperties.Name'
            ContainerLogsOptions = 'ContainerLogsOptions.AutomationProperties.Name'
            ContainerLogsCopy = 'ContainerLogsCopy.AutomationProperties.Name'
            ContainerLogsSave = 'ContainerLogsSave.AutomationProperties.Name'
        }
        foreach ($controlId in $controlResources.Keys) {
            $control = Wait-InViewport { By-Id $controlId } `
                "pseudo-locale $controlId control"
            $expected = Get-ExpectedUiText (Get-ResourceValue $controlResources[$controlId])
            if ($control.Current.Name -cne $expected) {
                throw "$controlId name '$($control.Current.Name)' did not equal '$expected'."
            }
        }
        $options = Wait-InViewport { By-Id 'ContainerLogsOptions' } `
            'pseudo-locale Logs options'
        $options.GetCurrentPattern(
            [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $dialogRoot = (Get-DialogParts).Root
        foreach ($textResource in @(
            'ContainerDetailsLogsTab.Text',
            'ContainerLogsIdlePromptText.Text',
            'ContainerLogsReadOptionsNextFollowNote.Text',
            'ContainerLogsExportHeading.Text',
            'ContainerLogsSecretsWarning.Text',
            'ContainerLogsCopyLabel.Text',
            'ContainerLogsSaveLabel.Text')) {
            $expectedText = Get-ExpectedUiText (Get-ResourceValue $textResource)
            $textElement = Wait-InViewport {
                Find-DescendantByExactName $dialogRoot $expectedText
            } "pseudo-locale Logs text $textResource"
            Assert-TextElementFits $textElement "pseudo-locale Logs $textResource"
            Assert-VisibleBounds $textElement $window.Current.BoundingRectangle `
                "pseudo-locale Logs $textResource"
        }
        Save-DetailsScreenshot 'container-logs-ploc'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cPseudoLocaleLogsFailed")
        throw
    }
    Assert-Calls 2 $trace
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'pseudo details close'
    Write-Host 'PASS: pseudo-localized Container details Overview, Inspect, and Logs render aligned, wrapped, and inside the 900x640 dialog with zero extra dispatch.'
}

function Assert-ContainerStart {
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake container-start session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi { -not (By-Id 'PrimaryButton') } `
        'connection confirmation to finish closing'
    Start-Sleep -Milliseconds 250
    $trace = $connectedTrace
    Assert-Calls 2 $trace

    Invoke-Button 'ContainerDetails_' -Prefix
    Invoke-Button 'ContainerDetailsActions'
    $detailsStart = Wait-ForUi { By-Id 'ContainerDetailsStart' } 'enabled details Start action'
    if (-not $detailsStart.Current.IsEnabled) {
        throw "Container details Start was disabled: $($detailsStart.Current.HelpText)"
    }
    Invoke-Button 'ContainerDetailsHeaderClose'
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } `
        'container-start details to close'
    $trace += ',gate:Inspect,info,inspect,details:closed'
    Assert-Calls 2 $trace

    Invoke-Button 'ContainerActions_' -Prefix
    $start = Wait-ForUi { By-IdPrefix 'ContainerStartAction_' } 'enabled row Start action'
    if (-not $start.Current.IsEnabled) {
        throw "Container row Start was disabled: $($start.Current.HelpText)"
    }
    Invoke-Button 'ContainerStartAction_' -Prefix
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } `
        'specific synthetic container Start confirmation'
    Start-Sleep -Milliseconds 250
    Assert-FocusedId 'CloseButton' 'Cancel is the default container Start action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-web' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'aaaaaaaaaaaa' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke') {
        throw 'The container Start confirmation did not name the exact target and session.'
    }
    Invoke-Button 'PrimaryButton'
    $containerStartId = [string]::new([char] 'a', 64)
    $expectedStartStatus = Get-ResourceValue 'ContainersStartSucceeded'
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $observedStartSucceeded = $false
    $lastStateDiagnostic = '<unset>'
    $lastStatusDiagnostic = '<unset>'
    do {
        try {
            $row = By-Id "ContainerItem_$containerStartId"
            $state = if ($row) {
                Find-DescendantByIdPrefix $row "ContainerStateCell_$containerStartId"
            } else {
                By-Id "ContainerStateCell_$containerStartId"
            }
            $status = By-Id 'ContainerActionStatus'
            $stateDiagnostic = if ($state) {
                "$($state.Current.AutomationId)=$($state.Current.Name)"
            } else { '<missing>' }
            $statusDiagnostic = if ($status) {
                Read-ElementText $status
            } else { '<missing>' }
            if ($stateDiagnostic -cne $lastStateDiagnostic) {
                Write-Host "DIAG: Container Start state changed: $stateDiagnostic"
                $lastStateDiagnostic = $stateDiagnostic
            }
            if ($statusDiagnostic -cne $lastStatusDiagnostic) {
                Write-Host "DIAG: ContainerActionStatus changed: $statusDiagnostic"
                $lastStatusDiagnostic = $statusDiagnostic
            }
            if ($state -and $state.Current.Name -ceq 'Running' -and $status -and
                $statusDiagnostic -ceq $expectedStartStatus) {
                $observedStartSucceeded = $true
                break
            }
        }
        catch { }
        Start-Sleep -Milliseconds 100
    } while ([DateTime]::UtcNow -lt $deadline)
    if (-not $observedStartSucceeded) {
        $stateNames = @($window.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
                Where-Object {
                    ([string] $_.Current.AutomationId).StartsWith(
                        'ContainerStateCell_', [StringComparison]::Ordinal)
                } |
                ForEach-Object { "$($_.Current.AutomationId)=$($_.Current.Name)" })
        $status = By-Id 'ContainerActionStatus'
        $statusText = if ($status) {
            Read-ElementText $status
        } else { '<missing>' }
        Write-Host "DIAG: Container Start timeout. State cells: $($stateNames -join ', '). Action status: $statusText"
        throw "Timed out waiting for the Start success outcome. State cells: $($stateNames -join ', '). Action status: $statusText"
    }
    $trace += ',gate:ContainerCreateStartStopDelete,info,container-start,gate:Inventory,info,containers,images'
    Assert-Calls 4 $trace
    Write-Host "PASS: row and details offered Start; one exact Start produced an observed Running refresh with no Restart; $trace"
}


function Assert-ContainerDetails {
    (Wait-ForUi { By-Id 'NavigateSettings' } 'Settings navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $picker = Wait-ForUi { By-Id 'SettingsAppearancePicker' } 'appearance picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Id 'SettingsAppearanceLight' } 'Light appearance').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.ItemStatus.Contains(';Theme=Light;')
    } 'Light theme'
    $containersItem = Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item after theme changes'
    $containersItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    $trace = $connectedTrace
    Assert-Calls 2 $trace
    foreach ($opening in 'initial', 'reset') {
        Invoke-Button 'ContainerDetails_' -Prefix
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        $overview = Wait-ForUi { By-Name 'Structured container configuration' } 'synthetic structured overview'
        $overviewParts = Get-DialogParts
        $overviewCard = Get-DialogCardRect $overviewParts
        $overviewCardWidth = $overviewCard.Rect.Width / $overviewCard.Scale
        Write-Host ('MEASURED: Container details Overview dialog width={0:F1} DIP opening={1}.' -f
            $overviewCardWidth, $opening)
        $overviewValues = [ordered]@{
            ContainerDetailsRuntimeImageValue_Name = 'smoke-web'
            ContainerDetailsRuntimeImageValue_Id = 'smoke-contai'
            ContainerDetailsRuntimeImageValue_Image = 'example.invalid/podwin/smoke:fixture'
            ContainerDetailsRuntimeImageValue_State = 'Running'
            ContainerDetailsRuntimeImageValue_User = 'synthetic-user'
            ContainerDetailsRuntimeImageValue_WorkingDirectory = '/synthetic'
            ContainerDetailsNetworkingMountsValue_Ports = '5432/tcp, 80/tcp'
        }
        foreach ($valueId in $overviewValues.Keys) {
            $value = Wait-InViewport { By-Id $valueId } "$valueId structured overview value"
            if ((Read-ElementText $value) -cne $overviewValues[$valueId]) {
                throw "Incorrect synthetic overview value for $valueId."
            }
        }
        $schemePicker = Wait-InViewport { By-Id 'PublishedPortSchemePicker' } 'published port scheme picker'
        try {
            $schemeText = Read-ElementText $schemePicker
        }
        catch {
            $selectionPattern = $null
            if ($schemePicker.TryGetCurrentPattern(
                    [System.Windows.Automation.SelectionPattern]::Pattern, [ref]$selectionPattern)) {
                $schemeText = @($selectionPattern.Current.GetSelection() |
                    ForEach-Object { $_.Current.Name }) -join ''
            }
            else {
                $expandPattern = $schemePicker.GetCurrentPattern(
                    [System.Windows.Automation.ExpandCollapsePattern]::Pattern)
                $expandPattern.Expand()
                try {
                    $selectionPattern = $schemePicker.GetCurrentPattern(
                        [System.Windows.Automation.SelectionPattern]::Pattern)
                    $schemeText = @($selectionPattern.Current.GetSelection() |
                        ForEach-Object { $_.Current.Name }) -join ''
                }
                finally {
                    $expandPattern.Collapse()
                }
            }
        }
        if ($schemeText -cne 'HTTP') {
            throw 'Published ports did not default the browser URL scheme to http.'
        }
        $created = Wait-InViewport {
            By-Id 'ContainerDetailsRuntimeImageValue_Created'
        } 'localized Created value'
        if ((Read-ElementText $created).Contains('T00:00:00Z')) {
            throw 'Container created time was not localized.'
        }
        $rawCreated = $created.Current.HelpText
        if ([string]::IsNullOrWhiteSpace($rawCreated)) {
            $createdBounds = $created.Current.BoundingRectangle
            Set-PointerPosition `
                ([int]($createdBounds.Left + $createdBounds.Width / 2)) `
                ([int]($createdBounds.Top + $createdBounds.Height / 2))
            $tooltip = Wait-ForUiOptional {
                $candidate = Find-PodWinToolTip '2026-01-01T00:00:00Z'
                if ($candidate) { $candidate }
            } 5000
            if (-not $tooltip) {
                throw 'The Container Created value did not expose the raw ISO-8601 timestamp as its tooltip.'
            }
            $rawCreated = Get-PodWinToolTipText $tooltip
            $reset = Get-WindowPointerResetPoint $process.MainWindowHandle $window.Current.BoundingRectangle
            Set-PointerPosition $reset.X $reset.Y
        }
        Assert-RawIso8601Timestamp $rawCreated '2026-01-01T00:00:00Z'
        Assert-VisibleBounds $created $window.Current.BoundingRectangle 'structured overview'
        Assert-ContainerOverviewAlignment
        Save-DetailsScreenshot "details-overview-$opening"
        $overviewTimerStart = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "OverviewStart-$opening"
        if ($overviewTimerStart.Ticks -ne 0 -or $overviewTimerStart.Running) {
            Throw-LogTimerFailure "OverviewStart-$opening" 'TimerWasNotInitiallyIdle' 0 $overviewTimerStart.Ticks `
                'False' ([string] $overviewTimerStart.Running)
        }
        if ($opening -eq 'initial') { Start-Sleep -Seconds 10 }
        $overviewTimerEnd = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "OverviewEnd-$opening"
        if ($overviewTimerEnd.Ticks -ne $overviewTimerStart.Ticks -or $overviewTimerEnd.Running) {
            Throw-LogTimerFailure "OverviewEnd-$opening" 'TimerTickedOrStayedRunning' `
                $overviewTimerStart.Ticks $overviewTimerEnd.Ticks 'False' ([string] $overviewTimerEnd.Running)
        }
        Write-Host "MEASURED: LogTimer phase=Overview opening=$opening ticks=$($overviewTimerStart.Ticks)->$($overviewTimerEnd.Ticks); running=$($overviewTimerEnd.Running)"
        Invoke-Button 'ContainerDetailsCopyId'
        $expectedOverviewCopy = Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsCopiedId')
        $null = Wait-ForUi {
            $overviewCopyStatus = By-Id 'ContainerDetailsOverviewActionStatus'
            if ($overviewCopyStatus -and $overviewCopyStatus.Current.Name -ceq $expectedOverviewCopy) { $overviewCopyStatus }
        } 'Overview container ID copy confirmation'
        $trace += ',copy:container-id'
        Assert-Calls 2 $trace
        Invoke-Button 'ContainerDetailsCopyImage'
        $expectedOverviewCopy = Get-ExpectedUiText (Get-ResourceValue 'ContainerDetailsCopiedImage')
        $null = Wait-ForUi {
            $overviewCopyStatus = By-Id 'ContainerDetailsOverviewActionStatus'
            if ($overviewCopyStatus -and $overviewCopyStatus.Current.Name -ceq $expectedOverviewCopy) { $overviewCopyStatus }
        } 'Overview image copy confirmation'
        $trace += ',copy:container-image'
        Assert-Calls 2 $trace
        $publishedPortList = Wait-ForUi { By-Id 'PublishedPortCandidates' } 'published-port candidates list'
        if ($publishedPortList.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
            $publishedPortList.GetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        }
        foreach ($viewer in (Get-ViewportChain $publishedPortList).Viewers) {
            $scroll = $null
            if ($viewer.TryGetCurrentPattern(
                    [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
                $scroll.Current.VerticallyScrollable) {
                $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
            }
        }
        $unboundExplanation = 'This container port has no reported host binding.'
        $expectedPublishedPortNames = @("5432, $unboundExplanation", '80, 127.0.0.1:8080')
        $script:publishedPortLayout = ''
        $script:publishedPortStable = 0
        $publishedPortCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem)
        $publishedPortRows = Wait-ForUi {
            try {
                $rows = @(
                    $publishedPortList.FindAll(
                        [System.Windows.Automation.TreeScope]::Children,
                        $publishedPortCondition) |
                        Sort-Object { $_.Current.BoundingRectangle.Top })
                if ($rows.Count -eq $expectedPublishedPortNames.Count) {
                    $layout = ($rows | ForEach-Object {
                        $bounds = $_.Current.BoundingRectangle
                        "$($_.Current.Name)@$($bounds.Top):$($bounds.Bottom)"
                    }) -join '|'
                    if ($layout -eq $script:publishedPortLayout) {
                        $script:publishedPortStable++
                    }
                    else {
                        $script:publishedPortLayout = $layout
                        $script:publishedPortStable = 1
                    }
                    if ($script:publishedPortStable -ge 3) { $rows }
                }
            }
            catch [System.Windows.Automation.ElementNotAvailableException] {
                $script:publishedPortStable = 0
                $script:publishedPortLayout = ''
            }
        } 'two published-port rows with stable bounds'
        $actualPublishedPortNames = @($publishedPortRows | ForEach-Object { $_.Current.Name })
        $publishedPortNamesMatch = $actualPublishedPortNames.Count -eq $expectedPublishedPortNames.Count
        for ($index = 0; $publishedPortNamesMatch -and
            $index -lt $expectedPublishedPortNames.Count; $index++) {
            $publishedPortNamesMatch = [string]::Equals(
                $actualPublishedPortNames[$index],
                $expectedPublishedPortNames[$index],
                [StringComparison]::Ordinal)
        }
        $publishedPortRowTexts = @($publishedPortRows | ForEach-Object {
            ((Get-RowTexts $_ | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }) -join ' | ')
        })
        if (-not $publishedPortNamesMatch) {
            [Console]::Error.WriteLine("PublishedPortNamesFailed; Actual=$($actualPublishedPortNames -join ' / '); Expected=$($expectedPublishedPortNames -join ' / '); Visible=$($publishedPortRowTexts -join '; ')")
            throw "Published-port row UIA names were '$($actualPublishedPortNames -join ' / ')', expected " +
                "'$($expectedPublishedPortNames -join ' / ')'. Visible row text: " +
                "'$($publishedPortRowTexts -join '; ')'."
        }
        for ($rowIndex = 0; $rowIndex -lt $publishedPortRows.Count; $rowIndex++) {
            $row = $publishedPortRows[$rowIndex]
            $visibleTexts = @(Get-RowTexts $row |
                Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
            if ($rowIndex -eq 0) { $expectedTexts = @('5432', $unboundExplanation) }
            else { $expectedTexts = @('80', '127.0.0.1:8080') }
            $textsMatch = $visibleTexts.Count -eq $expectedTexts.Count
            for ($textIndex = 0; $textsMatch -and $textIndex -lt $expectedTexts.Count; $textIndex++) {
                $textsMatch = [string]::Equals(
                    $visibleTexts[$textIndex], $expectedTexts[$textIndex], [StringComparison]::Ordinal)
            }
            $joinedText = $visibleTexts -join ', '
            $joinedMatchesName = [string]::Equals($joinedText, $row.Current.Name, [StringComparison]::Ordinal)
            if (-not $textsMatch -or $visibleTexts -contains ':' -or -not $joinedMatchesName) {
                [Console]::Error.WriteLine("PublishedPortTextsFailed; Row=$rowIndex; Actual=$($visibleTexts -join ' | '); Expected=$($expectedTexts -join ' | '); Name=$($row.Current.Name); Joined=$joinedText")
                throw 'Published-port visible Text elements did not exactly match the UIA row contract.'
            }
        }
        Write-Host "PASS: published-port rows expose the unbound explanation once and a host binding, with matching UIA names '$($actualPublishedPortNames -join ' / ')'."
        $null = Wait-InViewport {
            Visible-Name 'This container port has no reported host binding.'
        } 'the unbound published-port explanation'
        $dialogParts = Get-DialogParts
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $unboundExplanations = @($dialogParts.Root.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants, $textCondition) |
            Where-Object { $_.Current.Name -ceq 'This container port has no reported host binding.' })
        if ($unboundExplanations.Count -ne 1) {
            [Console]::Error.WriteLine(
                "PublishedPortExplanationFailed; Count=$($unboundExplanations.Count)")
            throw "The unbound published-port explanation appeared $($unboundExplanations.Count) times."
        }
        Select-DialogTab 'ContainerDetailsLogsTab'
        Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' @('Overview', 'Inspect', 'Logs' | ForEach-Object { "ContainerDetails${_}Tab" })
        $headerName = Wait-ForUi { By-Id 'ContainerDetailsHeaderName' } 'the pinned container header name'
        if (-not (Read-ElementText $headerName).Trim()) { throw 'Pinned container header name is empty.' }
        $dialogParts = Get-DialogParts
        if (-not $dialogParts) { throw 'Container details dialog is not open for the viewport check.' }
        $dialogBounds = $dialogParts.Root.Current.BoundingRectangle
        $windowBounds = $window.Current.BoundingRectangle
        if ($dialogBounds.Height -gt $windowBounds.Height + $dialogTolerance) {
            throw "Container details dialog height $($dialogBounds.Height) exceeds the window height $($windowBounds.Height)."
        }
        $follow = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle Follow prompt'
        if (By-Id 'ContainerLogsFollow') { throw 'Idle logs must not expose the redundant top-bar Follow action.' }
        $followPrompt = $follow
        if ($followPrompt.Current.Name -ne 'Start following logs for this container') {
            throw 'The idle Follow prompt accessible name changed.'
        }
        Assert-Calls 2 $trace
        $search = Wait-InViewport { By-Id 'ContainerLogsSearch' } 'Container logs search box'
        if ($search.Current.IsEnabled) { throw 'Container logs search must be disabled with zero lines.' }
        $copy = Wait-InViewport { By-Id 'ContainerLogsCopy' } 'disabled container logs Copy action'
        if ($copy.Current.IsEnabled) { throw 'Container logs Copy must be disabled with zero lines.' }
        $save = Wait-InViewport { By-Id 'ContainerLogsSave' } 'disabled container logs Save action'
        if ($save.Current.IsEnabled) { throw 'Container logs Save must be disabled with zero lines.' }

        # Options start collapsed; Expand reveals Tail, and Alt+O must reopen it without activating the shell's Compose nav (also O).
        $optionsElement = Wait-InViewport { By-Id 'ContainerLogsOptions' } 'the container log options'
        $optionsPattern = $optionsElement.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
        if ($optionsPattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
            throw 'Container log options must start collapsed.'
        }
        $optionsPattern.Expand()
        $tail = Wait-InViewport {
            $element = By-Id 'ContainerLogsTail'
            if ($element -and $element.Current.BoundingRectangle.Width -gt 0) { $element }
        } 'Container logs tail'
        if ($tail.Current.Name -ne 'Tail') { throw 'Tail accessible name changed.' }
        $timestamps = Wait-InViewport { By-Id 'ContainerLogsTimestamps' } 'Container logs timestamps'
        if ($timestamps.Current.Name -ne 'Timestamps') { throw 'Timestamps accessible name changed.' }
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since'
        if ($since.Current.Name -ne 'Since (UTC)') { throw 'Since accessible name changed.' }
        if ($since.Current.HelpText -ne 'On the next Follow, show logs from this UTC date and time (for example, 2026-11-23T14:30:00Z).') {
            throw 'Since HelpText changed.'
        }
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options'
        Initialize-KeyboardInput
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before Alt+O'
        Send-Chord @([uint16] 0x12) ([uint16] 0x4F)
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'Alt+O to expand container log options'
        $null = Wait-ForUi { $null -ne (By-Id 'ContainerLogsTail') -and $null -ne (By-Id 'ContainerDetailsTabs') } 'container logs still open after Alt+O'
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options after the Alt+O check'
        $optionsPattern.Expand()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'container log options before the invalid Since check'
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since box'
        $since.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('not-a-date')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options before invalid Follow'
        $follow = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle Follow prompt before invalid Since'
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before invalid Since'
        $follow.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'invalid Since expands container log options'
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsSince'
            $element -and $element.Current.HasKeyboardFocus
        } 'invalid Since must move focus to the Since box'
        $null = Wait-ForUi {
            $status = Visible-Name 'Log action status'
            if (-not $status) { return $null }
            try {
                $text = $status.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)
            } catch {
                return $null
            }
            if (([string] $text).Trim() -eq 'Enter a valid UTC date and time, or leave Since empty.') { $status }
        } 'invalid-Since status text'
        $since = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs since box after invalid Follow'
        $since.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('2026-01-01T00:00:00Z')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options after the invalid Since check'
        Write-Host 'PASS: invalid Since expanded Options, focused Since, showed the invalid-Since status, and dispatched nothing.'
        Assert-Calls 2 $trace
        Initialize-KeyboardInput
        $follow.SetFocus()
        Assert-FocusedId 'ContainerLogsFollowPrompt' 'idle Follow prompt focus before starting'
        Send-Chord ([uint16[]] @()) ([uint16] 0x20)
        $trace += ',gate:Logs,info,logs:follow'
        Assert-Calls 2 $trace
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsFollow'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled top-bar Follow after starting logs'
        $null = Wait-ForUi {
            $element = By-Id 'ContainerLogsStop'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled Stop after starting logs'
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus after starting logs from the idle prompt'
        $logOutputName = 'Container log output with standard output and standard error labels'
        $null = Wait-ForUi {
            $output = By-Name $logOutputName
            if ($output) {
                $text = Read-ElementText $output
                if ($text.Contains('[stdout] smoke-web ready: needle') -and
                    $text.Contains('[stderr] smoke-web diagnostic: needle')) {
                    $output
                }
            }
        } 'synthetic stdout and stderr log output'
        $readingTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "Reading-$opening"
        if ($readingTimer.Ticks -le $overviewTimerEnd.Ticks -or -not $readingTimer.Running) {
            Throw-LogTimerFailure "Reading-$opening" 'TimerDidNotTickWhileReading' `
                ($overviewTimerEnd.Ticks + 1) $readingTimer.Ticks 'True' ([string] $readingTimer.Running)
        }
        Write-Host "MEASURED: LogTimer phase=Reading opening=$opening ticks=$($readingTimer.Ticks); running=$($readingTimer.Running)"
        $copy = Wait-ForUi {
            $element = By-Id 'ContainerLogsCopy'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled container logs Copy action after Follow'
        Invoke-Button 'ContainerLogsCopy'
        $null = Wait-ForUi {
            $status = Visible-Name 'Log action status'
            if (-not $status) { return $null }
            if ((Read-ElementText $status).Trim() -eq 'Acknowledge the secrets warning before copying or saving logs.') {
                $status
            }
        } 'secrets acknowledgment export warning'
        $acknowledgment = Wait-InViewport { By-Id 'ContainerLogsSecretsAcknowledgment' } 'logs export acknowledgment'
        $acknowledgment.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null = Wait-ForUi { -not (Visible-Name 'Log action status') } 'cleared secrets acknowledgment export warning'
        Assert-Calls 2 $trace
        $search = Wait-ForUi {
            $element = By-Id 'ContainerLogsSearch'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'Container logs search after Follow'
        $search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('needle')
        $matchCount = Wait-ForUi {
            $element = By-Name 'Log search match count'
            if ($element -and (Read-ElementText $element) -eq '2 matches') { $element }
        } 'two highlighted log search matches'
        if ($matchCount.Current.IsOffscreen) { throw 'The log match count is offscreen.' }
        Assert-Calls 2 $trace
        Save-DetailsScreenshot "details-logs-follow-$opening"
        $stop = By-Id 'ContainerLogsStop'
        if (-not $stop) { throw 'Stop must remain available before keyboard activation.' }
        $stop.SetFocus()
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus before stopping logs'
        Send-Chord ([uint16[]] @()) ([uint16] 0x20)
        Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after stopping logs by keyboard'
        $null = Wait-ContainerLogStoppedStatus "Stopped-$opening"
        $stoppedTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "Stopped-$opening"
        if ($stoppedTimer.Ticks -lt $readingTimer.Ticks -or $stoppedTimer.Running) {
            Throw-LogTimerFailure "Stopped-$opening" 'TimerDidNotStop' $readingTimer.Ticks `
                $stoppedTimer.Ticks 'False' ([string] $stoppedTimer.Running)
        }
        if ($opening -eq 'initial') { Start-Sleep -Seconds 3 }
        $stoppedStableTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "StoppedStable-$opening"
        if ($stoppedStableTimer.Ticks -ne $stoppedTimer.Ticks -or $stoppedStableTimer.Running) {
            Throw-LogTimerFailure "StoppedStable-$opening" 'TimerTickedAfterStop' $stoppedTimer.Ticks `
                $stoppedStableTimer.Ticks 'False' ([string] $stoppedStableTimer.Running)
        }
        Assert-Calls 2 $trace
        Write-Host "MEASURED: LogTimer phase=Stopped opening=$opening ticks=$($stoppedTimer.Ticks)->$($stoppedStableTimer.Ticks); running=$($stoppedStableTimer.Running)"
        $optionsPattern.Expand()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'expanded container log options for natural stream end'
        $naturalEndSince = Wait-InViewport { By-Id 'ContainerLogsSince' } 'Container logs Since for natural stream end'
        $naturalEndSince.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('2030-01-02T03:04:05Z')
        $optionsPattern.Collapse()
        $null = Wait-ForUi { $optionsPattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'collapsed container log options for natural stream end'
        Invoke-Button 'ContainerLogsFollow'
        $trace += ',gate:Logs,info,logs:follow'
        Assert-Calls 2 $trace
        $naturalEndStop = Wait-ForUi {
            $element = By-Id 'ContainerLogsStop'
            if ($element -and $element.Current.IsEnabled) { $element }
        } 'enabled Stop before natural stream end'
        $naturalEndStop.SetFocus()
        Assert-FocusedId 'ContainerLogsStop' 'Stop focus before natural stream end'
        $null = Wait-ForUi {
            $status = By-Name 'Log stream status'
            if ($status -and -not $status.Current.IsOffscreen -and
                (Read-ElementText $status).Trim() -ceq 'Log stream ended') { $status }
        } 'completed status after natural stream end'
        Assert-FocusedId 'ContainerLogsFollow' 'Follow focus after natural stream end'
        $naturalEndTimer = Wait-ContainerLogTimerStatus 'ContainerDetailsHeaderClose' "NaturalEnd-$opening"
        if ($naturalEndTimer.Ticks -le $stoppedStableTimer.Ticks -or $naturalEndTimer.Running) {
            Throw-LogTimerFailure "NaturalEnd-$opening" 'NaturalEndTimerDidNotStop' `
                ($stoppedStableTimer.Ticks + 1) $naturalEndTimer.Ticks 'False' ([string] $naturalEndTimer.Running)
        }
        Assert-Calls 2 $trace
        Write-Host "PASS: focused Stop reached Completed and handed focus to Follow when the stream ended naturally ($opening)."
        foreach ($beforeInspectId in 'ContainerInspectorCommand', 'ContainerInspectorMounts') {
            $beforeInspect = By-Id $beforeInspectId
            if ($beforeInspect -and -not $beforeInspect.Current.IsOffscreen) {
                throw "$beforeInspectId showed before Inspect; selection alone must not expose inspect data."
            }
        }
        Select-DialogTab 'ContainerDetailsInspectTab'
        $inspectSection = Wait-ForUi {
            By-Id 'ContainerDetailsInspectSection'
        } 'container inspect section viewport'
        $inspectScroll = $inspectSection.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        if ($inspectScroll.Current.VerticallyScrollable) {
            $inspectScroll.SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        }
        $environmentCard = Wait-ForUi {
            By-Id 'ContainerDetailsEnvironmentVariablesCard'
        } 'environment variables card'
        $inspectParts = Get-DialogParts
        $inspectCard = Get-DialogCardRect $inspectParts
        $inspectCardWidth = $inspectCard.Rect.Width / $inspectCard.Scale
        $inspectContainerWidth = $inspectSection.Current.BoundingRectangle.Width / $inspectCard.Scale
        $environmentCardWidth = $environmentCard.Current.BoundingRectangle.Width / $inspectCard.Scale
        $inspectWidthDelta = [Math]::Abs($inspectCardWidth - $overviewCardWidth)
        if ($inspectWidthDelta -gt 1) {
            throw "Container details Inspect width $inspectCardWidth DIP differs from Overview width $overviewCardWidth DIP by $inspectWidthDelta DIP."
        }
        if ($environmentCardWidth -gt $inspectContainerWidth) {
            throw "Container details environment card width $environmentCardWidth DIP exceeds its $inspectContainerWidth DIP Inspect container."
        }
        Write-Host ('MEASURED: Container details Inspect dialog width={0:F1} DIP; environment card width={1:F1} DIP; opening={2}.' -f
            $inspectCardWidth,
            $environmentCardWidth,
            $opening)
        $revealLabel = Wait-ForUi { By-Id 'ContainerDetailsRevealLabel' } 'Reveal environment values label'
        Assert-TextElementFits $revealLabel 'Container details Reveal environment values label'
        Assert-NativeSmokeTextElementFits $revealLabel 'Container details Reveal environment values label'
        Assert-VisibleBounds $revealLabel $environmentCard.Current.BoundingRectangle `
            'Container details Reveal environment values label'
        $revealLabelRect = $revealLabel.Current.BoundingRectangle
        $environmentCardRect = $environmentCard.Current.BoundingRectangle
        Write-Host ('MEASURED: Container details Reveal label bounds L={0:F1},T={1:F1},R={2:F1},B={3:F1} DIP; environment card bounds L={4:F1},T={5:F1},R={6:F1},B={7:F1} DIP; opening={8}.' -f
            ($revealLabelRect.Left / $inspectCard.Scale),
            ($revealLabelRect.Top / $inspectCard.Scale),
            ($revealLabelRect.Right / $inspectCard.Scale),
            ($revealLabelRect.Bottom / $inspectCard.Scale),
            ($environmentCardRect.Left / $inspectCard.Scale),
            ($environmentCardRect.Top / $inspectCard.Scale),
            ($environmentCardRect.Right / $inspectCard.Scale),
            ($environmentCardRect.Bottom / $inspectCard.Scale),
            $opening)
        $environmentList = Wait-ForUi { By-Id 'ContainerDetailsEnvironment' } 'environment variables list'
        $visibleEnvironmentRows = @(Get-ListItems $environmentList)
        if ($visibleEnvironmentRows.Count -lt 5) {
            throw "Expected at least five on-screen environment variables; found $($visibleEnvironmentRows.Count)."
        }
        foreach ($environmentRow in $visibleEnvironmentRows) {
            if (-not (Test-ElementWithin $environmentRow $environmentCard) -or
                $environmentRow.Current.IsOffscreen) {
                throw 'A visible environment variable row is outside the environment card viewport.'
            }
        }
        $rawInspectJsonCard = Wait-InViewport {
            By-Id 'ContainerDetailsRawInspectJsonCard'
        } 'raw inspect JSON card'
        foreach ($actionId in 'ContainerDetailsReveal', 'ContainerDetailsCopyVariable', 'ContainerDetailsCopyAll') {
            $action = Wait-ForUi { By-Id $actionId } "$actionId in environment variables card"
            if (-not (Test-ElementWithin $action $environmentCard)) {
                throw "$actionId is outside the environment variables card."
            }
        }
        $copyJson = Wait-ForUi { By-Id 'ContainerDetailsCopyJson' } 'Copy JSON in raw inspect card'
        if (-not (Test-ElementWithin $copyJson $rawInspectJsonCard)) {
            throw 'Copy JSON is outside the raw inspect JSON card.'
        }
        $json = Wait-ForUi { By-Name 'Container inspect JSON with environment values redacted by default' } 'inspect JSON'
        if (-not (Test-ElementWithin $json $rawInspectJsonCard)) {
            throw 'The inspect JSON text box is outside the raw inspect JSON card.'
        }
        $jsonScroll = $null
        if ($json.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $jsonScroll) -and
            $jsonScroll.Current.HorizontallyScrollable) {
            throw 'Inspect JSON unexpectedly permits horizontal scrolling instead of wrapping.'
        }
        $hidden = Read-ElementText $json
        $jsonLineCount = @([regex]::Split($hidden, "\r\n|\r|\n")).Count
        if ($jsonLineCount -le 1) {
            throw "Inspect JSON is not indented across multiple lines; found $jsonLineCount."
        }
        if ($hidden.Contains('synthetic-inspect-secret') -or
            $hidden.Contains('\u003C') -or $hidden.Contains('\u003E') -or
            (($hidden | ConvertFrom-Json).Config.Env -join ',') -ne
                'SMOKE_TOKEN=<redacted>,SMOKE_MODE=<redacted>,SMOKE_ALPHA=<redacted>,SMOKE_BETA=<redacted>,SMOKE_GAMMA=<redacted>,SMOKE_DELTA=<redacted>') {
            throw 'Native inspect did not redact synthetic environment values.'
        }
        Write-Host "MEASURED: inspect JSON rendered $jsonLineCount logical lines inside the bounded raw JSON card."
        Save-DetailsScreenshot "details-inspect-$opening-hidden"
        foreach ($mode in $(if ($opening -eq 'initial') { @('hidden', 'revealed') } else { @('hidden') })) {
            if ($mode -eq 'revealed') {
                $environmentSelection = $environmentList.GetCurrentPattern(
                    [System.Windows.Automation.SelectionPattern]::Pattern)
                $selectedEnvironmentRows = @($environmentSelection.Current.GetSelection())
                if ($selectedEnvironmentRows.Count -ne 1) {
                    throw "Expected one selected environment row before deselection; found $($selectedEnvironmentRows.Count)."
                }
                $selectedEnvironmentRows[0].GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).RemoveFromSelection()
                $null = Wait-ForUi {
                    if (@($environmentSelection.Current.GetSelection()).Count -eq 0) {
                        $environmentList
                    }
                } 'environment row deselected'
                $copyVariable = By-Id 'ContainerDetailsCopyVariable'
                if ($copyVariable.Current.IsEnabled) {
                    throw 'Copy variable remained enabled after the environment selection was cleared.'
                }
                Invoke-Button 'ContainerDetailsReveal'
                $null = Wait-ForUi { (Read-ElementText $json).Contains('SMOKE_TOKEN=synthetic-inspect-secret') } 'explicit reveal'
                $null = Wait-ForUi {
                    $status = By-Id 'ContainerDetailsInspectStatus'
                    if ($status -and $status.Current.Name -ceq 'Inspect status') {
                        $status
                    }
                } 'sane reveal status'
                if (-not (By-Id 'ContainerDetailsTabs')) {
                    throw 'Container details closed or crashed after revealing with no environment selection.'
                }
                $firstEnvironmentRow = @(Get-ListItems $environmentList)[0]
                $firstEnvironmentRow.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $null = Wait-ForUi {
                    if (@($environmentSelection.Current.GetSelection()).Count -eq 1) {
                        $environmentList
                    }
                } 'environment row reselected after reveal'
                $revealedButton = Wait-ForUi {
                    $button = By-Id 'ContainerDetailsReveal'
                    if ($button -and -not $button.Current.IsEnabled -and
                        $button.Current.Name -ceq 'Values revealed for this container') {
                        $button
                    }
                } 'disabled values-revealed button'
                if (-not (Wait-ForUi { Visible-Name 'Values revealed' })) {
                    throw 'The reveal button did not present the Values revealed label.'
                }
                Save-DetailsScreenshot 'details-inspect-revealed'
            }
            foreach ($action in @(
                @{ Id = 'ContainerDetailsCopyJson'; Kind = 'json' },
                @{ Id = 'ContainerDetailsCopyVariable'; Kind = 'variable' },
                @{ Id = 'ContainerDetailsCopyAll'; Kind = 'all' }
            )) {
                Invoke-Button $action.Id
                $trace += ",copy:$($action.Kind):$mode"
                Assert-Calls 2 $trace
            }
        }
        if ($opening -eq 'initial') {
            Invoke-Button 'CloseButton' -DialogFooter
            $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'initial details close'
            $trace += ',details:closed'
            Assert-Calls 2 $trace
            Write-Host "PASS: initial details overview, three tabs, redaction and fake clipboard projections."
        }
    }
    $rawInspectJsonCard = Wait-InViewport {
        By-Id 'ContainerDetailsRawInspectJsonCard'
    } 'raw inspect JSON card after resets'
    $copyJsonLabel = Wait-InViewport {
        By-Id 'ContainerDetailsCopyJsonLabel'
    } 'Container details Copy JSON label'
    Assert-NativeSmokeTextElementFits $copyJsonLabel 'Container details Copy JSON label'
    $copyJsonMeasurement = Get-UiDiagnosticValue { $copyJsonLabel.Current.ItemStatus }
    Write-Host "MEASURED: Container details Copy JSON label $copyJsonMeasurement"
    Assert-VisibleBounds $copyJsonLabel $rawInspectJsonCard.Current.BoundingRectangle `
        'Container details Copy JSON label'
    Invoke-Button 'CloseButton' -DialogFooter
    $null = Wait-ForUi { -not (By-Id 'ContainerDetailsTabs') } 'reset details close'
    $trace += ',details:closed'
    Assert-Calls 2 $trace
    Write-Host "PASS: reset details overview, three tabs, redaction and fake clipboard projections."
    Write-Host "PASS: Light details reveal and close/reopen reset; Windows clipboard untouched; $(Get-UiDiagnosticItemStatus)"
}

function Get-ListItems($List) {
    if ($null -eq $List) { return @() }
    $deadline = [DateTime]::UtcNow.AddSeconds(2)
    while ($true) {
        $condition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::IsOffscreenProperty, $false))
        try {
            return @($List.FindAll([System.Windows.Automation.TreeScope]::Children, $condition))
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            if ([DateTime]::UtcNow -ge $deadline) { throw }
            Start-Sleep -Milliseconds 100
        }
    }
}

function Get-RealizedListItems($List) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::ListItem)
    @($List.FindAll([System.Windows.Automation.TreeScope]::Children, $condition))
}

function Assert-ImageRealizedRowMinimum(
    $List,
    [int] $Minimum,
    [string] $Description) {
    $proof = Wait-ForUi {
        $viewport = $List.Current.BoundingRectangle
        $visibleRows = @(Get-RealizedListItems $List | Where-Object {
            Test-VisibleBounds $_ $viewport
        })
        $visibleAction = $null
        foreach ($row in $visibleRows) {
            $action = Find-DescendantByIdPrefix $row 'ImagesRowActions_'
            if ($action -and (Test-VisibleBounds $action $viewport)) {
                $visibleAction = $action
                break
            }
        }
        if ($visibleRows.Count -ge $Minimum -and $visibleAction) {
            [pscustomobject]@{
                Rows = $visibleRows
                Action = $visibleAction
                Viewport = $viewport
            }
        }
    } "$Description to show at least $Minimum image rows and a row action in the list viewport"
    $scaleLabel = if ($scale -and $scale.TextText) { $scale.TextText } else { 'unreported' }
    $windowBounds = $window.Current.BoundingRectangle
    $summary = 'PASS: {0} has {1} wholly visible image rows and an on-screen row action ' +
        '(minimum {2}); TextScale={3}; Window={4:F0}x{5:F0}; Viewport={6:F0}x{7:F0}.'
    Write-Host ($summary -f $Description, $proof.Rows.Count, $Minimum, $scaleLabel,
        $windowBounds.Width, $windowBounds.Height, $proof.Viewport.Width, $proof.Viewport.Height)
}

function Get-RowTexts($Row) {
    $text = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
    @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $text) | ForEach-Object { $_.Current.Name })
}

function Find-RowByText($List, [string] $RowText) {
    foreach ($item in Get-ListItems $List) {
        if ((Get-RowTexts $item) -contains $RowText) { return $item }
    }
}

function Test-FocusOnRow([string] $RowText) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if (-not $focused -or -not (Test-PodWinOwnedElement $focused)) { return $false }
        if ($focused.Current.Name -eq $RowText) { return $true }
        (Get-RowTexts $focused) -contains $RowText
    } catch { $false }
}

function Wait-ForStableOffset([string] $ListId) {
    $state = @{ Last = $null }
    $stableState = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $offset = if ($title) { Get-InventoryOffset $title.Current.ItemStatus $ListId }
        $stable = $null -ne $offset -and $null -ne $state.Last -and $offset -eq $state.Last
        $state.Last = $offset
        if ($stable) { [pscustomobject]@{ Offset = $offset } }
    } "a stable $ListId scroll offset"
    $stableState.Offset
}

function Set-RefreshAnchorClippedAtBottom(
        [string] $ListId, [string] $RowAutomationId, [string] $RowText, [double] $ClippedFraction) {
    $null = Wait-ForStableOffset $ListId
    $state = Wait-ForUi {
        $currentList = By-Id $ListId
        $currentRow = if ($currentList) { Find-RowByText $currentList $RowText } else { $null }
        if (-not $currentRow -and $currentList -and $RowAutomationId) { $currentRow = By-Id $RowAutomationId }
        $title = By-Id 'PageTitle'
        $viewport = if ($title) { Get-InventoryViewport $title.Current.ItemStatus $ListId }
        $scrollable = if ($title) { Get-InventoryScrollableHeight $title.Current.ItemStatus $ListId }
        $extent = if ($title) { Get-InventoryExtentHeight $title.Current.ItemStatus $ListId }
        if ($currentList -and $currentRow -and $viewport -and $null -ne $scrollable -and $scrollable -gt 0 -and
            $null -ne $extent -and $extent -gt 0) {
            [pscustomobject]@{
                List = $currentList; ViewportHeight = $viewport.Height; Scrollable = $scrollable; Extent = $extent
            }
        }
    } "$ListId clipped refresh anchor geometry"
    $visibleFraction = 1.0 - $ClippedFraction
    $indexMatch = [regex]::Match($RowText, '\d{4}$', [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    if (-not $indexMatch.Success) { throw "$ListId clipped anchor '$RowText' has no synthetic row index." }
    $rowIndex = [int]$indexMatch.Value
    $rowHeightDip = $state.Extent / 1000
    $desiredOffset = [Math]::Max([double]0, [Math]::Min(
        [double]$state.Scrollable,
        [double](($rowIndex * $rowHeightDip) - $state.ViewportHeight + ($visibleFraction * $rowHeightDip))))
    Write-Host "MEASURED: $ListId clipped target row=$RowText, viewport=$($state.ViewportHeight) DIP, targetOffset=$desiredOffset."
    $scroll = $state.List.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $scroll.SetScrollPercent(
        [System.Windows.Automation.ScrollPattern]::NoScroll,
        100.0 * $desiredOffset / $state.Scrollable)
    $settled = Wait-ForStableOffset $ListId
    $clipped = Wait-ForUi {
        $currentList = By-Id $ListId
        $currentRow = if ($currentList) { Find-RowByText $currentList $RowText } else { $null }
        if (-not $currentRow -and $currentList -and $RowAutomationId) { $currentRow = By-Id $RowAutomationId }
        if (-not $currentList -or -not $currentRow) { return }
        $currentBounds = $currentRow.Current.BoundingRectangle
        $fullRowHeight = $rowHeightDip * (Get-NativeScale).Rasterization
        $fraction = [Math]::Max([double]0, [Math]::Min(
            [double]1,
            [double](($currentList.Current.BoundingRectangle.Bottom - $currentBounds.Top) / $fullRowHeight)))
        if ([Math]::Abs($fraction - $visibleFraction) -le 0.15) {
            [pscustomobject]@{ VisibleFraction = $fraction }
        }
    } "$ListId row clipped at the bottom by $([int]($ClippedFraction * 100)) percent"
    Write-Host "MEASURED: $ListId clipped anchor visible=$([Math]::Round($clipped.VisibleFraction * 100, 1)) percent; offset=$settled."
    $settled
}

function Test-ContainerCaptionText([string] $Actual, [string] $CountText, [switch] $LastKnown) {
    $expected = 'Snapshot · ' + $CountText
    if ($LastKnown) { $expected += ' (last known)' }
    $Actual.StartsWith($expected + ' · ', [StringComparison]::Ordinal) -or
        [string]::Equals($Actual, $expected, [StringComparison]::Ordinal)
}

function Wait-ContainerCaption([string] $CountText, [string] $Description, [switch] $LastKnown) {
    Wait-ForUi {
        $caption = By-Id 'ContainersInventoryCount'
        if ($caption -and -not $caption.Current.IsOffscreen -and
            (Test-ContainerCaptionText $caption.Current.Name $CountText -LastKnown:$LastKnown)) {
            $caption
        }
    } $Description
}

function Assert-FilterStep($List, $Filter, $Count, [string] $Query, [string] $CountText, [string] $FirstRow) {
    $listBounds = $List.Current.BoundingRectangle
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $Filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Query)
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $countMs = $null
    while ($true) {
        Assert-Running
        if ($null -eq $countMs -and (Test-ContainerCaptionText $Count.Current.Name $CountText)) {
            $countMs = $watch.ElapsedMilliseconds
        }
        if ($null -ne $countMs) {
            $row = Find-RowByText $List $FirstRow
            if ($row -and (Test-VisibleBounds $row $listBounds)) { break }
        }
        if ([DateTime]::UtcNow -ge $deadline) {
            [Console]::Error.WriteLine("Filter '$Query': count text '$($Count.Current.Name)' (wanted '$CountText'), first row '$FirstRow' not visible.")
            throw 'Native UI assertion timed out.'
        }
        Start-Sleep -Milliseconds 5
    }
    $rowMs = $watch.ElapsedMilliseconds
    Write-Host "MEASURED: filter '$Query' count=$countMs ms; first-row=$rowMs ms (UIA-observed upper bound; 1000 synthetic rows)"
    if ($rowMs -gt 1000) { throw "Filtering '$Query' took $rowMs ms to show its first row (limit 1000 ms)." }
}

function Assert-RefreshRetention([string] $Label, [string] $ListId, [string] $RowPattern, [scriptblock] $FindRefresh,
        [int] $Calls, [string] $Trace, [string] $SelectionAutomationId, [string] $ReadyText,
        [switch] $FocusRefreshButton) {
    $list = Wait-ForUi { By-Id $ListId } "$ListId inventory list before refresh retention"
    $scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 50)
    $null = Wait-ForStableOffset $ListId
    $viewport = $list.Current.BoundingRectangle
    $centerY = $viewport.Top + $viewport.Height / 2
    $row = Get-ListItems $list | Where-Object { Test-VisibleBounds $_ $viewport } |
        Sort-Object { $b = $_.Current.BoundingRectangle; [Math]::Abs($b.Top + $b.Height / 2 - $centerY) } |
        Select-Object -First 1
    if (-not $row) { throw "$Label list has no fully visible row after scrolling." }
    $rowText = Get-RowTexts $row | Where-Object { $_ -match $RowPattern } | Select-Object -First 1
    if (-not $rowText) { throw "$Label middle row has no text matching $RowPattern." }
    if ($rowText -match '^smoke-(web-)?0000$') { throw "$Label list did not scroll; the middle row is the first row." }
    $rowAutomationId = [string]$row.Current.AutomationId
    $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $clippedRefreshAnchor = $MinimumSize -and $ListId -eq 'ContainerInventory'
    if (-not $clippedRefreshAnchor -and
            $row.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $row.SetFocus()
    $null = Wait-ForUi {
        $current = Find-RowByText $list $rowText
        $current -and $current.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected -and
            (Test-FocusOnRow $rowText)
    } "$Label row $rowText selected and focused"
    if ($SelectionAutomationId) {
        $null = Wait-ForUi { By-Id $SelectionAutomationId } "$Label selection marker '$SelectionAutomationId'"
        if ($ListId -eq 'ContainerInventory' -and (By-Id 'ContainerSelectionCount')) {
            throw 'ContainerSelectionCount must stay absent for a single selection.'
        }
    }
    $expected = if ($clippedRefreshAnchor) {
        Set-RefreshAnchorClippedAtBottom $ListId $rowAutomationId $rowText 0.50
    }
    else {
        Wait-ForStableOffset $ListId
    }

    $refresh = Wait-ForUi { $element = & $FindRefresh; if ($element -and $element.Current.IsEnabled) { $element } } "$Label refresh button"
    if ($refresh.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
        $refresh.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
    }
    $null = Wait-ForUi { Test-VisibleBounds (& $FindRefresh) $window.Current.BoundingRectangle } "$Label refresh button visible"
    if ($FocusRefreshButton) {
        $refresh.SetFocus()
        $null = Wait-ForUi {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $focused -and $focused.Current.AutomationId -eq 'RefreshButton'
        } `
            "$Label refresh button focused before invoke"
    }
    # The default path invokes without SetFocus; the explicit variant covers the mouse path.
    $refresh.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Assert-Calls $Calls $Trace
    $null = Wait-ForUi { $element = & $FindRefresh; $element -and $element.Current.IsEnabled } "$Label refresh to finish"
    if ($ReadyText) {
        if ($ListId -eq 'ContainerInventory') {
            $null = Wait-ContainerCaption $ReadyText "$Label count '$ReadyText'"
        }
        else {
            $null = Wait-ForUi { Visible-Name $ReadyText } "$Label count '$ReadyText'"
        }
    }

    try {
        $actual = Wait-ForStableOffset $ListId
        $retainedState = Wait-ForUi {
            try {
                $currentList = By-Id $ListId
                $retainedRow = if ($currentList -and $rowAutomationId) { By-Id $rowAutomationId }
                if (-not $retainedRow -and $currentList) { $retainedRow = Find-RowByText $currentList $rowText }
                if (-not $retainedRow) { return }
                $retainedSelection = [bool]$retainedRow -and $retainedRow.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
                [pscustomobject]@{
                    Row = $retainedRow; Selected = $retainedSelection
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } "$Label retained row after refresh"
    }
    catch {
        $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "RefreshRetentionSettleFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase")
        throw
    }
    $current = $retainedState.Row
    $selected = $retainedState.Selected
    $focusOk = Test-FocusOnRow $rowText
    $selectionVisible = -not $SelectionAutomationId -or [bool](By-Id $SelectionAutomationId)
    # Account for WinUI's single-precision offset storage while enforcing the user's visible retention tolerance.
    $offsetDelta = if ($null -ne $actual -and $null -ne $expected) {
        [Math]::Abs($actual - $expected)
    }
    $sameOffset = $null -ne $offsetDelta -and $offsetDelta -le 1.0
    if (-not $sameOffset -or -not $focusOk -or -not $selected -or -not $selectionVisible) {
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused -IncludeControlType
        [Console]::Error.WriteLine("$Label retention failed; Expected offset=$expected; Actual offset=$actual; Row=$rowText; Selected=$selected; SelectionMarkerVisible=$selectionVisible")
        [Console]::Error.WriteLine("RefreshRetentionFailed; Label=$Label; Focused=$focusedDetails; FocusOnRow=$focusOk")
        throw "$Label unchanged refresh lost scroll offset, focus, or selection."
    }
    Write-Host "PASS: $Label unchanged refresh kept offset=$actual, focus and selection on $rowText."
}

function Assert-FooterSnapshotText([string] $Scenario) {
    $expectedPattern = if ($Scenario -eq 'LargeInventory') {
        '^1,000 containers · 1,000 images · Read (?<Time>.+)$'
    }
    elseif ($Scenario -eq 'Default') {
        '^1 container · 1 image · Read (?<Time>.+)$'
    }
    elseif ($Scenario -eq 'Owned') {
        '^1 container · 0 images · Read (?<Time>.+)$'
    }
    else {
        throw "Unknown footer snapshot scenario '$Scenario'."
    }
    $expected = if ($Scenario -eq 'LargeInventory') {
        '1,000 containers · 1,000 images · Read …'
    }
    elseif ($Scenario -eq 'Default') {
        '1 container · 1 image · Read …'
    }
    else {
        '0 containers · 0 images · Read …'
    }

    $element = By-Id 'SnapshotText'
    $actual = Get-UiDiagnosticValue {
        if ($element) { [string]$element.Current.Name }
    } '<missing>'
    $match = [regex]::Match(
        $actual,
        $expectedPattern,
        [System.Text.RegularExpressions.RegexOptions]::CultureInvariant)
    $capturedTime = [System.DateTimeOffset]::MinValue
    $timeValid = $match.Success -and [System.DateTimeOffset]::TryParse(
        $match.Groups['Time'].Value,
        [System.Globalization.CultureInfo]::CurrentCulture,
        [System.Globalization.DateTimeStyles]::AllowWhiteSpaces,
        [ref]$capturedTime)

    if (-not $timeValid) {
        $scenarioSafe = Get-UiDiagnosticValue { $Scenario } '<missing>'
        $expectedSafe = Get-UiDiagnosticValue { $expected } '<missing>'
        $actualSafe = Get-UiDiagnosticValue { $actual } '<missing>'
        [Console]::Error.WriteLine("FooterSnapshotFailed; Scenario=$scenarioSafe; Expected=$expectedSafe; Actual=$actualSafe")
        throw "FooterSnapshotFailed; Scenario=$scenarioSafe"
    }

    Write-Host "PASS: footer snapshot; Scenario=$Scenario; Text=$actual"
}

function Get-InventoryHeaderEdgeDeltas($HeaderBounds, $CellBounds) {
    $leadingDelta = if ($RightToLeft) {
        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)
    } else {
        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)
    }
    $trailingDelta = if ($RightToLeft) {
        [Math]::Abs($HeaderBounds.Left - $CellBounds.Left)
    } else {
        [Math]::Abs($HeaderBounds.Right - $CellBounds.Right)
    }
    [pscustomobject]@{
        Leading = $leadingDelta
        Trailing = $trailingDelta
    }
}

function Assert-ImageHeaderSingleLine($LineHeights, $HeaderScale) {
    $singleLineMaxDip = 24 * $HeaderScale.Text
    $wrapped = @($LineHeights.GetEnumerator() |
        Where-Object { $_.Value -gt $singleLineMaxDip } |
        ForEach-Object { '{0}={1:F1}DIP' -f $_.Key, $_.Value })
    $heights = @($LineHeights.GetEnumerator() |
        Sort-Object Key | ForEach-Object { '{0}={1:F1}DIP' -f $_.Key, $_.Value })
    Write-Host "MEASURED: Images headers single-line limit=$singleLineMaxDip DIP; heights=$($heights -join ', ')."
    if ($wrapped.Count -gt 0) {
        throw "Images headers exceeded one caption line: $($wrapped -join ', '); limit=$singleLineMaxDip DIP."
    }
    Write-Host 'PASS: every ImagesColumn header rendered on one line within the caption-line height limit.'
}

function Assert-InventoryHeaderColumnsAligned($HeaderId, $List, $Row) {
    if ($HeaderId -ceq 'ImageInventoryHeader') {
        $script:imageHeaderLineHeights = @{}
        $imageHeaderLineHeights = @{}
        $headerScale = Get-NativeScale
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::Text)
        $texts = @($Row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
        if ($texts.Count -lt 5) {
            $rowId = if ($Row) { [string]$Row.Current.AutomationId } else { '<missing>' }
            $rowName = if ($Row) { [string]$Row.Current.Name } else { '<missing>' }
            [Console]::Error.WriteLine("InventoryHeaderRowCellsFailed; Header=$HeaderId; RowId=$rowId; RowName=$rowName; TextCount=$($texts.Count)")
            throw "Images inventory row did not expose the five expected text cells; Header=$HeaderId; TextCount=$($texts.Count)."
        }
    }
    switch ($HeaderId) {
        'ContainerInventoryHeader' {
            $cells = @(
                @{ Header = 'ContainersColumnContainer';
                   Prefix = 'ContainerNameCell_'; Label = 'Container' },
                @{ Header = 'ContainersColumnState';
                   Prefix = 'ContainerStateCell_'; Label = 'State' },
                @{ Header = 'ContainersColumnPorts';
                   Prefix = 'ContainerPortsCell_'; Label = 'Ports' },
                @{ Header = 'ContainersColumnActions';
                   Prefix = 'ContainerActionsCell_'; Label = 'Actions' }
            )
        }
        'ImageInventoryHeader' {
            $cells = @(
                @{ Header = 'ImagesColumnRepository';
                   Prefix = 'ImageRepositoryCell_'; Label = 'Repository' },
                @{ Header = 'ImagesColumnTag';
                   Prefix = 'ImageTagCell_'; Label = 'Tag' },
                @{ Header = 'ImagesColumnId';
                   Prefix = 'ImageIdCell_'; Label = 'ID' },
                @{ Header = 'ImagesColumnCreated';
                   Prefix = 'ImageCreatedCell_'; Label = 'Created' },
                @{ Header = 'ImagesColumnSize';
                   Prefix = 'ImageSizeCell_'; Label = 'Size' },
                @{ Header = 'ImagesColumnUsage';
                   Prefix = 'ImageUsageCell_'; Label = 'Usage' },
                @{ Header = 'ImagesColumnActions';
                   Prefix = 'ImagesRowActions_'; Label = 'Actions' }
            )
        }
        'VolumeInventoryHeader' {
            $cells = @(
                @{ Header = 'VolumesColumnName';
                   Prefix = 'VolumesNameCell_'; Label = 'Name' },
                @{ Header = 'VolumesColumnDriver';
                   Prefix = 'VolumesDriverCell_'; Label = 'Driver' },
                @{ Header = 'VolumesColumnScope';
                   Prefix = 'VolumesScopeCell_'; Label = 'Scope' },
                @{ Header = 'VolumesColumnMountpoint';
                   Prefix = 'VolumesMountpointCell_'; Label = 'Mountpoint' },
                @{ Header = 'VolumesColumnSize';
                   Prefix = 'VolumesSizeCell_'; Label = 'Size' },
                @{ Header = 'VolumesColumnActions';
                   Prefix = 'VolumesRowActionsCell_';
                   DetailsCell = Find-DescendantByIdPrefix $Row 'VolumesRowDetails_';
                   MoreCell = Find-DescendantByIdPrefix $Row 'VolumesRowActions_'; Label = 'Actions' }
            )
        }
        default { throw "No inventory column map exists for $HeaderId." }
    }

    foreach ($column in $cells) {
        if ($column.Prefix) {
            $column.Cell = Wait-ForUi {
                Find-DescendantByIdPrefix $Row $column.Prefix
            } "$($column.Label) inventory row cell"
        }
        $header = Wait-ForUi { By-Id $column.Header } "$($column.Label) inventory column header"
        if (-not $column.Cell) {
            $diagnosticHeader = ([string] $HeaderId) -replace '[\r\n;]', ' '
            $diagnosticLabel = ([string] $column.Label) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine(
                "InventoryHeaderCellMissing; Header=$diagnosticHeader; Label=$diagnosticLabel")
            throw "$($column.Label) inventory row cell was not realized."
        }
        Assert-VisibleBounds $header $window.Current.BoundingRectangle "$($column.Label) inventory column header"
        Assert-VisibleBounds $column.Cell $List.Current.BoundingRectangle "$($column.Label) inventory row cell"
        $headerBounds = $header.Current.BoundingRectangle
        $cellBounds = $column.Cell.Current.BoundingRectangle
        $edgeDeltas = Get-InventoryHeaderEdgeDeltas $headerBounds $cellBounds
        $leadingDelta = $edgeDeltas.Leading
        $trailingDelta = $edgeDeltas.Trailing
        if ($leadingDelta -gt 2 -or $trailingDelta -gt 2) {
            $diagnosticHeader = ([string] $HeaderId) -replace '[\r\n;]', ' '
            $diagnosticLabel = ([string] $column.Label) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine(
                "InventoryHeaderAlignmentFailed; Header=$diagnosticHeader; Label=$diagnosticLabel; LeadingDelta=$leadingDelta; TrailingDelta=$trailingDelta; HeaderBounds=$headerBounds; CellBounds=$cellBounds; Direction=$(if ($RightToLeft) { 'RightToLeft' } else { 'LeftToRight' })")
            throw "$($column.Label) header and row differ by leading=$leadingDelta and trailing=$trailingDelta DIP."
        }

        if ($HeaderId -ceq 'ImageInventoryHeader') {
            $script:imageHeaderLineHeights[$column.Header] = $headerBounds.Height
            $imageHeaderLineHeights[$column.Header] =
                $headerBounds.Height / $headerScale.Rasterization
        }

        if ($column.ContainsKey('DetailsCell')) {
            if (-not $column.DetailsCell -or -not $column.MoreCell) {
                throw "$($column.Label) inventory row actions were not realized."
            }
            $detailsBounds = $column.DetailsCell.Current.BoundingRectangle
            $moreBounds = $column.MoreCell.Current.BoundingRectangle
            if ($RightToLeft -and $detailsBounds.Left -lt $moreBounds.Right - 2) {
                [Console]::Error.WriteLine(
                    "InventoryActionsOrderFailed; Header=$HeaderId; Direction=RightToLeft; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds")
                throw 'Details must sit to the right of More in a right-to-left inventory row.'
            }
            if (-not $RightToLeft -and $detailsBounds.Right -gt $moreBounds.Left + 2) {
                [Console]::Error.WriteLine(
                    "InventoryActionsOrderFailed; Header=$HeaderId; Direction=LeftToRight; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds")
                throw 'Details must sit to the left of More in a left-to-right inventory row.'
            }
            Write-Host "MEASURED: Inventory actions; Header=$HeaderId; HeaderBounds=$headerBounds; CellBounds=$cellBounds; DetailsBounds=$detailsBounds; MoreBounds=$moreBounds"
        }
    }

    if ($HeaderId -ceq 'ImageInventoryHeader') {
        $oneLineHeight = ($script:imageHeaderLineHeights.Values | Measure-Object -Minimum).Minimum
        $wrapped = @($script:imageHeaderLineHeights.GetEnumerator() |
            Where-Object { $_.Value -gt $oneLineHeight + 1 } |
            ForEach-Object { "$($_.Key)=$($_.Value)" })
        if ($wrapped.Count -gt 0) {
            throw "Images headers did not stay on one caption line: $($wrapped -join ', '); baseline=$oneLineHeight."
        }
        Assert-ImageHeaderSingleLine $imageHeaderLineHeights $headerScale
        $script:imageHeaderLineHeights = $null
    }
}

function Assert-H2cSelectedContainerHeaderAlignment([string] $Context) {
    try {
        $list = Wait-ForUi { By-Id 'ContainerInventory' } "$Context selected container inventory"
        $row = Wait-ForUi { Find-RowByText $list 'smoke-web' } "$Context selected container row"
        Assert-VisibleBounds $row $list.Current.BoundingRectangle "$Context selected container row"
        $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $candidate = Find-RowByText $list 'smoke-web'
            if ($candidate -and $candidate.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) {
                $candidate
            }
        } "$Context container row selection"
        $row = Wait-ForUi {
            Find-RowByText $list 'smoke-web'
        } "$Context selected container row after selection"
        Assert-InventoryHeaderColumnsAligned 'ContainerInventoryHeader' $list $row
    }
    catch {
        $marker = if ($Context -eq 'Maximize') {
            'H2cMaximizeContainerHeaderFailed'
        } else {
            'H2cMinimumSizeContainerHeaderFailed'
        }
        [Console]::Error.WriteLine("$marker; Context=$Context; Error=$($_.Exception.Message)")
        throw
    }
    Write-Host "PASS: $Context selected container row headers align within 2 DIP."
}

function Assert-PinnedInventory([string] $Label, [string] $HeaderId, [string] $ListId) {
    $list = Wait-ForUi { By-Id $ListId } "$Label inventory list"
    $header = Wait-ForUi { By-Id $HeaderId } "$Label pinned inventory header"
    Assert-VisibleBounds $header $window.Current.BoundingRectangle "$Label pinned inventory header"
    $before = $header.Current.BoundingRectangle
    $scroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    if (-not $scroll.Current.VerticallyScrollable) {
        throw "$Label inventory did not overflow its sole inventory scrollport."
    }
    $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 50)
    $null = Wait-ForStableOffset $ListId
    $midpoint = Wait-ForUi {
        try {
            $currentList = By-Id $ListId
            if (-not $currentList) { return }
            $currentViewport = $currentList.Current.BoundingRectangle
            $centerY = $currentViewport.Top + $currentViewport.Height / 2
            $currentRow = Get-ListItems $currentList |
                Where-Object { Test-VisibleBounds $_ $currentViewport } |
                Sort-Object {
                    $bounds = $_.Current.BoundingRectangle
                    [Math]::Abs($bounds.Top + $bounds.Height / 2 - $centerY)
                } | Select-Object -First 1
            if ($currentRow) {
                [pscustomobject]@{
                    List = $currentList
                    Viewport = $currentViewport
                    Row = $currentRow
                }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } "$Label fully visible row after scrolling to its midpoint"
    $list = $midpoint.List
    $viewport = $midpoint.Viewport
    $row = $midpoint.Row
    $after = (Wait-ForUi { By-Id $HeaderId } "$Label header after scrolling").Current.BoundingRectangle
    if ([Math]::Abs($before.Top - $after.Top) -gt 2 -or $after.Bottom -gt $viewport.Top + 2) {
        throw "$Label header moved into or away from its pinned position while rows scrolled."
    }
    Assert-InventoryHeaderColumnsAligned $HeaderId $list $row
    Write-Host "PASS: $Label column header stayed pinned and aligned at the midpoint of the virtualized list."
}

function Assert-CompactUnknownImageUsage($List) {
    $viewport = $List.Current.BoundingRectangle
    $rows = @(Get-ListItems $List | Where-Object {
        $bounds = $_.Current.BoundingRectangle
        (Test-VisibleBounds $_ $viewport) -and
            $bounds.Top -gt $viewport.Top + 4 -and
            $bounds.Bottom -lt $viewport.Bottom - 4
    })
    if ($rows.Count -lt 2) { throw 'Not enough visible image rows to prove uniform unknown-usage height.' }
    $heights = @($rows | ForEach-Object { $_.Current.BoundingRectangle.Height })
    if ((($heights | Measure-Object -Maximum).Maximum - ($heights | Measure-Object -Minimum).Minimum) -gt 1) {
        [Console]::Error.WriteLine(
            "ImageUsageRowHeightsFailed; Count=$($heights.Count); Heights=$($heights -join ',')")
        throw "Unknown image usage produced mixed row heights: $($heights -join ', ')."
    }
    $usage = Wait-ForUi {
        Get-ListItems $List | ForEach-Object {
            Find-DescendantByIdPrefix $_ 'ImageUsage_'
        } | Where-Object { $_ } | Select-Object -First 1
    } 'one compact unknown image usage badge'
    if ($usage.Current.Name -cne 'Usage unknown') {
        throw "Unknown image usage displayed '$($usage.Current.Name)' instead of 'Usage unknown'."
    }
    $help = 'Image identity could not be resolved unambiguously.'
    if ($usage.Current.HelpText -cne $help) {
        throw "Unknown image usage help was '$($usage.Current.HelpText)', expected '$help'."
    }
    $row = $rows[0]
    $repository = Find-DescendantByExactName $row (
        (Get-RowTexts $row | Where-Object { $_ -match '^smoke-\d{4}$' } | Select-Object -First 1))
    if (-not $repository -or $usage.Current.BoundingRectangle.Height -gt
        $repository.Current.BoundingRectangle.Height + 8) {
        throw 'Unknown image usage wrapped beyond one compact text line.'
    }
    Write-Host 'PASS: unknown image usage is one-line Usage unknown with localized help and uniform row height.'
}

function Assert-InventoryHeaderHidden([string] $Destination) {
    $headers = @{
        Containers = 'ContainerInventoryHeader'
        Images = 'ImageInventoryHeader'
        Volumes = 'VolumeInventoryHeader'
    }
    if (-not $headers.ContainsKey($Destination)) { return }
    if (By-Id $headers[$Destination]) {
        throw "$Destination inventory header is visible without a populated inventory."
    }
}

function Assert-LargeInventory {
    $item = Wait-ForUi { By-Id 'NavigateContainers' } 'the Containers navigation item'
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Open-SessionFlyout
    $pickerNow = By-Id 'SessionPicker'
    if (-not ($pickerNow -and $pickerNow.Current.IsEnabled)) { Invoke-Button 'DiscoverButton' }
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ContainerCaption '1,000 of 1,000 containers' 'thousand-container count'
    $script:phase = 'footer snapshot assertion'
    Assert-FooterSnapshotText 'LargeInventory'
    $list = Assert-InventoryViewport 'ContainerInventory'

    if ($MinimumSize) {
        foreach ($toolbarTheme in 'Light', 'Dark') {
            Set-DialogAppearance $toolbarTheme
            (Wait-ForUi { By-Id 'NavigateContainers' } "$toolbarTheme Containers navigation").
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            $null = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $title -and $title.Current.Name -eq 'Containers' -and
                    $title.Current.ItemStatus.Contains(";Theme=$toolbarTheme;")
            } "$toolbarTheme connected Containers toolbar"
            Assert-ContainerToolbarAlignment $toolbarTheme
            if ($EvidenceDirectory) {
                Save-DetailsScreenshot "containers-toolbar-$($toolbarTheme.ToLowerInvariant())"
            }
        }
        Set-DialogAppearance 'Light'
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation after toolbar alignment').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    }

    $script:phase = 'large inventory filter timing'
    $containerFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ContainerFilter.AutomationProperties.Name')
    $filter = Wait-ForUi { Get-FilterEdit 'ContainerFilter' $containerFilterName } `
        'the container filter edit'
    $count = Wait-ForUi { By-Id 'ContainersInventoryCount' } 'the container inventory caption'
    Assert-FilterStep $list $filter $count 'smoke-web-05' '100 of 1,000 containers' 'smoke-web-0500'
    Assert-FilterStep $list $filter $count 'smoke-web-0999' '1 of 1,000 containers' 'smoke-web-0999'
    $filter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('no-container-matches-this')
    $null = Wait-ForUi { By-Id 'ContainersClearFilters' } 'the Containers Clear filters action'
    Invoke-Button 'ContainersClearFilters'
    $null = Wait-ContainerCaption '1,000 of 1,000 containers' 'container caption after Clear filters'
    $null = Wait-ForUi { Find-RowByText $list 'smoke-web-0000' } 'container rows after Clear filters'
    Assert-FocusWithin 'ContainerFilter' 'focus returned to the container filter after Clear filters'
    Assert-Calls 2 $connectedTrace
    $visibleRows = @(Get-RealizedListItems $list)
    if ($visibleRows.Count -lt 2) { throw 'Large inventory did not realize two rows for multi-selection.' }
    $visibleRows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $visibleRows[1].GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection()
    $selectionCount = Wait-ForUi { By-Id 'ContainerSelectionCount' } 'two-row container selection count'
    if ($selectionCount.Current.Name -cne '2 selected') {
        throw "Multi-selection count was '$($selectionCount.Current.Name)' instead of '2 selected'."
    }
    Save-DetailsScreenshot 'containers-multi-selection'
    Invoke-Button 'ContainerClearSelection'
    $null = Wait-ForUi { -not (By-Id 'ContainerSelectionCount') } 'multi-selection cleared'
    $script:largeInventoryRowAuditFailure = $null
    try {
        $realizedRows = Wait-ForUi {
            try {
                $rows = @(Get-RealizedListItems $list)
                $rowHeightThreshold = Get-InventoryRowHeightThreshold $rows
                if ($rows.Count -lt 2) {
                    $reason = "Expected at least two realized container rows; found $($rows.Count)."
                    if (-not $script:largeInventoryRowAuditFailure -or
                        $script:largeInventoryRowAuditFailure.Reason -ne $reason) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $null; Visible = $null; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $null $null $list $reason $rowHeightThreshold
                    }
                    return
                }
                $fullyVisibleRows = @($rows | Where-Object {
                    (Test-VisibleBounds $_ $list.Current.BoundingRectangle) -and
                        $_.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
                })
                if ($fullyVisibleRows.Count -eq 0) {
                    $reason = 'No fully visible rows meet the viewport and full-height requirements.'
                    if (-not $script:largeInventoryRowAuditFailure -or
                        $script:largeInventoryRowAuditFailure.Reason -ne $reason -or
                        $script:largeInventoryRowAuditFailure.RowHeightThreshold -ne $rowHeightThreshold) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $null; Visible = $false; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $null $false $list $reason $rowHeightThreshold
                    }
                    return
                }
                $unexpected = @($rows | Where-Object {
                    $row = $_
                    $itemId = [string]$row.Current.AutomationId
                    $rowFullyVisible = Test-VisibleBounds $row $list.Current.BoundingRectangle
                    if ($rowFullyVisible) {
                        $rowFullyVisible = $row.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
                    }
                    $details = if ($rowFullyVisible) {
                        Find-DescendantByIdPrefix $row 'ContainerDetails_'
                    }
                    else {
                        Find-DescendantByIdPrefix $row 'ContainerDetails_' -IncludeOffscreen
                    }
                    $reason = $null
                    if (-not $itemId.StartsWith('ContainerRow_', [System.StringComparison]::Ordinal)) {
                        $reason = 'Row AutomationId is missing the ContainerRow_ prefix.'
                    }
                    elseif (-not $details) {
                        $reason = if ($rowFullyVisible) {
                            'Visible row does not expose an on-screen ContainerDetails_ action.'
                        }
                        else {
                            'Partly visible or offscreen row does not structurally expose a ContainerDetails_ action.'
                        }
                    }
                    if ($reason -and (-not $script:largeInventoryRowAuditFailure -or
                        ($rowFullyVisible -and -not $script:largeInventoryRowAuditFailure.Visible))) {
                        $script:largeInventoryRowAuditFailure = [pscustomobject]@{
                            Row = $row; Visible = $rowFullyVisible; RowHeightThreshold = $rowHeightThreshold; Reason = $reason
                        }
                        Write-RowAuditFailure $row $rowFullyVisible $list $reason $rowHeightThreshold
                    }
                    $reason
                })
                if ($unexpected) { return }
                $rows
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) {
                    Write-RowAuditFailure $null $null $list 'Row audit evaluation failed unexpectedly.' $null
                    throw
                }
            }
        } 'every realized ContainerInventory ListItem to expose a container Details action'
    }
    catch {
        $failure = $script:largeInventoryRowAuditFailure
        if ($failure) {
            Write-RowAuditFailure $failure.Row $failure.Visible $list $failure.Reason $failure.RowHeightThreshold
        }
        else {
            Write-RowAuditFailure $null $null $list 'Timed out before the row audit could be evaluated.' $null
        }
        throw
    }
    finally {
        $script:largeInventoryRowAuditFailure = $null
    }
    $rowHeightThreshold = Get-InventoryRowHeightThreshold $realizedRows
    $fullyVisibleRows = @($realizedRows | Where-Object {
        (Test-VisibleBounds $_ $list.Current.BoundingRectangle) -and
            $_.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
    })
    if ($fullyVisibleRows.Count -eq 0) {
        $reason = 'No fully visible rows meet the viewport and full-height requirements.'
        Write-RowAuditFailure $null $false $list $reason $rowHeightThreshold
        throw 'Realized container row audit failed.'
    }
    $rowDetailIds = @($realizedRows | ForEach-Object {
        $row = $_
        $rowFullyVisible = Test-VisibleBounds $row $list.Current.BoundingRectangle
        if ($rowFullyVisible) {
            $rowFullyVisible = $row.Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        }
        $details = if ($rowFullyVisible) {
            Find-DescendantByIdPrefix $row 'ContainerDetails_'
        }
        else {
            Find-DescendantByIdPrefix $row 'ContainerDetails_' -IncludeOffscreen
        }
        if (-not $details) {
            Write-RowAuditFailure $row $rowFullyVisible $list 'A realized container row no longer exposes its ContainerDetails_ action.' $rowHeightThreshold
            throw 'Realized container row audit failed.'
        }
        $details.Current.AutomationId
    })
    if ($rowDetailIds.Count -lt 2) {
        $firstRowFullyVisible = (Test-VisibleBounds $realizedRows[0] $list.Current.BoundingRectangle) -and
            $realizedRows[0].Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        Write-RowAuditFailure $realizedRows[0] $firstRowFullyVisible $list "Expected at least two row action ids; found $($rowDetailIds.Count)." $rowHeightThreshold
        throw 'Realized container row audit failed.'
    }
    $distinctRowIds = @($rowDetailIds | Sort-Object -Unique).Count
    if ($distinctRowIds -ne $rowDetailIds.Count) {
        $duplicateCount = $rowDetailIds.Count - $distinctRowIds
        $firstRowFullyVisible = (Test-VisibleBounds $realizedRows[0] $list.Current.BoundingRectangle) -and
            $realizedRows[0].Current.BoundingRectangle.Height -ge ($rowHeightThreshold - 1.0)
        Write-RowAuditFailure $realizedRows[0] $firstRowFullyVisible $list "Found $duplicateCount duplicate row action AutomationId value(s)." $rowHeightThreshold
        throw 'Realized container row action AutomationIds are not unique.'
    }
    Assert-PinnedInventory 'Containers' 'ContainerInventoryHeader' 'ContainerInventory'
    Write-Host 'PASS: filtering 1,000 containers stayed responsive and ran no runtime read.'

    $script:phase = 'containers unchanged refresh retention'
    Assert-RefreshRetention 'Containers' 'ContainerInventory' '^smoke-web-\d{4}$' { By-Id 'RefreshButton' } `
        4 "$connectedTrace,gate:Inventory,info,containers,images" 'ContainerInspectorName' '1,000 of 1,000 containers'

    $script:phase = 'containers mouse refresh retention'
    Assert-RefreshRetention 'Containers mouse' 'ContainerInventory' '^smoke-web-\d{4}$' { By-Id 'RefreshButton' } `
        6 "$connectedTrace,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images" `
        'ContainerInspectorName' '1,000 of 1,000 containers' -FocusRefreshButton

    $script:phase = 'images unchanged refresh retention'
    Select-Navigation 'NavigateImages' 'Images navigation after containers refresh retention'
    $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Images' } 'the Images page'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    Assert-ImageRealizedRowMinimum $imageList 2 'LargeInventory Images'
    Assert-PinnedInventory 'Images' 'ImageInventoryHeader' 'ImageInventory'
    Assert-CompactUnknownImageUsage (By-Id 'ImageInventory')
    $largeImageTrace = "$connectedTrace,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images,gate:Inventory,info,containers,images"
    Assert-RefreshRetention 'Images' 'ImageInventory' '^smoke-\d{4}$' { By-Id 'ImagesRefreshButton' } `
        8 $largeImageTrace $null $null
    $imageFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'ImagesSearch.AutomationProperties.Name')
    $imageFilter = Wait-ForUi { Get-FilterEdit 'ImagesSearch' $imageFilterName } `
        'the Images filter edit for Clear filters'
    $imageFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-image-matches-this')
    $null = Wait-ForUi { By-Id 'ImagesClearFilters' } 'the Images Clear filters action'
    Invoke-Button 'ImagesClearFilters'
    $null = Wait-ForUi { Find-RowByText (By-Id 'ImageInventory') 'smoke-0000' } 'image rows after Clear filters'
    Assert-FocusWithin 'ImagesSearch' 'focus returned to the Images filter after Clear filters'
    Assert-Calls 8 $largeImageTrace
}

function Wait-ForStableHeight([scriptblock] $Measure, [string] $Description, [scriptblock] $Extra = { $true }) {
    $script:lastHeight = -1.0
    $null = Wait-ForUi {
        $height = & $Measure
        if ($null -eq $height) {
            $script:lastHeight = -1.0
            return
        }
        $stable = [Math]::Abs($height - $script:lastHeight) -lt 0.5
        $script:lastHeight = $height
        if ((& $Extra $height) -and $stable) { $true }
    } $Description
    $script:lastHeight
}

function Set-MinimumWindow {
    $script:phase = 'minimum window resize'
    $before = $window.Current.BoundingRectangle
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized.' }
    $transform.Resize(1, 1)
    $script:previousBounds = [System.Windows.Rect]::Empty
    try {
        $null = Wait-ForUi {
            $now = $window.Current.BoundingRectangle
            $same = $now -eq $script:previousBounds
            $script:previousBounds = $now
            $now.Width -le $before.Width -and $now.Height -le $before.Height -and
                ($now.Width -lt $before.Width -or $now.Height -lt $before.Height) -and $same
        } 'the window to settle at its minimum size'
    }
    catch {
        [Console]::Error.WriteLine("MinimumSize resize failed; before=$before; after=$($window.Current.BoundingRectangle)")
        throw
    }
    $after = $window.Current.BoundingRectangle
    $ratio = $after.Width / $after.Height
    if ([Math]::Abs($ratio / (900 / 640) - 1) -gt 0.03) {
        [Console]::Error.WriteLine("MinimumSize ratio mismatch; before=$before; after=$after; ratio=$ratio")
        throw 'The resized window does not match the 900 x 640 minimum aspect ratio.'
    }
    Write-Host ('MEASURED: minimum window bounds={0} (before={1}; ratio={2:F3}; expected 1.406)' -f $after, $before, $ratio)

    Assert-TitleBarCaptionAlignment 'minimum size'
    $buttonCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)
    $captions = @($window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $buttonCondition) |
        Where-Object { $_.Current.Name -in 'Minimize', 'Maximize', 'Restore', 'Close' })
    foreach ($caption in $captions) {
        $captionName = Get-UiDiagnosticValue { $caption.Current.Name }
        $captionBounds = Get-UiDiagnosticValue { $caption.Current.BoundingRectangle }
        Write-Host "MEASURED: caption $captionName bounds=$captionBounds"
    }
    if (-not $captions) { Write-Host 'MEASURED: caption buttons not exposed to UIA' }
}

function Test-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
    # One physical pixel of tolerance absorbs DPI rounding between sibling rectangles.
    -not $Inner.IsEmpty -and $Inner.Width -gt 0 -and $Inner.Height -gt 0 -and
        $Inner.Left -ge $Outer.Left - 1 -and $Inner.Top -ge $Outer.Top - 1 -and
        $Inner.Right -le $Outer.Right + 1 -and $Inner.Bottom -le $Outer.Bottom + 1
}

function Get-ScrollViewport($Element) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $parent = $walker.GetParent($Element)
    while ($parent -and -not [System.Windows.Automation.Automation]::Compare($parent, $window)) {
        $hasScroll = $null
        $isViewer = $parent.Current.ClassName -eq 'ScrollViewer' -or
            $parent.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)
        if ($isViewer) { return $parent }
        $parent = $walker.GetParent($parent)
    }
    return $null
}

function Get-ViewportChain($Element, [scriptblock] $Reacquire, [string] $Label = 'viewport chain') {
    $candidate = $Element
    for ($attempt = 1; $attempt -le 2; $attempt++) {
        try {
            # Intersection of the window and every ancestor scroll viewport, plus those viewers (nearest first).
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            $rect = $window.Current.BoundingRectangle
            $viewers = [System.Collections.Generic.List[object]]::new()
            $parent = $walker.GetParent($candidate)
            while ($parent -and -not [System.Windows.Automation.Automation]::Compare($parent, $window)) {
                $hasScroll = $null
                if ($parent.Current.ClassName -eq 'ScrollViewer' -or
                    $parent.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)) {
                    $viewers.Add($parent)
                    $rect = [System.Windows.Rect]::Intersect($rect, $parent.Current.BoundingRectangle)
                }
                $parent = $walker.GetParent($parent)
            }
            return [pscustomobject]@{ Element = $candidate; Rect = $rect; Viewers = $viewers }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            if ($attempt -eq 2) {
                $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
                $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
                [Console]::Error.WriteLine("ViewportWalkFailed; Label=$diagnosticLabel; Phase=$diagnosticPhase")
                throw
            }
            $retryLabel = ([string] $Label) -replace '[\r\n;]', ' '
            $retryPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            Write-Host "NOTE: ViewportWalkRetry; Label=$retryLabel; Phase=$retryPhase"
            Start-Sleep -Milliseconds 100
            if ($Reacquire) {
                try {
                    $replacement = & $Reacquire
                    if ($replacement) { $candidate = $replacement }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            }
        }
    }
}

function Wait-InViewport([scriptblock] $Find, [string] $Description, [switch] $PreserveFocus) {
    # Window bounds alone do not prove visibility: an ancestor ScrollViewer can clip the control.
    $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $previous = $null
    $stableCount = 0
    $state = 'element not found'
    $detail = 'no element'
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        $element = & $Find
        if ($element) {
            if ($element.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                $element.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
            }
            if (-not $PreserveFocus -and $element.Current.IsKeyboardFocusable) {
                $element.SetFocus()
            }
            $chain = Get-ViewportChain $element { & $Find } $Description
            $element = $chain.Element
            $bounds = $element.Current.BoundingRectangle
            $detail = "IsOffscreen=$($element.Current.IsOffscreen); Bounds=$bounds; Viewport=$($chain.Rect)"
            if (-not $element.Current.IsOffscreen -and (Test-RectInside $bounds $chain.Rect)) {
                if ($previous -and $previous.Equals($bounds)) { $stableCount++ } else { $stableCount = 1 }
                $previous = $bounds
                $state = 'settling'
                if ($stableCount -ge 3) {
                    Start-Sleep -Milliseconds 300
                    return $element
                }
            } else {
                $previous = $null
                $stableCount = 0
                $state = 'clipped'
                $viewer = $chain.Viewers | Where-Object { -not (Test-RectInside $bounds $_.Current.BoundingRectangle) } |
                    Select-Object -First 1
                $hasScroll = $null
                if ($viewer -and $viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $hasScroll)) {
                    $scroll = $hasScroll
                    $view = $viewer.Current.BoundingRectangle
                    if ($scroll.Current.VerticallyScrollable) {
                        if ($bounds.Bottom -gt $view.Bottom) {
                            $amount = if ($bounds.Bottom - $view.Bottom -gt $view.Height / 2) { 'LargeIncrement' } else { 'SmallIncrement' }
                            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::$amount)
                        } elseif ($bounds.Top -lt $view.Top) {
                            $amount = if ($view.Top - $bounds.Top -gt $view.Height / 2) { 'LargeDecrement' } else { 'SmallDecrement' }
                            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::$amount)
                        }
                    }
                    if ($scroll.Current.HorizontallyScrollable) {
                        if ($bounds.Right -gt $view.Right) {
                            $amount = if ($bounds.Right - $view.Right -gt $view.Width / 2) { 'LargeIncrement' } else { 'SmallIncrement' }
                            $scroll.ScrollHorizontal([System.Windows.Automation.ScrollAmount]::$amount)
                        } elseif ($bounds.Left -lt $view.Left) {
                            $amount = if ($view.Left - $bounds.Left -gt $view.Width / 2) { 'LargeDecrement' } else { 'SmallDecrement' }
                            $scroll.ScrollHorizontal([System.Windows.Automation.ScrollAmount]::$amount)
                        }
                    }
                }
            }
        } else {
            $previous = $null
            $stableCount = 0
        }
        Start-Sleep -Milliseconds 100
    }
    [Console]::Error.WriteLine("ViewportWaitFailed; State=$state; $detail; Target=$Description")
    throw "$Description must settle with positive, on-screen bounds wholly inside its viewport."
}

function Measure-Reachability($Element, [string] $Destination, [string] $State, $Scrolled, [ref] $ScrolledCount) {
    $types = [System.Windows.Automation.ControlType]
    # Keep the enumerated AutomationElement reference: AutomationId values are not unique in WinUI templates.
    $current = $Element.Current
    if (-not $current.IsEnabled) { return [pscustomobject]@{ Outcome = 'skipped' } }
    # Caption buttons are system chrome owned by the window frame, not by PodWin UI.
    if ($current.ControlType -eq $types::Button -and $current.Name -in 'Minimize', 'Maximize', 'Restore', 'Close' -and
        $current.AutomationId -eq '' -and $current.ClassName -ne 'Button') { return [pscustomobject]@{ Outcome = 'skipped' } }
    # ScrollBar RepeatButtons are template parts whose reachability is covered by ScrollPattern.
    if ($current.ControlType -eq $types::Button) {
        $parent = $null
        try { $parent = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($Element) } catch { }
        if ($parent -and $parent.Current.ControlType -eq $types::ScrollBar) { return [pscustomobject]@{ Outcome = 'skipped' } }
    }
    $windowRect = $window.Current.BoundingRectangle
    $chain = Get-ViewportChain $Element
    $viewportRect = $chain.Rect
    $bounds = $current.BoundingRectangle
    $reachable = (-not $current.IsOffscreen) -and (Test-RectInside $bounds $viewportRect)
    if (-not $reachable -and $chain.Viewers.Count) {
        # Record each viewer's original offsets once, before any scrolling.
        foreach ($viewer in $chain.Viewers) {
            $known = $false
            foreach ($entry in $Scrolled) { if ([System.Windows.Automation.Automation]::Compare($entry.Viewer, $viewer)) { $known = $true; break } }
            if ($known) { continue }
            $pattern = $null
            if ($viewer.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) {
                $info = $pattern.Current
                $Scrolled.Add([pscustomobject]@{
                    Viewer = $viewer; Pattern = $pattern
                    Horizontal = $info.HorizontalScrollPercent; Vertical = $info.VerticalScrollPercent
                    HorizontallyScrollable = $info.HorizontallyScrollable; VerticallyScrollable = $info.VerticallyScrollable })
            }
        }
        $target = $Element
        while (-not $reachable -and $target -and
            -not [System.Windows.Automation.Automation]::Compare($target, $window)) {
            $item = $null
            if (-not $target.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $item)) {
                $target = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($target)
                continue
            }
            $item.ScrollIntoView()
            Start-Sleep -Milliseconds 150
            $ScrolledCount.Value++
            Write-Host ('MEASURED: {0} ({1}) scrolled into view: AutomationId=''{2}''; Name=''{3}''' -f $Destination, $State, $current.AutomationId, $current.Name)


            $chain = Get-ViewportChain $Element
            $viewportRect = $chain.Rect
            $now = $Element.Current
            $bounds = $now.BoundingRectangle
            $reachable = (-not $now.IsOffscreen) -and (Test-RectInside $bounds $viewportRect)
            $target = [System.Windows.Automation.TreeWalker]::ControlViewWalker.GetParent($target)
        }
    }
    $detail = ("AutomationId='{0}'; Name='{1}'; ControlType={2}; Offscreen={3}; Bounds={4}; Viewport={5}; Window={6}" -f
        $current.AutomationId, $current.Name, $current.ControlType.ProgrammaticName, $current.IsOffscreen, $bounds, $viewportRect, $windowRect)
    return [pscustomobject]@{ Outcome = $(if ($reachable) { 'checked' } else { 'failed' }); Detail = $detail }
}

function Assert-ControlReachability([string] $Destination, [string] $State, $Root = $window) {
    $script:phase = "control reachability for $Destination ($State)"
    $types = [System.Windows.Automation.ControlType]
    $any = [System.Windows.Automation.OrCondition]::new([System.Windows.Automation.Condition[]]@(
        foreach ($type in $types::Button, $types::ComboBox, $types::Edit, $types::CheckBox, $types::Hyperlink,
            $types::ListItem, $types::DataItem, $types::RadioButton) {
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
        }))
    $found = @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $any))
    $safetyCap = 5000
    if ($found.Count -gt $safetyCap) {
        [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); enumerated $($found.Count) elements, above the safety cap of $safetyCap.")
        throw "$Destination ($State) enumerated more than $safetyCap controls; reachability cannot be proven."
    }
    $failures = [System.Collections.Generic.List[string]]::new()
    $scrolled = [System.Collections.Generic.List[object]]::new()
    $checked = 0; $skipped = 0; $scrolledIn = [ref] 0; $unreadable = 0
    $restoreErrors = [System.Collections.Generic.List[string]]::new()
    try {
        foreach ($element in $found) {
            $result = $null
            for ($attempt = 1; $attempt -le 2 -and -not $result; $attempt++) {
                try { $result = Measure-Reachability $element $Destination $State $scrolled $scrolledIn }
                catch { if ($attempt -eq 1) { Start-Sleep -Milliseconds 150 } else { $lastError = $_.Exception.Message } }
            }
            if (-not $result) {
                $unreadable++
                $failures.Add("Unreadable element after retry (runtimeId=$($element.GetHashCode())); error=$lastError")
            }
            elseif ($result.Outcome -eq 'skipped') { $skipped++ }
            elseif ($result.Outcome -eq 'checked') { $checked++ }
            else { $checked++; $failures.Add($result.Detail) }
        }
    }
    finally {
        $noScroll = [System.Windows.Automation.ScrollPattern]::NoScroll
        foreach ($entry in $scrolled) {
            try {
                $h = if ($entry.HorizontallyScrollable) { $entry.Horizontal } else { $noScroll }
                $v = if ($entry.VerticallyScrollable) { $entry.Vertical } else { $noScroll }
                $entry.Pattern.SetScrollPercent($h, $v)
            }
            catch { $restoreErrors.Add($_.Exception.Message) }
        }
    }
    if ($restoreErrors.Count) {
        foreach ($restoreError in $restoreErrors) { [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); scroll restore failed: $restoreError") }
        throw "$Destination ($State) could not restore the original scroll offsets."
    }
    Write-Host "MEASURED: $Destination ($State) reachability enumerated=$($found.Count); checked=$checked; skipped=$skipped; unreadable=$unreadable; scrolledIntoView=$($scrolledIn.Value); failures=$($failures.Count)"
    if ($checked + $skipped + $unreadable -ne $found.Count) {
        [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); unaccounted elements: enumerated=$($found.Count); checked=$checked; skipped=$skipped; unreadable=$unreadable")
        throw "$Destination ($State) left enumerated controls unchecked."
    }
    if ($failures.Count) {
        foreach ($failure in $failures) { [Console]::Error.WriteLine("ControlReachabilityFailed; $Destination ($State); $failure") }
        throw "$Destination ($State) has $($failures.Count) interactive control(s) clipped, zero-size, unreadable, or unreachable at the minimum window size."
    }
}

function Measure-PageLayout([string] $Destination, [string] $Sentinel, [switch] $Pseudo) {
    # The Frame has no UIA peer. The page region runs from the bottom of the shell page header (PageDescription, or an open ShellActionNotices block) to the status row.
    # A mid-page sentinel is not a page top, so it is only used for visibility.
    $frame = {
        $description = By-Id 'PageDescription'
        $snapshot = By-Id 'SnapshotText'
        if (-not $description -or -not $snapshot) { return $null }
        $headerBottom = $description.Current.BoundingRectangle.Bottom
        $notices = By-Id 'ShellActionNotices'
        if ($notices) {
            $noticeBounds = $notices.Current.BoundingRectangle
            if (-not $noticeBounds.IsEmpty -and $noticeBounds.Bottom -le $window.Current.BoundingRectangle.Bottom) {
                $headerBottom = [Math]::Max($headerBottom, $noticeBounds.Bottom)
            }
        }
        $snapshot.Current.BoundingRectangle.Top - $headerBottom
    }
    $missingLayoutIds = @(
        @('SnapshotText', [bool](By-Id 'SnapshotText')),
        @($Sentinel, [bool](By-Id $Sentinel)),
        @('SessionStatusButton', [bool](By-Id 'SessionStatusButton'))
    ) | Where-Object { -not $_[1] } | ForEach-Object { $_[0] }
    $missingLayoutIds = @($missingLayoutIds)
    if ($missingLayoutIds.Count) {
        [Console]::Error.WriteLine("LayoutControlsMissing; Destination=$Destination; Missing=$($missingLayoutIds -join ',')")
        throw "$Destination layout controls are missing: $($missingLayoutIds -join ', ')."
    }
    Close-SessionFlyout
    $viewport = $window.Current.BoundingRectangle
    $pageHeight = Wait-ForStableHeight $frame "$Destination page height with the session flyout closed"
    $snapshot = Wait-ForUi { By-Id 'SnapshotText' } "$Destination status row after closing the flyout"
    $sentinelElement = Wait-VisiblePageContent $Destination $Sentinel `
        "$Destination readiness marker after closing the flyout"
    Assert-VisibleBounds $snapshot $viewport "$Destination status row (flyout closed)"
    Assert-VisibleBounds $sentinelElement $viewport "$Destination readiness marker (flyout closed)"
    Assert-ControlReachability $Destination 'flyout-closed'

    # The session controls live in the title-bar flyout; measure that they fit the window instead of the page height.
    Open-SessionFlyout
    Assert-SessionFlyoutFit "$Destination session flyout"
    $flyoutBounds = (Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' }).Current.BoundingRectangle
    if (-not (Test-RectInside $flyoutBounds $viewport)) {
        throw "$Destination SessionFlyout bounds $flyoutBounds are not inside the window $viewport."
    }
    Write-Host "MEASURED: $Destination SessionFlyout bounds=$flyoutBounds; window=$viewport"
    Close-SessionFlyout

    $windowHeight = $viewport.Height
    Write-Host ('MEASURED: {0} page content height={1:F0} ({2:P0}) of window height {3:F0} physical px, flyout closed' -f
        $Destination, $pageHeight, ($pageHeight / $windowHeight), $windowHeight)
    if (-not ($pageHeight / $windowHeight -gt 0.5)) {
        [Console]::Error.WriteLine("MinimumSize gate failed; $Destination pageHeight=$pageHeight; window=$windowHeight")
        throw "$Destination page content does not exceed half the window height."
    }

    Assert-PageDescriptionFit $Destination -Pseudo:$Pseudo
}

function Assert-ContainerToolbarAlignment([string] $Theme) {
    $filter = Wait-ForUi { By-Id 'ContainerFilter' } "$Theme container filter"
    $running = Wait-ForUi { By-Id 'ContainerOnlyRunning' } "$Theme Running only check box"
    $sort = Wait-ForUi { By-Id 'ContainerSort' } "$Theme container sort"
    $refresh = Wait-ForUi { By-Id 'RefreshButton' } "$Theme container refresh"
    $viewport = Wait-ForUi { By-Id 'ContainersPageViewport' } "$Theme Containers page viewport"
    $toolbar = Wait-ForUi { By-Id 'ContainerToolbar' } "$Theme container toolbar"
    Assert-VisibleBounds $toolbar $viewport.Current.BoundingRectangle "$Theme container toolbar at page scroll offset 0"
    $scale = Get-NativeScale
    $tolerance = $scale.Rasterization
    $filterRect = $filter.Current.BoundingRectangle
    $runningRect = $running.Current.BoundingRectangle
    $sortRect = $sort.Current.BoundingRectangle
    $refreshRect = $refresh.Current.BoundingRectangle
    $rightDeltaDip = [Math]::Abs($sortRect.Right - $refreshRect.Right) / $scale.Rasterization
    $leftDeltaDip = [Math]::Abs($runningRect.Left - $filterRect.Left) / $scale.Rasterization
    if ($runningRect.Top -lt $filterRect.Bottom - $tolerance -or
        $rightDeltaDip -gt 1 -or $leftDeltaDip -gt 1) {
        [Console]::Error.WriteLine(
            "ContainerToolbarAlignmentFailed; Theme=$Theme; Filter=$filterRect; Running=$runningRect; Sort=$sortRect; Refresh=$refreshRect; RightDeltaDip=$rightDeltaDip; LeftDeltaDip=$leftDeltaDip")
        throw "The narrow Containers toolbar must align the second row within 1 DIP in $Theme."
    }
    foreach ($control in @(
            @{ Id = 'ContainerFilter'; Element = $filter },
            @{ Id = 'ContainerOnlyRunning'; Element = $running },
            @{ Id = 'ContainerSort'; Element = $sort },
            @{ Id = 'RefreshButton'; Element = $refresh })) {
        Assert-VisibleBounds $control.Element $viewport.Current.BoundingRectangle `
            "$Theme $($control.Id) inside the Containers toolbar viewport"
        Assert-VisibleBounds $control.Element $window.Current.BoundingRectangle `
            "$Theme $($control.Id) inside the minimum-size window"
    }
    Write-Host "MEASURED: $Theme Containers toolbar row-2 left delta=$([Math]::Round($leftDeltaDip, 2)) DIP; right delta=$([Math]::Round($rightDeltaDip, 2)) DIP."
    Write-Host "PASS: $Theme Containers toolbar controls are fully contained in the toolbar viewport at the minimum size."
}

function Assert-MinimumSizeContainerToolbar {
    Select-Navigation 'NavigateContainers' 'minimum-size Containers navigation'
    Open-SessionFlyout
    $picker = Wait-ForUi {
        $element = By-Id 'SessionPicker'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'minimum-size fake session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'minimum-size fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-Calls 0 $startupTrace
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'minimum-size connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ForUi {
        $refresh = By-Id 'RefreshButton'
        if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
    } 'minimum-size connected Containers refresh'
    Assert-ContainerToolbarAlignment 'Light'
    Assert-H2cSelectedContainerHeaderAlignment 'MinimumSize'
}

function Assert-PageDescriptionFit([string] $Destination, [switch] $Pseudo) {
    # PageDescription wraps, so only the lower bound guards against clipping; the full UIA name must match the resource text.
    $description = Wait-ForUi { By-Id 'PageDescription' } "$Destination PageDescription"
    $expected = Get-ExpectedPageDescription $Destination -Pseudo:$Pseudo
    if ($expected -and -not [string]::Equals($description.Current.Name, $expected, [StringComparison]::Ordinal)) {
        throw "$Destination PageDescription name '$($description.Current.Name)' does not equal the expected description '$expected'."
    }
    $descriptionBounds = $description.Current.BoundingRectangle
    $viewportBounds = $window.Current.BoundingRectangle
    Write-Host "MEASURED: $Destination PageDescription bounds=$descriptionBounds; window=$viewportBounds"
    Assert-VisibleBounds $description $viewportBounds "$Destination PageDescription"
    if ($descriptionBounds.Height -le 0) {
        throw "$Destination PageDescription has no rendered height; the description is missing or clipped."
    }
    # Element bounds cannot show a clipped last line, so read the rendered text and each line rectangle via TextPattern.
    $range = $description.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $text = $range.GetText(-1)
    if ($expected -and -not [string]::Equals($text, $expected, [StringComparison]::Ordinal)) {
        throw "$Destination PageDescription TextPattern text '$text' does not equal the expected description '$expected'."
    }
    $lineRects = @($range.GetBoundingRectangles())
    if ($lineRects.Count -eq 0) {
        throw "$Destination PageDescription TextPattern returned no line rectangles; the text did not render."
    }
    foreach ($rect in $lineRects) {
        if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
            throw "$Destination PageDescription line rectangle $rect is empty; the text did not render."
        }
        $null = Assert-RectInside $rect $viewportBounds 2 "$Destination PageDescription line inside the window"
    }
    # The last line has the greatest Top; FindText is unsupported by the WinUI TextBlock provider.
    $lastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
    if ($lastLine.Bottom -gt $descriptionBounds.Bottom + 2) {
        throw "$Destination PageDescription last line bottom $($lastLine.Bottom) is below the description bounds $descriptionBounds; the final words are clipped."
    }
    Write-Host "MEASURED: $Destination PageDescription lines=$(@($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique).Count); lastLineRect=$lastLine"
}

function Assert-DefaultPageDescription([string] $Destination) {
    # Same PageDescription checks as Measure-PageLayout, run at the default window size.
    Assert-PageDescriptionFit $Destination
}

function Get-ExpectedPageDescription([string] $Destination, [switch] $Pseudo) {
    $key = switch ($Destination) {
        'Containers' { 'ShellDescriptionContainers' }
        'Images' { 'ShellDescriptionImages' }
        'Volumes' { 'ShellDescriptionVolumes' }
        'Networks' { 'ShellDescriptionNetworks' }
        'Environment' { 'ShellDescriptionEnvironment' }
        'AgentSandboxes' { 'AgentSandboxesDescription' }
        default { $null }
    }
    if (-not $key) { return $null }
    $text = Get-ResourceValue $key
    if ($Pseudo) { return Get-PseudoText $text }
    return $text
}

function Get-PseudoText([string] $Text) {
    & (Join-Path $PSScriptRoot 'New-PseudoLocale.ps1') -Text $Text
}

function Get-ExpectedUiText([string] $Text) {
    if ($PseudoLocale) { return Get-PseudoText $Text }
    return $Text
}

function Wait-ContainersToolbarScrollState([bool] $Expected) {
    Wait-ForUi {
        $candidate = By-Id 'ContainersPageViewport'
        if (-not $candidate) { return }
        $pattern = $null
        if (-not $candidate.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern)) { return }
        if ($pattern.Current.VerticallyScrollable -eq $Expected) { $candidate }
    } "the Containers controls viewport scroll state $Expected"
}

function Get-HeightOnlyResizePlan(
    [double] $WorkAreaTop, [double] $WorkAreaBottom, [double] $WindowTop,
    [double] $OriginalHeight, [double] $Growth) {
    $workAreaHeight = $WorkAreaBottom - $WorkAreaTop
    $requiredHeight = $OriginalHeight + $Growth
    $requiredBottom = $WindowTop + $requiredHeight
    $canResize = $workAreaHeight -gt 0 -and $WindowTop -ge $WorkAreaTop -and
        $requiredBottom -le $WorkAreaBottom
    $skipMessage = $null
    if (-not $canResize) {
        $skipMessage = "SKIP: Containers height-only resize does not fit in the monitor work area; work-area top={0:F0}px; bottom={1:F0}px; height={2:F0}px; window top={3:F0}px; original height={4:F0}px; required height={5:F0}px." -f
            $WorkAreaTop, $WorkAreaBottom, $workAreaHeight, $WindowTop, $OriginalHeight, $requiredHeight
    }
    [pscustomobject]@{
        CanResize = $canResize
        WorkAreaHeight = $workAreaHeight
        WindowTop = $WindowTop
        OriginalHeight = $OriginalHeight
        RequiredHeight = $requiredHeight
        TargetHeight = $requiredHeight
        RequiredBottom = $requiredBottom
        SkipMessage = $skipMessage
    }
}

function Assert-ContainersToolbarHeightResize {
    $script:phase = 'Containers toolbar height-only resize baseline'
    $original = $window.Current.BoundingRectangle
    # #89 caps the first-run card at half the page row; the capped transition is covered by ResponsiveToolbarTests and ResponsivePageSourceContractTests.
    $null = Wait-ContainersToolbarScrollState $false
    $setupCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the first-run setup card'
    Assert-VisibleBounds $setupCard $window.Current.BoundingRectangle 'first-run setup card before resize'
    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the setup card'
    $accentActions = @(@('FirstRunCheckAgain', 'FirstRunStorageAction', 'FirstRunSessionAction') |
        ForEach-Object { By-Id $_ } |
        Where-Object { $_ -and $_.Current.IsEnabled })
    if ($accentActions.Count -ne 1) {
        throw "The first-run setup card exposed $($accentActions.Count) actions; expected exactly one accent action."
    }
    $action = $accentActions[0]
    $scrollPattern = $null
    if ($action.TryGetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern, [ref]$scrollPattern)) {
        $scrollPattern.ScrollIntoView()
    }
    $null = Wait-ForUi { Test-VisibleBounds $action $window.Current.BoundingRectangle } 'visible first-run setup accent action'
    Assert-VisibleBounds $action $window.Current.BoundingRectangle 'first-run setup accent action'
    Write-Host "PASS: Containers controls viewport is not capped at the minimum height; the setup card is the single CTA surface."

    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $resizePlan = Get-HeightOnlyResizePlan $work.Top $work.Bottom $original.Top $original.Height 200
    if (-not $resizePlan.CanResize) {
        Write-Host $resizePlan.SkipMessage
        return
    }

    $script:phase = 'Containers toolbar height-only resize expanded'
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized for the Containers toolbar check.' }
    $expandedHeight = $resizePlan.TargetHeight
    $transform.Resize($original.Width, $expandedHeight)
    $expanded = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 1 -and
            [Math]::Abs($bounds.Height - $expandedHeight) -le 1) { $bounds }
    } 'the Containers window height-only expansion'
    $null = Wait-ContainersToolbarScrollState $false
    Write-Host ('PASS: Containers controls viewport uncapped after height-only growth to {0:F0}px; width stayed {1:F0}px; VerticallyScrollable=False.' -f $expanded.Height, $expanded.Width)

    $script:phase = 'Containers toolbar height-only resize restored'
    $transform.Resize($original.Width, $original.Height)
    $restored = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $original.Width) -le 1 -and
            [Math]::Abs($bounds.Height - $original.Height) -le 1) { $bounds }
    } 'the Containers window height restoration'
    $null = Wait-ContainersToolbarScrollState $false
    $restoredCard = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the restored first-run setup card'
    Assert-VisibleBounds $restoredCard $window.Current.BoundingRectangle 'first-run setup card after restoration'
    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the Containers connect empty state hidden behind the restored setup card'
    Write-Host ('PASS: Containers controls viewport stays uncapped after height restoration to {0:F0}px; the setup card remains the single CTA surface; VerticallyScrollable=False.' -f $restored.Height)
}

function Assert-PseudoLocaleImageEnvironmentFit {
    $script:phase = 'pseudo image details connection'
    (Open-SessionPickerReady).GetCurrentPattern(
        [System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'pseudo image details fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ConsentPrimaryWithoutSessionFlyout 'pseudo image details connection consent'
    Invoke-Button 'PrimaryButton'

    $script:phase = 'pseudo image details environment'
    Select-Navigation 'NavigateImages' 'pseudo-localized Images navigation'
    $null = Wait-ForUi { By-Id 'ImagesPageReady' } 'pseudo image inventory'
    $imageList = Wait-ForUi { By-Id 'ImageInventory' } 'pseudo image inventory list'
    Assert-ImageRealizedRowMinimum $imageList 1 'Pseudo-locale Images at minimum window size'
    $smokeImage = Wait-ForUi {
        $row = Find-RowByText $imageList 'smoke'
        if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
    } 'pseudo image details image row'
    $smokeRow = Get-SelectionItemFromAncestor $smokeImage 'The pseudo image row'
    $smokeRow.Select()
    Invoke-Button 'ImagesRowActions_' -Prefix
    Invoke-Button 'ImageDetailsAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'pseudo image details tabs'
    Select-DialogTab 'ImageDetailsEnvironmentTab'
    $list = Wait-ForUi { By-Id 'ImageDetailsEnvironmentList' } 'pseudo image environment list'
    $resources = [xml]::new()
    $resources.Load((Join-Path $PSScriptRoot '..\src\PodWin.App\Strings\en-US\Resources.resw'))
    $redactedResource = $resources.SelectSingleNode(
        "/root/data[@name='SensitiveValueRedacted']/value").InnerText
    $expectedMaskedName = 'PATH=' + (& (Join-Path $PSScriptRoot 'New-PseudoLocale.ps1') -Text $redactedResource)
    $masked = Wait-InViewport {
        $value = By-Id 'ImageDetailsEnvironmentValue'
        if ($value -and $value.Current.Name -ceq $expectedMaskedName) { $value }
    } 'the structurally selected masked image environment value' -PreserveFocus
    $maskedBounds = $masked.Current.BoundingRectangle
    $reveal = Wait-InViewport { By-Id 'ImageDetailsReveal' } `
        'the Image details Reveal control in qps-ploc' -PreserveFocus
    Assert-VisibleBounds $masked $list.Current.BoundingRectangle `
        'the masked image environment value in qps-ploc'
    Assert-VisibleBounds $reveal (Get-ViewportChain $reveal).Rect `
        'the Image details Reveal control in qps-ploc'
    $revealBounds = $reveal.Current.BoundingRectangle
    $maskedHeight = $maskedBounds.Height

    Invoke-Button 'ImageDetailsReveal'
    $revealed = Wait-InViewport {
        $value = By-Id 'ImageDetailsEnvironmentValue'
        if ($value -and $value.Current.Name -ceq
            'PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin') {
            $value
        }
    } 'the structurally selected revealed image environment value' -PreserveFocus
    Assert-VisibleBounds $revealed $list.Current.BoundingRectangle `
        'the revealed image environment value in qps-ploc'
    $revealedHeight = $revealed.Current.BoundingRectangle.Height
    if ($revealedHeight -le $maskedHeight) {
        throw 'The long revealed image environment value did not wrap to more than one line in qps-ploc.'
    }
    Write-Host ('MEASURED: qps-ploc image environment masked bounds={0}; Reveal bounds={1}.' -f
        $maskedBounds, $revealBounds)
    Write-Host ("PASS: qps-ploc masked and revealed Image details environment values are fully inside ImageDetailsEnvironmentList; " +
        "the revealed long value wraps from {0:F0}px to {1:F0}px." -f
        $maskedHeight, $revealedHeight)
    Close-Dialog 'pseudo image details' 'ImagesRowActions_' -OpenerPrefix -GoneId 'ImageDetailsTabs'
    Write-Host 'PASS: qps-ploc Image details opened from the row menu, closed, and restored focus to its row menu button.'
}

function Assert-PseudoLocaleUserGuide {
    Open-AboutUserGuide
    $guideText = Wait-ForUi {
        $element = By-Id 'UserGuideText'
        if ($element -and
            -not [string]::IsNullOrWhiteSpace((Read-ElementText $element))) { $element }
    } 'pseudo-localized user guide text'
    $parts = Get-DialogParts
    if (-not $parts -or $parts.Root.Current.Name -notmatch '^\[.+~\]$') {
        throw 'The user guide dialog did not load pseudo-localized resources.'
    }
    foreach ($paneId in @('UserGuideFilter', 'UserGuideSections', 'UserGuideText')) {
        Assert-VisibleBounds (Wait-ForUi {
            By-Id $paneId
        } "pseudo guide $paneId") $window.Current.BoundingRectangle "pseudo guide $paneId"
    }
    $sections = By-Id 'UserGuideSections'
    $gettingStarted = Find-DescendantByExactName $sections 'Getting started'
    if (-not $gettingStarted) { throw 'The user guide Getting started section is missing.' }
    $gettingStarted.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $guideText = Wait-ForUi {
        $element = By-Id 'UserGuideText'
        if ($element -and
            (Read-ElementText $element).StartsWith(
                '• Platform:', [StringComparison]::Ordinal)) { $element }
    } 'pseudo guide list and paragraph content'
    $document = $guideText.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $body = Read-ElementText $guideText
    $samples = [ordered]@{
        Paragraph = 'The separately installed Microsoft WSLc client is required.'
        List = '• Platform:'
        Monospace = '%LOCALAPPDATA%'
    }
    foreach ($sample in $samples.Keys) {
        if ($body.IndexOf($samples[$sample], [StringComparison]::OrdinalIgnoreCase) -lt 0) {
            throw "The pseudo guide did not render its $sample sample."
        }
        Write-Host "MEASURED: pseudo guide $sample sample is present in the rendered document."
    }
    $rectangles = @($document.GetBoundingRectangles() | Where-Object { -not $_.IsEmpty })
    if ($rectangles.Count -eq 0) {
        throw 'The pseudo guide rendered no measurable text lines.'
    }
    foreach ($rectangle in $rectangles) {
        if ($rectangle.Width -le 0 -or $rectangle.Height -le 0 -or
            $rectangle.Left -lt $guideText.Current.BoundingRectangle.Left - 8 -or
            $rectangle.Right -gt $guideText.Current.BoundingRectangle.Right + 8) {
            throw 'The pseudo guide body clips or overflows horizontally.'
        }
    }
    Write-Host "MEASURED: pseudo guide rendered $($rectangles.Count) wrapped text lines without horizontal clipping."
    Save-DetailsScreenshot 'pseudo-user-guide'
    foreach ($viewer in (Get-ViewportChain $guideText).Viewers) {
        $scroll = $null
        if ($viewer.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
            $scroll.Current.VerticallyScrollable) {
            $scroll.SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, 25)
            Start-Sleep -Milliseconds 500
            Save-DetailsScreenshot 'pseudo-user-guide-code'
            break
        }
    }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'UserGuideText') } 'pseudo user guide close'
    Close-AboutUserGuide
    Write-Host 'PASS: pseudo-localized user guide rendered paragraphs, list rows, and monospace content without clipping.'
}

function Assert-MaximizedImageDetailsEnvironmentAndLayers {
    Select-DialogTab 'ImageDetailsEnvironmentTab'
    $list = Wait-ForUi { By-Id 'ImageDetailsEnvironmentList' } 'maximized image environment list'
    $masked = Wait-ForUi {
        $value = By-Id 'ImageDetailsEnvironmentValue'
        if ($value -and $value.Current.Name -ceq 'PATH=<redacted>') { $value }
    } 'the maximized masked image environment value'
    Assert-VisibleBounds $masked $list.Current.BoundingRectangle `
        'the maximized masked image environment value'
    $maskedHeight = $masked.Current.BoundingRectangle.Height

    Invoke-Button 'ImageDetailsReveal'
    $revealed = Wait-ForUi {
        $value = By-Id 'ImageDetailsEnvironmentValue'
        if ($value -and $value.Current.Name -ceq
            'PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin') {
            $value
        }
    } 'the maximized revealed image environment value'
    Assert-VisibleBounds $revealed $list.Current.BoundingRectangle `
        'the maximized revealed image environment value'
    $revealedHeight = $revealed.Current.BoundingRectangle.Height
    if ($revealedHeight -le $maskedHeight) {
        throw 'The maximized long revealed image environment value did not wrap to more than one line.'
    }
    $imageWindow = $window.Current.BoundingRectangle
    Write-Host ('MEASURED: Image details environment values fit ImageDetailsEnvironmentList at window {0:F0}x{1:F0}px; the revealed long value wraps from {2:F0}px to {3:F0}px.' -f
        $imageWindow.Width, $imageWindow.Height, $maskedHeight, $revealedHeight)

    Select-DialogTab 'ImageDetailsLayersTab'
    $null = Wait-InViewport {
        $copy = By-Id 'ImageDetailsLayerCopy_1'
        if ($copy -and $copy.Current.IsKeyboardFocusable -and
            $copy.Current.Name -ceq 'Copy layer 1 digest') {
            $copy
        }
    } 'the maximized accessible inline image layer Copy button'
}

function Assert-PseudoLocaleJourney($Destinations, $Labels) {
    # Resources the generator rewrote are bracketed; an unapplied language override leaves plain en-US names.
    $marker = '^\[.+~\]$'
    $keyControls = [ordered]@{
        Containers = 'FirstRunSetupCard'; Images = 'ImagesEmptyStateTitle';
        Volumes = 'VolumesEmptyStateTitle'; Networks = 'NetworksEmptyStateTitle'
        Settings = 'SettingsAppearancePicker'
    }
    foreach ($destination in $Destinations.Keys) {
        $label = if ($Labels.ContainsKey($destination)) { $Labels[$destination] } else { $destination }
        $pseudoLabel = Get-PseudoText $label
        $readyId = $Destinations[$destination]
        $script:phase = "pseudo navigation to $destination"
        $item = Wait-ForUi {
            Find-Element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) "Navigate$destination"
        } "the $destination navigation item"
        $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $selection.Select()
        try {
            $settledTitle = Wait-ForUi {
                $title = By-Id 'PageTitle'
                if ($selection.Current.IsSelected -and $title -and $title.Current.Name -eq $pseudoLabel -and
                    (By-Id $readyId)) { $title }
            } "the pseudo-localized $destination title"
            $null = Wait-VisiblePageContent $destination $readyId `
                "the pseudo-localized $destination title and visible page content"
        }
        catch {
            $navName = Get-UiDiagnosticValue { $item.Current.Name }
            $titleName = Get-UiDiagnosticValue {
                $titleElement = By-Id 'PageTitle'
                if ($titleElement) { $titleElement.Current.Name }
            }
            $readyFound = Get-UiDiagnosticValue { [bool](By-Id $readyId) }
            [Console]::Error.WriteLine(
                "Expected=$pseudoLabel; NavName=$navName; TitleName=$titleName; ReadyFound=$readyFound")
            throw
        }
        if ($item.Current.Name -notmatch $marker -or $item.Current.Name -ne $pseudoLabel) {
            [Console]::Error.WriteLine("Navigation item name is not pseudo-localized: $($item.Current.Name)")
            throw "$destination navigation item did not load the pseudo-localized resources."
        }
        if ($settledTitle.Current.Name -notmatch $marker) {
            throw "$destination page title did not load the pseudo-localized resources."
        }
        $viewport = $window.Current.BoundingRectangle
        Assert-VisibleBounds $item $viewport "$destination navigation item"
        $snapshot = Wait-ForUi { By-Id 'SnapshotText' } "$destination status row after pseudo navigation"
        $ready = Wait-VisiblePageContent $destination $readyId `
            "$destination readiness marker after pseudo navigation"
        Assert-VisibleBounds $snapshot $viewport "$destination status row"
        Assert-VisibleBounds $ready $viewport "$destination readiness marker"
        Assert-InventoryHeaderHidden $destination
        if ($keyControls.Contains($destination)) {
            $control = Wait-ForUi { By-Id $keyControls[$destination] } "$destination key control"
            Assert-VisibleBounds $control $viewport "$destination key control $($keyControls[$destination])"
            if ($destination -ne 'AgentSandboxes' -and $control.Current.Name -notmatch $marker) {
                [Console]::Error.WriteLine("PseudoKeyControlFailed; Destination=$destination; Id=$($control.Current.AutomationId); Name=$($control.Current.Name); Bounds=$($control.Current.BoundingRectangle)")
                throw "$destination key control $($keyControls[$destination]) did not load the pseudo-localized resources."
            }
            if ($destination -eq 'Containers') {
                Assert-ContainersToolbarHeightResize
            }
        }
        if ($destination -eq 'AgentSandboxes') {
            $message = Wait-ForUi { InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).' } "$destination MCP state message"
            Assert-VisibleBounds $message $viewport "$destination key control AgentMcpState message"
            $mcpState = Wait-ForUi { By-Id 'AgentMcpState' } "$destination MCP state"
            if ($mcpState.Current.Name -notmatch $marker) {
                [Console]::Error.WriteLine("PseudoKeyControlFailed; Destination=$destination; Id=$($mcpState.Current.AutomationId); Name=$($mcpState.Current.Name); Bounds=$($mcpState.Current.BoundingRectangle)")
                throw "$destination MCP state did not load the pseudo-localized resources."
            }
            Assert-VisibleBounds $mcpState $viewport "$destination key control AgentMcpState"
        }
        $script:phase = "pseudo layout measurement for $destination"
        Measure-PageLayout $destination $readyId -Pseudo
        Assert-SecondarySections $destination
        Write-Host "PASS: $destination pseudo name '$pseudoLabel', title and layout verified."
    }
    $script:phase = 'pseudo-localized user guide'
    Assert-PseudoLocaleUserGuide
    $script:phase = 'pseudo-localized zero dispatch'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: pseudo-localized resources loaded on all destinations at the minimum window size; zero inventory reads."
    Assert-PseudoLocaleImageEnvironmentFit
}

function Initialize-KeyboardInput {
    if ('PodWinSmoke.Keyboard' -as [type]) { return }
    Add-Type -Namespace PodWinSmoke -Name Keyboard -MemberDefinition @'
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct MOUSEINPUT { public int dx; public int dy; public uint mouseData; public uint dwFlags; public uint time; public System.IntPtr dwExtraInfo; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct KEYBDINPUT { public ushort wVk; public ushort wScan; public uint dwFlags; public uint time; public System.IntPtr dwExtraInfo; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)]
public struct INPUTUNION { [System.Runtime.InteropServices.FieldOffset(0)] public MOUSEINPUT mi; [System.Runtime.InteropServices.FieldOffset(0)] public KEYBDINPUT ki; }
[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
public struct INPUT { public uint type; public INPUTUNION u; }
[System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
public static extern uint SendInput(uint count, INPUT[] inputs, int size);
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern System.IntPtr GetForegroundWindow();
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool SetForegroundWindow(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool AttachThreadInput(uint attach, uint attachTo, bool attachInput);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool BringWindowToTop(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern System.IntPtr SetActiveWindow(System.IntPtr hWnd);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern void SwitchToThisWindow(System.IntPtr hWnd, bool altTab);
[System.Runtime.InteropServices.DllImport("kernel32.dll")]
private static extern uint GetCurrentThreadId();
private delegate bool EnumWindowsProc(System.IntPtr hWnd, System.IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool EnumWindows(EnumWindowsProc callback, System.IntPtr lParam);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern uint GetWindowThreadProcessId(System.IntPtr hWnd, out uint processId);
[System.Runtime.InteropServices.DllImport("user32.dll")]
private static extern bool IsWindowVisible(System.IntPtr hWnd);
public static System.IntPtr[] VisibleTopLevelWindows(uint processId, System.IntPtr mainWindow) {
    var windows = new System.Collections.Generic.List<System.IntPtr>();
    EnumWindows((handle, _) => {
        uint owner;
        GetWindowThreadProcessId(handle, out owner);
        if (handle != mainWindow && owner == processId && IsWindowVisible(handle)) { windows.Add(handle); }
        return true;
    }, System.IntPtr.Zero);
    return windows.ToArray();
}
public static uint Send(ushort vk, ushort scan, uint flags) {
    var input = new INPUT[1];
    input[0].type = 1;
    input[0].u.ki.wVk = vk; input[0].u.ki.wScan = scan; input[0].u.ki.dwFlags = flags;
    return SendInput(1, input, System.Runtime.InteropServices.Marshal.SizeOf(typeof(INPUT)));
}
public static bool RequestForeground(System.IntPtr hWnd) {
    if (SetForegroundWindow(hWnd)) { return true; }
    var currentThread = GetCurrentThreadId();
    uint ignored;
    var foregroundThread = GetWindowThreadProcessId(GetForegroundWindow(), out ignored);
    var targetThread = GetWindowThreadProcessId(hWnd, out ignored);
    var foregroundAttached = foregroundThread != 0 && foregroundThread != currentThread &&
        AttachThreadInput(foregroundThread, currentThread, true);
    var targetAttached = targetThread != 0 && targetThread != currentThread &&
        AttachThreadInput(targetThread, currentThread, true);
    try {
        BringWindowToTop(hWnd);
        SetActiveWindow(hWnd);
        if (SetForegroundWindow(hWnd)) { return true; }
        SwitchToThisWindow(hWnd, true);
        return SetForegroundWindow(hWnd);
    }
    finally {
        if (targetAttached) { AttachThreadInput(targetThread, currentThread, false); }
        if (foregroundAttached) { AttachThreadInput(foregroundThread, currentThread, false); }
    }
}
'@
}

function Assert-ForegroundWindow {
    # Keys go to the foreground window only; refuse to inject unless it is the launched PodWin window.
    $handle = $process.MainWindowHandle
    if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $handle) {
        $null = [PodWinSmoke.Keyboard]::RequestForeground($handle)
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ([DateTime]::UtcNow -lt $deadline -and [PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $handle) {
            Start-Sleep -Milliseconds 100
        }
    }
    $foreground = [PodWinSmoke.Keyboard]::GetForegroundWindow()
    if ($foreground -ne $handle) {
        $foregroundDiagnostics = try {
            if (-not ('PodWinSmoke.ForegroundDiagnostics' -as [type])) { Initialize-ForegroundDiagnostics }
            [PodWinSmoke.ForegroundDiagnostics]::DescribeForeground($foreground)
        } catch {
            'ForegroundPid=<unavailable>; ForegroundProcess=<unavailable>; ForegroundClass=<unavailable>'
        }
        [Console]::Error.WriteLine(
            "ForegroundDeclined; Expected=$handle; Foreground=$foreground; $foregroundDiagnostics")
        throw 'Windows declined the foreground request; keyboard injection would be unreliable, so the scenario stops.'
    }
}

function Send-Chord([uint16[]] $Modifiers, [uint16] $Key) {
    Assert-ForegroundWindow
    $keyUp = 2
    foreach ($modifier in $Modifiers) { $null = [PodWinSmoke.Keyboard]::Send($modifier, 0, 0) }
    $null = [PodWinSmoke.Keyboard]::Send($Key, 0, 0)
    $null = [PodWinSmoke.Keyboard]::Send($Key, 0, $keyUp)
    for ($i = $Modifiers.Count - 1; $i -ge 0; $i--) { $null = [PodWinSmoke.Keyboard]::Send($Modifiers[$i], 0, $keyUp) }
}

function Send-Text([string] $Text) {
    Assert-ForegroundWindow
    foreach ($character in $Text.ToCharArray()) {
        $null = [PodWinSmoke.Keyboard]::Send(0, [uint16] $character, 4)
        $null = [PodWinSmoke.Keyboard]::Send(0, [uint16] $character, 6)
    }
}

function Get-PaletteResults {
    $list = By-Id 'CommandPaletteResults'
    if (-not $list) { return @() }
    @($list.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::ListItem),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewItem'))))
}

function Get-PaletteGroupHeader([string] $Name) {
    $list = By-Id 'CommandPaletteResults'
    if (-not $list) { return $null }
    $list.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ClassNameProperty, 'ListViewHeaderItem'),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, $Name)))
}

function Assert-CommandPaletteTextFit($Element, $Viewport, [string] $Label, [string] $ExpectedText) {
    Assert-VisibleBounds $Element $Viewport $Label
    $range = $Element.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $text = $range.GetText(-1)
    if (-not [string]::Equals($text, $ExpectedText, [StringComparison]::Ordinal)) {
        throw "$Label text '$text' does not equal the expected text '$ExpectedText'."
    }
    $lineRects = @($range.GetBoundingRectangles())
    if ($lineRects.Count -eq 0) { throw "$Label returned no rendered text line rectangles." }
    foreach ($rect in $lineRects) {
        if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) {
            throw "$Label returned an empty rendered text line rectangle."
        }
        $null = Assert-RectInside $rect $Viewport 2 "$Label rendered line"
    }
    $lastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
    $elementBounds = $Element.Current.BoundingRectangle
    if ($lastLine.Bottom -gt $elementBounds.Bottom + 2) {
        throw "$Label's final line is clipped below the element bounds."
    }
}

function Assert-CommandPaletteInventoryNotice([string] $Label, [switch] $Connected) {
    $expected = if ($Connected) {
        $containerCount = Get-ResourceValue 'CommandPaletteContainerCountOne'
        $imageCount = Get-ResourceValue 'CommandPaletteImageCountOne'
        (Get-ResourceValue 'CommandPaletteInventoryReady') -f $containerCount, $imageCount
    }
    else {
        Get-ResourceValue 'CommandPaletteInventoryUnknown'
    }
    if ($PseudoLocale) { $expected = Get-PseudoText $expected }
    $notice = Wait-ForUi { By-Id 'CommandPaletteInventoryNotice' } "$Label command palette inventory notice"
    $viewport = $notice.Current.BoundingRectangle
    Assert-CommandPaletteTextFit $notice $viewport $Label $expected
    Write-Host "PASS: $Label command palette inventory notice matched '$expected' and all rendered lines fit."
}

function Assert-CommandPaletteDefaultResultsFit([string] $Label, [switch] $Connected) {
    $list = Wait-ForUi { By-Id 'CommandPaletteResults' } "$Label command palette results list"
    $rows = @(Wait-ForUi {
        $results = @(Get-PaletteResults)
        if ($results.Count -gt 0) { $results }
    } "$Label command palette default results")
    $expectedCount = if ($Connected) { 10 } else { 9 }
    if (-not ($rows.Count -eq $expectedCount)) {
        throw "$Label command palette should contain $expectedCount default result rows; found $($rows.Count)."
    }
    $lastRow = $rows[-1]
    $lastName = Get-UiDiagnosticValue { $lastRow.Current.Name }
    $expectedLastText = if ($Connected) { 'Refresh inventory' } else { 'Open user guide' }
    $expectedLastName = if ($PseudoLocale) { Get-PseudoText $expectedLastText } else { $expectedLastText }
    if ($lastName -cne $expectedLastName) {
        throw "$Label command palette's last default result is '$lastName'; expected '$expectedLastName'."
    }
    $scale = Get-NativeScale
    if ($scale.Text -le 1.01) {
        foreach ($row in $rows) {
            if ($row.Current.IsOffscreen -or
                -not (Test-RectInside $row.Current.BoundingRectangle $list.Current.BoundingRectangle)) {
                [Console]::Error.WriteLine(
                    "CommandPaletteResultClipped; Label=$Label; Row=$($row.Current.Name); RowBounds=$($row.Current.BoundingRectangle); List=$($list.Current.BoundingRectangle); IsOffscreen=$($row.Current.IsOffscreen)")
                throw "$Label command palette result '$($row.Current.Name)' is clipped by the results list viewport."
            }
        }
        Write-Host "PASS: $Label command palette has all $($rows.Count) default result rows fully inside the results list viewport; last='$lastName'."
        return
    }
    $initiallyVisible = -not $lastRow.Current.IsOffscreen -and
        (Test-RectInside $lastRow.Current.BoundingRectangle $list.Current.BoundingRectangle)
    if (-not $initiallyVisible) {
        $scrollIntoView = $null
        if (-not $lastRow.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollItemPattern]::Pattern, [ref] $scrollIntoView)) {
            throw "$Label command palette's last default result does not expose ScrollItemPattern."
        }
        $scrollIntoView.ScrollIntoView()
        $lastRow = Wait-ForUi {
            $candidates = @(Get-PaletteResults)
            $candidate = if ($candidates.Count -gt 0) { $candidates[-1] } else { $null }
            if ($candidate -and $candidate.Current.Name -ceq $expectedLastName -and
                -not $candidate.Current.IsOffscreen -and
                (Test-RectInside $candidate.Current.BoundingRectangle $list.Current.BoundingRectangle)) {
                $candidate
            }
        } "$Label command palette's last default result to scroll into the results viewport"
        Write-Host "PASS: $Label command palette has all $($rows.Count) expected default results; last '$lastName' became reachable by scrolling at text scale $($scale.TextText)."
        return
    }
    Write-Host "PASS: $Label command palette has all $($rows.Count) expected default results; last '$lastName' is fully inside the results list viewport at text scale $($scale.TextText)."
}

function Resize-CommandPaletteProofWindow([string] $Label) {
    $original = $window.Current.BoundingRectangle
    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $scale = (Get-NativeScale).Rasterization
    $width = [int][Math]::Ceiling(1200 * $scale)
    $height = [int][Math]::Ceiling(800 * $scale)
    $workWidth = [double]($work.Right - $work.Left)
    $workHeight = [double]($work.Bottom - $work.Top)
    if ($workWidth -lt $width -or $workHeight -lt $height) {
        throw "The monitor work area cannot fit the required 1200 x 800 DIP command palette proof."
    }
    $target = [pscustomobject]@{
        Left = [int]($work.Left + ($workWidth - $width) / 2)
        Top = [int]($work.Top + ($workHeight - $height) / 2)
        Width = $width
        Height = $height
        WorkLeft = $work.Left
        WorkTop = $work.Top
        WorkRight = $work.Right
        WorkBottom = $work.Bottom
    }
    Resize-DialogGeometryWindow 'Expanded' $original $target
    [pscustomobject]@{ Original = $original; Target = $target }
}

function Assert-CommandPaletteConnectedFirstOpenFit([string] $Theme) {
    $resize = Resize-CommandPaletteProofWindow "$Theme connected palette"
    $scale = (Get-NativeScale).Rasterization
    try {
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "$Theme connected palette focus anchor"
        $anchor.SetFocus()
        Assert-FocusedId 'SessionStatusButton' "$Theme connected command palette focus anchor"
        Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "$Theme connected command palette"
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs(($bounds.Width / $scale) - 1200) -gt 0.1 -or
            [Math]::Abs(($bounds.Height / $scale) - 800) -gt 0.1) {
            throw "$Theme connected palette proof window is not 1200 x 800 DIP: $bounds at scale $scale."
        }
        Assert-CommandPaletteDefaultResultsFit "$Theme connected 1200 x 800 first open" -Connected
        Assert-CommandPaletteInventoryNotice "$Theme connected 1200 x 800 first open" -Connected
        if ($RightToLeft) { Save-DetailsScreenshot "command-palette-RightToLeft-connected-$Theme" }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
        Write-Host "PASS: $Theme connected command palette fit and inventory notice verified at 1200 x 800 DIP."
    }
    finally {
        Resize-DialogGeometryWindow 'Minimum' $resize.Original $resize.Target
    }
}

function Format-FocusedElementFailureDetails($Focused, [switch] $IncludeControlType) {
    if (-not $Focused) { return 'Process=missing' }
    try {
        if (Test-PodWinOwnedElement $Focused) {
            $focusedId = $Focused.Current.AutomationId
            $focusedClass = $Focused.Current.ClassName
            $focusedName = $Focused.Current.Name
            if ($IncludeControlType) {
                $focusedControlType = $Focused.Current.ControlType.ProgrammaticName
                return "Id=$focusedId; Class=$focusedClass; ControlType=$focusedControlType; Name=$focusedName"
            }
            return "Id=$focusedId; Class=$focusedClass; Name=$focusedName"
        }
        $otherPid = $Focused.Current.ProcessId
        $otherProcessName = 'unknown'
        $otherTitle = 'none'
        try {
            $otherProcess = Get-Process -Id $otherPid -ErrorAction SilentlyContinue
            if ($null -ne $otherProcess) {
                if ($otherProcess.ProcessName) {
                    $otherProcessName = [string] $otherProcess.ProcessName
                }
                $otherWindowTitle = [string] $otherProcess.MainWindowTitle
                if ($otherWindowTitle) {
                    $otherTitle = $otherWindowTitle -replace "[`r`n]", ' '
                    $otherTitle = $otherTitle -replace ';', ' '
                }
            }
        }
        catch {
            $otherProcessName = 'unknown'
            $otherTitle = 'none'
        }
        return "Process=other; OtherProcess=$otherProcessName; OtherPid=$otherPid; OtherTitle=$otherTitle"
    }
    catch [System.Windows.Automation.ElementNotAvailableException] {
        return 'Process=missing'
    }
    catch {
        return 'Process=missing'
    }
}

function Assert-FocusedId([string] $Id, [string] $Description, [switch] $Prefix) {
    $focused = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused)) {
                $focusedId = $focused.Current.AutomationId
                if ($Prefix) {
                    if ([bool] $focusedId -and $focusedId.StartsWith($Id, [System.StringComparison]::Ordinal)) { return $focused }
                }
                elseif ($focusedId -eq $Id) { return $focused }
            }
            $candidate = if ($Prefix) { By-IdPrefix $Id } else { By-Id $Id }
            if ($candidate -and $candidate.Current.HasKeyboardFocus) { $candidate }
            $title = By-Id 'PageTitle'
            if ($title -and [string] $title.Current.ItemStatus -match '(?:^|;)Focus=(?<Id>[^;]*)') {
                $nativeFocus = $Matches.Id
                $matchesExpected = if ($Prefix) {
                    $nativeFocus -and $nativeFocus.StartsWith($Id, [StringComparison]::Ordinal)
                }
                else { $nativeFocus -eq $Id }
                if ($matchesExpected -and $candidate) { $candidate }
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } ($TimeoutSeconds * 1000)
    if ($focused) { return }
    $actual = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $actual
    [Console]::Error.WriteLine("FocusedIdFailed; Expected=$Id; $focusedDetails; Description=$Description")
    throw "The focused UIA element did not match $Id."
}

function Assert-FocusWithin([string] $HostId, [string] $Description) {
    $focused = Wait-ForUiOptional {
        try {
            $candidate = [System.Windows.Automation.AutomationElement]::FocusedElement
            if (-not $candidate -or -not (Test-PodWinOwnedElement $candidate)) { return }
            $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
            while ($candidate) {
                if ($candidate.Current.AutomationId -eq $HostId) { return $candidate }
                $candidate = $walker.GetParent($candidate)
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } ($TimeoutSeconds * 1000)
    if ($focused) { return }
    $actual = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $actual
    [Console]::Error.WriteLine(
        "FocusWithinFailed; Expected=$HostId; $focusedDetails; Description=$Description")
    throw "The focused UIA element was not within $HostId."
}

function Find-DescendantByExactName($Root, [string] $Name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::NameProperty, $Name)
    $Root.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition)
}

function Assert-InfoFlyoutKeyboard([string] $OpenerId, [string] $ExpectedName, [string[]] $ExpectedTexts,
    [string] $Label) {
    $opener = Wait-ForUiOptional { By-Id $OpenerId } ($TimeoutSeconds * 1000)
    if (-not $opener -or -not $opener.Current.IsEnabled -or -not $opener.Current.IsKeyboardFocusable -or
        $opener.Current.Name -cne $ExpectedName) {
        $actualName = if ($opener) { $opener.Current.Name } else { '<missing>' }
        $enabled = if ($opener) { $opener.Current.IsEnabled } else { $false }
        $focusable = if ($opener) { $opener.Current.IsKeyboardFocusable } else { $false }
        [Console]::Error.WriteLine("InfoFlyoutOpenerFailed; Label=$Label; Id=$OpenerId; ExpectedName=$ExpectedName; ActualName=$actualName; Enabled=$enabled; KeyboardFocusable=$focusable")
        throw "$Label flyout opener is missing, disabled, not focusable, or misnamed."
    }
    Show-Element $opener
    Assert-FocusedId $OpenerId "$Label flyout opener before Enter"
    Send-Chord ([uint16[]] @()) ([uint16] 0x0D)

    $presenter = Wait-ForUiOptional { Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout' } 5000
    if (-not $presenter) {
        [Console]::Error.WriteLine("InfoFlyoutOpenFailed; Label=$Label; Id=$OpenerId; ExpectedPresenter=PodWinInfoFlyout")
        throw "$Label did not open PodWinInfoFlyout from Enter."
    }
    $focusInside = Wait-ForUiOptional {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused) -and
                (Test-ElementWithin $focused $presenter)) { $focused }
        } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
    } 5000
    if (-not $focusInside) {
        $focusInside = $presenter.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.Condition]::TrueCondition) |
            Where-Object { $_.Current.HasKeyboardFocus } |
            Select-Object -First 1
    }
    if (-not $focusInside -and
        (Get-UiDiagnosticItemStatus) -match '(?:^|;)Focus=PodWinInfoFlyout(?:;|$)') {
        $focusInside = $presenter
    }
    if (-not $focusInside) {
        $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
        $focusedDetails = Format-FocusedElementFailureDetails $focused
        [Console]::Error.WriteLine("InfoFlyoutFocusFailed; Label=$Label; OpenerId=$OpenerId; $focusedDetails; Presenter=PodWinInfoFlyout")
        throw "$Label did not move keyboard focus into PodWinInfoFlyout."
    }
    foreach ($expectedText in $ExpectedTexts) {
        $text = Wait-ForUiOptional {
            $element = Find-DescendantByExactName $presenter $expectedText
            if ($element -and -not $element.Current.IsOffscreen) { $element }
        } 5000
        if (-not $text) {
            $available = @($presenter.FindAll([System.Windows.Automation.TreeScope]::Descendants,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::Text)) |
                ForEach-Object { $_.Current.Name }) -join ' | '
            [Console]::Error.WriteLine("InfoFlyoutTextFailed; Label=$Label; Id=$OpenerId; Expected=$expectedText; Available=$available")
            throw "$Label did not expose the expected flyout text."
        }
    }
    Start-Sleep -Milliseconds 300
    $flyoutBounds = $presenter.Current.BoundingRectangle
    $presenterAndDescendants = @($presenter) + @($presenter.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.Condition]::TrueCondition))
    foreach ($scrollElement in $presenterAndDescendants) {
        $horizontalScroll = $null
        if (-not $scrollElement.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $horizontalScroll)) { continue }
        $horizontalScrollable = [bool] $horizontalScroll.Current.HorizontallyScrollable
        $horizontalViewSize = [double] $horizontalScroll.Current.HorizontalViewSize
        if ($horizontalScrollable -or $horizontalViewSize -lt 100) {
            [Console]::Error.WriteLine("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontallyScrollable=$horizontalScrollable; HorizontalViewSize=$horizontalViewSize")
            throw "$Label exposes horizontal scrolling in PodWinInfoFlyout."
        }
    }
    $horizontalScrollBar = $presenter.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'HorizontalScrollBar'))
    if ($horizontalScrollBar) {
        [Console]::Error.WriteLine("InfoFlyoutHorizontalScrollFailed; Flyout=$OpenerId; HorizontalScrollBar=True")
        throw "$Label exposes a horizontal scrollbar in PodWinInfoFlyout."
    }
    $flyoutTextCondition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
        [System.Windows.Automation.ControlType]::Text)
    $flyoutTextElements = @($presenter.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $flyoutTextCondition))
    for ($textIndex = 0; $textIndex -lt $flyoutTextElements.Count; $textIndex++) {
        $flyoutText = $flyoutTextElements[$textIndex]
        $textBounds = $flyoutText.Current.BoundingRectangle
        if (-not (Test-RectInside $textBounds $flyoutBounds)) {
            $textIdentity = $flyoutText.Current.AutomationId
            if ([string]::IsNullOrWhiteSpace($textIdentity)) { $textIdentity = $textIndex.ToString() }
            [Console]::Error.WriteLine("InfoFlyoutTextClippedFailed; Flyout=$OpenerId; Text=$textIdentity; TextBounds=$textBounds; FlyoutBounds=$flyoutBounds")
            throw "$Label has text outside the flyout presenter bounds."
        }
    }
    Write-Host "PASS: $Label $ExpectedName opened by Enter, focused PodWinInfoFlyout, and exposed $($ExpectedTexts.Count) exact text element(s)."

    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $closed = Wait-ForUiOptional { if (-not (Find-VisibleSessionFlyoutElement 'PodWinInfoFlyout')) { $true } } 5000
    if (-not $closed) {
        [Console]::Error.WriteLine("InfoFlyoutCloseFailed; Label=$Label; Id=$OpenerId; Presenter=PodWinInfoFlyout")
        throw "$Label did not close PodWinInfoFlyout after Escape."
    }
    Assert-FocusedId $OpenerId "$Label opener focus restored after Escape"
}

function Get-AccessKeyTipWindows {
    $tips = [System.Collections.Generic.List[object]]::new()
    foreach ($handle in @([PodWinSmoke.Keyboard]::VisibleTopLevelWindows(
        [uint32] $process.Id, $process.MainWindowHandle))) {
        try {
            $element = [System.Windows.Automation.AutomationElement]::FromHandle($handle)
            if (-not $element -or $element.Current.IsOffscreen) { continue }
            if ($element.Current.ControlType -eq [System.Windows.Automation.ControlType]::ToolTip -or
                $element.Current.ClassName -like '*ToolTip*') { continue }
            $tooltip = $element.FindFirst([System.Windows.Automation.TreeScope]::Subtree,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::ToolTip))
            if ($tooltip) { continue }
            $keyNames = @($element.FindAll(
                [System.Windows.Automation.TreeScope]::Subtree,
                [System.Windows.Automation.Condition]::TrueCondition) |
                ForEach-Object { $_.Current.Name } |
                Where-Object { $_ -cmatch '^[A-Z0-9]$' } |
                Sort-Object -Unique)
            if ($keyNames.Count -gt 0) {
                $tips.Add([pscustomobject]@{
                    Element = $element
                    Keys = $keyNames
                    Handle = $handle
                })
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    }
    $tips.ToArray()
}

function Toggle-AccessKeyTips {
    $toggle = Wait-ForUi { By-Id 'NativeSmokeAccessKeyToggle' } 'native smoke access-key toggle'
    $toggle.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
}

function Assert-AccessKeyTipBounds([string] $Label) {
    Initialize-KeyboardInput
    $requiredKeys = @('C', 'I', 'V', 'N', 'E', 'A', 'G', 'S')
    Toggle-AccessKeyTips
    $tips = @(Wait-ForUi {
        $visible = @(Get-AccessKeyTipWindows)
        $present = @($visible | ForEach-Object { $_.Keys } | Sort-Object -Unique)
        if (@($requiredKeys | Where-Object { $present -notcontains $_ }).Count -eq 0) { $visible }
    } "the access-key tips for $Label")
    $keys = @($tips | ForEach-Object { $_.Keys } | Sort-Object -Unique)
    foreach ($key in $requiredKeys) {
        if (-not ($keys -ccontains $key)) {
            [Console]::Error.WriteLine("AccessKeyTipMissing; Label=$Label; Key=$key; Found=$($keys -join ',')")
            throw "The access-key tips for $Label did not expose key $key."
        }
    }
    $main = $window.Current.BoundingRectangle
    foreach ($tip in $tips) {
        $bounds = $tip.Element.Current.BoundingRectangle
        if (-not (Test-RectInside $bounds $main)) {
            [Console]::Error.WriteLine(
                "AccessKeyTipBoundsFailed; Label=$Label; Handle=$($tip.Handle); Keys=$($tip.Keys -join ','); Tip=$bounds; Window=$main")
            throw "An access-key tip for $Label leaves the PodWin window."
        }
    }
    Write-Host "PASS: $Label access-key tips stay inside $main; windows=$($tips.Count); keys=$($keys -join ',')."
    Toggle-AccessKeyTips
    $null = Wait-ForUi {
        if (@(Get-AccessKeyTipWindows).Count -eq 0) { $true }
    } "the access-key tips to close with Esc after $Label"
    Assert-Calls 0 $startupTrace
}

function Assert-AccessKeyTipsOnEveryDestination([string] $Label) {
    $composeNavigation = Wait-ForUiOptional { By-Id 'NavigateCompose' } 1000
    if ($composeNavigation) {
        throw "NavigateCompose must be absent before the access-key-tip check for $Label."
    }
    $accessKeyDestinations = [ordered]@{
        NavigateContainers = @('Containers', 'ContainersPageReady')
        NavigateImages = @('Images', 'ImagesPageReady')
        NavigateVolumes = @('Volumes', 'VolumesPageReady')
        NavigateNetworks = @('Networks', 'NetworksPageReady')
        NavigateEnvironment = @('Environment', 'EnvironmentPageReady')
        NavigateAgentSandboxes = @('Agent Sandboxes', 'AgentSandboxesPageReady')
        NavigateSettings = @('Settings', 'SettingsAppearancePicker')
    }
    foreach ($id in $accessKeyDestinations.Keys) {
        $item = Wait-ForUi { By-Id $id } "$id navigation for access-key tips"
        $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $expected = $accessKeyDestinations[$id]
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.Name -eq $expected[0] -and (By-Id $expected[1])) { $title }
        } "$($expected[0]) title for access-key tips"
        $null = Wait-VisiblePageContent $expected[0] $expected[1] `
            "$($expected[0]) page for access-key tips"
        Assert-InventoryHeaderHidden $expected[0]
        Assert-AccessKeyTipBounds "$Label/$($expected[0])"
    }
}

function Set-AccessKeyTipsLayout([string] $Layout) {
    $windowPattern = $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern)
    if ($Layout -eq 'Maximized') {
        $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
        $null = Wait-ForUi {
            if ($windowPattern.Current.WindowVisualState -eq [System.Windows.Automation.WindowVisualState]::Maximized) {
                $window.Current.BoundingRectangle
            }
        } 'the maximized access-key-tip layout'
        return
    }
    if ($windowPattern.Current.WindowVisualState -ne [System.Windows.Automation.WindowVisualState]::Normal) {
        $windowPattern.SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Normal)
    }
    if ($Layout -eq 'Minimum') {
        Set-MinimumWindow
        return
    }
    $scale = (Get-NativeScale).Rasterization
    $targetWidth = [int][Math]::Ceiling(1280 * $scale)
    $targetHeight = [int][Math]::Ceiling(800 * $scale)
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) { throw 'The window cannot be resized for access-key tips.' }
    $transform.Resize($targetWidth, $targetHeight)
    $null = Wait-ForUi {
        $bounds = $window.Current.BoundingRectangle
        if ([Math]::Abs($bounds.Width - $targetWidth) -le 2 -and
            [Math]::Abs($bounds.Height - $targetHeight) -le 2) { $bounds }
    } 'the 1280 by 800 access-key-tip layout'
}

function Assert-AccessKeyNavigation {
    $routes = [ordered]@{
        NavigateContainers = @('Containers', 0x43)
        NavigateImages = @('Images', 0x49)
        NavigateVolumes = @('Volumes', 0x56)
        NavigateNetworks = @('Networks', 0x4E)
        NavigateEnvironment = @('Environment', 0x45)
        NavigateAgentSandboxes = @('Agent Sandboxes', 0x41)
        NavigateSettings = @('Settings', 0x53)
    }
    foreach ($id in $routes.Keys) {
        $startId = if ($id -eq 'NavigateSettings') { 'NavigateContainers' } else { 'NavigateSettings' }
        (Wait-ForUi { By-Id $startId } "$startId before access-key $id").
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $startName = if ($startId -eq 'NavigateSettings') { 'Settings' } else { 'Containers' }
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.Name -eq $startName) { $title }
        } "$startName before access-key $id"
        $expected = $routes[$id]
        Toggle-AccessKeyTips
        Send-Chord @() ([uint16] $expected[1])
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $target = By-Id $id
            if ($title -and $title.Current.Name -eq $expected[0] -and $target -and
                $target.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected) { $target }
        } "Alt+$([char] $expected[1]) selects $($expected[0])"
        Write-Host "PASS: Alt+$([char] $expected[1]) selected $($expected[0])."
    }
    Assert-Calls 0 $startupTrace
}

function Assert-AccessKeyTipsJourney {
    Initialize-KeyboardInput
    $navigationChecked = $false
    foreach ($layout in 'Default', 'Minimum', 'Maximized') {
        Set-AccessKeyTipsLayout $layout
        foreach ($theme in 'Light', 'Dark') {
            Set-DialogAppearance $theme
            Assert-AccessKeyTipsOnEveryDestination "$layout/$theme"
            if (-not $navigationChecked -and $layout -eq 'Default' -and $theme -eq 'Light') {
                Assert-AccessKeyNavigation
                $navigationChecked = $true
            }
        }
    }
    Write-Host 'PASS: access-key tips fit at 1280 x 800, minimum, and maximized in Light and Dark; destination access keys navigate with no dispatch.'
}

function Assert-CommandPalette {
    Initialize-KeyboardInput
    $control = [uint16] 0x11; $escape = [uint16] 0x1B; $enter = [uint16] 0x0D
    $space = [uint16] 0x20; $keyK = [uint16] 0x4B
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor before opening the palette'
    $startingTitle = Wait-ForUi { By-Id 'PageTitle' } 'the page title before opening the palette'
    $before = $startingTitle.Current.Name
    if ($before -ne 'Containers') { throw "Expected the palette journey to start on Containers; found $before." }

    $script:phase = 'Ctrl+5 Environment shortcut'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'focus on PodWin before checking the Ctrl+5 Environment shortcut'
    Send-Chord @($control) ([uint16] 0x35)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -eq 'Environment') { $title }
    } 'Environment after Ctrl+5'
    Assert-Calls 0 $startupTrace
    Send-Chord @($control) ([uint16] 0x31)
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.Name -eq 'Containers') { $title }
    } 'Containers restored after Ctrl+5'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Ctrl+5 selected Environment and performed no runtime dispatch.'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "Containers before $theme first-open palette"
        $script:phase = "$theme first-open command palette fit"
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "the focus anchor before $theme first-open palette"
        $anchor.SetFocus()
        Start-Sleep -Milliseconds 1500
        if (Find-PodWinToolTip 'Ctrl+1') {
            $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
            throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip before the first palette open.'
        }
        Send-Chord @($control) $keyK
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "the $theme command palette search box"
        Assert-CommandPaletteDefaultResultsFit "$theme disconnected first open"
        Assert-CommandPaletteInventoryNotice "$theme disconnected first open"
        if ($RightToLeft) { Save-DetailsScreenshot "command-palette-RightToLeft-$theme" }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
    }
    $script:phase = 'command palette open'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'keyboard focus on the anchor before Ctrl+K'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the command palette search box after Ctrl+K'
    Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the palette search box'
    $allRows = @(Wait-ForUi {
        $rows = @(Get-PaletteResults)
        if ($rows.Count -eq 9) { $rows }
    } 'the seven available unfiltered palette destinations and two actions')
    $all = $allRows.Count
    $pageRows = @($allRows | Where-Object { $_.Current.Name.Contains('Shortcut: Ctrl+') })
    if ($pageRows.Count -ne 7) {
        throw "The command palette should contain seven available page shortcuts; found $($pageRows.Count)."
    }
    $actionRows = @($allRows | Where-Object { -not $_.Current.Name.Contains('Shortcut: Ctrl+') })
    if ($actionRows.Count -ne 2 -or
        @($actionRows | Where-Object { $_.Current.Name -in 'Open session controls', 'Open user guide' }).Count -ne 2) {
        throw "The command palette should contain the two quick actions; found $($actionRows.Count)."
    }
    if (@($allRows | Where-Object { $_.Current.Name.StartsWith('Compose', [StringComparison]::Ordinal) }).Count -ne 0) {
        throw 'The command palette must not contain a Compose destination.'
    }
    Assert-CommandPaletteDefaultResultsFit 'Default'
    $null = Wait-ForUi { Get-PaletteGroupHeader 'Pages' } 'the Pages group header in the command palette'
    $null = Wait-ForUi { Get-PaletteGroupHeader 'Actions' } 'the Actions group header in the command palette'
    $firstRow = @(Get-PaletteResults)[0]
    if (-not $firstRow.Current.Name.Contains('Shortcut: Ctrl+1')) { throw "The first palette result should show Ctrl+1; found '$($firstRow.Current.Name)'." }
    Write-Host "PASS: Ctrl+K opened the command palette with focus in the search box; unfiltered results=$all, Pages group and Ctrl+1 shortcut present."

    $script:phase = 'command palette no-match Open state'
    Send-Text 'no-such-command-palette-result'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $summary = By-Id 'CommandPaletteResultSummary'
            $rows.Count -eq 0 -and $summary -and $summary.Current.Name -eq '0 results'
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the palette to reach zero results'
    $openButton = Wait-ForUi { By-Id 'PrimaryButton' } 'the palette Open button at zero results'
    if ($openButton.Current.IsEnabled) {
        throw 'The command palette Open button must be disabled at zero results.'
    }
    Send-Chord @() $enter
    if (-not (Wait-ForUiOptional { By-Id 'CommandPaletteSearch' } 3000)) {
        throw 'Enter must keep the command palette open when there are zero results.'
    }
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: no-match filtering disabled Open, and Enter kept the palette open with no runtime dispatch.'

    Send-Chord @($control) ([uint16] 0x41)
    $script:phase = 'command palette filter'
    Send-Text 'Volumes'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $rows.Count -eq 1 -and $rows[0].Current.Name.StartsWith('Volumes', [StringComparison]::Ordinal)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the palette filtered to the single Volumes result'
    if (-not (@(Get-PaletteResults)[0].Current.Name).Contains('Ctrl+3')) { throw 'The filtered Volumes result should show Ctrl+3.' }
    Write-Host "PASS: typing 'Volumes' narrowed the palette from $all results to 1 with its Ctrl+3 shortcut."

    $script:phase = 'command palette Enter navigation'
    Send-Chord @() $enter
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close after Enter'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $content = By-Id 'VolumesPageReady'
        $navigation = By-Id 'NavigateVolumes'
        $title -and $title.Current.Name -eq 'Volumes' -and $content -and -not $content.Current.IsOffscreen -and
            $navigation -and $navigation.GetCurrentPattern(
                [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
    } 'Volumes selected after Enter'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Enter ran the selected command; destination changed from $before to Volumes with no runtime dispatch."

    $script:phase = 'command palette user guide action'
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor before opening the user guide action'
    $anchor.SetFocus()
    Assert-FocusedId 'SessionStatusButton' 'keyboard focus on the anchor before the user guide action'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the palette opened for the user guide action'
    Send-Text 'user guide'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $rows.Count -eq 1 -and $rows[0].Current.Name.StartsWith('Open user guide', [StringComparison]::Ordinal)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the palette filtered to the Open user guide action'
    Send-Chord @() $enter
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close before opening the user guide'
    $null = Wait-ForUi { By-Id 'UserGuideText' } 'the user guide opened by the palette action'
    Assert-Calls 0 $startupTrace
    Send-Chord @() $escape
    $null = Wait-ForUi { -not (By-Id 'UserGuideText') } 'the user guide to close after Escape'
    Assert-FocusedId 'SessionStatusButton' 'focus restored after closing the user guide action'
    Write-Host 'PASS: Open user guide ran from the command palette after the palette closed, and Escape restored focus with no runtime dispatch.'

    $script:phase = 'command palette Escape focus restore'
    $anchor = Wait-ForUi { By-Id 'CommandPaletteButton' } 'the title-bar command palette button on Volumes'
    $anchor.SetFocus()
    Assert-FocusedId 'CommandPaletteButton' 'keyboard focus on the title-bar command palette button before Space'
    Start-Sleep -Milliseconds 1500
    Assert-FocusedId 'CommandPaletteButton' `
        'keyboard focus remains on the title-bar command palette button before Space'
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after programmatic focus.'
    }
    Send-Chord @() $space
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the command palette opened by the title-bar button'
    Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the reopened palette'
    Send-Chord @() 0x28
    $null = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            $images = @(Get-PaletteResults) |
                Where-Object { $_.Current.Name.StartsWith('Images', [StringComparison]::Ordinal) } |
                Select-Object -First 1
            ($focused -and (Test-PodWinOwnedElement $focused) -and
                $focused.Current.ClassName -eq 'ListViewItem' -and
                $focused.Current.Name.StartsWith('Images', [StringComparison]::Ordinal)) -or
                ($images -and $images.GetCurrentPattern(
                    [System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'Down to move keyboard focus to the Images page result'
    Write-Host 'PASS: Down moved keyboard focus from Containers to the Images result in the palette.'
    Send-Chord @() $escape
    $null = Wait-ForUi { -not (By-Id 'CommandPaletteSearch') } 'the palette to close after Escape'
    Assert-FocusedId 'CommandPaletteButton' 'focus restored to the title-bar command palette button'
    Start-Sleep -Milliseconds 1500
    if (Find-PodWinToolTip 'Ctrl+1') {
        $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Phase=$diagnosticPhase")
        throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip after focus restoration.'
    }
    $title = Wait-ForUi {
        $element = By-Id 'PageTitle'
        if ($element -and $element.Current.Name -eq 'Volumes') { $element }
    } 'Volumes page after closing the command palette'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: Escape closed the palette, restored focus to CommandPaletteButton, and kept Volumes with no runtime dispatch; $startupTrace"
}

function Assert-CommandPalettePseudoLocale {
    Initialize-KeyboardInput
    $control = [uint16] 0x11; $keyK = [uint16] 0x4B
    $null = Resize-CommandPaletteProofWindow 'pseudo-locale palette'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "Containers before $theme pseudo-locale palette"
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "$theme pseudo-locale palette focus anchor"
        $anchor.SetFocus()
        Assert-ForegroundWindow
        Send-Chord @($control) $keyK
        $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "$theme pseudo-locale command palette"
        Assert-CommandPaletteDefaultResultsFit "$theme pseudo-locale first open"
        Assert-CommandPaletteInventoryNotice "$theme pseudo-locale first open"
        $rows = @(Get-PaletteResults)
        $pseudoRows = @($rows | Where-Object { $_.Current.Name -match '^\[.+~\]' })
        if ($pseudoRows.Count -ne $rows.Count) {
            throw "$theme pseudo-locale palette exposed plain result text."
        }
        Save-DetailsScreenshot "command-palette-pseudo-$($theme.ToLowerInvariant())"
        Close-Dialog 'Pseudo-locale command palette' 'SessionStatusButton' `
            -Escape -GoneId 'CommandPaletteSearch'
    }
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: pseudo-locale command palette rows and inventory notice rendered without clipping in Light and Dark; zero dispatch.'
}

function Assert-H2cVolumeDetailsLayout([string] $Theme) {
    try {
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            if ($title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;")) { $title }
        } "$Theme theme for Volume details"
        $ids = @(
            'VolumeDetailsHeaderName',
            'VolumeDetailsHeaderBadge',
            'VolumeDetailsOptions',
            'VolumeDetailsOptionsValue_0',
            'VolumeDetailsLabels',
            'VolumeDetailsLabelsValue_0',
            'VolumeDetailsInspectStatus',
            'VolumeDetailsInspectStatusValue_0'
        )
        foreach ($id in $ids) {
            $element = Wait-InViewport { By-Id $id } "$Theme Volume details $id"
            Assert-VisibleBounds $element $window.Current.BoundingRectangle "$Theme Volume details $id"
        }
        Save-DetailsScreenshot "volume-details-$($Theme.ToLowerInvariant())"
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cVolumeDetails$($Theme)LayoutFailed; Theme=$Theme; Error=$($_.Exception.Message)")
        throw
    }
    Write-Host "PASS: $Theme Volume details header and all structured/redacted cards fit the dialog."
}

function Assert-VolumesJourney {
    Initialize-KeyboardInput
    Initialize-PointerInput
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation for volume setup').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $volumeAppearance = Get-Variable dialogAppearance -Scope Script -ErrorAction SilentlyContinue
    $volumeOriginalAppearance = if ($volumeAppearance -and $volumeAppearance.Value) {
        $volumeAppearance.Value
    } else {
        'Light'
    }
    Open-SessionFlyout
    (Wait-ForUi { $picker = By-Id 'SessionPicker'; if ($picker -and $picker.Current.IsEnabled) { $picker } } 'volume session picker').
        GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name 'UI smoke' } 'volume fake session').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $volumeConnectTitle = (Get-ExpectedUiText (Get-ResourceValue 'ShellConnectTitle')) -f 'UI smoke'
    $null = Wait-ForUi { Visible-Name $volumeConnectTitle } 'volume connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace

    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $refresh = By-Id 'VolumesRefreshButton'
        $title -and $title.Current.Name -eq (
            Get-ExpectedUiText (Get-ResourceValue 'ShellNavVolumes.Content')) -and $refresh -and
            $refresh.Current.IsEnabled -and -not $refresh.Current.IsOffscreen
    } 'connected Volumes page with explicit Refresh enabled'
    if (By-Id 'VolumeInventory') { throw 'Navigating to Volumes dispatched an inventory read.' }
    $volumeNotRead = Get-ExpectedUiText (Get-ResourceValue 'VolumesEmptyTitleNotRead')
    $null = Wait-ForUi { By-Name $volumeNotRead } 'honest not-read volume state'
    $readAction = Wait-ForUi { By-Id 'VolumesReadInventory' } 'explicit volume inventory read action'
    $readActionName = Get-ExpectedUiText (Get-ResourceValue 'VolumesReadInventoryAction')
    if ($readAction.Current.Name -cne $readActionName) {
        throw "The volume empty-state action was '$($readAction.Current.Name)'."
    }
    foreach ($filterId in @('VolumesSearch', 'VolumesSort')) {
        $filter = Wait-ForUi { By-Id $filterId } "disabled pre-read $filterId"
        if ($filter.Current.IsEnabled) { throw "$filterId was enabled before the first volume read." }
    }
    Assert-Calls 2 $connectedTrace

    $script:phase = 'volume inventory refresh'
    Invoke-Button 'VolumesReadInventory'
    $volumeTrace = "$connectedTrace,gate:Inspect,info,volumes,containers,inspect"
    $inventory = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            if (-not $currentList) { return }
            $currentRows = @(Get-ListItems $currentList)
            if ($currentRows.Count -ge 2) {
                [pscustomobject]@{ List = $currentList; Rows = $currentRows }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'fake volume inventory with realized rows'
    $list = $inventory.List
    $rows = @($inventory.Rows)
    $rowIds = @($rows | ForEach-Object { $_.Current.AutomationId })
    $null = Wait-ForUi {
        try {
            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
            if ($focused -and (Test-PodWinOwnedElement $focused)) {
                $focusedId = $focused.Current.AutomationId
                if ($focusedId -eq 'VolumeInventory' -or $focusedId -like 'VolumesRow_*' -or
                    $rowIds -contains $focusedId) { return $focused }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'volume inventory or one of its rows to retain focus after the explicit read'
    $volumeFilterName = Get-ExpectedUiText (
        Get-ResourceValue 'VolumesSearch.AutomationProperties.Name')
    $volumeFilter = Wait-ForUi { Get-FilterEdit 'VolumesSearch' $volumeFilterName } `
        'the Volumes filter edit for Clear filters'
    if ($PseudoLocale) {
        $volumeFilterHost = By-Id 'VolumesSearch'
        $volumePlaceholder = Get-ExpectedUiText (
            Get-ResourceValue 'VolumesSearch.PlaceholderText')
        $placeholder = Wait-ForUi {
            Find-DescendantByExactName $volumeFilterHost $volumePlaceholder
        } 'the localized pseudo-locale Volumes filter placeholder'
        if (-not $placeholder -or $placeholder.Current.Name -cne $volumePlaceholder) {
            throw "The pseudo-locale Volume filter placeholder was '$($placeholder.Current.Name)', expected '$volumePlaceholder'."
        }
        Assert-VisibleBounds $placeholder $window.Current.BoundingRectangle `
            'pseudo-locale Filter volumes placeholder'
        Save-DetailsScreenshot 'volumes-pseudo-locale-filter'
        Write-Host 'PASS: pseudo-locale Volumes Filter placeholder is localized and visible.'
    }
    $volumeFilter.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue(
        'no-volume-matches-this')
    $null = Wait-ForUi { By-Id 'VolumesClearFilters' } 'the Volumes Clear filters action'
    Invoke-Button 'VolumesClearFilters'
    $list = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            if ($currentList -and @(Get-ListItems $currentList).Count -ge 2) { $currentList }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception) -and
                $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
        }
    } 'volume rows after Clear filters'
    Assert-FocusWithin 'VolumesSearch' 'focus returned to the Volumes filter after Clear filters'
    Assert-Calls 3 $volumeTrace
    $expectedRowName = (Get-ExpectedUiText (Get-ResourceValue 'VolumesRowAccessibleName')) -f `
        'smoke-volume', 'local', 'local', '/synthetic/volumes/smoke-volume', '8 GB'
    $smokeVolume = Find-RowByText $list 'smoke-volume'
    if (-not $smokeVolume -or $smokeVolume.Current.Name -ne $expectedRowName) {
        throw "The volume row accessible name was '$($smokeVolume.Current.Name)', expected '$expectedRowName'."
    }
    $script:phase = 'pointer double-click volume row'
    $volumeInspectBefore = Get-VolumeInspectCount
    try {
        $smokeVolume.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        $smokeVolume = Wait-ForUi { Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume' } 'the smoke volume row scrolled into view'
    } catch {}
    $smokeVolumeBounds = $smokeVolume.Current.BoundingRectangle
    $volumeRowPoint = Get-RowBodyPointerPoint $smokeVolumeBounds
    Invoke-PointerDoubleClick $volumeRowPoint.X $volumeRowPoint.Y
    $null = Wait-ForUi { By-Id 'VolumeDetailsStatus' } 'volume details opened by pointer double-click'
    if ((Get-VolumeInspectCount) -ne $volumeInspectBefore + 1) {
        throw 'Pointer double-clicking a volume row did not add exactly one volume-inspect trace.'
    }
    Save-DetailsScreenshot 'volume-row-double-click'
    $close = Wait-ForUi { By-Id 'CloseButton' } 'volume details Close button'
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'VolumeDetailsStatus') } 'volume details closed after row double-click'
    $smokeVolume = Wait-ForUi { Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume' } 'the smoke volume row after closing details'
    Assert-FocusedId $smokeVolume.Current.AutomationId 'keyboard focus returned to the double-clicked volume row'
    Write-Host 'PASS: double-clicking a volume row added exactly one volume-inspect and closing details returned focus to the row.'
    $doubleClickTrace = "$volumeTrace,gate:Inspect,info,volume-inspect,volume-details:closed"
    Assert-Calls 3 $doubleClickTrace
    $captionCount = Wait-ForUi { By-Id 'VolumesInventoryCount' } 'merged volume snapshot count'
    $captionText = Read-ElementText $captionCount
    $volumeCountText = (Get-ExpectedUiText (Get-ResourceValue 'VolumesCount')) -f 40, 40
    $volumeCaption = (Get-ExpectedUiText (Get-ResourceValue 'VolumesSnapshotCaption')) -f `
        $volumeCountText
    $timedCaption = Get-ExpectedUiText (Get-ResourceValue 'VolumesSnapshotCaptionTimed')
    $captionPrefix = $timedCaption.Substring(0, $timedCaption.IndexOf('{1}')) -f $volumeCaption
    if (-not $captionText.StartsWith($captionPrefix, [StringComparison]::Ordinal)) {
        throw 'The volume snapshot caption did not merge state and count.'
    }
    $captionSearch = Wait-ForUi { By-Id 'VolumesSearch' } 'Volumes content alignment anchor'
    if ($captionCount.Current.IsOffscreen -or $captionCount.Current.BoundingRectangle.IsEmpty) {
        throw 'The volume snapshot caption was not visible in Ready.'
    }
    $captionStatus = By-Id 'VolumesInventoryStatus'
    if ($captionStatus -and -not $captionStatus.Current.IsOffscreen) {
        throw 'Volumes Ready exposed both the snapshot caption and inventory status.'
    }
    $captionScale = Get-NativeScale
    $captionHeightDip = $captionCount.Current.BoundingRectangle.Height / $captionScale.Rasterization
    $singleLineMaxDip = 24 * $captionScale.Text
    if ($captionHeightDip -gt $singleLineMaxDip) {
        throw "The volume snapshot caption wrapped across multiple lines; height=$captionHeightDip DIP, limit=$singleLineMaxDip DIP."
    }
    $alignmentTolerance = 2 * $captionScale.Rasterization
    $captionEdgeDelta = if ($RightToLeft) {
        [Math]::Abs(
            $captionCount.Current.BoundingRectangle.Right -
            $captionSearch.Current.BoundingRectangle.Right)
    } else {
        [Math]::Abs(
            $captionCount.Current.BoundingRectangle.Left -
            $captionSearch.Current.BoundingRectangle.Left)
    }
    if ($captionEdgeDelta -gt $alignmentTolerance) {
        $captionEdgeDeltaDip = $captionEdgeDelta / $captionScale.Rasterization
        throw "The volume snapshot caption leading edge is misaligned by $captionEdgeDeltaDip DIP."
    }
    $captionWindow = $window.Current.BoundingRectangle
    Write-Host ('MEASURED: volume caption window={0:F0}x{1:F0}; edgeDelta={2:F1}px; height={3:F1}DIP; single-line max={4:F1}DIP.' -f
        $captionWindow.Width, $captionWindow.Height, $captionEdgeDelta, $captionHeightDip, $singleLineMaxDip)
    $sort = Wait-ForUi { By-Id 'VolumesSort' } 'enabled volume size sorting'
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sizeSortLargest = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortSizeLargest.Content')
    $sizeSortSmallest = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortSizeSmallest.Content')
    foreach ($sizeSortName in @($sizeSortLargest, $sizeSortSmallest)) {
        $null = Wait-ForUi { By-Name $sizeSortName } "the $sizeSortName sort option"
    }
    (Wait-ForUi { By-Name $sizeSortLargest } 'largest-volume sort option').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $sizeSortLargest) { $sort }
        }
    } 'largest-volume sort selected'
    $largestFirst = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
            $expected = if ($currentList) { Find-RowByText $currentList 'smoke-volume' }
            if ($expected -and $orderedRows.Count -gt 0 -and
                $orderedRows[0].Current.AutomationId -eq $expected.Current.AutomationId) {
                return $orderedRows[0]
            }
        }
        catch {
        }
        $null
    } 'largest volume first'
    if (-not $largestFirst) { throw 'The largest-size sort did not put smoke-volume first.' }
    $unknownLargest = try {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-002'
    }
    catch {
    }
    if ($unknownLargest -and $unknownLargest.Current.AutomationId -eq
        $largestFirst.Current.AutomationId) {
        throw 'The largest-size sort put the unknown-size volume first.'
    }
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $sizeSortSmallest } 'smallest-volume sort option').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $sizeSortSmallest) { $sort }
        }
    } 'smallest-volume sort selected'
    $smallestFirst = Wait-ForUi {
        try {
            $currentList = By-Id 'VolumeInventory'
            $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
            $expected = if ($currentList) { Find-RowByText $currentList 'smoke-volume-001' }
            if ($expected -and $orderedRows.Count -gt 0 -and
                $orderedRows[0].Current.AutomationId -eq $expected.Current.AutomationId) {
                return $orderedRows[0]
            }
        }
        catch {
        }
        $null
    } 'smallest volume first'
    if (-not $smallestFirst) { throw 'The smallest-size sort did not put smoke-volume-001 first.' }
    $unknownSmallest = try {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-002'
    }
    catch {
    }
    if ($unknownSmallest -and $unknownSmallest.Current.AutomationId -eq
        $smallestFirst.Current.AutomationId) {
        throw 'The smallest-size sort put the unknown-size volume first.'
    }
    if ($unknownSmallest -and -not $unknownSmallest.Current.IsOffscreen) {
        $unknownId = $unknownSmallest.Current.AutomationId
        $null = Wait-ForUi {
            try {
                $currentList = By-Id 'VolumeInventory'
                $orderedRows = if ($currentList) { @(Get-ListItems $currentList) } else { @() }
                if ($orderedRows.Count -gt 0 -and
                    $orderedRows[-1].Current.AutomationId -eq $unknownId) { $true }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception) -and
                    $_.Exception -isnot [System.Management.Automation.RuntimeException]) { throw }
            }
        } 'the visible unknown-size volume to stay last in smallest-size order'
    }
    Assert-Calls 3 $doubleClickTrace
    $sort.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $nameSort = Get-ExpectedUiText (Get-ResourceValue 'VolumesSortNameAscending.Content')
    (Wait-ForUi { By-Name $nameSort } 'name sort option after volume size checks').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $sort = By-Id 'VolumesSort'
        if ($sort) {
            $selection = $sort.GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern)
            $selected = @($selection.Current.GetSelection())
            if ($selected.Count -eq 1 -and $selected[0].Current.Name -ceq $nameSort) { $sort }
        }
    } 'name sort restored after volume size checks'
    $smokeVolume = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume'
    } 'the smoke volume row after restoring name sort'
    $smokeVolume.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $smokeDetails = Wait-ForUi {
        $details = Find-DescendantByIdPrefix $smokeVolume 'VolumesRowDetails_'
        if ($details -and $details.Current.IsEnabled) { $details }
    } 'enabled volume row details'
    Assert-PinnedInventory 'Volumes' 'VolumeInventoryHeader' 'VolumeInventory'
    if (By-Name 'synthetic-list-secret') { throw 'Volume list labels leaked through the inventory UI.' }
    Assert-Calls 3 $doubleClickTrace
    Save-DetailsScreenshot 'volumes-inventory'

    try {
        Set-DialogAppearance 'Dark'
        (Wait-ForUi { By-Id 'NavigateVolumes' } 'Dark Volumes navigation').`
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $darkList = Wait-ForUi { By-Id 'VolumeInventory' } 'Dark Volumes inventory list'
        $darkScroll = $darkList.GetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern)
        $darkScroll.SetScrollPercent(
            [System.Windows.Automation.ScrollPattern]::NoScroll, 0)
        $darkRow = Wait-ForUi {
            Find-RowByText $darkList 'smoke-volume'
        } 'Dark Volumes smoke-volume row'
        $darkRow.GetCurrentPattern(
            [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        Assert-VisibleBounds $darkList $window.Current.BoundingRectangle 'Dark Volumes inventory'
        Assert-VisibleBounds $darkRow $darkList.Current.BoundingRectangle 'Dark Volumes selected row'
        Assert-PinnedInventory 'Volumes Dark' 'VolumeInventoryHeader' 'VolumeInventory'
        Assert-RowAccessibleName $darkList 'smoke-volume' $expectedRowName 'VolumeListItem' `
            'Dark Volumes row'
        Save-DetailsScreenshot 'volumes-inventory-dark'
    }
    catch {
        [Console]::Error.WriteLine(
            "H2cVolumesDarkLayoutFailed; Theme=Dark; Error=$($_.Exception.Message)")
        throw
    }
    Set-DialogAppearance $volumeOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring appearance').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    Assert-Calls 3 $doubleClickTrace
    $volumeList = Wait-ForUi { By-Id 'VolumeInventory' } 'volume list before scroll reset'
    $volumeScroll = $volumeList.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $volumeScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-001'
    } 'the in-use volume row before the deletion guard'

    $script:phase = 'in-use volume deletion guard'
    $usedVolume = Wait-ForUi {
        Find-RowByText (By-Id 'VolumeInventory') 'smoke-volume-001'
    } 'in-use volume row in view'
    $usedActions = Find-DescendantByIdPrefix $usedVolume 'VolumesRowActions_'
    $usedActions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $usedDeleteId = $usedActions.Current.AutomationId.Replace(
        'VolumesRowActions_', 'VolumesRowDelete_')
    $usedDelete = Wait-ForUi { By-Id $usedDeleteId } 'disabled in-use volume Delete action'
    $usedReason = Wait-ForUi { By-Id "$usedDeleteId`_Reason" } 'visible in-use volume Delete reason'
    if ($usedDelete.Current.IsEnabled) { throw 'Delete was enabled for a volume used by a container.' }
    $usedReasonText = (Get-ExpectedUiText (
        Get-ResourceValue 'VolumesDeleteUnavailableInUse')) -f 1
    if ($usedReason.Current.Name -cne $usedReasonText) {
        throw "The in-use Delete reason was '$($usedReason.Current.Name)'."
    }
    Assert-Calls 3 $doubleClickTrace

    $script:phase = 'dark volume delete confirmation'
    Set-DialogAppearance 'Dark'
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation for Delete confirmation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $list = Wait-ForUi { By-Id 'VolumeInventory' } 'volume inventory before Delete confirmation'
    $smokeVolume = Find-RowByText $list 'smoke-volume'
    $smokeVolume.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $null = Wait-ForUi { By-Id 'VolumeDetailsDelete' } 'unused volume details Delete action'
    Invoke-Button 'VolumeDetailsDelete'
    $deleteTitle = (Get-ExpectedUiText (Get-ResourceValue 'VolumesDeleteTitle')) -f 'smoke-volume'
    $null = Wait-ForUi { Visible-Name $deleteTitle } 'specific volume Delete confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default volume Delete action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke-volume' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'local' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne '0') {
        throw 'The volume Delete confirmation did not name the exact target and its usage.'
    }
    Save-DetailsScreenshot 'volume-delete-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $deleteTitle) } `
        'volume Delete confirmation to close after Cancel'
    $deleteTrace = "$doubleClickTrace,gate:Inspect,info,volume-inspect,volume-details:closed"
    Assert-Calls 3 $deleteTrace

    $script:phase = 'volume details and default redaction'
    $readVolumeValueById = {
        param([string] $AutomationId)
        $deadline = [DateTime]::UtcNow.AddSeconds(2)
        while ([DateTime]::UtcNow -lt $deadline) {
            try {
                $candidate = By-Id $AutomationId
                if ($candidate) { return Read-ElementText $candidate }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
            Start-Sleep -Milliseconds 50
        }
        throw "Could not read volume details value '$AutomationId' before its retry deadline."
    }
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $inspectTrace = "$deleteTrace,gate:Inspect,info,volume-inspect"
    $detailHeader = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'volume details dialog'
    $badge = Wait-ForUi { By-Id 'VolumeDetailsHeaderBadge' } 'labeled volume driver and scope badge'
    $expectedBadge = (Get-ResourceValue 'VolumeDetailsHeaderBadge') -f 'local', 'local'
    if (-not $PseudoLocale -and (Read-ElementText $badge) -cne $expectedBadge) {
        throw "The volume badge was '$((Read-ElementText $badge))'."
    }
    if ($PseudoLocale) {
        $pseudoBadge = (Get-PseudoText (Get-ResourceValue 'VolumeDetailsHeaderBadge')) -f `
            'local', 'local'
        $observedBadge = (Read-ElementText $badge) -replace '\s+', ' '
        $expectedBadgeText = $pseudoBadge -replace '\s+', ' '
        if ($observedBadge -cne $expectedBadgeText) {
            [Console]::Error.WriteLine(
                "PseudoVolumeBadgeFailed; Expected=$expectedBadgeText; Observed=$observedBadge")
            throw "The pseudo-locale volume badge was '$observedBadge'; expected '$expectedBadgeText'."
        }
        Assert-VisibleBounds $detailHeader $window.Current.BoundingRectangle 'pseudo-locale volume details header'
        Assert-VisibleBounds $badge $window.Current.BoundingRectangle 'pseudo-locale volume details badge'
        $close = Wait-ForUi { By-Id 'CloseButton' } 'pseudo-locale volume details Close button'
        Assert-VisibleBounds $close $window.Current.BoundingRectangle 'pseudo-locale volume details Close button'
        Save-DetailsScreenshot 'volumes-pseudo-locale-details'
        Write-Host 'PASS: pseudo-locale Volume details header/badge fit and Close is visible.'
    }
    $null = Wait-InViewport { By-Id 'VolumeDetailsOptions' } 'volume options card'
    $optionsId = 'VolumeDetailsOptionsValue_0'
    $null = Wait-InViewport { By-Id $optionsId } 'redacted volume options'
    $null = Wait-InViewport { By-Id 'VolumeDetailsLabels' } 'volume labels card' -PreserveFocus
    $labelsId = 'VolumeDetailsLabelsValue_0'
    $null = Wait-InViewport { By-Id $labelsId } 'redacted volume labels' -PreserveFocus
    $null = Wait-InViewport {
        By-Id 'VolumeDetailsInspectStatus'
    } 'volume status card' -PreserveFocus
    $statusId = 'VolumeDetailsInspectStatusValue_0'
    $null = Wait-InViewport { By-Id $statusId } 'redacted volume status data' -PreserveFocus
    $redactedValue = Get-ExpectedUiText (Get-ResourceValue 'SensitiveValueRedacted')
    foreach ($elementId in @($optionsId, $labelsId, $statusId)) {
        $null = Wait-InViewport { By-Id $elementId } "redacted volume $elementId" -PreserveFocus
        $text = & $readVolumeValueById $elementId
        if (-not $text.Contains($redactedValue)) { throw "Volume details did not redact '$elementId'." }
        if ($text.Contains('synthetic-volume-')) { throw "Volume details leaked '$elementId'." }
    }
    $mountpoint = Wait-ForUi { By-Id 'VolumeDetailsOverviewValue_Mountpoint' } 'structured volume mountpoint'
    if ((& $readVolumeValueById 'VolumeDetailsOverviewValue_Mountpoint') -cne
        '/synthetic/volumes/smoke-volume') {
        throw 'Volume details did not expose the structured mountpoint value.'
    }
    Invoke-Button 'VolumeDetailsOverviewCopy_Mountpoint'
    $inspectTrace += ',copy:volume-mountpoint'
    if (By-Name 'synthetic-list-secret') { throw 'The volume list label secret leaked in the details dialog.' }
    Assert-Calls 3 $inspectTrace
    Assert-H2cVolumeDetailsLayout 'Dark'
    Save-DetailsScreenshot 'volume-details-redacted'

    Invoke-Button 'VolumeDetailsReveal'
    $null = Wait-ForUi {
        (& $readVolumeValueById 'VolumeDetailsOptionsValue_0').
            Contains('synthetic-volume-option-secret') -and
        (& $readVolumeValueById 'VolumeDetailsLabelsValue_0').
            Contains('synthetic-volume-label-secret') -and
        (& $readVolumeValueById 'VolumeDetailsInspectStatusValue_0').
            Contains('synthetic-volume-status-secret')
    } 'explicitly revealed volume values'
    $null = Wait-ForUi {
        $button = By-Id 'VolumeDetailsReveal'
        if ($button -and -not $button.Current.IsEnabled -and
            $button.Current.Name -ceq (Get-ExpectedUiText (
                Get-ResourceValue 'VolumeDetailsValuesRevealedAccessibleName'))) { $button }
    } 'disabled values-revealed action'
    if (By-Id 'VolumeDetailsSensitiveNotice') { throw 'Volume details kept the hidden-values notice after Reveal.' }
    $revealedStatus = Wait-ForUi { By-Id 'VolumeDetailsStatus' } 'revealed volume status'
    if ((& $readVolumeValueById 'VolumeDetailsStatus') -cne (
        Get-ExpectedUiText (Get-ResourceValue 'VolumeDetailsRevealed'))) {
        throw 'Volume details status did not reflect the revealed state.'
    }
    Assert-FocusedId 'VolumeDetailsOptions' 'volume details options after Reveal'
    Assert-Calls 3 $inspectTrace
    Save-DetailsScreenshot 'volume-details-revealed'
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $inspectTrace += ',volume-details:closed'
    Assert-Calls 3 $inspectTrace
    Set-DialogAppearance $volumeOriginalAppearance
    (Wait-ForUi { By-Id 'NavigateVolumes' } 'Volumes navigation after restoring detail appearance').`
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()

    $script:phase = 'reopened volume details remain redacted'
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $reopenedInspectTrace = "$inspectTrace,gate:Inspect,info,volume-inspect"
    $null = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'reopened volume details'
    foreach ($elementId in @(
        'VolumeDetailsOptionsValue_0',
        'VolumeDetailsLabelsValue_0',
        'VolumeDetailsInspectStatusValue_0')) {
        $text = Read-ElementText (Wait-ForUi { By-Id $elementId } "redacted reopened volume $elementId")
        if (-not $text.Contains($redactedValue)) { throw "Reopened volume details did not redact '$elementId'." }
        if ($text.Contains('synthetic-volume-')) { throw "Reopened volume details leaked '$elementId'." }
    }
    $null = Wait-ForUi {
        $button = By-Id 'VolumeDetailsReveal'
        if ($button -and $button.Current.IsEnabled -and
            $button.Current.Name -ceq (Get-ExpectedUiText (
                Get-ResourceValue 'VolumeDetailsRevealAccessibleName'))) { $button }
    } 'reopened volume reveal action'
    if (-not (By-Id 'VolumeDetailsSensitiveNotice')) {
        throw 'Reopened volume details did not restore the hidden-values notice.'
    }
    Assert-Calls 3 $reopenedInspectTrace
    Assert-H2cVolumeDetailsLayout $volumeOriginalAppearance
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $reopenedInspectTrace += ',volume-details:closed'
    Assert-Calls 3 $reopenedInspectTrace

    $script:phase = 'row volume details'
    $list = Wait-ForUi { By-Id 'VolumeInventory' } 'volume list after reopening details'
    $volumeScroll = $list.GetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern)
    $volumeScroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0)
    $null = Wait-ForUi { Find-RowByText $list 'smoke-volume' } 'smoke volume row at the top'
    Invoke-Button 'VolumesRowDetails_' -Prefix
    $rowInspectTrace = "$reopenedInspectTrace,gate:Inspect,info,volume-inspect"
    $null = Wait-ForUi { By-Id 'VolumeDetailsHeaderName' } 'row-opened volume details'
    Assert-Calls 3 $rowInspectTrace
    Close-Dialog 'Volume details' 'VolumesRowDetails_' -OpenerPrefix -GoneId 'VolumeDetailsStatus'
    $rowInspectTrace += ',volume-details:closed'
    Assert-Calls 3 $rowInspectTrace

    $script:phase = 'disconnect clears the volume inventory'
    Open-SessionFlyout
    Invoke-Button 'DisconnectButton'
    $null = Wait-ForUi {
        $empty = By-Name (Get-ExpectedUiText (
            Get-ResourceValue 'VolumesEmptyTitleNotConnected'))
        $connect = By-Id 'VolumesConnectSession'
        if ($empty -and $connect -and
            -not (By-Id 'VolumesSearch') -and -not (By-Id 'VolumesSort') -and
            -not (By-Id 'VolumesRefreshButton') -and
            -not (By-Id 'VolumeInventory')) { $true }
    } 'disconnected Volumes page with no rows or enabled details'
    Assert-Calls 3 $rowInspectTrace

    $script:phase = 'reconnect requires a new volume inventory read'
    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name $volumeConnectTitle } 'volume reconnection consent'
    Invoke-Button 'PrimaryButton'
    $reconnectedTrace = "$rowInspectTrace,gate:Inventory,info,containers,images"
    $null = Wait-ForUi {
        $notRead = By-Name $volumeNotRead
        $read = By-Id 'VolumesReadInventory'
        if ($notRead -and $read -and -not (By-Id 'VolumesDetails') -and
            -not (By-Id 'VolumeInventory')) { $true }
    } 'reconnected Volumes page with no stale rows or enabled details'
    foreach ($filterId in @('VolumesSearch', 'VolumesSort')) {
        $filter = Wait-ForUi { By-Id $filterId } "disabled reconnected $filterId"
        if ($filter.Current.IsEnabled) { throw "$filterId was enabled again before the new volume read." }
    }
    Assert-Calls 5 $reconnectedTrace
    Write-Host "PASS: Volumes stayed dispatch-free on navigation, reopened details redacted, disconnected and cleared, and reconnected not-read without stale rows; $reconnectedTrace"
}

$startupTrace = if ($Arm64) {
    'gate:Discover,prerequisite:UnsupportedArchitecture'
} else {
    'gate:Discover,info'
}
$connectedTrace = "$startupTrace,gate:Inventory,info,containers,images"
$failedTrace = "$connectedTrace,gate:Inventory,info,containers-fail"

function Assert-ImageRemoveJourney {
    Open-SessionFlyout
    $picker = Wait-ForUi { By-Id 'SessionPicker' } 'external image session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sessionItem = Wait-ForUi {
        $items = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'UI smoke'))
        $items | Where-Object {
            $_.Current.ControlType -eq [System.Windows.Automation.ControlType]::ListItem -and
            (Test-PodWinOwnedElement $_)
        } | Select-Object -First 1
    } 'UI smoke picker item for image Remove'
    $sessionItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'image remove connection consent'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for Remove consent'
    $actions = Wait-ForUi {
        $element = By-IdPrefix 'ImagesRowActions_'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'enabled synthetic image row actions'
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Invoke-Button 'ImageRemoveAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'specific image Remove confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default image Remove action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne 'smoke:latest (fedcba987654)' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'fedcba987654: 1' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'No') {
        throw 'The image Remove confirmation did not name the exact target, session, usage, and --force state.'
    }
    $force = Wait-ForUi { By-Id 'ImageRemoveForce' } 'explicit image force option'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $forceValue = Wait-ForUi {
        $element = By-Id 'ConsentFieldValue3'
        if ($element -and (Read-ElementText $element) -ceq 'Yes (--force)') { $element }
    } 'image Remove force consent field after opt-in'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'image Remove force primary button'
    if ($forceValue.Current.Name -cne 'Yes (--force)' -or
        $primary.Current.Name -cne 'Remove with force') {
        throw 'The opted-in image Remove confirmation did not update its accessible force state and action.'
    }
    $togglePattern = $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if ($togglePattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On) {
        throw 'The image Remove force checkbox did not reach the On toggle state.'
    }
    # The WinUI AnimatedIcon check animation needs to finish before this glyph is captured.
    Start-Sleep -Milliseconds 1200
    Save-DetailsScreenshot 'image-remove-confirm-dark'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    $forceValue = Wait-ForUi {
        $element = By-Id 'ConsentFieldValue3'
        if ($element -and (Read-ElementText $element) -ceq 'No') { $element }
    } 'image Remove force consent field after opt-out'
    $primary = Wait-ForUi { By-Id 'PrimaryButton' } 'image Remove non-force primary button'
    if ($forceValue.Current.Name -cne 'No' -or
        $primary.Current.Name -cne 'Remove image') {
        throw 'The opted-out image Remove confirmation did not restore its accessible force state and action.'
    }
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } `
        'image Remove confirmation to close after Cancel'
    Assert-Calls 2 $connectedTrace

    $actions = Wait-ForUi {
        $element = By-IdPrefix 'ImagesRowActions_'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'image row actions after Cancel'
    $actions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    Invoke-Button 'ImageRemoveAction_' -Prefix -Popup
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'reopened image Remove confirmation'
    $force = Wait-ForUi { By-Id 'ImageRemoveForce' } 'reopened explicit image force option'
    $force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'ImagesActionStatus'
        if ($status -and $status.Current.Name.Contains('removed')) { $status }
    } 'successful image Remove result'
    $removedTrace = "$connectedTrace,gate:ImageRemove,info,containers,images,image-remove:sha256:fedcba987654,gate:Inventory,info,containers,images"
    Assert-Calls 6 $removedTrace
    Write-Host "PASS: image Remove canceled without mutation, then recorded exactly one consented fake mutation; $removedTrace"
}

function Assert-ImagePruneJourney {
    Open-SessionFlyout
    $picker = Wait-ForUi { By-Id 'SessionPicker' } 'external prune session picker'
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $sessionItem = Wait-ForUi {
        $items = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
            [System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, 'UI smoke'))
        foreach ($item in $items) {
            if ($item.Current.ControlType.Id -eq
                [System.Windows.Automation.ControlType]::ListItem.Id) { return $item }
        }
    } 'fake image prune session'
    $sessionItem.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    Set-DialogAppearance 'Dark'
    Select-Navigation 'NavigateImages' 'Images navigation for prune consent'
    $prune = Wait-ForUi {
        $button = By-Id 'ImagesPruneButton'
        if ($button -and $button.Current.IsEnabled) { $button }
    } 'enabled unused-image prune action'
    $prune.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'exact image prune confirmation'
    Assert-FocusedId 'CloseButton' 'Cancel is the default image prune action'
    if ((Read-ElementText (By-Id 'ConsentFieldValue0')) -cne '<none>:<none> (fedcba987654)' -or
        (Read-ElementText (By-Id 'ConsentFieldValue1')) -cne 'UI smoke' -or
        (Read-ElementText (By-Id 'ConsentFieldValue2')) -cne 'fedcba987654: 0' -or
        (Read-ElementText (By-Id 'ConsentFieldValue3')) -cne 'No') {
        throw 'The image prune confirmation did not show the exact preview, session, usage, and no-force state.'
    }
    Save-DetailsScreenshot 'image-prune-confirm-dark'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ConsentFieldValue0') } 'image prune confirmation to close after Cancel'
    Assert-Calls 2 $connectedTrace

    Invoke-Button 'ImagesPruneButton'
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'reopened image prune confirmation'
    Invoke-Button 'PrimaryButton'
    $null = Wait-ForUi {
        $status = By-Id 'ImagesActionStatus'
        if ($status -and $status.Current.Name.Contains('removed')) { $status }
    } 'successful image prune result'
    $prunedTrace = "$connectedTrace,gate:ImageRemove,info,containers,images,image-prune:sha256:fedcba987654,gate:Inventory,info,containers,images"
    Assert-Calls 6 $prunedTrace

    Invoke-Button 'ImagesPruneButton'
    $nothing = Wait-ForUi {
        $status = By-Id 'ImagesActionStatus'
        if ($status -and $status.Current.Name.Contains('Nothing to remove')) { $status }
    } 'empty image prune preview'
    if (By-Id 'ConsentFieldValue0') { throw 'An empty prune preview opened a confirmation dialog.' }
    Assert-Calls 6 $prunedTrace
    Write-Host "PASS: image prune showed the exact preview; Cancel made zero mutations; consent recorded exactly one; $prunedTrace"
    Write-Host 'PASS: empty image prune preview showed Nothing to remove without another mutation.'
}

$dialogTolerance = 4.0
$dialogMargins = [System.Collections.Generic.List[double]]::new()

function Get-RectMargins([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer) {
    [pscustomobject]@{
        Left = $Inner.Left - $Outer.Left; Top = $Inner.Top - $Outer.Top
        Right = $Outer.Right - $Inner.Right; Bottom = $Outer.Bottom - $Inner.Bottom
    }
}

function Assert-RectInside([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer, [double] $Tolerance, [string] $Description) {
    $m = Get-RectMargins $Inner $Outer
    $worst = ($m.Left, $m.Top, $m.Right, $m.Bottom | Measure-Object -Minimum).Minimum
    if ($Inner.IsEmpty -or $worst -lt -$Tolerance) {
        [Console]::Error.WriteLine("DialogContainmentFailed; $Description; Inner=$Inner; Outer=$Outer; Margins=L$($m.Left) T$($m.Top) R$($m.Right) B$($m.Bottom); Tolerance=$Tolerance")
        throw "$Description is not contained in its bounds."
    }
    $script:dialogMargins.Add($worst)
    $m
}

function Get-DialogParts {
    # The ContentDialog template host is ContentScrollViewer; the nearest Popup ancestor is the dialog layer.
    # The shared consent view has a separate inner ConsentContentScroll ScrollViewer, which does not replace this host.
    $hostElement = By-Id 'ContentScrollViewer'
    if (-not $hostElement) { return }
    $bounds = $hostElement.Current.BoundingRectangle
    if ($bounds.IsEmpty -or $bounds.Width -le 0 -or $bounds.Height -le 0) { return }
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $root = $walker.GetParent($hostElement)
    while ($root -and $root.Current.ClassName -ne 'Popup') { $root = $walker.GetParent($root) }
    if ($root) {
        $closeCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton')
        $closeElement = $root.FindFirst(
            [System.Windows.Automation.TreeScope]::Descendants, $closeCondition)
        [pscustomobject]@{ Host = $hostElement; Root = $root; Close = $closeElement }
    }
}

function Get-DialogElements($Root, [System.Windows.Automation.ControlType[]] $Types) {
    $conditions = foreach ($type in $Types) {
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, $type)
    }
    $any = if (@($conditions).Count -eq 1) { @($conditions)[0] }
        else { [System.Windows.Automation.OrCondition]::new([System.Windows.Automation.Condition[]] @($conditions)) }
    @($Root.FindAll([System.Windows.Automation.TreeScope]::Descendants, $any) | Where-Object {
        $b = $_.Current.BoundingRectangle
        -not $_.Current.IsOffscreen -and -not $b.IsEmpty -and $b.Width -gt 0 -and $b.Height -gt 0
    })
}

function Initialize-DialogCapture {
    if ('PodWinSmoke.Capture' -as [type]) { return }
    Add-Type -AssemblyName System.Drawing
    Add-Type -Namespace PodWinSmoke -Name Capture -ReferencedAssemblies System.Drawing -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")]
public static extern bool PrintWindow(System.IntPtr window, System.IntPtr dc, uint flags);
public static double MeanLuminance(System.IntPtr window, int width, int height, int left, int top, int right, int bottom, string path) {
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return -1; } } finally { graphics.ReleaseHdc(dc); }
        if (!string.IsNullOrEmpty(path)) { bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }
        double sum = 0; int count = 0;
        for (int y = System.Math.Max(0, top); y < System.Math.Min(height, bottom); y += 3) {
            for (int x = System.Math.Max(0, left); x < System.Math.Min(width, right); x += 2) {
                var c = bitmap.GetPixel(x, y);
                sum += (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0; count++;
            }
        }
        return count == 0 ? -1 : sum / count;
    }
}
// Captures the row border on the first call and compares the second capture with that baseline.
// Returns -1 after baseline initialization and a changed-pixel count after focus.
public static int BorderPixelDifference(System.IntPtr window, int width, int height, int left, int top, int right, int bottom, double rasterizationScale, string baselinePath) {
        using (var bitmap = new System.Drawing.Bitmap(width, height))
        using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
            var dc = graphics.GetHdc();
            try { if (!PrintWindow(window, dc, 2)) { return -1; } } finally { graphics.ReleaseHdc(dc); }
            if (!System.IO.File.Exists(baselinePath)) {
                bitmap.Save(baselinePath, System.Drawing.Imaging.ImageFormat.Png);
                return -1;
            }
            using (var baseline = new System.Drawing.Bitmap(baselinePath)) {
                if (baseline.Width != width || baseline.Height != height) { return -1; }
                return CompareBorderPixelDifference(baseline, bitmap, left, top, right, bottom, rasterizationScale);
            }
        }
}
public static int CompareBorderPixelDifference(System.Drawing.Bitmap baseline, System.Drawing.Bitmap after,
    int left, int top, int right, int bottom, double rasterizationScale) {
    if (baseline.Width != after.Width || baseline.Height != after.Height) { return -1; }
    int ring = (int)System.Math.Ceiling((2.0 + 2.0) * rasterizationScale) + 1;
    ring = System.Math.Max(1, ring);
    int changed = 0;
    for (int y = System.Math.Max(0, top); y < System.Math.Min(after.Height, bottom); y++) {
        for (int x = System.Math.Max(0, left); x < System.Math.Min(after.Width, right); x++) {
            bool border = y - top < ring || bottom - y <= ring || x - left < ring || right - x <= ring;
            if (!border) { continue; }
            var before = baseline.GetPixel(x, y);
            var current = after.GetPixel(x, y);
            int distance = System.Math.Abs(before.R - current.R) +
                System.Math.Abs(before.G - current.G) +
                System.Math.Abs(before.B - current.B);
            if (distance >= 30) { changed++; }
        }
    }
    return changed;
}
// Dominant interior color for a button, ignoring border pixels and text that cover too few pixels to become the mode.
public static int[] DominantColor(System.IntPtr window, int width, int height, int left, int top, int right, int bottom) {
    if (left < 0 || right > width || top < 0 || bottom > height || bottom - top < 8 || right - left < 8) { return null; }
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return null; } } finally { graphics.ReleaseHdc(dc); }
        var counts = new System.Collections.Generic.Dictionary<int, int>();
        int x0 = left + 4, x1 = right - 4, y0 = top + 4, y1 = bottom - 4;
        int best = 0, bestCount = 0;
        for (int y = y0; y < y1; y++) {
            for (int x = x0; x < x1; x++) {
                var color = bitmap.GetPixel(x, y);
                int value = (color.R << 16) | (color.G << 8) | color.B;
                int current = 0;
                int count = counts.TryGetValue(value, out current) ? current + 1 : 1;
                counts[value] = count;
                if (count > bestCount) { best = value; bestCount = count; }
            }
        }
        return bestCount == 0 ? null : new[] { (best >> 16) & 0xff, (best >> 8) & 0xff, best & 0xff, bestCount };
    }
}
// Strongest luminance difference between any pixel in the box and a background pixel just left of it.
public static double MaxContrast(System.IntPtr window, int width, int height, int left, int top, int right, int bottom, string path) {
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return -1; } } finally { graphics.ReleaseHdc(dc); }
        if (!string.IsNullOrEmpty(path)) { bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }
        System.Func<System.Drawing.Color, double> lum = c => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        if (left < 8 || right > width || top < 0 || bottom > height || bottom <= top || right <= left) { return -1; }
        double background = lum(bitmap.GetPixel(left - 6, (top + bottom) / 2)), max = 0;
        for (int y = top; y < bottom; y++) {
            for (int x = left; x < right; x++) { max = System.Math.Max(max, System.Math.Abs(lum(bitmap.GetPixel(x, y)) - background)); }
        }
        return max;
    }
}
// Strongest WCAG contrast between the dominant background and a repeated non-background text color.
public static double[] TextContrast(System.IntPtr window, int width, int height, int left, int top, int right, int bottom) {
    if (left < 0 || right > width || top < 0 || bottom > height || bottom <= top || right <= left) { return null; }
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return null; } } finally { graphics.ReleaseHdc(dc); }
        var counts = new System.Collections.Generic.Dictionary<int, int>();
        int background = 0, backgroundCount = 0;
        for (int y = top; y < bottom; y++) {
            for (int x = left; x < right; x++) {
                var color = bitmap.GetPixel(x, y);
                int value = (color.R << 16) | (color.G << 8) | color.B;
                int count;
                counts.TryGetValue(value, out count);
                count++;
                counts[value] = count;
                if (count > backgroundCount) { background = value; backgroundCount = count; }
            }
        }
        int br = (background >> 16) & 0xff, bg = (background >> 8) & 0xff, bb = background & 0xff;
        System.Func<int, int, int, double> luminance = (r, g, b) => {
            System.Func<double, double> channel = value => {
                value /= 255.0;
                return value <= 0.04045 ? value / 12.92 : System.Math.Pow((value + 0.055) / 1.055, 2.4);
            };
            return 0.2126 * channel(r) + 0.7152 * channel(g) + 0.0722 * channel(b);
        };
        double backgroundLuminance = luminance(br, bg, bb), bestRatio = 0;
        int foreground = background;
        foreach (var item in counts) {
            int value = item.Key, fr = (value >> 16) & 0xff, fg = (value >> 8) & 0xff, fb = value & 0xff;
            int dr = fr - br, dg = fg - bg, db = fb - bb;
            if (item.Value < 3 || dr * dr + dg * dg + db * db < 24 * 24) { continue; }
            double foregroundLuminance = luminance(fr, fg, fb);
            double ratio = (System.Math.Max(backgroundLuminance, foregroundLuminance) + 0.05) /
                (System.Math.Min(backgroundLuminance, foregroundLuminance) + 0.05);
            if (ratio > bestRatio) { bestRatio = ratio; foreground = value; }
        }
        if (bestRatio == 0) { return null; }
        return new double[] {
            bestRatio, br, bg, bb,
            (foreground >> 16) & 0xff, (foreground >> 8) & 0xff, foreground & 0xff
        };
    }
}
public static int[] ClosestColor(System.IntPtr window, int width, int height, int left, int top, int right, int bottom, int red, int green, int blue, int tolerance) {
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return null; } } finally { graphics.ReleaseHdc(dc); }
        int bestDistance = int.MaxValue, bestRed = 0, bestGreen = 0, bestBlue = 0, matches = 0;
        for (int y = System.Math.Max(0, top); y < System.Math.Min(height, bottom); y++) {
            for (int x = System.Math.Max(0, left); x < System.Math.Min(width, right); x++) {
                var color = bitmap.GetPixel(x, y);
                int dr = color.R - red, dg = color.G - green, db = color.B - blue;
                int distance = dr * dr + dg * dg + db * db;
                if (distance <= tolerance * tolerance) { matches++; }
                if (distance < bestDistance) {
                    bestDistance = distance; bestRed = color.R; bestGreen = color.G; bestBlue = color.B;
                }
            }
        }
        return bestDistance == int.MaxValue
            ? null
            : new[] { bestRed, bestGreen, bestBlue, (int)System.Math.Ceiling(System.Math.Sqrt(bestDistance)), matches };
    }
}
// Stroke pixels inside a caption button, inset from its border: {count, strongest signed separation in the polarity direction, background}.
// Returns null when PrintWindow fails or the capture is blank.
public static double[] GlyphStats(System.IntPtr window, int width, int height, int left, int top, int right, int bottom, int inset, int polarity, string path) {
    using (var bitmap = new System.Drawing.Bitmap(width, height))
    using (var graphics = System.Drawing.Graphics.FromImage(bitmap)) {
        var dc = graphics.GetHdc();
        try { if (!PrintWindow(window, dc, 2)) { return null; } } finally { graphics.ReleaseHdc(dc); }
        System.Func<System.Drawing.Color, double> lum = c => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255.0;
        double lowest = 1, highest = 0;
        for (int y = 0; y < height; y += 8) {
            for (int x = 0; x < width; x += 8) { double v = lum(bitmap.GetPixel(x, y)); lowest = System.Math.Min(lowest, v); highest = System.Math.Max(highest, v); }
        }
        if (highest - lowest < 0.001) { return null; }
        if (!string.IsNullOrEmpty(path)) { bitmap.Save(path, System.Drawing.Imaging.ImageFormat.Png); }
        int x0 = System.Math.Max(0, left + inset), x1 = System.Math.Min(width, right - inset);
        int y0 = System.Math.Max(0, top + inset), y1 = System.Math.Min(height, bottom - inset);
        if (x1 <= x0 || y1 <= y0) { return null; }
        var values = new System.Collections.Generic.List<double>();
        for (int y = y0; y < y1; y++) { for (int x = x0; x < x1; x++) { values.Add(lum(bitmap.GetPixel(x, y))); } }
        values.Sort();
        double background = values[values.Count / 2];
        int count = 0; double extreme = 0;
        foreach (var v in values) {
            double separation = v - background;
            if (polarity * separation >= 0.25) { count++; }
            if (polarity * separation > polarity * extreme) { extreme = separation; }
        }
        return new double[] { count, extreme, background };
    }
}
'@
}

function Assert-UserGuideHighContrastForeground(
    [System.Windows.Automation.AutomationElement] $Element, [string] $Label,
    [double] $StartRatio, [double] $EndRatio, [string] $ExpectedSystemColor) {
    if (-not $ExpectHighContrast) { return }
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $rect = $Element.Current.BoundingRectangle
    $left = [int][Math]::Floor($rect.Left - $outer.Left + $rect.Width * $StartRatio)
    $right = [int][Math]::Ceiling($rect.Left - $outer.Left + $rect.Width * $EndRatio)
    $top = [int][Math]::Floor($rect.Top - $outer.Top)
    $bottom = [int][Math]::Ceiling($rect.Bottom - $outer.Top)
    $expected = switch ($ExpectedSystemColor) {
        'HotTrack' { [System.Drawing.SystemColors]::HotTrack; break }
        'WindowText' { [System.Drawing.SystemColors]::WindowText; break }
        default { throw "Unknown expected user guide high-contrast color '$ExpectedSystemColor'." }
    }
    $tolerance = 36
    $observed = [PodWinSmoke.Capture]::ClosestColor(
        $process.MainWindowHandle, [int] $outer.Width, [int] $outer.Height,
        $left, $top, $right, $bottom, $expected.R, $expected.G, $expected.B, $tolerance)
    if (-not $observed -or $observed[4] -eq 0) {
        $observedRgb = if ($observed) { "$($observed[0]),$($observed[1]),$($observed[2])" } else { 'unavailable' }
        throw ("The $Label did not use expected high-contrast $ExpectedSystemColor. " +
            "Observed RGB=$observedRgb; expected RGB=$($expected.R),$($expected.G),$($expected.B); tolerance=$tolerance.")
    }
    Write-Host ("MEASURED: user guide $Label high-contrast $ExpectedSystemColor; " +
        "observed RGB=$($observed[0]),$($observed[1]),$($observed[2]); " +
        "expected RGB=$($expected.R),$($expected.G),$($expected.B); " +
        "distance=$($observed[3]); tolerance=$tolerance; matchingPixels=$($observed[4]).")
}

function Measure-DialogBackground($LeafRect, [string] $Theme, [string] $Label) {
    # Dialog padding strip left of the leftmost content element: no content or scroll bar lives there, so it is background only.
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $scale = (Get-NativeScale).Rasterization
    $padding = 24 * $scale
    $left = [int]($LeafRect.Left - $outer.Left - $padding + 6)
    $right = [int]($LeafRect.Left - $outer.Left - 6)
    $top = [int]($LeafRect.Top - $outer.Top + 4)
    $bottom = [int]($LeafRect.Bottom - $outer.Top - 4)
    $previous = -1.0
    $script:lastSample = -1.0
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path ('dialog-{0}-{1}.png' -f ($Label -replace '[^A-Za-z0-9]+', '-'), $Theme) } else { $null }
    $mean = -1.0
    $null = Wait-ForUi {
        $script:sample = [PodWinSmoke.Capture]::MeanLuminance($process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom, $savePath)
        $stable = $script:sample -ge 0 -and [Math]::Abs($script:sample - $script:lastSample) -lt 0.02
        $script:lastSample = $script:sample
        $stable
    } "a stable $Label background sample"
    $mean = $script:sample
    Write-Host ('MEASURED: {0} [{1}] dialog background mean luminance={2:F3} (strip x={3}..{4}, y={5}..{6})' -f $Label, $Theme, $mean, $left, $right, $top, $bottom)
    if ($Theme -eq 'Light' -and -not ($mean -ge 0.80)) { throw "$Label background is not light in the Light theme (luminance $mean)." }
    if ($Theme -eq 'Dark' -and -not ($mean -le 0.30)) { throw "$Label background is not dark in the Dark theme (luminance $mean)." }
}

function Get-DialogViewportStatus($Parts) {
    $hostStatus = [string] $Parts.Host.Current.ItemStatus
    if ($hostStatus -match 'Pinned=(True|False).*HostActual=[0-9]') { return $hostStatus }
    $fallback = if ($hostStatus -match 'Pinned=(True|False)') { $hostStatus } else { $hostStatus }
    $statusCondition = [System.Windows.Automation.OrCondition]::new(
        [System.Windows.Automation.Condition[]] @(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Text),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Group)))
    foreach ($element in $Parts.Root.FindAll(
        [System.Windows.Automation.TreeScope]::Descendants, $statusCondition)) {
        $status = [string] $element.Current.ItemStatus
        if ($status -match 'Pinned=(True|False).*HostActual=[0-9]') { return $status }
        if ($status -match 'Pinned=(True|False)' -and -not $fallback) { $fallback = $status }
    }
    $fallback
}

function Get-DialogViewportActualHeight([string] $Status) {
    $match = [regex]::Match($Status, 'HostActual=([0-9]+(?:\.[0-9]+)?)')
    if (-not $match.Success) {
        throw 'NativeSmoke did not report the dialog viewport actual height.'
    }
    [double]::Parse(
        $match.Groups[1].Value,
        [System.Globalization.CultureInfo]::InvariantCulture)
}

function Measure-DialogButtonFill([System.Windows.Automation.AutomationElement] $Button,
    [string] $Label, [string] $Theme) {
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $buttonRect = $Button.Current.BoundingRectangle
    $left = [int][Math]::Floor($buttonRect.Left - $outer.Left)
    $top = [int][Math]::Floor($buttonRect.Top - $outer.Top)
    $right = [int][Math]::Ceiling($buttonRect.Right - $outer.Left)
    $bottom = [int][Math]::Ceiling($buttonRect.Bottom - $outer.Top)
    $script:lastButtonFill = $null
    $fill = Wait-ForUi {
        $sample = [PodWinSmoke.Capture]::DominantColor(
            $process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom)
        if ($sample) {
            $hex = '#{0:X2}{1:X2}{2:X2}' -f $sample[0], $sample[1], $sample[2]
            $stable = $hex -eq $script:lastButtonFill
            $script:lastButtonFill = $hex
            if ($stable) {
                [pscustomobject]@{ Hex = $hex; Red = $sample[0]; Green = $sample[1]; Blue = $sample[2]; Pixels = $sample[3] }
            }
        }
    } "a stable $Label button fill sample"
    Write-Host ('MEASURED: {0} [{1}] button fill={2}; dominant pixels={3}; bounds={4}' -f
        $Label, $Theme, $fill.Hex, $fill.Pixels, $buttonRect)
    $fill
}

function Assert-ReadOnlyDialogCloseIsNeutral([string] $Label, [string] $Theme, $AccentFill) {
    $close = Wait-ForUi { By-Id 'CloseButton' } "$Label footer Close button"
    $closeFill = Measure-DialogButtonFill $close "$Label Close" $Theme
    $distance = [Math]::Sqrt(
        [Math]::Pow($closeFill.Red - $AccentFill.Red, 2) +
        [Math]::Pow($closeFill.Green - $AccentFill.Green, 2) +
        [Math]::Pow($closeFill.Blue - $AccentFill.Blue, 2))
    if ($distance -lt 12) {
        [Console]::Error.WriteLine("ReadOnlyDialogCloseAccentFailed; Label=$Label; Theme=$Theme; Close=$($closeFill.Hex); Accent=$($AccentFill.Hex); Distance=$distance")
        throw "$Label Close button matches the accent fill of the command palette Open button."
    }
    Write-Host ('PASS: {0} [{1}] footer Close fill {2} is neutral relative to accent Open fill {3} (RGB distance={4:F1}).' -f
        $Label, $Theme, $closeFill.Hex, $AccentFill.Hex, $distance)
}

function Get-DialogCardRect($Parts) {
    $status = if ($Parts.Close) { [string] $Parts.Close.Current.ItemStatus } else { '' }
    $match = [regex]::Match(
        $status,
        'DialogCardLeft=(?<Left>[^;]+);DialogCardTop=(?<Top>[^;]+);DialogCardWidth=(?<Width>[^;]+);DialogCardHeight=(?<Height>[^;]+);RasterizationScale=(?<Scale>[^;]+)')
    if (-not $match.Success) {
        throw 'NativeSmoke did not report the visible dialog card bounds on the footer Close button.'
    }
    $culture = [System.Globalization.CultureInfo]::InvariantCulture
    $left = [double]::Parse($match.Groups['Left'].Value, $culture)
    $top = [double]::Parse($match.Groups['Top'].Value, $culture)
    $width = [double]::Parse($match.Groups['Width'].Value, $culture)
    $height = [double]::Parse($match.Groups['Height'].Value, $culture)
    $scale = [double]::Parse($match.Groups['Scale'].Value, $culture)
    $client = $Parts.Root.Current.BoundingRectangle
    if ($client.IsEmpty -or $width -le 0 -or $height -le 0 -or $scale -le 0) {
        throw 'NativeSmoke reported invalid dialog client or card geometry.'
    }
    [pscustomobject]@{
        Rect = [System.Windows.Rect]::new(
            $client.Left + $left * $scale, $client.Top + $top * $scale,
            $width * $scale, $height * $scale)
        Scale = $scale
    }
}

function Assert-DialogCentered([string] $Label, [string] $Theme, [string] $State, $Parts) {
    if (-not $Parts) { throw "$Label dialog parts were unavailable for the center assertion ($State)." }
    $card = Get-DialogCardRect $Parts
    $cardRect = $card.Rect
    $clientRect = $Parts.Root.Current.BoundingRectangle
    if ($cardRect.IsEmpty -or $clientRect.IsEmpty) {
        throw "$Label dialog card or client bounds are empty for the center assertion ($State)."
    }
    $horizontalDelta = [Math]::Abs(
        ($cardRect.Left + $cardRect.Width / 2) - ($clientRect.Left + $clientRect.Width / 2))
    $verticalDelta = [Math]::Abs(
        ($cardRect.Top + $cardRect.Height / 2) - ($clientRect.Top + $clientRect.Height / 2))
    $tolerance = [Math]::Ceiling(2.0 * $card.Scale)
    Write-Host ('MEASURED: {0} [{1}/{2}] dialog card center versus client: delta x={3:F1}px y={4:F1}px; tolerance={5}px; card={6}; client={7}; rasterization={8}' -f
        $Label, $Theme, $State, $horizontalDelta, $verticalDelta, $tolerance, $cardRect, $clientRect, $card.Scale)
    if ($horizontalDelta -gt $tolerance -or $verticalDelta -gt $tolerance) {
        [Console]::Error.WriteLine("DialogCenterFailed; Label=$Label; Theme=$Theme; State=$State; Card=$cardRect; Client=$clientRect; DeltaX=$horizontalDelta; DeltaY=$verticalDelta; Tolerance=$tolerance")
        throw "$Label dialog card is not centered in its client area ($State)."
    }
}

function Test-RectInsideTolerance([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer, [double] $Tolerance) {
    if ($Inner.IsEmpty -or $Outer.IsEmpty -or $Inner.Width -le 0 -or $Inner.Height -le 0) { return $false }
    $m = Get-RectMargins $Inner $Outer
    ($m.Left, $m.Top, $m.Right, $m.Bottom | Measure-Object -Minimum).Minimum -ge -$Tolerance
}

function Get-DialogBodyViewport($Element, $Parts, [scriptblock] $Reacquire, [string] $Description) {
    $chain = Get-ViewportChain $Element $Reacquire $Description
    $bodyViewer = $null
    foreach ($viewer in $chain.Viewers) {
        if (-not [System.Windows.Automation.Automation]::Compare($viewer, $Parts.Host)) {
            $bodyViewer = $viewer
            break
        }
    }
    $isScrolling = $false
    if ($bodyViewer) {
        $scroll = $null
        if ($bodyViewer.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
            $isScrolling = $scroll.Current.HorizontallyScrollable -or $scroll.Current.VerticallyScrollable
        }
    }
    [pscustomobject]@{
        IsBody = [bool] $bodyViewer
        IsScrollingBody = $isScrolling
        BodyViewer = $bodyViewer
        Chain = $chain
    }
}

function Assert-DialogElementInside(
    [string] $Label, [string] $Theme, [string] $Id, $Element, [System.Windows.Rect] $Client,
    $ViewportInfo, [double] $Tolerance) {
    $safeLabel = ([string] $Label) -replace '[\r\n;]', ' '
    $safeTheme = ([string] $Theme) -replace '[\r\n;]', ' '
    $safeId = ([string] $Id) -replace '[\r\n;]', ' '
    $bounds = $Element.Current.BoundingRectangle
    $insideClient = Test-RectInsideTolerance $bounds $Client $Tolerance
    $insideChain = Test-RectInsideTolerance $bounds $ViewportInfo.Chain.Rect $Tolerance
    $bodyRect = if ($ViewportInfo.IsBody) {
        $ViewportInfo.BodyViewer.Current.BoundingRectangle
    } else {
        [System.Windows.Rect]::Empty
    }
    $insideBody = -not $ViewportInfo.IsBody -or (Test-RectInsideTolerance $bounds $bodyRect $Tolerance)
    if (-not $insideClient -or -not $insideChain -or -not $insideBody) {
        $boundsText = ([string] $bounds) -replace '[\r\n;]', ' '
        $bodyText = ([string] $bodyRect) -replace '[\r\n;]', ' '
        $chainText = ([string] $ViewportInfo.Chain.Rect) -replace '[\r\n;]', ' '
        $clientText = ([string] $Client) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "DialogElementContainmentFailed; Label=$safeLabel; Theme=$safeTheme; Id=$safeId; Bounds=$boundsText; BodyViewport=$bodyText; ViewportChain=$chainText; Client=$clientText; Tolerance=$Tolerance")
        throw "$safeLabel $safeId is not fully visible inside its body viewport and dialog client."
    }
    $bounds
}

function Assert-ConfirmationCloseIsNeutral([string] $Label, [string] $Theme, $AccentFill) {
    $close = Wait-ForUi { By-Id 'CloseButton' } "$Label default Close button"
    $closeFill = Measure-DialogButtonFill $close "$Label Close" $Theme
    $distance = [Math]::Sqrt(
        [Math]::Pow($closeFill.Red - $AccentFill.Red, 2) +
        [Math]::Pow($closeFill.Green - $AccentFill.Green, 2) +
        [Math]::Pow($closeFill.Blue - $AccentFill.Blue, 2))
    if ($distance -lt 12) {
        [Console]::Error.WriteLine("ConsentCloseAccentFailed; Label=$Label; Theme=$Theme; Close=$($closeFill.Hex); Accent=$($AccentFill.Hex); Distance=$distance")
        throw "$Label Close button matches the accent fill."
    }
    Write-Host ('PASS: {0} [{1}] safe-default Close fill {2} differs from accent fill {3} (RGB distance={4:F1}).' -f
        $Label, $Theme, $closeFill.Hex, $AccentFill.Hex, $distance)
}

function Measure-CommandPaletteAccentFill([string] $Theme) {
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } "$Theme command palette accent anchor"
    $anchor.SetFocus()
    Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } "$Theme command palette accent reference"
    $open = Wait-ForUi { By-Id 'PrimaryButton' } "$Theme command palette accent button"
    $fill = Measure-DialogButtonFill $open "$Theme command palette accent reference" $Theme
    Close-Dialog 'Command palette accent reference' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
    $fill
}

function Assert-ConsentTone([string] $Label, [switch] $Caution) {
    if ($Caution) {
        $null = Wait-ForUi { By-Id 'ConsentCautionTitle' } "$Label caution title"
    }
    else {
        $null = Wait-ForUi { -not (By-Id 'ConsentCautionTitle') } "$Label informational title"
    }
    Write-Host ('PASS: {0} uses the {1} title treatment.' -f $Label, $(if ($Caution) { 'caution' } else { 'informational' }))
}

function Test-RectInsideTolerance([System.Windows.Rect] $Inner, [System.Windows.Rect] $Outer, [double] $Tolerance) {
    if ($Inner.IsEmpty -or $Outer.IsEmpty -or $Inner.Width -le 0 -or $Inner.Height -le 0) { return $false }
    $m = Get-RectMargins $Inner $Outer
    ($m.Left, $m.Top, $m.Right, $m.Bottom | Measure-Object -Minimum).Minimum -ge -$Tolerance
}

function Get-DialogBodyViewport($Element, $Parts, [scriptblock] $Reacquire, [string] $Description) {
    $chain = Get-ViewportChain $Element $Reacquire $Description
    $bodyViewer = $null
    foreach ($viewer in $chain.Viewers) {
        if (-not [System.Windows.Automation.Automation]::Compare($viewer, $Parts.Host)) {
            $bodyViewer = $viewer
            break
        }
    }
    $isScrolling = $false
    if ($bodyViewer) {
        $scroll = $null
        if ($bodyViewer.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)) {
            $isScrolling = $scroll.Current.HorizontallyScrollable -or $scroll.Current.VerticallyScrollable
        }
    }
    [pscustomobject]@{
        IsBody = [bool] $bodyViewer
        IsScrollingBody = $isScrolling
        BodyViewer = $bodyViewer
        Chain = $chain
    }
}

function Assert-DialogElementInside(
    [string] $Label, [string] $Theme, [string] $Id, $Element, [System.Windows.Rect] $Client,
    $ViewportInfo, [double] $Tolerance) {
    $safeLabel = ([string] $Label) -replace '[\r\n;]', ' '
    $safeTheme = ([string] $Theme) -replace '[\r\n;]', ' '
    $safeId = ([string] $Id) -replace '[\r\n;]', ' '
    $bounds = $Element.Current.BoundingRectangle
    $insideClient = Test-RectInsideTolerance $bounds $Client $Tolerance
    $insideChain = Test-RectInsideTolerance $bounds $ViewportInfo.Chain.Rect $Tolerance
    $bodyRect = if ($ViewportInfo.IsBody) {
        $ViewportInfo.BodyViewer.Current.BoundingRectangle
    } else {
        [System.Windows.Rect]::Empty
    }
    $insideBody = -not $ViewportInfo.IsBody -or (Test-RectInsideTolerance $bounds $bodyRect $Tolerance)
    if (-not $insideClient -or -not $insideChain -or -not $insideBody) {
        $boundsText = ([string] $bounds) -replace '[\r\n;]', ' '
        $bodyText = ([string] $bodyRect) -replace '[\r\n;]', ' '
        $chainText = ([string] $ViewportInfo.Chain.Rect) -replace '[\r\n;]', ' '
        $clientText = ([string] $Client) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "DialogElementContainmentFailed; Label=$safeLabel; Theme=$safeTheme; Id=$safeId; Bounds=$boundsText; BodyViewport=$bodyText; ViewportChain=$chainText; Client=$clientText; Tolerance=$Tolerance")
        throw "$safeLabel $safeId is not fully visible inside its body viewport and dialog client."
    }
    $bounds
}

function Assert-DialogGeometry([string] $Label, [string] $Theme, [string[]] $Ids = @(), [string[]] $Buttons = @('CloseButton'),
    [switch] $CheckTheme) {
    $script:phase = "dialog geometry: $Label ($Theme)"
    $script:lastRect = [System.Windows.Rect]::Empty
    $parts = Wait-ForUi {
        $found = Get-DialogParts
        if ($found) {
            $now = $found.Host.Current.BoundingRectangle
            $same = $now -eq $script:lastRect
            $script:lastRect = $now
            if ($same) { $found }
        }
    } "the $Label dialog to open and settle"
    $hostRect = $parts.Host.Current.BoundingRectangle
    $client = $parts.Root.Current.BoundingRectangle
    $windowRect = $window.Current.BoundingRectangle
    Assert-DialogCentered $Label $Theme 'Open' $parts
    $null = Assert-RectInside $client $windowRect $dialogTolerance "$Label dialog root inside the window"
    if ($hostRect.Left -lt $client.Left - $dialogTolerance -or
        $hostRect.Right -gt $client.Right + $dialogTolerance) {
        [Console]::Error.WriteLine("DialogWidthFailed; $Label; Host=$hostRect; Layer=$client; Tolerance=$dialogTolerance")
        throw "$Label content scroll viewport is wider than the dialog layer."
    }

    $measuredDetail = $Label -match '^(Container details|Image details|View logs|Volume details)'
    $hostStatus = if ($measuredDetail) {
        Wait-ForUiOptional {
            $status = Get-DialogViewportStatus $parts
            if ($status -match 'Pinned=(True|False).*HostActual=[0-9]') { $status }
        } 5000
    }
    else {
        [string] $parts.Host.Current.ItemStatus
    }
    $reportedActual = $false
    $actualHeight = 0.0
    if ($hostStatus -match 'HostActual=') {
        $actualHeight = Get-DialogViewportActualHeight $hostStatus
        $reportedActual = $true
        if ($actualHeight -le 0 -or $actualHeight -gt $client.Height + $dialogTolerance) {
            throw "$Label actual content viewport height $actualHeight exceeds its $($client.Height)-pixel dialog layer."
        }
    }
    elseif (-not $measuredDetail) {
        # Dialogs without PodWin's detail-body owner expose trustworthy UIA bounds for the template host.
        $null = Assert-RectInside $hostRect $client $dialogTolerance "$Label content scroll viewport"
    }
    else {
        Write-Host "NOTE: $Label uses a scroll extent UIA rectangle after a theme retemplate; native layout is proven by the dialog root and reachability checks."
    }
    Assert-ControlReachability $Label "$Theme dialog" $parts.Root
    $script:phase = "dialog geometry elements: $Label ($Theme)"

    $expected = @($Buttons | ForEach-Object { $_ }) + @($Ids)
    $measured = [System.Collections.Generic.List[object]]::new()
    foreach ($id in $expected) {
        $element = Wait-ForUi { By-Id $id } "$Label $id"
        if (-not $element) {
            throw "$Label is missing the on-screen element $id."
        }
        $measured.Add([pscustomobject]@{ Id = $id; Element = $element })
    }

    $contentSpan = [System.Windows.Rect]::new($hostRect.Left, $client.Top, $hostRect.Width, $client.Height)
    $worstHorizontal = [double]::MaxValue
    $outsideScrollingLeaves = [System.Windows.Rect]::Empty
    $bodyChecked = 0
    foreach ($entry in $measured) {
        $id = $entry.Id
        $element = $entry.Element
        $viewportInfo = Get-DialogBodyViewport $element $parts { By-Id $id } "$Label $id"
        if ($viewportInfo.IsScrollingBody) {
            try {
                $element = Wait-InViewport { By-Id $id } "$Label $id" -PreserveFocus
            }
            catch {
                $safeLabel = ([string] $Label) -replace '[\r\n;]', ' '
                $safeTheme = ([string] $Theme) -replace '[\r\n;]', ' '
                $safeId = ([string] $id) -replace '[\r\n;]', ' '
                $bounds = try {
                    $candidate = By-Id $id
                    if ($candidate) { $candidate.Current.BoundingRectangle }
                    else { [System.Windows.Rect]::Empty }
                } catch { [System.Windows.Rect]::Empty }
                [Console]::Error.WriteLine(
                    "DialogElementContainmentFailed; Label=$safeLabel; Theme=$safeTheme; Id=$safeId; Bounds=$bounds; Reason=scroll-to-view-failed")
                throw
            }
            $viewportInfo = Get-DialogBodyViewport $element $parts { By-Id $id } "$Label $id after scrolling"
            $b = Assert-DialogElementInside $Label $Theme $id $element $client $viewportInfo $dialogTolerance
            $bodyChecked++
        }
        else {
            $b = Assert-DialogElementInside $Label $Theme $id $element $client $viewportInfo $dialogTolerance
            $outsideScrollingLeaves.Union($b)
        }
        if ($b.IsEmpty) { throw "$Label $($element.Current.AutomationId) has empty UIA bounds." }
        $horizontal = Get-RectMargins $b $contentSpan
        if ([Math]::Min($horizontal.Left, $horizontal.Right) -lt -$dialogTolerance) {
            $safeLabel = ([string] $Label) -replace '[\r\n;]', ' '
            $safeTheme = ([string] $Theme) -replace '[\r\n;]', ' '
            $safeId = ([string] $id) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine(
                "DialogElementContainmentFailed; Label=$safeLabel; Theme=$safeTheme; Id=$safeId; Bounds=$b; ContentSpan=$contentSpan; Reason=outside-horizontal-content-span")
            throw "$safeLabel $safeId is wider than the dialog content span."
        }
        $worstHorizontal = [Math]::Min(
            $worstHorizontal, [Math]::Min($horizontal.Left, $horizontal.Right))
        if ([Math]::Min($horizontal.Left, $horizontal.Right) -lt 1) {
            $elementType = Get-UiDiagnosticValue { $element.Current.ControlType.ProgrammaticName }
            $elementId = Get-UiDiagnosticValue { $element.Current.AutomationId }
            $elementName = Get-UiDiagnosticValue { $element.Current.Name }
            Write-Host "NOTE: $Label $elementType id='$elementId' name='$elementName' bounds=$b content=$contentSpan"
        }
    }
    if ($outsideScrollingLeaves.IsEmpty) { throw "$Label has no measured elements outside the scrolling body." }
    $surfaceMargins = Assert-RectInside $outsideScrollingLeaves $client $dialogTolerance "$Label measured elements outside scrolling body"
    Write-Host ('MEASURED: {0} [{1}] root margins to window L{2:F0} T{3:F0} R{4:F0} B{5:F0}; outside-scroll-to-layer L{6:F0} T{7:F0} R{8:F0} B{9:F0}; min element margin to content width={10:F1}px; checked {11} elements ({12} body, {13} outside scrolling body)' -f
        $Label, $Theme, (Get-RectMargins $client $windowRect).Left, (Get-RectMargins $client $windowRect).Top,
        (Get-RectMargins $client $windowRect).Right, (Get-RectMargins $client $windowRect).Bottom,
        $surfaceMargins.Left, $surfaceMargins.Top, $surfaceMargins.Right, $surfaceMargins.Bottom, $worstHorizontal,
        $measured.Count, $bodyChecked, ($measured.Count - $bodyChecked))
    if ($CheckTheme) {
        if ($script:highContrast) { Write-Host "SKIPPED (high contrast): $Label [$Theme] dialog background luminance check" }
        else { Measure-DialogBackground $outsideScrollingLeaves $Theme $Label }
    }
}

function Resize-DialogGeometryWindow([string] $State, $Original, $ResizeTarget) {
    $transform = $window.GetCurrentPattern([System.Windows.Automation.TransformPattern]::Pattern)
    if (-not $transform.Current.CanResize) {
        [Console]::Error.WriteLine("DialogResizeCanResizeFailed; State=$State")
        throw 'The window cannot be resized for dialog geometry.'
    }
    if (-not $transform.Current.CanMove) {
        [Console]::Error.WriteLine("DialogResizeCanMoveFailed; State=$State")
        throw 'The window cannot be moved for dialog geometry.'
    }
    $before = $window.Current.BoundingRectangle
    if ($State -eq 'Expanded') {
        $transform.Move($ResizeTarget.Left, $ResizeTarget.Top)
        $transform.Resize($ResizeTarget.Width, $ResizeTarget.Height)
    }
    else {
        $transform.Resize($Original.Width, $Original.Height)
        $transform.Move($Original.Left, $Original.Top)
    }

    $script:dialogResizePrevious = [System.Windows.Rect]::Empty
    $settled = Wait-ForUiOptional {
        $now = $window.Current.BoundingRectangle
        $same = $now -eq $script:dialogResizePrevious
        $script:dialogResizePrevious = $now
        $inside = $now.Left -ge $ResizeTarget.WorkLeft - 1 -and $now.Top -ge $ResizeTarget.WorkTop - 1 -and
            $now.Right -le $ResizeTarget.WorkRight + 1 -and $now.Bottom -le $ResizeTarget.WorkBottom + 1
        $targetMet = if ($State -eq 'Expanded') {
            $now.Width -ge $ResizeTarget.Width - 1 -and $now.Height -ge $ResizeTarget.Height - 1 -and
                $now.Width -gt $Original.Width -and $now.Height -gt $Original.Height
        } else {
            [Math]::Abs($now.Left - $Original.Left) -le 1 -and
                [Math]::Abs($now.Top - $Original.Top) -le 1 -and
                [Math]::Abs($now.Width - $Original.Width) -le 1 -and
                [Math]::Abs($now.Height - $Original.Height) -le 1
        }
        if ($same -and $inside -and $targetMet) { $now }
    } 10000
    if (-not $settled) {
        $after = $window.Current.BoundingRectangle
        [Console]::Error.WriteLine("DialogResizeFailed; State=$State; Before=$before; After=$after; Work=($($ResizeTarget.WorkLeft),$($ResizeTarget.WorkTop))..($($ResizeTarget.WorkRight),$($ResizeTarget.WorkBottom)); Target=$($ResizeTarget.Width)x$($ResizeTarget.Height); Restore=$Original")
        throw "The dialog geometry window did not settle in the $State state."
    }
    Write-Host "MEASURED: dialog geometry window $State bounds=$settled; work area=($($ResizeTarget.WorkLeft),$($ResizeTarget.WorkTop))..($($ResizeTarget.WorkRight),$($ResizeTarget.WorkBottom)); target=$($ResizeTarget.Width)x$($ResizeTarget.Height); restore=$Original"
}

function Assert-PinnedDetailHeader([string] $Label, [string] $Theme, [string] $State,
    [string] $HeaderId, [string] $TabsId) {
    $parts = Wait-ForUiOptional { Get-DialogParts } 5000
    $scrollHost = if ($parts) { $parts.Host } else { $null }
    $header = Wait-ForUiOptional { By-Id $HeaderId } 5000
    $tabs = Wait-ForUiOptional { By-Id $TabsId } 5000
    $viewportStatus = Wait-ForUiOptional {
        $status = Get-DialogViewportStatus $parts
        if ($status -match 'Pinned=(True|False)') { $status }
    } 5000
    if (-not $scrollHost -or -not ($viewportStatus -match 'Pinned=(True|False)')) {
        throw "$Label did not report its measured pinned/scrolling layout mode."
    }
    Assert-DialogCentered $Label $Theme $State $parts
    $pinned = $Matches[1] -eq 'True'
    if (-not $pinned) {
        [Console]::Error.WriteLine("DetailDialogUnpinnedFailed; Label=$Label; Theme=$Theme; State=$State; Layout=$viewportStatus")
        throw "$Label sections must stay in a starred row."
    }
    Write-Host "MEASURED: $Label [$Theme/$State] layout '$viewportStatus'"
    $inside = $scrollHost -and $header -and $tabs -and
        (Test-ElementWithin $header $scrollHost) -and (Test-ElementWithin $tabs $scrollHost) -and
        (Test-RectInside $header.Current.BoundingRectangle $scrollHost.Current.BoundingRectangle) -and
        (Test-RectInside $tabs.Current.BoundingRectangle $scrollHost.Current.BoundingRectangle)
    if (-not $inside) {
        $hostRect = if ($scrollHost) { $scrollHost.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
        $headerRect = if ($header) { $header.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
        $tabsRect = if ($tabs) { $tabs.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
        [Console]::Error.WriteLine("PinnedDetailHeaderContainmentFailed; Label=$Label; Theme=$Theme; State=$State; Host=$hostRect; Header=$headerRect; Tabs=$tabsRect")
        throw "$Label header and tabs are not inside ContentScrollViewer."
    }

    $scroll = $null
    $hasScroll = $scrollHost.TryGetCurrentPattern(
        [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll)
    $verticallyScrollable = $hasScroll -and $scroll.Current.VerticallyScrollable
    $headerTopBefore = $header.Current.BoundingRectangle.Top
    $tabsTopBefore = $tabs.Current.BoundingRectangle.Top
    $headerDelta = 0.0
    $tabsDelta = 0.0
    $reachedEnd = $true
    $restored = $true
    if ($verticallyScrollable) {
        $original = $scroll.Current.VerticalScrollPercent
        try {
            $scroll.SetScrollPercent(
                [System.Windows.Automation.ScrollPattern]::NoScroll, 100)
            $reachedEnd = [bool](Wait-ForUiOptional {
                if ($scroll.Current.VerticalScrollPercent -ge 99.9) { $true }
            } 5000)
            $moved = Wait-ForUi {
                $nextHeader = By-Id $HeaderId
                $nextTabs = By-Id $TabsId
                if ($nextHeader -and $nextTabs) {
                    [pscustomobject]@{
                        Header = $nextHeader.Current.BoundingRectangle.Top
                        Tabs = $nextTabs.Current.BoundingRectangle.Top
                    }
                }
            } "$Label header and tabs after scrolling"
            $headerDelta = [Math]::Abs($moved.Header - $headerTopBefore)
            $tabsDelta = [Math]::Abs($moved.Tabs - $tabsTopBefore)
        }
        catch { $reachedEnd = $false }
        finally {
            try {
                $scroll.SetScrollPercent(
                    [System.Windows.Automation.ScrollPattern]::NoScroll, $original)
            }
            catch { $restored = $false }
        }
    }
    $unchangedChrome = $headerDelta -le 1 -and $tabsDelta -le 1
    if (-not $reachedEnd -or -not $restored -or -not $unchangedChrome) {
        [Console]::Error.WriteLine("PinnedDetailHeaderScrollFailed; Label=$Label; Theme=$Theme; State=$State; VerticallyScrollable=$verticallyScrollable; ReachedEnd=$reachedEnd; Restored=$restored; HeaderDelta=$headerDelta; TabsDelta=$tabsDelta")
        throw "$Label header or tabs moved while ContentScrollViewer scrolled."
    }
    Write-Host "PASS: $Label [$Theme/$State] header and tabs started inside ContentScrollViewer; mode=pinned; verticalRange=$verticallyScrollable; headerDelta=$headerDelta; tabsDelta=$tabsDelta."
}

function Assert-DetailDialogPinnedResizeCycle([string] $Label, [string] $Theme,
    [string] $HeaderId, [string] $TabsId) {
    Assert-PinnedDetailHeader $Label $Theme 'Minimum' $HeaderId $TabsId
    $original = $window.Current.BoundingRectangle
    $work = Get-WindowMonitorWorkRectangle $process.MainWindowHandle
    $target = Get-DialogGeometryResizeTarget $original $work (Get-NativeScale).Rasterization
    if (-not $target.CanExpand) {
        [Console]::Error.WriteLine("DialogResizeSkipped; Reason=NoLargerTarget; Minimum=$original; Work=($($work.Left),$($work.Top))..($($work.Right),$($work.Bottom)); Target=$($target.Width)x$($target.Height)")
        return
    }
    Resize-DialogGeometryWindow 'Expanded' $original $target
    Assert-PinnedDetailHeader $Label $Theme 'Expanded' $HeaderId $TabsId
    Resize-DialogGeometryWindow 'Minimum' $original $target
    Assert-PinnedDetailHeader $Label $Theme 'Minimum-restored' $HeaderId $TabsId
}

function Scroll-ConsentContentToEnd([string] $Label) {
    $scrollHost = By-Id 'ConsentContentScroll'
    $scroll = $null
    if ($scrollHost -and
        $scrollHost.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
        return
    }

    $scrollHost = By-Id 'ContentScrollViewer'
    $scroll = $null
    if ($scrollHost -and
        $scrollHost.TryGetCurrentPattern(
            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) {
        $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100)
    }
}

function Assert-ConsentLayout([string] $Label, [string] $FirstValue) {
    $script:phase = "consent layout: $Label"
    $parts = Wait-ForUi { Get-DialogParts } "$Label dialog parts"
    $textType = @([System.Windows.Automation.ControlType]::Text)
    $texts = Get-DialogElements $parts.Root $textType
    if (-not @($texts | Where-Object { $_.Current.AutomationId -eq 'ConsentExplanation' }).Count) {
        Scroll-ConsentContentToEnd "$Label consent"
    }
    $texts = Wait-ForUi {
        $found = Get-DialogElements $parts.Root $textType
        if (@($found | Where-Object { $_.Current.AutomationId -eq 'ConsentExplanation' }).Count) { $found }
    } "the $Label explanation to scroll into view"
    $labels = @($texts | Where-Object { $_.Current.AutomationId -like 'ConsentFieldLabel*' } | Sort-Object { $_.Current.AutomationId })
    $values = @($texts | Where-Object { $_.Current.AutomationId -like 'ConsentFieldValue*' } | Sort-Object { $_.Current.AutomationId })
    $explanation = @($texts | Where-Object { $_.Current.AutomationId -eq 'ConsentExplanation' })[0]
    if ($labels.Count -lt 1 -or $labels.Count -ne $values.Count) {
        throw "$Label shows $($labels.Count) field labels and $($values.Count) field values; expected equal counts of at least 1."
    }
    if ($values[0].Current.Name -ne $FirstValue) {
        throw "$Label first field value is '$($values[0].Current.Name)'; expected '$FirstValue'."
    }
    $client = $parts.Root.Current.BoundingRectangle
    $span = [System.Windows.Rect]::new($parts.Host.Current.BoundingRectangle.Left, $client.Top,
        $parts.Host.Current.BoundingRectangle.Width, $client.Height)
    $minGap = [double]::MaxValue
    for ($i = 0; $i -lt $labels.Count; $i++) {
        $labelRect = $labels[$i].Current.BoundingRectangle
        $valueRect = $values[$i].Current.BoundingRectangle
        if ($RightToLeft) {
            if ($labelRect.Left -lt $valueRect.Right - $dialogTolerance) {
                throw "$Label $($labels[$i].Current.AutomationId) starts at $($labelRect.Left), past its value at $($valueRect.Right)."
            }
            $minGap = [Math]::Min($minGap, $labelRect.Left - $valueRect.Right)
        } else {
            if ($labelRect.Right -gt $valueRect.Left + $dialogTolerance) {
                throw "$Label $($labels[$i].Current.AutomationId) ends at $($labelRect.Right), past its value at $($valueRect.Left)."
            }
            $minGap = [Math]::Min($minGap, $valueRect.Left - $labelRect.Right)
        }
    }
    $valueBottom = ($values | ForEach-Object { $_.Current.BoundingRectangle.Bottom } | Measure-Object -Maximum).Maximum
    $explanationBounds = $explanation.Current.BoundingRectangle
    if ($explanationBounds.Top -lt $valueBottom - $dialogTolerance) {
        throw "$Label explanation starts at $($explanationBounds.Top), above its field values' bottom at $valueBottom."
    }
    foreach ($element in @($labels) + @($values) + @($explanation)) {
        $null = Assert-RectInside $element.Current.BoundingRectangle $span $dialogTolerance `
            "$Label $($element.Current.AutomationId) inside the dialog content width"
    }
    Write-Host ('MEASURED: {0} consent layout fields={1}; min label-to-value gap={2:F1}px; explanation top={3:F0} vs values bottom={4:F0}' -f
        $Label, $labels.Count, $minGap, $explanationBounds.Top, $valueBottom)
}

function Assert-DetailTabStrip([string] $Label, [string] $TabsId, [string[]] $TabIds) {
    # Dead per-tab close buttons are gone: exactly the expected section items, no CloseButton inside the section bar,
    # and one footer Close inside this dialog (not an unrelated closable shell control).
    $script:phase = "$Label section bar"
    $script:lastDetailTabState = 'section bar not found'
    try {
        $state = Wait-ForUi {
            try {
                $readStep = 'tabs'
                $tabs = By-Id $TabsId
                if (-not $tabs -or $tabs.Current.IsOffscreen) {
                    $script:lastDetailTabState = 'section bar missing or offscreen'
                    return
                }
                $readStep = 'dialog'
                $dialogParts = Get-DialogParts
                if (-not $dialogParts -or -not (Test-ElementWithin $tabs $dialogParts.Root)) {
                    $script:lastDetailTabState = 'section bar is outside the open dialog'
                    return
                }
                $readStep = 'items'
                $itemCondition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                    [System.Windows.Automation.ControlType]::ListItem)
                $items = @($tabs.FindAll([System.Windows.Automation.TreeScope]::Descendants, $itemCondition))
                $readStep = 'item ids'
                $itemIds = @($items | ForEach-Object { $_.Current.AutomationId })
                $missingIds = @($TabIds | Where-Object { $itemIds -notcontains $_ })
                $orderedIdsMatch = $itemIds.Count -eq $TabIds.Count
                for ($index = 0; $orderedIdsMatch -and $index -lt $TabIds.Count; $index++) {
                    $orderedIdsMatch = [string]::Equals(
                        $itemIds[$index], $TabIds[$index], [StringComparison]::Ordinal)
                }
                $readStep = 'section close'
                $closeCondition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton')
                $hasSectionClose = [bool]($tabs.FindFirst(
                    [System.Windows.Automation.TreeScope]::Descendants, $closeCondition))
                $readStep = 'footer close'
                $footerCondition = [System.Windows.Automation.AndCondition]::new(
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, 'CloseButton'),
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                        [System.Windows.Automation.ControlType]::Button))
                $footer = @($dialogParts.Root.FindAll(
                    [System.Windows.Automation.TreeScope]::Descendants, $footerCondition))
                $script:lastDetailTabState = "Type=$($tabs.Current.ControlType.ProgrammaticName); Items=$($items.Count); Ids=$($itemIds -join ','); Missing=$($missingIds -join ','); Order=$orderedIdsMatch; SectionClose=$hasSectionClose; FooterClose=$($footer.Count)"
                if ($tabs.Current.ControlType -eq [System.Windows.Automation.ControlType]::Group -and
                    $items.Count -eq $TabIds.Count -and
                    $missingIds.Count -eq 0 -and $orderedIdsMatch -and
                    -not $hasSectionClose -and $footer.Count -eq 1) {
                    [pscustomobject]@{ Tabs = $tabs; Items = $items }
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                $script:lastDetailTabState =
                    "ReadUnavailable=$readStep;$($_.Exception.GetType().Name)"
            }
        } "$Label section bar to realize its exact items and one footer Close"
    }
    catch {
        [Console]::Error.WriteLine("DetailTabStripFailed; Label=$Label; TabsId=$TabsId; $script:lastDetailTabState")
        throw
    }
    Assert-VisibleBounds $state.Tabs $window.Current.BoundingRectangle "$Label section bar"
}

function Get-ImageInspectCount {
    # The fake runtime trace is exposed on PageTitle; count image-inspect records in its Trace= field.
    $title = Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the image-inspect trace'
    $status = $title.Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') { throw "Status has no trace: $status" }
    @($Matches[1].Split(',') | Where-Object { $_ -eq 'image-inspect' }).Count
}

function Get-VolumeInspectCount {
    $title = Wait-ForUi { By-Id 'PageTitle' } 'PageTitle for the volume-inspect trace'
    $status = $title.Current.ItemStatus
    if ($status -notmatch 'Trace=([^;]*)') { throw "Status has no trace: $status" }
    @($Matches[1].Split(',') | Where-Object { $_ -eq 'volume-inspect' }).Count
}

function Wait-DialogOpenerState([string] $Label, [string] $OpenerId, [switch] $Prefix) {
    $deadline = [DateTime]::UtcNow.AddSeconds([Math]::Min([double] $TimeoutSeconds, 2.0))
    $lastReadSucceeded = $false
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        try {
            $opener = if ($Prefix) { By-IdPrefix $OpenerId } else { By-Id $OpenerId }
            $lastReadSucceeded = $true
            if ($opener) {
                return [pscustomobject]@{
                    Found = $true; Enabled = [bool] $opener.Current.IsEnabled
                }
            }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            $lastReadSucceeded = $false
        }
        Start-Sleep -Milliseconds 100
    }
    if ($lastReadSucceeded) {
        return [pscustomobject]@{ Found = $false; Enabled = $false }
    }
    $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
    $diagnosticId = ([string] $OpenerId) -replace '[\r\n;]', ' '
    $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
    [Console]::Error.WriteLine(
        "DialogOpenerStateFailed; Label=$diagnosticLabel; Id=$diagnosticId; Phase=$diagnosticPhase")
    throw 'The dialog opener remained unreadable after the dialog closed.'
}

function Close-Dialog([string] $Label, [string] $OpenerId, [switch] $Escape, [string] $GoneId = 'ContentScrollViewer', [switch] $OpenerPrefix) {
    $script:phase = "closing $Label"
    if ($Escape) { Send-Chord @() ([uint16] 0x1B) }
    else {
        $close = Wait-ForUi { $element = By-Id 'CloseButton'; if ($element -and $element.Current.IsEnabled) { $element } } "$Label footer Close button"
        $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    }
    $null = Wait-ForUi { -not (By-Id $GoneId) } "$Label to close"
    if ($OpenerId) {
        $openerState = Wait-DialogOpenerState $Label $OpenerId -Prefix:$OpenerPrefix
        if (-not $openerState.Found) {
            $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
            $diagnosticId = ([string] $OpenerId) -replace '[\r\n;]', ' '
            $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            Write-Host "NOTE: DialogOpenerMissing; Label=$diagnosticLabel; Id=$diagnosticId; Phase=$diagnosticPhase"
            return
        }
        if (-not $openerState.Enabled) {
            $diagnosticLabel = ([string] $Label) -replace '[\r\n;]', ' '
            $diagnosticId = ([string] $OpenerId) -replace '[\r\n;]', ' '
            $diagnosticPhase = ([string] $script:phase) -replace '[\r\n;]', ' '
            Write-Host "NOTE: DialogOpenerDisabled; Label=$diagnosticLabel; Id=$diagnosticId; Phase=$diagnosticPhase"
            return
        }
        Assert-FocusedId $OpenerId "focus returned to $OpenerId after closing $Label" -Prefix:$OpenerPrefix
    }
}

function Select-DialogTab([string] $Id) {
    # SelectorBarItem exposes ListItem with SelectionItem; fall back to Invoke when a build exposes only Invoke.
    $item = Wait-ForUi { $element = By-Id $Id; if ($element -and -not $element.Current.IsOffscreen) { $element } } "the $Id section item"
    $selection = $null
    if ($item.TryGetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection)) {
        $selection.Select()
        $null = Wait-ForUi { $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } "$Id selected"
        return
    }
    $invoke = $null
    if ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $invoke)) {
        $invoke.Invoke()
        return
    }
    throw "$Id section item exposes neither SelectionItem nor Invoke."
}

function Set-DialogAppearance([string] $Theme) {
    $script:phase = "$Theme appearance"
    (Wait-ForUi { By-Id 'NavigateSettings' } 'Settings navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Set-SettingsScrollTop
    $picker = Wait-InViewport { By-Id 'SettingsAppearancePicker' } 'appearance picker'
    $picker = Wait-ForUi { $element = By-Id 'SettingsAppearancePicker'; if ($element -and
        (Test-VisibleBounds $element (Get-ViewportChain $element).Rect)) { $element } } `
        "$Theme appearance picker visible after Settings navigation"
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Id "SettingsAppearance$Theme" } "$Theme appearance").
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.ItemStatus.Contains(";Theme=$Theme;")
    } "$Theme theme"
    if ($ConsentPreview) {
        # The consent journey measures the dialog after it opens; Settings itself can animate continuously
        # while the system high-contrast palette is active, so a fixed post-selection settle is less reliable.
        Start-Sleep -Milliseconds 500
    }
    else {
        Wait-ForSettingsLayoutToSettle "$Theme Settings layout"
    }
    $script:dialogAppearance = $Theme
}

function Get-TitleBarParts([switch] $AllowHiddenBack) {
    $bar = Wait-ForUi { By-Id 'ShellTitleBar' } 'the title bar'
    $icon = $bar.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Image))
    $parts = [ordered]@{
        Bar = $bar; Back = By-Id 'PART_BackButton'; Toggle = By-Id 'PART_PaneToggleButton'; Icon = $icon; Title = By-Id 'PART_TitleText'
        Search = By-Id 'CommandPaletteButton'; Session = By-Id 'SessionStatusButton'
        # A maximized window exposes its middle caption button as Restore.
        Minimize = By-Id 'Minimize'; Maximize = $(if ($m = By-Id 'Maximize') { $m } else { By-Id 'Restore' }); Close = By-Id 'Close'
    }
    foreach ($name in $parts.Keys) {
        $allowedHidden = ($AllowHiddenBack -and $name -eq 'Back') -or $name -eq 'Title'
        if (-not $parts[$name] -and -not $allowedHidden) {
            throw "Title bar part $name is not exposed through UI Automation."
        }
    }
    $rects = [ordered]@{}
    foreach ($name in $parts.Keys) {
        $rects[$name] = if ($parts[$name]) { $parts[$name].Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    }
    return $rects
}

function Measure-TitleContrast([string] $Label) {
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $titleElement = Wait-ForUi { By-Id 'PART_TitleText' } "$Label title text"
    $title = $titleElement.Current.BoundingRectangle
    $left = [int]($title.Left - $outer.Left)
    $top = [int]($title.Top - $outer.Top)
    $right = [int]($title.Right - $outer.Left)
    $bottom = [int]($title.Bottom - $outer.Top)
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path ("titlebar-$Label.png") } else { $null }
    $script:lastSample = -1.0
    $null = Wait-ForUi {
        $script:sample = [PodWinSmoke.Capture]::MaxContrast($process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
            $left, $top, $right, $bottom, $savePath)
        $stable = $script:sample -ge 0 -and [Math]::Abs($script:sample - $script:lastSample) -lt 0.01
        $script:lastSample = $script:sample
        $stable
    } "a stable $Label title contrast sample"
    Write-Host ('MEASURED: {0} title text contrast={1:F3} (box x={2}..{3}, y={4}..{5})' -f $Label, $script:sample, $left, $right, $top, $bottom)
    return $script:sample
}

function Get-NavigationPaneOpenWidth([double] $TextScale) {
    $growth = [Math]::Min([Math]::Max($TextScale - 1, 0), 1)
    return 220 + (320 - 220) * $growth
}

function Get-NativeScale {
    $status = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.ItemStatus.Contains('RasterizationScale=') -and $title.Current.ItemStatus.Contains('TextScale=')) {
            $title.Current.ItemStatus
        }
    } 'the native scale status'
    $raster = [regex]::Match($status, 'RasterizationScale=([0-9.]+)').Groups[1].Value
    $text = [regex]::Match($status, 'TextScale=([0-9.]+)').Groups[1].Value
    $hc = [regex]::Match($status, 'HighContrast=(True|False)').Groups[1].Value
    if (-not $raster -or -not $text) { throw "The native smoke status does not report RasterizationScale and TextScale: $status" }
    $invariant = [System.Globalization.CultureInfo]::InvariantCulture
    return [pscustomobject]@{
        RasterizationText = $raster; TextText = $text
        Rasterization = [double]::Parse($raster, $invariant); Text = [double]::Parse($text, $invariant)
        HighContrast = if ($hc) { $hc -eq 'True' } else { $null }
    }
}

function Convert-TitleBarRegionRects([string] $Value) {
    foreach ($entry in @($Value.Split('|', [StringSplitOptions]::RemoveEmptyEntries))) {
        $coordinates = @($entry.Split(',') | ForEach-Object { [int]::Parse($_,
            [System.Globalization.NumberStyles]::Integer, [System.Globalization.CultureInfo]::InvariantCulture) })
        if ($coordinates.Count -ne 4) { throw "Invalid native title-bar region rectangle '$entry'." }
        [System.Windows.Rect]::new($coordinates[0], $coordinates[1], $coordinates[2], $coordinates[3])
    }
}

function Get-NativeTitleBarRegions {
    $status = Wait-ForUi {
        $title = By-Id 'PageTitle'
        if ($title -and $title.Current.ItemStatus -match
            'PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)') {
            $title.Current.ItemStatus
        }
    } 'the native title-bar drag region report'
    $match = [regex]::Match($status,
        'PassthroughRegions=(?<Passthrough>[^;]+);CaptionRegions=(?<Caption>[^;]+)')
    [pscustomobject]@{
        Passthrough = @(Convert-TitleBarRegionRects $match.Groups['Passthrough'].Value)
        Caption = @(Convert-TitleBarRegionRects $match.Groups['Caption'].Value)
    }
}

function Assert-TitleBarCaptionAlignment([string] $Label) {
    $script:phase = "$Label title bar alignment"
    $script:settledKey = $null
    $script:settledParts = $null
    $null = Wait-ForUi {
        $parts = Get-TitleBarParts -AllowHiddenBack
        $key = ($parts.Values | ForEach-Object { $_.ToString() }) -join ';'
        $settled = $key -eq $script:settledKey
        $script:settledKey = $key
        $script:settledParts = $parts
        $settled
    } "a settled $Label title bar layout"
    $r = $script:settledParts
    $scale = Get-NativeScale
    $close = $r.Close
    # WinUI keeps the 48 DIP title bar and 32 DIP caption buttons top-anchored, so the buttons are flush with the bar top
    # and the content is centered on the bar. The caption buttons are not centered on the bar.
    $barCenter = $r.Bar.Top + $r.Bar.Height / 2
    $topDelta = [Math]::Abs($close.Top - $r.Bar.Top)
    $barHeightExcess = $close.Height - $r.Bar.Height
    $titleBarDipWidth = $r.Bar.Width / $scale.Rasterization
    $sessionDip = $r.Session.Height / $scale.Rasterization
    # Caption line height is 16 DIP; 22 DIP allows for the title-bar pill's control padding and borders.
    $oneLineMax = (16 * $scale.Text) + 22
    Write-Host ('MEASURED title bar {0}: bar={1}, close={2}, scale={3}, text={4}, session={5:F1} DIP, one-line max={6:F1} DIP' -f
        $Label, $r.Bar, $close, $scale.RasterizationText, $scale.TextText, $sessionDip, $oneLineMax)

    $failures = @()
    if ($topDelta -gt 2) { $failures += "caption buttons top differs from the bar top by $topDelta px" }
    if ($barHeightExcess -gt 2) { $failures += "caption buttons are $barHeightExcess px taller than the title bar" }
    $deltas = [ordered]@{}
    foreach ($part in 'Back', 'Toggle', 'Icon', 'Title', 'Search', 'Session') {
        $rect = $r[$part]
        if ($rect.IsEmpty) {
            $hiddenByCompactState = $part -eq 'Title' -and $titleBarDipWidth -lt 1000
            if ($part -ne 'Back' -and -not $hiddenByCompactState) {
                $failures += "$part has no on-screen bounds"; continue
            }
            $reason = if ($hiddenByCompactState) { 'the compact title-bar state' } else { 'this state' }
            Write-Host "NOTE: $Label title bar has no $part bounds (hidden in $reason); its alignment is not measured."
            continue
        }
        $delta = [Math]::Abs(($rect.Top + $rect.Height / 2) - $barCenter)
        $deltas[$part] = $delta
        if ($delta -gt 3) { $failures += "$part center is $delta px from the title bar center" }
    }
    if ($sessionDip -gt $oneLineMax) {
        $failures += "session status pill is $sessionDip DIP tall; one-line maximum is $oneLineMax DIP"
    }
    $searchDipWidth = $r.Search.Width / $scale.Rasterization
    $searchDipHeight = $r.Search.Height / $scale.Rasterization
    $searchLabelThresholdDip = 1140 * [Math]::Min([Math]::Max($scale.Text, 1), 2)
    if ($titleBarDipWidth -lt $searchLabelThresholdDip) {
        if ($searchDipWidth -lt 32 -or $searchDipHeight -lt 32) {
            $failures += "compact search target is $searchDipWidth by $searchDipHeight DIP; both dimensions must be at least 32 DIP"
        }
        if ([Math]::Abs($searchDipWidth - 40) -gt 1) {
            $failures += "search pill is $searchDipWidth DIP wide below $searchLabelThresholdDip DIP; expected 40 DIP"
        }
        if ([Math]::Abs($searchDipHeight - 40) -gt 1) {
            $failures += "search pill is $searchDipHeight DIP tall below $searchLabelThresholdDip DIP; expected 40 DIP"
        }
    }
    elseif ($searchDipWidth -lt 239 -or $searchDipWidth -gt 361) {
        $failures += "search pill is $searchDipWidth DIP wide at $titleBarDipWidth DIP window width"
    }
    if ($r.Session.Left -gt $r.Search.Left) {
        $captionStart = ($r.Minimize.Left, $r.Maximize.Left, $r.Close.Left | Measure-Object -Minimum).Minimum
        $captionGapDip = ($captionStart - $r.Session.Right) / $scale.Rasterization
        if ([Math]::Abs($captionGapDip - 16) -gt 2) {
            $failures += "session trailing edge is $captionGapDip DIP from caption buttons"
        }
        Write-Host ('MEASURED title bar {0} caption gap: {1:F1} DIP; search target: {2:F1} x {3:F1} DIP at {4:F1} DIP title bar width.' -f
            $Label, $captionGapDip, $searchDipWidth, $searchDipHeight, $titleBarDipWidth)
    }
    $windowRect = $window.Current.BoundingRectangle
    $regions = Wait-ForUi {
        $candidate = Get-NativeTitleBarRegions
        $searchCenterX = $r.Search.Left + $r.Search.Width / 2 - $windowRect.Left
        $searchCenterY = $r.Search.Top + $r.Search.Height / 2 - $windowRect.Top
        $sessionCenterX = $r.Session.Left + $r.Session.Width / 2 - $windowRect.Left
        $sessionCenterY = $r.Session.Top + $r.Session.Height / 2 - $windowRect.Top
        if (@($candidate.Passthrough | Where-Object { $_.Contains($searchCenterX, $searchCenterY) }).Count -gt 0 -and
            @($candidate.Passthrough | Where-Object { $_.Contains($sessionCenterX, $sessionCenterY) }).Count -gt 0) {
            $candidate
        }
    } "$Label native passthrough regions to contain the interactive title-bar controls"
    $nativePartRegions = [ordered]@{}
    $nativeRegionTolerancePixels = 4
    foreach ($part in 'Search', 'Session') {
        $rect = $r[$part]
        $centerX = $rect.Left + $rect.Width / 2 - $windowRect.Left
        $centerY = $rect.Top + $rect.Height / 2 - $windowRect.Top
        $nativeMatches = @($regions.Passthrough | Where-Object {
            $relative = $_
            $relative.Inflate(4, 4)
            $relative.Contains($centerX, $centerY)
        })
        if (-not $nativeMatches) {
            $failures += "$part center is not in a native Passthrough region"
            continue
        }
        $nativePartRegions[$part] = $nativeMatches[0]
        $nativeWidthDelta = [Math]::Abs($nativeMatches[0].Width - $rect.Width)
        $nativeHeightDelta = [Math]::Abs($nativeMatches[0].Height - $rect.Height)
        # The native geometry is measured in physical pixels; excess is bounded on both sides so a
        # passthrough region cannot consume the caption or drag area.
        if ($nativeWidthDelta -gt $nativeRegionTolerancePixels -or $nativeHeightDelta -gt $nativeRegionTolerancePixels) {
            $failures += "$part native Passthrough size differs by $nativeWidthDelta by $nativeHeightDelta px"
        }
    }
    if ($nativePartRegions.Contains('Search') -and $nativePartRegions.Contains('Session') -and
        $nativePartRegions.Search.IntersectsWith($nativePartRegions.Session)) {
        $failures += "Search and Session native Passthrough regions overlap"
    }
    $captionWidthDip = if ($regions.Caption.Count) {
        ($regions.Caption | ForEach-Object { $_.Width } | Measure-Object -Maximum).Maximum /
            $scale.Rasterization
    } else { 0 }
    if ($captionWidthDip -lt 48) {
        $failures += "largest native Caption region is only $captionWidthDip DIP"
    }
    $deltaText = @($deltas.Keys | ForEach-Object { '{0}={1:F1}' -f $_, $deltas[$_] }) -join ', '
    Write-Host ('MEASURED title bar {0} alignment: caption top delta={1:F1}, caption height excess={2:F1}; content center deltas to bar: {3}; passthrough={4}, caption={5}' -f
        $Label, $topDelta, $barHeightExcess, $deltaText, $regions.Passthrough.Count, $regions.Caption.Count)
    if ($failures) { throw "Title bar $Label is misaligned with the caption buttons: $($failures -join '; ')." }
    Write-Host "PASS: title bar $Label is aligned with the caption buttons at $($scale.RasterizationText) display scale."
}

function Assert-CaptionGlyph([string] $Theme) {
    if ($script:highContrast) { Write-Host "SKIPPED (high contrast): $Theme caption glyph contrast gate"; return }
    $script:phase = "$Theme caption glyph"
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $minimize = Wait-ForUi { By-Id 'Minimize' } "$Theme Minimize caption button"
    $rect = $minimize.Current.BoundingRectangle
    $left = [int]($rect.Left - $outer.Left)
    $top = [int]($rect.Top - $outer.Top)
    $right = [int]($rect.Right - $outer.Left)
    $bottom = [int]($rect.Bottom - $outer.Top)
    # A dark glyph is darker than its background in Light; a light glyph is lighter in Dark.
    $polarity = if ($Theme -eq 'Light') { -1 } else { 1 }
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path "caption-$Theme.png" } else { $null }
    $script:lastGlyph = $null
    $script:glyph = $null
    try {
        $null = Wait-ForUi {
            $stats = [PodWinSmoke.Capture]::GlyphStats($process.MainWindowHandle, [int]$outer.Width, [int]$outer.Height,
                $left, $top, $right, $bottom, 6, $polarity, $savePath)
            $key = if ($stats) { '{0}|{1}' -f $stats[0], $stats[2] } else { $null }
            $stable = $key -and $key -eq $script:lastGlyph
            $script:lastGlyph = $key
            if ($stable) { $script:glyph = $stats }
            $stable
        } "a stable $Theme caption glyph capture"
    }
    catch {
        throw "Caption glyph evidence is unsupported on this host: PrintWindow returned no usable capture of the Minimize button. $($_.Exception.Message)"
    }
    $count = [int]$script:glyph[0]
    $separation = $script:glyph[1]
    $background = $script:glyph[2]
    Write-Host ('MEASURED caption glyph {0}: pixels={1}, separation={2:F3}, background={3:F3}' -f $Theme, $count, $separation, $background)
    if ($count -lt 4) { throw "The $Theme Minimize caption glyph is not visible ($count stroke pixels; at least 4 are required)." }
    Write-Host "PASS: $Theme Minimize caption glyph contrasts with its button background."
}

function Close-CleanlyAndAssert([string] $Label) {
    $script:phase = "$Label normal close"
    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request normal close.' }
    $null = $process.WaitForExit($TimeoutSeconds * 1000)
    $hasExited = $process.HasExited
    $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
    $remaining = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
        [System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
    Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remaining
    Write-Host "PASS: $Label closed normally with exit code zero and no remaining top-level windows."
}

function Restore-PodWinForeground {
    # UIA SetFocus asks the launched window to activate; the foreground check then confirms it.
    (Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor').SetFocus()
    Assert-ForegroundWindow
}

function Assert-TitleBarDimming {
    Initialize-KeyboardInput
    Add-Type -AssemblyName System.Windows.Forms
    $null = Wait-ForUi { By-Id 'PART_TitleText' } 'the title text'
    $script:phase = 'active title contrast'
    Restore-PodWinForeground
    $active = Measure-TitleContrast 'active'
    if ($active -lt 0.30) { throw "The active title text has too little contrast to measure dimming ($active)." }

    $script:phase = 'inactive title contrast'
    $helper = [System.Windows.Forms.Form]::new()
    try {
        $helper.Text = 'PodWin harness helper'
        $helper.ShowInTaskbar = $false
        $helper.StartPosition = [System.Windows.Forms.FormStartPosition]::Manual
        $helper.Size = [System.Drawing.Size]::new(280, 120)
        $helper.Location = [System.Drawing.Point]::new(60, 60)
        $helper.Show()
        $null = $helper.Activate()
        $deadline = [DateTime]::UtcNow.AddSeconds(5)
        while ([DateTime]::UtcNow -lt $deadline -and [PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $helper.Handle) {
            $null = [PodWinSmoke.Keyboard]::SetForegroundWindow($helper.Handle)
            [System.Windows.Forms.Application]::DoEvents()
            Start-Sleep -Milliseconds 100
        }
        if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -ne $helper.Handle) {
            throw 'Windows declined the harness helper window foreground request; inactive dimming cannot be proven.'
        }
        if ([PodWinSmoke.Keyboard]::GetForegroundWindow() -eq $process.MainWindowHandle) { throw 'PodWin is still the foreground window.' }
            $inactive = Measure-TitleContrast 'inactive'
            Write-Host ('MEASURED: inactive/active title contrast ratio={0:F3}' -f ($inactive / $active))
            if ($script:highContrast) {
                # High contrast owns the caption palette. Windows may intentionally keep active and
                # inactive caption text identical; requiring luminance dimming would reduce its contract.
                if ([Math]::Abs($inactive - $active) -gt 0.08) {
                    [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; inactive=$inactive; highContrast=True")
                    throw 'The high-contrast title text did not retain the system foreground contrast while inactive.'
                }
            }
            elseif (-not ($inactive -le $active * 0.85 -and $inactive -le $active - 0.08)) {
                [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; inactive=$inactive; highContrast=False")
                throw 'The title text did not dim when the window was inactive.'
            }
    }
    finally { $helper.Close(); $helper.Dispose() }

    $script:phase = 'reactivated title contrast'
    Restore-PodWinForeground
    $restored = Measure-TitleContrast 'reactivated'
    if ([Math]::Abs($restored - $active) -gt 0.08) {
        [Console]::Error.WriteLine("TitleDimming gate failed; active=$active; reactivated=$restored")
        throw 'The title text did not return to its active look.'
    }
    if ($script:highContrast) {
        Write-Host ('PASS: the high-contrast title text retained system foreground contrast while inactive ({0:F3} -> {1:F3}) and reactivated ({2:F3}).' -f $active, $inactive, $restored)
    }
    else {
        Write-Host ('PASS: the title text dimmed when inactive (contrast {0:F3} -> {1:F3}) and returned when reactivated ({2:F3}).' -f $active, $inactive, $restored)
    }
}

function Format-TitleRect($Rect) { '{0:F0}..{1:F0}' -f $Rect.Left, $Rect.Right }

function Assert-TitleBarRightToLeft($Ltr) {
    $r = Get-TitleBarParts
    $caption = [Math]::Min($r.Minimize.Left, [Math]::Min($r.Maximize.Left, $r.Close.Left))
    $parts = 'Back', 'Toggle', 'Icon', 'Title', 'Search', 'Session'
    Write-Host ('MEASURED: RTL bar={0}; caption buttons start at {1:F0}; ' -f (Format-TitleRect $r.Bar), $caption +
        (($parts | ForEach-Object { "$_=$(Format-TitleRect $r[$_])" }) -join '; '))
    Write-Host ('MEASURED: LTR bar={0}; ' -f (Format-TitleRect $Ltr.Bar) + (($parts | ForEach-Object { "$_=$(Format-TitleRect $Ltr[$_])" }) -join '; '))
    $overlap = @($parts | Where-Object { $r[$_].Right -gt $caption })
    if ($overlap) {
        [Console]::Error.WriteLine("TitleBar RTL gate failed; $($overlap -join ',') overlap the caption buttons at $caption.")
        throw 'Title bar content overlaps the caption buttons.'
    }
    $ltrOrdered = $Ltr.Back.Left -lt $Ltr.Toggle.Left -and $Ltr.Toggle.Left -lt $Ltr.Icon.Left -and $Ltr.Icon.Left -lt $Ltr.Title.Left
    $mirrored = $r.Back.Left -gt $r.Toggle.Left -and $r.Toggle.Left -gt $r.Icon.Left -and $r.Icon.Left -gt $r.Title.Left
    if (-not $ltrOrdered -or -not $mirrored) {
        [Console]::Error.WriteLine("TitleBar RTL gate failed; ltrOrdered=$ltrOrdered; mirrored=$mirrored")
        throw 'The title bar content is not mirrored for right-to-left.'
    }
    if (-not ($Ltr.Session.Left -gt $Ltr.Search.Left -and $r.Session.Left -lt $r.Search.Left)) {
        throw 'The session button does not move from the visual right of search in left-to-right to the visual left in right-to-left.'
    }
    if ($r.Session.IntersectsWith($r.Search)) {
        throw 'The right-to-left session and command palette buttons overlap.'
    }
    $center = ($r.Bar.Left + $r.Bar.Right) / 2
    $ltrCenter = ($Ltr.Bar.Left + $Ltr.Bar.Right) / 2
    if (-not ($r.Back.Left -gt $center -and $Ltr.Back.Right -lt $ltrCenter)) {
        throw 'The back button is not on the leading edge (right in right-to-left, left otherwise).'
    }
    Write-Host 'PASS: right-to-left mirrors the title-bar anatomy, places Session left of Search, and avoids caption and control overlap.'
}

function Assert-TitleBarJourney {
    Assert-TitleBarDimming
    $ltr = Get-TitleBarParts
    Assert-TitleBarCaptionAlignment 'left-to-right'
    Set-MinimumWindow
    Close-CleanlyAndAssert 'the left-to-right run'

    $script:phase = 'right-to-left launch'
    $info = [System.Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $path
    $info.WorkingDirectory = Split-Path -Parent $path
    $info.UseShellExecute = $false
    $info.RedirectStandardError = $true
    $info.Arguments = '--native-smoke-rtl'
    $script:process.Dispose()
    $script:process = Invoke-StartupProcess $info
    $script:stderr = $script:process.StandardError.ReadToEndAsync()
    $script:window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the right-to-left native window'
    Assert-Calls 0 $startupTrace
    $script:phase = 'right-to-left title bar'
    Assert-TitleBarRightToLeft $ltr
    Assert-TitleBarCaptionAlignment 'right-to-left'
    Assert-AccessKeyTipsOnEveryDestination 'RightToLeft'
    Assert-Calls 0 $startupTrace
}

function Assert-LongSessionName {
    $longName = 'UISmokeLongUnbrokenSessionName0123456789abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZTAIL'
    Set-DialogAppearance 'Light'
    (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
    $picker = Open-SessionPickerReady
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    (Wait-ForUi { By-Name $longName } 'long session name').
        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { By-Id 'ConsentFieldValue0' } 'the long session name consent value'

    # Reads the value's text and every line rectangle; returns null until the value exists.
    # FindText is unsupported by the WinUI TextBlock provider, so the last line is the greatest-Top rect.
    $readLongName = {
        $value = By-Id 'ConsentFieldValue0'
        if (-not $value) { return $null }
        $range = $value.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
        $lineRects = @($range.GetBoundingRectangles())
        [pscustomobject]@{
            Element = $value
            Name = $value.Current.Name
            Text = $range.GetText(-1)
            Lines = $lineRects
            LineTops = @($lineRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
            LastLine = $lineRects | Sort-Object -Property Top -Descending | Select-Object -First 1
        }
    }
    # The dialog title "Connect to {name}?" wraps like the value; its rects are read the same way.
    $readTitle = {
        # The dialog container shares this Name, so select the Text element that supports TextPattern.
        $titleCondition = [System.Windows.Automation.AndCondition]::new(
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text),
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::NameProperty, "Connect to ${longName}?"))
        $title = $window.FindAll([System.Windows.Automation.TreeScope]::Descendants, $titleCondition) |
            Where-Object { -not $_.Current.IsOffscreen -and
                $_.GetSupportedPatterns() -contains [System.Windows.Automation.TextPattern]::Pattern } |
            Select-Object -First 1
        if (-not $title) { return $null }
        $range = $title.GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange
        $titleRects = @($range.GetBoundingRectangles())
        [pscustomobject]@{
            Element = $title
            Text = $range.GetText(-1)
            Lines = $titleRects
            LineTops = @($titleRects | ForEach-Object { [math]::Round($_.Top) } | Sort-Object -Unique)
            LastLine = $titleRects | Sort-Object -Property Top -Descending | Select-Object -First 1
        }
    }
    $null = Wait-ForUi {
        $measure = & $readLongName
        $titleMeasure = & $readTitle
        $measure -and $measure.LineTops.Count -ge 2 -and $measure.Lines.Count -gt 0 -and
            @($measure.Lines | Where-Object { $_.IsEmpty -or $_.Top -lt 0 }).Count -eq 0 -and
            $titleMeasure -and $titleMeasure.LineTops.Count -ge 2 -and $titleMeasure.Lines.Count -gt 0 -and
            @($titleMeasure.Lines | Where-Object { $_.IsEmpty -or $_.Top -lt 0 }).Count -eq 0
    } 'the wrapped long session name and title with every line rendered'

    $m = & $readLongName
    if ($m.Name -ne $longName) { throw "Long session name consent value Name was '$($m.Name)', not the full name." }
    if ($m.Text -ne $longName) { throw "Long session name TextPattern text was '$($m.Text)', not the full name." }
    if ($m.LineTops.Count -lt 2) { throw "Long session name did not wrap; found $($m.LineTops.Count) line(s)." }
    $viewers = (Get-ViewportChain $m.Element).Viewers
    if ($viewers.Count -eq 0) { throw 'Long session name has no ScrollViewer ancestor to measure against.' }
    $viewport = $viewers[0].Current.BoundingRectangle
    $dialog = (Get-DialogParts).Root.Current.BoundingRectangle
    foreach ($rect in $m.Lines) {
        $null = Assert-RectInside $rect $viewport $dialogTolerance 'long name line inside the dialog content viewport'
        $null = Assert-RectInside $rect $dialog $dialogTolerance 'long name line inside the ContentDialog horizontally'
    }

    $t = & $readTitle
    if (-not $t) { throw "Connect dialog title 'Connect to ${longName}?' was not found." }
    if ($t.Text -ne "Connect to ${longName}?") { throw "Long session name title TextPattern text was '$($t.Text)', not the full title." }
    if ($t.LineTops.Count -lt 2) { throw "Long session name title did not wrap; found $($t.LineTops.Count) line(s)." }
    foreach ($rect in $t.Lines) {
        $null = Assert-RectInside $rect $dialog $dialogTolerance 'long name title line inside the ContentDialog'
    }
    Write-Host "MEASURED long session name: valueLines=$($m.LineTops.Count); lastLineRect=$($m.LastLine); titleLines=$($t.LineTops.Count); titleLastLineRect=$($t.LastLine); viewportRect=$viewport"

    Assert-DialogGeometry 'Long session consent' 'Light' -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
        -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
    Close-Dialog 'Long session consent' 'ConnectButton'
    Assert-Calls 0 $startupTrace
}

function Expand-DistributionDetails {
    $section = Wait-ForUi { By-Id 'SettingsDistributionDetails' } 'the distribution details expander'
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed) {
        $pattern.Expand()
    }
    $null = Wait-ForUi { By-Id 'CheckUpdates' } 'the Check for updates button'
}

function Get-ResourceValue([string] $Name, [string] $Language = 'en-US') {
    $resourcePath = Join-Path $PSScriptRoot "..\src\PodWin.App\Strings\$Language\Resources.resw"
    if (-not (Test-Path -LiteralPath $resourcePath)) {
        throw "Localized resources for '$Language' were not found at '$resourcePath'."
    }
    $resources = [xml](Get-Content -LiteralPath $resourcePath -Raw -Encoding UTF8)
    $entry = @($resources.root.data | Where-Object { $_.name -eq $Name })[0]
    if (-not $entry) { throw "Resource $Name was not found in Resources.resw." }
    return [string] $entry.value
}

function Assert-LanguageResources([string] $Language) {
    $expectedPageTitle = Get-ResourceValue -Name 'ShellPageTitle.Text' -Language $Language
    $expectedContainers = Get-ResourceValue `
        -Name 'ShellNavContainers.AutomationProperties.Name' -Language $Language
    $expectedImages = Get-ResourceValue `
        -Name 'ShellNavImages.AutomationProperties.Name' -Language $Language
    $null = Wait-ForUi {
        $pageTitle = By-Id 'PageTitle'
        $containers = By-Id 'NavigateContainers'
        $images = By-Id 'NavigateImages'
        if ($pageTitle -and $pageTitle.Current.Name -ceq $expectedPageTitle -and
            $containers -and $containers.Current.Name -ceq $expectedContainers -and
            $images -and $images.Current.Name -ceq $expectedImages) {
            $pageTitle
        }
    } "the $Language page title and navigation labels"
    Write-Host ("PASS: $Language localized page title='$expectedPageTitle'; " +
        "navigation='$expectedContainers','$expectedImages'.")
}

function ConvertTo-LfText([string] $Text) {
    return ($Text -replace "`r`n", "`n") -replace "`r", "`n"
}

function Wait-UpdateStatus([string] $Expected, [string] $What) {
    # The status TextBlock's AutomationProperties.Name is the fixed "Update status" label, so read its text instead.
    $null = Wait-InViewport { By-Name 'Update status' } $What -PreserveFocus
    $null = Wait-ForUi {
        $status = Visible-Name 'Update status'
        if ($status -and (Read-ElementText $status) -ceq $Expected) { $status }
    } $What
}

function Assert-ConsentFieldText(
    [string] $Channel, [string] $SourceEffect, [string] $Impact,
    [string] $Explanation, [string] $Command = '') {
    $expected = [ordered]@{
        ConsentFieldLabel0 = 'Channel'
        ConsentFieldValue0 = $Channel
        ConsentFieldLabel1 = 'Source / Effect'
        ConsentFieldValue1 = $SourceEffect
        ConsentFieldLabel2 = 'Impact'
        ConsentFieldValue2 = $Impact
    }
    if ($Command) {
        $expected.ConsentFieldLabel3 = 'Command'
        $expected.ConsentFieldValue3 = $Command
    }
    foreach ($id in $expected.Keys) {
        $element = Wait-ForUi {
            $candidate = By-Id $id
            if ($candidate) { $candidate }
        } "consent element $id"
        if ($element.Current.Name -ne $expected[$id]) {
            throw "Consent element $id was '$($element.Current.Name)', not '$($expected[$id])'."
        }
    }
    $explanationElement = Wait-ForUi { By-Id 'ConsentExplanation' } 'ConsentExplanation'
    $actualExplanation = ConvertTo-LfText (Read-ElementText $explanationElement)
    $expectedExplanation = ConvertTo-LfText $Explanation
    if (-not [string]::Equals($actualExplanation, $expectedExplanation, [StringComparison]::Ordinal)) {
        throw "ConsentExplanation text was '$actualExplanation', not '$expectedExplanation'."
    }
}

function Assert-ConsentBoundsSettled([string] $Label, [string] $Theme) {
    # Read-only: UIA property reads only, so focus, scroll position, and dialog state are left untouched.
    $script:phase = "consent bounds: $Label ($Theme)"
    $ids = @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentExplanation')
    $script:consentRects = @{}
    $beforeFocus = [System.Windows.Automation.AutomationElement]::FocusedElement
    $beforeId = if ($beforeFocus) { $beforeFocus.Current.AutomationId } else { $null }
    $parts = Wait-ForUi {
        $found = Get-DialogParts
        if ($found) {
            $hostRect = $found.Host.Current.BoundingRectangle
            $layerRect = $found.Root.Current.BoundingRectangle
            $windowRect = $window.Current.BoundingRectangle
            $settled = $true
            foreach ($id in $ids) {
                $element = By-Id $id
                if (-not $element -or $element.Current.IsOffscreen) { $settled = $false; continue }
                $rect = $element.Current.BoundingRectangle
                if ($rect.IsEmpty -or $rect.Width -le 0 -or $rect.Height -le 0) { $settled = $false; continue }
                $previous = $script:consentRects[$id]
                $script:consentRects[$id] = $rect
                if ($null -eq $previous -or $rect -ne $previous) { $settled = $false }
                if (-not ((Test-VisibleBounds $element $hostRect) -and (Test-VisibleBounds $element $layerRect) -and
                        (Test-VisibleBounds $element $windowRect))) { $settled = $false }
            }
            if ($settled) { $found }
        }
    } "$Label [$Theme] consent fields and explanation to settle inside the dialog viewports"
    $afterFocus = [System.Windows.Automation.AutomationElement]::FocusedElement
    $afterId = if ($afterFocus) { $afterFocus.Current.AutomationId } else { $null }
    if ($afterId -ne $beforeId) {
        $beforeFocusDetails = Format-FocusedElementFailureDetails $beforeFocus
        $afterFocusDetails = Format-FocusedElementFailureDetails $afterFocus
        [Console]::Error.WriteLine(
            "ConsentBoundsFocusFailed; Label=$Label; Theme=$Theme; Before=$beforeFocusDetails; After=$afterFocusDetails")
        throw "$Label consent bounds check moved focus."
    }
    $details = foreach ($id in $ids) { '{0}={1}' -f $id, $script:consentRects[$id] }
    $hostViewport = Get-UiDiagnosticValue { $parts.Host.Current.BoundingRectangle }
    Write-Host ('MEASURED: {0} [{1}] consent bounds {2}; host viewport={3}' -f
        $Label, $Theme, ($details -join '; '), $hostViewport)
}

function Wait-ConsentOpenerSettled([string] $OpenerId) {
    $null = Wait-ForUi { $opener = By-Id $OpenerId; if ($opener -and $opener.Current.IsEnabled) { $opener } } "the $OpenerId opener to be enabled"
}

function Test-ConsentFocusOnOpener([string] $OpenerId) {
    try {
        $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
        if ($focused -and (Test-PodWinOwnedElement $focused) -and $focused.Current.AutomationId -eq $OpenerId) {
            return $true
        }
        $opener = By-Id $OpenerId
        if ($opener -and $opener.Current.HasKeyboardFocus) { return $true }
        (Get-UiDiagnosticItemStatus) -match "(?:^|;)Focus=$([Regex]::Escape($OpenerId))(?:;|$)"
    }
    catch [System.Windows.Automation.ElementNotAvailableException] {
        return $false
    }
}

function Assert-ConsentFocusRestored([string] $OpenerId, [string] $Label, [string] $Theme) {
    $null = Wait-ForUi { Test-ConsentFocusOnOpener $OpenerId } "keyboard focus to return to the $OpenerId opener after declining $Label [$Theme]"
    Write-Host "PASS: focus returned to $OpenerId after declining $Label [$Theme]"
    $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
    $focusedDetails = Format-FocusedElementFailureDetails $focused
    Write-Host "MEASURED: focus after declining $Label [$Theme] = $focusedDetails"
}

function Assert-ConsentPreviewJourney {
    $checkTrace = "$startupTrace,update:check"
    $downloadTrace = "$checkTrace,update:download"
    $downloadTitle = 'Download PodWin 1.2.3?'
    $restartTitle = 'Restart and apply PodWin 1.2.3?'
    $startupTitle = 'Register PodWin to start at sign-in?'
    $downloadChannel = 'Direct'
    $restartChannel = 'Direct'
    $startupChannel = 'Direct'
    $downloadSourceEffect = 'GitHub Releases'
    $restartSourceEffect = 'Restarts PodWin'
    $startupSourceEffect = 'Windows Run key'
    $downloadSummary = 'Downloads the update from GitHub Releases without installing it or restarting PodWin.'
    $restartSummary = 'Closes PodWin now, applies the downloaded update, and restarts PodWin.'
    $startupSummary = 'Registers the displayed command in your Windows Run key if Windows allows startup.'
    $startupCommand = '"C:\Example\PodWin.exe"'
    $downloadExplanation = Get-ResourceValue 'ShellUpdateDownloadMessage'
    $restartExplanation = (Get-ResourceValue 'ShellUpdateRestartNoOwned') + "`n`n" + (Get-ResourceValue 'ShellUpdateRestartMessage')
    $startupExplanation = Get-ResourceValue 'DirectStartupConsentMessage'

    $script:phase = 'consent preview setup'
    Set-MinimumWindow
    Initialize-KeyboardInput

    $accentButtonFills = @{}
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        $accentButtonFills[$theme] = Measure-CommandPaletteAccentFill $theme
        $script:phase = "$theme consent preview check update"
        Expand-DistributionDetails
        if ($theme -eq 'Light') {
            Invoke-Button 'CheckUpdates'
            Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
            Assert-Calls 0 $checkTrace
        }

        $script:phase = "$theme consent preview download decline"
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Assert-ConsentFieldText $downloadChannel $downloadSourceEffect $downloadSummary $downloadExplanation
        Assert-ConsentBoundsSettled 'Download update' $theme
        Assert-DialogGeometry 'Download update' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-FocusedId 'CloseButton' "$theme download consent initial focus on Close"
        Assert-ConsentTone 'Download update'
        Assert-ConfirmationCloseIsNeutral 'Download update' $theme $accentButtonFills[$theme]
        if ($theme -eq 'Light') {
            Send-Chord @() ([uint16] 0x0D)
            $null = Wait-ForUi { -not (Visible-Name $downloadTitle) } 'the download confirmation to close on Enter'
        }
        else {
            Close-Dialog 'Download update' 'DownloadUpdate'
        }
        Wait-ConsentOpenerSettled 'DownloadUpdate'
        Assert-ConsentFocusRestored 'DownloadUpdate' 'download update' $theme
        Assert-Calls 0 $checkTrace
    }

    $script:phase = 'consent preview confirmed download'
    Invoke-Button 'DownloadUpdate'
    $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title before confirming'
    Invoke-Button 'PrimaryButton'
    Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
    Assert-Calls 0 $downloadTrace

    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        Expand-DistributionDetails

        $script:phase = "$theme consent preview restart decline"
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'
        Assert-ConsentFieldText $restartChannel $restartSourceEffect $restartSummary $restartExplanation
        Assert-ConsentBoundsSettled 'Restart and apply update' $theme
        Assert-DialogGeometry 'Restart and apply update' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentTone 'Restart and apply update'
        Close-Dialog 'Restart and apply update' 'ApplyUpdate'
        Wait-ConsentOpenerSettled 'ApplyUpdate'
        Assert-ConsentFocusRestored 'ApplyUpdate' 'restart and apply update' $theme
        Assert-Calls 0 $downloadTrace

        $script:phase = "$theme consent preview startup decline"
        $toggle = Wait-ForUi { By-Id 'DirectStartupToggle' } 'the Start at sign-in toggle'
        $toggle.SetFocus()
        $toggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
        $null = Wait-ForUi { Visible-Name $startupTitle } 'the startup confirmation title'
        Assert-ConsentFieldText $startupChannel $startupSourceEffect $startupSummary $startupExplanation $startupCommand
        Assert-ConsentBoundsSettled 'Start at sign-in Direct' $theme
        $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } 'startup ConsentExplanation'
        if ((Read-ElementText $explanation).Contains($startupCommand)) {
            throw "Startup ConsentExplanation contains the separately displayed command $startupCommand."
        }
        Assert-DialogGeometry 'Start at sign-in Direct' $theme -Ids @('ConsentFieldLabel0', 'ConsentFieldValue0', 'ConsentFieldLabel1', 'ConsentFieldValue1', 'ConsentFieldLabel2', 'ConsentFieldValue2', 'ConsentFieldLabel3', 'ConsentFieldValue3', 'ConsentExplanation') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        Assert-ConsentTone 'Start at sign-in Direct'
        Close-Dialog 'Start at sign-in Direct' 'DirectStartupToggle'
        $null = Wait-ForUi {
            $startupToggle = By-Id 'DirectStartupToggle'
            if ($startupToggle -and
                $startupToggle.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq [System.Windows.Automation.ToggleState]::Off) { $startupToggle }
        } 'the Start at sign-in toggle to return to Off'
        Wait-ConsentOpenerSettled 'DirectStartupToggle'
        Assert-ConsentFocusRestored 'DirectStartupToggle' 'Start at sign-in Direct' $theme
        $null = Wait-ForUi { Visible-Name 'Off. No startup command is registered for this installation.' } 'the Off startup status'
        Assert-Calls 0 $downloadTrace
    }

    Write-Host "PASS: consent preview opened download, restart, and startup confirmations in Light and Dark; only the download was confirmed and no restart, startup, or Run key write occurred. trace=$downloadTrace"
}

function Assert-UpdateRestartJourney {
    $topLevelWindows = @()
    $crashDialogs = @()
    try {
        $script:phase = 'update restart setup'
        Set-MinimumWindow
        Set-DialogAppearance 'Light'
        Expand-DistributionDetails

        $checkTrace = "$startupTrace,update:check"
        $downloadTrace = "$checkTrace,update:download"
        $downloadTitle = 'Download PodWin 1.2.3?'
        $restartTitle = 'Restart and apply PodWin 1.2.3?'

        $script:phase = 'accepted update restart check'
        Invoke-Button 'CheckUpdates'
        Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
        Assert-Calls 0 $checkTrace

        $script:phase = 'accepted update restart download'
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Invoke-Button 'PrimaryButton'
        Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
        Assert-Calls 0 $downloadTrace

        $script:phase = 'accepted update restart consent'
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'

        $exitWatch = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Button 'PrimaryButton'
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Refresh()
            $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
            $crashDialogs = @($topLevelWindows | Where-Object {
                    $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
                })
            throw "The accepted update restart did not exit within $TimeoutSeconds seconds."
        }
        $exitWatch.Stop()

        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        $crashDialogs = @($topLevelWindows | Where-Object {
                $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
            })
        $remainingWindows = $topLevelWindows.Count
        if ($crashDialogs.Count -ne 0) {
            throw 'The accepted update restart showed the PodWin crash dialog.'
        }
        Assert-NativeSmokeExit -HasExited $process.HasExited -ExitCode $process.ExitCode `
            -RemainingWindows $remainingWindows

        $stderrText = $stderr.GetAwaiter().GetResult()
        $updateApplyMarker = 'NativeSmoke: fake update apply-on-exit requested.'
        $applyMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateApplyMarker })
        if ($applyMarkers.Count -ne 1) {
            throw "The fake update backend received $($applyMarkers.Count) apply-on-exit requests."
        }

        Write-Host "MEASURED: accepted Restart and apply exited in $($exitWatch.ElapsedMilliseconds) ms; fake apply markers=$($applyMarkers.Count); crash dialogs=$($crashDialogs.Count); remaining top-level windows=$remainingWindows."
        Write-Host 'PASS: accepted Restart and apply requested fake apply-on-exit exactly once with zero real Velopack or network activity.'
        Write-Host 'PASS: accepted Restart and apply exited with code 0, no crash dialog, and no remaining top-level windows.'
    }
    catch {
        $failure = $_.Exception
        $diagnosticPhase = ([string]$script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "UpdateRestartFailed; Phase=$diagnosticPhase; HResult=$($failure.HResult); Type=$($failure.GetType().Name); TopLevelWindows=$($topLevelWindows.Count); CrashDialogs=$($crashDialogs.Count)")
        throw
    }
}

function Assert-UpdateRestartFailureJourney {
    $topLevelWindows = @()
    $crashDialogs = @()
    try {
        $script:phase = 'update restart failure setup'
        Set-MinimumWindow
        Set-DialogAppearance 'Dark'
        Expand-DistributionDetails

        $checkTrace = "$startupTrace,update:check"
        $downloadTrace = "$checkTrace,update:download"
        $downloadTitle = 'Download PodWin 1.2.3?'
        $restartTitle = 'Restart and apply PodWin 1.2.3?'
        $failureTitle = Get-ResourceValue 'ShellUpdateRestartFailedTitle'
        $failureMessage = Get-ResourceValue 'ShellUpdateRestartFailedMessage'
        $failureClose = Get-ResourceValue 'ShellUpdateRestartFailedClose'

        $script:phase = 'accepted update restart failure check'
        Invoke-Button 'CheckUpdates'
        Wait-UpdateStatus 'Version 1.2.3 is available. Download requires your approval.' 'the update available status'
        Assert-Calls 0 $checkTrace

        $script:phase = 'accepted update restart failure download'
        Invoke-Button 'DownloadUpdate'
        $null = Wait-ForUi { Visible-Name $downloadTitle } 'the download confirmation title'
        Invoke-Button 'PrimaryButton'
        Wait-UpdateStatus 'Version 1.2.3 is ready. Restart requires separate approval; closing normally will not apply it.' 'the update ready status'
        Assert-Calls 0 $downloadTrace

        $script:phase = 'accepted update restart failure consent'
        Invoke-Button 'ApplyUpdate'
        $null = Wait-ForUi { Visible-Name $restartTitle } 'the restart confirmation title'
        Invoke-Button 'PrimaryButton'
        $null = Wait-ForUi { Visible-Name $failureTitle } 'the update restart failed dialog title'

        $script:phase = 'update restart failure dialog assertions'
        $process.Refresh()
        if ($process.HasExited) { throw 'PodWin exited before the update restart failed dialog could be closed.' }
        $message = Wait-ForUi { Visible-Name $failureMessage } 'the update restart failed dialog message'
        if ((Read-ElementText $message) -cne $failureMessage) {
            throw "The update restart failed message does not equal '$failureMessage'."
        }
        $closeButton = Wait-ForUi { By-Id 'CloseButton' } 'the update restart failed dialog Close button'
        if ($closeButton.Current.Name -cne $failureClose) {
            throw "The update restart failed Close button is named '$($closeButton.Current.Name)' instead of '$failureClose'."
        }
        if ($EvidenceDirectory) { Save-DetailsScreenshot 'update-restart-failed-dark' }
        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))

        $script:phase = 'update restart failure close'
        $exitWatch = [Diagnostics.Stopwatch]::StartNew()
        Invoke-Button 'CloseButton'
        if (-not $process.WaitForExit($TimeoutSeconds * 1000)) {
            $process.Refresh()
            $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
            $crashDialogs = @($topLevelWindows | Where-Object {
                    $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
                })
            throw "The update restart failed dialog did not close and exit within $TimeoutSeconds seconds."
        }
        $exitWatch.Stop()

        $topLevelWindows = @([System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children,
                [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)))
        $crashDialogs = @($topLevelWindows | Where-Object {
                $_.Current.ClassName -eq '#32770' -and $_.Current.Name -eq 'PodWin'
            })
        $remainingWindows = $topLevelWindows.Count
        if ($crashDialogs.Count -ne 0) {
            throw 'The update restart failed dialog exit showed the PodWin crash dialog.'
        }
        Assert-NativeSmokeExit -HasExited $process.HasExited -ExitCode $process.ExitCode `
            -RemainingWindows $remainingWindows

        $stderrText = $stderr.GetAwaiter().GetResult()
        $updateRefusalMarker = 'NativeSmoke: fake update apply-on-exit refused.'
        $updateApplyMarker = 'NativeSmoke: fake update apply-on-exit requested.'
        $refusalMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateRefusalMarker })
        $applyMarkers = @($stderrText -split '\r?\n' | Where-Object { $_ -ceq $updateApplyMarker })
        if ($refusalMarkers.Count -ne 1) {
            throw "The fake update backend wrote $($refusalMarkers.Count) refusal markers."
        }
        if ($applyMarkers.Count -ne 0) {
            throw "The fake update backend wrote $($applyMarkers.Count) successful apply markers."
        }

        Write-Host "MEASURED: update restart failed dialog remained visible until Close; Close exited in $($exitWatch.ElapsedMilliseconds) ms; refusal markers=$($refusalMarkers.Count); apply markers=$($applyMarkers.Count); crash dialogs=$($crashDialogs.Count); remaining top-level windows=$remainingWindows."
        Write-Host 'PASS: dark update restart failed dialog showed exact resource text and closed PodWin with code 0, no crash dialog, and no remaining windows.'
    }
    catch {
        $failure = $_.Exception
        $diagnosticPhase = ([string]$script:phase) -replace '[\r\n;]', ' '
        [Console]::Error.WriteLine(
            "UpdateRestartFailureFailed; Phase=$diagnosticPhase; HResult=$($failure.HResult); Type=$($failure.GetType().Name); TopLevelWindows=$($topLevelWindows.Count); CrashDialogs=$($crashDialogs.Count)")
        throw
    }
}

function Test-ElementWithin($Element, $Root) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    $node = $Element
    while ($node) {
        if ([System.Windows.Automation.Automation]::Compare($node, $Root)) { return $true }
        $node = $walker.GetParent($node)
    }
    $false
}

# The user guide link lives in Settings > About (AboutUserGuideLink) since P4 removed it from the session flyout.
function Open-AboutUserGuide {
    Select-Navigation 'NavigateSettings' 'Settings navigation'
    $section = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'About section'
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -ne [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $pattern.Expand()
        $null = Wait-ForUi { $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded } 'About section expanded'
    }
    Invoke-Button 'AboutUserGuideLink'
}

# Restores the About expander to Collapsed, which Assert-SecondarySections requires as its starting state.
function Close-AboutUserGuide {
    $section = By-Id 'SettingsAboutDetails'
    if (-not $section) { return }
    $pattern = $section.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern)
    if ($pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Expanded) {
        $pattern.Collapse()
        $null = Wait-ForUi { $pattern.Current.ExpandCollapseState -eq [System.Windows.Automation.ExpandCollapseState]::Collapsed } 'About section collapsed'
    }
}

function Assert-ImagePullUnavailable([string] $Theme, [int] $Calls, [string] $Trace) {
    $titleText = Get-ResourceValue 'ImagePullDialogUnavailable.Title'
    $messageText = Get-ResourceValue 'ImagePullDialogUnavailable.Message'
    Invoke-Button 'ImagesPullOpenButton'
    $warning = Wait-ForUiOptional { By-Id 'ImagePullUnavailable' } ($TimeoutSeconds * 1000)
    $title = if ($warning) { Find-DescendantByExactName $warning $titleText } else { $null }
    $message = if ($warning) { Find-DescendantByExactName $warning $messageText } else { $null }
    $start = By-Id 'ImagePullStart'
    $reference = By-Id 'ImagePullReference'
    $signpost = By-Id 'ImagePullSignpost'
    $windowRect = $window.Current.BoundingRectangle
    if (-not $warning -or -not $title -or -not (Test-VisibleBounds $title $windowRect) -or
        -not $message -or -not (Test-VisibleBounds $message $windowRect) -or
        ($start -and -not $start.Current.IsOffscreen) -or
        ($reference -and -not $reference.Current.IsOffscreen) -or
        ($signpost -and -not $signpost.Current.IsOffscreen)) {
        $titleFound = [bool] $title
        $messageFound = [bool] $message
        [Console]::Error.WriteLine("ImagePullUnavailableFailed; Theme=$Theme; TitleFound=$titleFound; MessageFound=$messageFound; StartVisible=$($start -and -not $start.Current.IsOffscreen); ReferenceVisible=$($reference -and -not $reference.Current.IsOffscreen); SignpostVisible=$($signpost -and -not $signpost.Current.IsOffscreen)")
        throw 'The pull-unavailable warning did not expose only its title, message, action and Close button.'
    }
    Write-Host "PASS: $Theme pull-unavailable warning exposed '$titleText' and its complete message without a reference or review button."
    Close-Dialog 'Pull unavailable' 'ImagesPullOpenButton' -GoneId 'ImagePullUnavailable'
    Assert-Calls $Calls $Trace
    Invoke-Button 'ImagesPullOpenButton'
    $openControls = Wait-ForUi {
        $element = By-Id 'ImagePullOpenSessionControls'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'the Open session controls action in the pull warning'
    $openControls.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'ImagePullUnavailable') -and
        (Find-VisibleSessionFlyoutElement 'SessionFlyout') } 'the pull warning opening session controls'
    if (Visible-Name 'Pull this image?') { throw 'Open session controls started pull consent.' }
    Assert-Calls $Calls $Trace
    Close-SessionFlyout
}

function Write-UserGuideInitialFocusFailure(
    [string] $Theme, [int] $Attempt, $Focused, [string] $Step) {
    $focusedDetails = Format-FocusedElementFailureDetails $Focused
    [Console]::Error.WriteLine("UserGuideInitialFocusFailed; Theme=$Theme; Attempt=$Attempt; Step=$Step; $focusedDetails")
}

function Assert-MissingGuideJourney {
    Initialize-KeyboardInput
    $failedText = Get-ResourceValue 'UserGuideFailed'
    $transientTexts = @((Get-ResourceValue 'UserGuideLoading'), (Get-ResourceValue 'UserGuideReady'))
    $emptyPanes = @('UserGuideFilter', 'UserGuideText', 'UserGuideSections')
    $tab = [uint16] 0x09; $shift = [uint16] 0x10; $control = [uint16] 0x11
    $enter = [uint16] 0x0D; $keyK = [uint16] 0x4B
    if ($Arm64) {
        $linkId = 'Arm64LearnAboutSupport'
        Invoke-Button $linkId
        $null = Wait-ForUi { Visible-Name $failedText } 'the Arm64 missing user guide failure'
        Close-Dialog 'Arm64 missing user guide' $linkId -Escape -GoneId 'UserGuideSections'
        Assert-FocusedId $linkId 'Arm64 guide link after the missing-guide failure'
        Assert-Calls 0 $startupTrace
    }
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme

        $script:phase = "$theme missing user guide"
        Open-AboutUserGuide
        $status = Wait-ForUi { Visible-Name $failedText } 'the user guide read-failure status'
        $errorIcon = By-Id 'UserGuideErrorIcon'
        Assert-DialogGeometry 'Missing user guide' $theme -CheckTheme
        $parts = Get-DialogParts
        if (-not $parts -or -not (Test-ElementWithin $status $parts.Root)) { throw 'The user guide read-failure status is not inside the dialog.' }
        if (-not $errorIcon -or -not (Test-ElementWithin $errorIcon $parts.Root)) {
            throw "The user guide read-failure icon is not visible inside the dialog [$theme]."
        }
        if (-not (By-Id 'UserGuideStatus')) {
            throw "The accessible user guide status is missing [$theme]."
        }
        Assert-UserGuideHighContrastForeground $errorIcon 'critical error icon' 0 1 'WindowText'
        foreach ($text in $transientTexts) {
            if (Visible-Name $text) { throw "The failed user guide still shows '$text'." }
        }
        Assert-FocusedId 'CloseButton' "initial focus on the footer Close button after the user guide failed to load [$theme]"
        $closeButton = By-Id 'CloseButton'
        if (-not $closeButton -or -not (Test-ElementWithin $closeButton $parts.Root)) {
            throw "The focused Close button is not the user guide dialog's [$theme]."
        }
        $visible = Get-DialogElements $parts.Root @([System.Windows.Automation.ControlType]::Edit, [System.Windows.Automation.ControlType]::List)
        foreach ($id in $emptyPanes) {
            $paneVisible = Get-UiDiagnosticValue {
                @($visible | Where-Object { $_.Current.AutomationId -eq $id }).Count -gt 0
            }
            Write-Host "MEASURED: missing user guide [$theme] $id visible=$paneVisible"
        }

        # Every Tab and Shift+Tab stop stays in the dialog and skips the empty panes; a cyclic order returns to Close.
        $stops = [System.Collections.Generic.List[string]]::new()
        foreach ($backward in @($false, $false, $false, $true, $true, $true)) {
            if ($backward) { Send-Chord @($shift) $tab } else { Send-Chord ([uint16[]] @()) $tab }
            Start-Sleep -Milliseconds 400
            $focused = Wait-ForUi {
                try {
                    $candidate = [System.Windows.Automation.AutomationElement]::FocusedElement
                    if ($candidate -and (Test-PodWinOwnedElement $candidate)) { return $candidate }
                    $logical = $parts.Root.FindAll(
                        [System.Windows.Automation.TreeScope]::Descendants,
                        [System.Windows.Automation.Condition]::TrueCondition) |
                        Where-Object { $_.Current.HasKeyboardFocus } |
                        Select-Object -First 1
                    if ($logical) { $logical }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } "keyboard focus inside PodWin after Tab from the failed user guide [$theme]"
            $stop = '{0}:{1}' -f $focused.Current.AutomationId, $focused.Current.ClassName
            $stops.Add($stop)
            if (-not (Test-ElementWithin $focused $parts.Root)) { throw "Tab moved focus out of the failed user guide dialog to $stop [$theme]." }
            if ($emptyPanes -ccontains $focused.Current.AutomationId -or $focused.Current.ClassName -eq 'ListViewItem') {
                throw "Tab stopped on the empty user guide pane $stop [$theme]."
            }
        }
        Write-Host "MEASURED: missing user guide [$theme] Tab x3 then Shift+Tab x3 stops: $($stops -join ' > ')"
        Assert-FocusedId 'CloseButton' "focus back on the footer Close button after Tab x3 and Shift+Tab x3 [$theme]"
        Save-DetailsScreenshot "user-guide-missing-focus-$theme"
        Close-Dialog 'Missing user guide' 'AboutUserGuideLink' -Escape
        Close-AboutUserGuide
        Assert-Calls 0 $startupTrace
    }

    $script:phase = 'Dark missing user guide from palette'
    $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the session controls focus anchor before the palette'
    $anchor.SetFocus()
    Send-Chord @($control) $keyK
    $null = Wait-ForUi { By-Id 'CommandPaletteSearch' } 'the palette before the missing-guide action'
    Send-Text 'user guide'
    $null = Wait-ForUi {
        try {
            $rows = @(Get-PaletteResults)
            $rows.Count -eq 1 -and $rows[0].Current.Name.StartsWith('Open user guide', [StringComparison]::Ordinal)
        } catch [System.Windows.Automation.ElementNotAvailableException] { $false }
    } 'the missing user guide action'
    Send-Chord @() $enter
    $status = Wait-ForUi { Visible-Name $failedText } 'the missing user guide opened from the palette action'
    $parts = Get-DialogParts
    if (-not $parts -or -not (Test-ElementWithin $status $parts.Root)) {
        throw 'The palette user guide read-failure status is not inside the dialog.'
    }
    Close-Dialog 'Missing user guide from palette' 'SessionStatusButton' -Escape -GoneId 'UserGuideText'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: missing user guide showed its failure status and error icon, focused Close, kept Tab and Shift+Tab inside the dialog off the empty panes, and Esc restored focus to the opener in Light and Dark with no runtime dispatch.'
}

function Assert-DialogGeometryJourney {
    Initialize-KeyboardInput
    $containerTabs = [ordered]@{
        Overview = @('PublishedPortSchemePicker')
        Inspect = @('ContainerDetailsReveal', 'ContainerDetailsCopyJson', 'ContainerDetailsCopyVariable', 'ContainerDetailsCopyAll')
        Logs = @('ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsFollowPrompt')
    }
    $containerOverviewCards = @(
        'ContainerDetailsRuntimeImageCard',
        'ContainerDetailsNetworkingMountsCard',
        'ContainerDetailsPublishedPortsCard')
    $containerInspectCards = @(
        'ContainerDetailsEnvironmentVariablesCard',
        'ContainerDetailsRawInspectJsonCard')
    $containerTabIds = @($containerTabs.Keys | ForEach-Object { "ContainerDetails${_}Tab" })
    $assertContainerRowFit = {
        param([string] $State, [string] $Theme)
        $list = Wait-ForUi { By-Id 'ContainerInventory' } 'the container inventory'
        $row = @(Get-ListItems $list)[0]
        if (-not $row) { throw "No container row to measure for $State $Theme." }
        if (($MinimumSize -or $DialogGeometry) -and
            $row.GetSupportedPatterns() -contains [System.Windows.Automation.ScrollItemPattern]::Pattern) {
            $row.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
        }
        $textCondition = [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)
        $texts = @($row.FindAll([System.Windows.Automation.TreeScope]::Descendants, $textCondition))
        if ($texts.Count -lt 5) { throw "Expected name, image, state, status, and ports text in the first container row; found $($texts.Count)." }
        $chain = Get-ViewportChain $row
        $viewers = $chain.Viewers
        if ($viewers.Count -eq 0) { throw 'The container row has no ancestor scroll viewport.' }
        $viewport = $viewers[0].Current.BoundingRectangle
        $details = Find-DescendantByIdPrefix $row 'ContainerDetails_'
        $actions = Find-DescendantByIdPrefix $row 'ContainerActions_'
        $elements = [ordered]@{
            Name = $texts[0]; Image = $texts[1]; State = $texts[2]
            Status = $texts[3]; Ports = $texts[4]; Details = $details; Actions = $actions
        }
        $failures = [System.Collections.Generic.List[string]]::new()
        foreach ($key in $elements.Keys) {
            $element = $elements[$key]
            if (-not $element) { $failures.Add("$key missing"); continue }
            $bounds = $element.Current.BoundingRectangle
            if (-not (Test-RectInside $bounds $viewport)) { $failures.Add(('{0} {1}' -f $key, $bounds)) }
        }
        $rowRect = $row.Current.BoundingRectangle
        $rowScale = Get-NativeScale
        $null = Assert-ContainerRowHeight $row $rowScale.Rasterization $rowScale.Text $State $Theme
        if (($MinimumSize -or $DialogGeometry) -and $rowScale.Text -ge 2) {
            $rowHeightDip = $rowRect.Height / $rowScale.Rasterization
            $innerViewer = $viewers[0]
            $innerViewportRect = $innerViewer.Current.BoundingRectangle
            $innerScrollPattern = $null
            $hasInnerScrollPattern = $innerViewer.TryGetCurrentPattern(
                [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $innerScrollPattern)
            if (-not $hasInnerScrollPattern -or $null -eq $innerScrollPattern) {
                [Console]::Error.WriteLine("ContainerRowScrollEvidenceFailed; State=$State; Theme=$Theme; Reason=missing-scroll-pattern")
                throw "Container row fit requires ScrollPattern evidence from the inner container-list viewport."
            }
            $innerScrollable = $innerScrollPattern.Current.VerticallyScrollable
            $innerVerticalViewSize = $innerScrollPattern.Current.VerticalViewSize
            $status = Get-UiDiagnosticItemStatus
            $logicalEvidence = Get-ContainerInventoryScrollEvidence $status
            if ($null -eq $logicalEvidence) {
                [Console]::Error.WriteLine("ContainerRowLogicalEvidenceFailed; State=$State; Theme=$Theme; Reason=missing-duplicate-or-malformed-entry")
                throw "Container row fit requires exactly one valid ContainerInventory/ScrollViewer diagnostic entry."
            }
            $innerViewportHeightDip = $logicalEvidence.ViewportHeight
            $innerExtentHeightDip = $logicalEvidence.ExtentHeight
            $innerScrollableHeightDip = $logicalEvidence.ScrollableHeight
            $ancestorRectsPx = [System.Collections.Generic.List[string]]::new()
            $scrollPatternValues = [System.Collections.Generic.List[string]]::new()
            foreach ($ancestorViewer in $viewers) {
                $ancestorRect = $ancestorViewer.Current.BoundingRectangle
                [void] $ancestorRectsPx.Add((('{0};{1};{2};{3};{4};{5}' -f
                    $ancestorRect.Left, $ancestorRect.Top, $ancestorRect.Width,
                    $ancestorRect.Height, $ancestorRect.Right, $ancestorRect.Bottom)))
                $ancestorScrollPattern = $null
                $ancestorVerticallyScrollable = $false
                $ancestorVerticalViewSize = 0
                if ($ancestorViewer.TryGetCurrentPattern(
                    [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $ancestorScrollPattern)) {
                    $ancestorVerticallyScrollable = $ancestorScrollPattern.Current.VerticallyScrollable
                    $ancestorVerticalViewSize = $ancestorScrollPattern.Current.VerticalViewSize
                }
                [void] $scrollPatternValues.Add((('{0};{1}' -f
                    ([Convert]::ToInt32($ancestorVerticallyScrollable)),
                    $ancestorVerticalViewSize)))
            }
            $combinedIntersection = [System.Windows.Rect]::Intersect($rowRect, $chain.Rect)
            $combinedIntersectionHeightPx = if ($combinedIntersection.IsEmpty) {
                0
            } else {
                $combinedIntersection.Height
            }
            $fits = Test-ContainerRowFitDecision `
                $rowRect.Height $combinedIntersectionHeightPx $innerViewportHeightDip `
                $innerExtentHeightDip $innerScrollableHeightDip $true $innerScrollable $rowHeightDip
            if (-not $fits) {
                [Console]::Error.WriteLine((('{0};{1};{2};{3};{4};{5};{6};{7};{8};{9};{10};{11};{12};{13};{14};{15};{16};{17};{18};{19};{20};{21};{22}' -f
                    $rowScale.Rasterization, $rowScale.Text,
                    $rowRect.Left, $rowRect.Top, $rowRect.Width, $rowRect.Height, $rowRect.Right, $rowRect.Bottom,
                    $innerViewportRect.Left, $innerViewportRect.Top, $innerViewportRect.Width, $innerViewportRect.Height,
                    $innerViewportRect.Right, $innerViewportRect.Bottom,
                    $combinedIntersectionHeightPx,
                    $rowHeightDip, $innerViewportHeightDip, $innerExtentHeightDip,
                    ([Convert]::ToInt32($innerScrollable)), $innerScrollableHeightDip,
                    ([Math]::Max($rowHeightDip, 92)),
                    ($ancestorRectsPx -join '|'),
                    ($scrollPatternValues -join '|'))))
                throw "Light container row is not fully visible in the inner container-list viewport ($State, $Theme)."
            }
            Write-Host ('MEASURED: Text200 inventory list viewport={0:F1} DIP row={1:F1} DIP required={2:F1} DIP' -f `
                ($innerViewportHeightDip - 0), $rowHeightDip, ([Math]::Max($rowHeightDip, 92)))
        }
        Write-Host ('MEASURED: container row fit state={0} theme={1} viewport={2:F1} row={3:F1}' -f
            $State, $Theme, $viewport.Height, $rowRect.Height)
        if ($failures.Count -gt 0) {
            [Console]::Error.WriteLine("ContainerRowFitFailed; State=$State; Theme=$Theme; Viewport=$viewport; Row=$rowRect; Elements=$($failures -join '; ')")
            throw "Container row elements must fit inside the ContainerInventory scroll viewport ($State, $Theme)."
        }
    }
    $trace = $startupTrace
    $connected = $false
    $accentButtonFills = @{}
    foreach ($theme in @('Light', 'Dark')) {
        Set-DialogAppearance $theme
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # Command palette (keyboard only, foreground-gated).
        $script:phase = "$theme command palette"
        if ($theme -eq 'Dark' -and $connected) {
            Assert-CommandPaletteConnectedFirstOpenFit 'Dark'
        }
        $anchor = Wait-ForUi { By-Id 'SessionStatusButton' } 'the focus anchor'
        $anchor.SetFocus()
        Assert-FocusedId 'SessionStatusButton' 'focus on the anchor before Ctrl+K'
        Send-Chord @([uint16] 0x11) ([uint16] 0x4B)
        Assert-DialogGeometry 'Command palette' $theme -Ids @('CommandPaletteSearch', 'CommandPaletteResults') `
            -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
        $openButton = Wait-ForUi { By-Id 'PrimaryButton' } "$theme command palette Primary Open button"
        if ($openButton.Current.Name -cne 'Open') {
            throw "$theme command palette PrimaryButton is '$($openButton.Current.Name)'; expected 'Open'."
        }
        $accentButtonFills[$theme] = Measure-DialogButtonFill $openButton "$theme command palette Open" $theme
        if ($theme -eq 'Dark' -and $connected) {
            Assert-FocusedId 'CommandPaletteSearch' 'keyboard focus in the palette search box before filtering for groups'
            Send-Text 'smoke-web'
            $null = Wait-ForUi { Get-PaletteGroupHeader 'Containers' } 'the Containers group header for the smoke-web filter'
            Save-DetailsScreenshot 'command-palette-groups-Dark'
        }
        Close-Dialog 'Command palette' 'SessionStatusButton' -Escape -GoneId 'CommandPaletteSearch'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # User guide.
        $script:phase = "$theme user guide"
        for ($guideAttempt = 1; $guideAttempt -le 3; $guideAttempt++) {
            $script:phase = "$theme user guide open $guideAttempt"
            Open-AboutUserGuide
            Assert-DialogGeometry 'User guide' $theme -Ids @('UserGuideFilter', 'UserGuideSections', 'UserGuideText') -CheckTheme
            if ($guideAttempt -eq 1) {
                Assert-ReadOnlyDialogCloseIsNeutral 'User guide' $theme $accentButtonFills[$theme]
            }
            $guideText = Wait-ForUiOptional {
                $element = By-Id 'UserGuideText'
                try {
                    if ($element -and -not [string]::IsNullOrWhiteSpace((Read-ElementText $element))) { $element }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $guideText) {
                [Console]::Error.WriteLine("UserGuideInitialFocusFailed; Theme=$theme; Attempt=$guideAttempt; TextReady=False")
                throw 'The first user guide section text did not load.'
            }
            $focusAtLoad = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
            if ($focusAtLoad -and (Test-PodWinOwnedElement $focusAtLoad) -and
                ($focusAtLoad.Current.AutomationId -eq 'UserGuideSections' -or
                $focusAtLoad.Current.ClassName -eq 'ListView')) {
                Write-UserGuideInitialFocusFailure $theme $guideAttempt $focusAtLoad 'InitialList'
                throw 'The settled initial focus must be a section item, never the section list.'
            }
            $firstItem = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    $selection = $null
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'PodWin user guide' -and
                        $focused.TryGetCurrentPattern(
                            [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection) -and
                        $selection.Current.IsSelected) { $focused }
                    $sections = By-Id 'UserGuideSections'
                    $condition = [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin user guide')
                    $item = if ($sections) {
                        $sections.FindFirst(
                            [System.Windows.Automation.TreeScope]::Descendants, $condition)
                    }
                    if ($item -and $item.Current.HasKeyboardFocus -and
                        $item.TryGetCurrentPattern(
                            [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection) -and
                        $selection.Current.IsSelected) { $item }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $firstItem) {
                $focused = try { [System.Windows.Automation.AutomationElement]::FocusedElement } catch { $null }
                Write-UserGuideInitialFocusFailure $theme $guideAttempt $focused 'InitialItem'
                throw 'The selected PodWin user guide item did not receive initial focus.'
            }

            Start-Sleep -Milliseconds 500
            $settled = try {
                [System.Windows.Automation.AutomationElement]::FocusedElement
            }
            catch { $null }
            $stableState = try {
                $sections = By-Id 'UserGuideSections'
                $condition = [System.Windows.Automation.PropertyCondition]::new(
                    [System.Windows.Automation.AutomationElement]::NameProperty, 'PodWin user guide')
                $currentItem = if ($sections) {
                    $sections.FindFirst(
                        [System.Windows.Automation.TreeScope]::Descendants, $condition)
                }
                $selection = $null
                if ($currentItem -and
                    $currentItem.TryGetCurrentPattern(
                        [System.Windows.Automation.SelectionItemPattern]::Pattern, [ref] $selection)) {
                    [pscustomobject]@{
                        Focused = $currentItem.Current.HasKeyboardFocus
                        Selected = $selection.Current.IsSelected
                    }
                }
            }
            catch { $null }
            if (-not $stableState -or -not $stableState.Focused -or -not $stableState.Selected) {
                $focusedDetails = Format-FocusedElementFailureDetails $settled
                $stableSelection = if ($stableState) { $stableState.Selected } else { $false }
                [Console]::Error.WriteLine("UserGuideSettledFocusFailed; Theme=$theme; Attempt=$guideAttempt; $focusedDetails; Selected=$stableSelection")
                throw 'The selected user guide item did not retain focus for 500 milliseconds.'
            }

            $guideFirstText = Read-ElementText $guideText
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId 'UserGuideText' "$theme user guide text after Tab (open $guideAttempt)"
            Send-Chord @([uint16] 0x10) ([uint16] 0x09)
            $firstItem = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'PodWin user guide') { $focused }
                } catch [System.Windows.Automation.ElementNotAvailableException] { $null }
            } 5000
            if (-not $firstItem) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Step=ShiftTab; Expected=PodWin user guide")
                throw 'Shift+Tab did not return from the guide text to its selected first section.'
            }
            Send-Chord ([uint16[]] @()) ([uint16] 0x27)
            $gettingStartedFocused = Wait-ForUiOptional {
                try {
                    $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                    $guideBody = By-Id 'UserGuideText'
                    $text = if ($guideBody) { (Read-ElementText $guideBody) -join '' } else { '' }
                    if ($focused -and (Test-PodWinOwnedElement $focused) -and
                        $focused.Current.ClassName -eq 'ListViewItem' -and
                        $focused.Current.Name -eq 'Getting started' -and
                        $text.StartsWith('• Platform: Direct installs require Windows 11 22H2',
                            [StringComparison]::Ordinal)) { $focused }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                    $null
                }
            } 5000
            if (-not $gettingStartedFocused) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Step=Right; Expected=Getting started")
                throw 'Right did not select the Getting started section and show its text.'
            }
            $guideSecondText = Wait-ForUi {
                try {
                    $guideBody = By-Id 'UserGuideText'
                    if ($guideBody) {
                        $text = Read-ElementText $guideBody
                        if (-not [string]::IsNullOrWhiteSpace($text)) { $text }
                    }
                }
                catch {
                    if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                }
            } "$theme Getting started user guide text"
            if ($guideSecondText -eq $guideFirstText) {
                [Console]::Error.WriteLine("UserGuideKeyboardFailed; Theme=$theme; Attempt=$guideAttempt; Step=TextChange")
                throw 'The user guide text did not change after selecting the Getting started section.'
            }

            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            Assert-FocusedId 'UserGuideText' "$theme user guide text before its hyperlink (open $guideAttempt)"
            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
            $externalLink = Wait-ForUi {
                $element = By-Id 'UserGuideExternalLink'
                if ($element -and $element.Current.ControlType -eq
                    [System.Windows.Automation.ControlType]::Hyperlink -and
                    $element.Current.Name -ceq 'official WSLc setup guide, opens in your browser') {
                    $element
                }
            } "$theme user guide external hyperlink"
            Assert-FocusedId 'UserGuideExternalLink' "$theme user guide hyperlink reached with Tab"
            Start-Sleep -Milliseconds 500
            $stillFocused = Assert-FocusedId 'UserGuideExternalLink' `
                "$theme user guide hyperlink retained focus without launching"
            $stillPresent = By-Id 'UserGuideExternalLink'
            if (-not $stillPresent -or
                $stillPresent.Current.Name -cne 'official WSLc setup guide, opens in your browser') {
                throw 'Focusing the user guide hyperlink launched it or changed its accessible name.'
            }
            Write-Host ("PASS: $theme user guide hyperlink reached with Tab and retained focus " +
                "for 500 ms without launching (open $guideAttempt).")
            Assert-UserGuideHighContrastForeground $externalLink 'hyperlink text' 0 0.82 'HotTrack'
            Assert-UserGuideHighContrastForeground $externalLink 'external-link glyph' 0.82 1 'HotTrack'
            Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

            $filter = Wait-ForUi { By-Id 'UserGuideFilter' } "$theme user guide topic filter"
            $filter.SetFocus()
            Assert-FocusedId 'UserGuideFilter' "$theme user guide filter before typing (open $guideAttempt)"
            Send-Text 'palette'
            $filteredItem = Wait-ForUiOptional {
                try {
                    $list = By-Id 'UserGuideSections'
                    $body = By-Id 'UserGuideText'
                    $filterElement = By-Id 'UserGuideFilter'
                    $items = @(
                        if ($list) { Get-ListItems $list }
                    )
                    $text = if ($body) { (Read-ElementText $body) -join '' } else { '' }
                    $itemNames = @($items | ForEach-Object {
                        $item = $_
                        Get-UiDiagnosticValue { $item.Current.Name }
                    })
                    $value = if ($filterElement) {
                        $filterElement.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value
                    }
                    else { '<missing>' }
                    $preview = if ($text.Length -gt 100) { $text.Substring(0, 100) } else { $text }
                    $script:userGuideFilterDiagnostic = "Filter=$value; Items=$($items.Count); Names=$($itemNames -join ','); Body=$preview"
                    $paletteItem = $null
                    if ($items | Where-Object { $_.Current.Name -eq 'Command palette' }) {
                        $paletteItem = $items | Where-Object { $_.Current.Name -eq 'Command palette' } |
                            Select-Object -First 1
                    }
                    if ($paletteItem -and
                        $text.StartsWith('Press Ctrl+K to open the command palette.', [StringComparison]::Ordinal)) {
                        $paletteItem
                    }
                }
                catch [System.Windows.Automation.ElementNotAvailableException] {
                    $script:userGuideFilterDiagnostic = 'transient UIA element unavailable'
                }
                catch [System.Management.Automation.PropertyNotFoundException] {
                    $script:userGuideFilterDiagnostic = 'transient UIA property unavailable'
                }
            } ($TimeoutSeconds * 1000)
            if (-not $filteredItem) {
                [Console]::Error.WriteLine("UserGuideFilterFailed; Theme=$theme; Attempt=$guideAttempt; $script:userGuideFilterDiagnostic")
                throw 'The user guide filter did not narrow the list and select the Command palette topic.'
            }
            Save-DetailsScreenshot "user-guide-focus-$theme-$guideAttempt"
            Close-Dialog 'User guide' 'AboutUserGuideLink'
            Close-AboutUserGuide
            Write-Host "PASS: $theme user guide open $guideAttempt retained selected first-item focus, then Tab, Shift+Tab, and Right worked."
        }
        (Wait-ForUi { By-Id 'NavigateContainers' } 'Containers navigation').
            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi { $title = By-Id 'PageTitle'; $title -and $title.Current.Name -eq 'Containers' } 'Containers page'
        Assert-Calls $(if ($connected) { 2 } else { 0 }) $trace

        # Connection consent: a read-only confirmation that Light confirms to load the fake inventory.
        # ConnectButton is collapsed while the owned session is connected, so the Dark pass verifies that state instead.
        $script:phase = "$theme connection consent"
        if (-not $connected) {
            (Open-SessionPickerReady).GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
            (Wait-ForUi { By-Name 'UI smoke' } 'fake session').
                GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
            Invoke-Button 'ConnectButton'
            $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Connection consent'
            Assert-ConsentLayout 'Connection consent' 'UI smoke'
            Assert-DialogGeometry 'Connection consent' $theme -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
                -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
            Invoke-Button 'PrimaryButton'
            $trace = $connectedTrace
            Assert-Calls 2 $trace
            $connected = $true
            Assert-CommandPaletteConnectedFirstOpenFit 'Light'
        }
        else {
            Open-SessionFlyout
            Assert-ButtonAbsentOrDisabled 'ConnectButton' 'ConnectButton must be collapsed while the owned session is connected.'
            Close-SessionFlyout
            Assert-Calls 2 $trace
        }

        # Container details from the row actions, every tab.
        $script:phase = "$theme container details"
        $null = Wait-ForUi { Visible-Name 'smoke-web' } 'the synthetic container row'
        Invoke-Button 'ContainerDetails_' -Prefix
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        $null = Wait-ForUi { By-Name 'Structured container configuration' } 'container details overview'
        Assert-DetailDialogPinnedResizeCycle 'Container details' $theme `
            'ContainerDetailsHeaderName' 'ContainerDetailsTabs'
        $first = $true
        foreach ($tab in $containerTabs.Keys) {
            Select-DialogTab "ContainerDetails${tab}Tab"
            if ($tab -eq 'Overview') {
                foreach ($cardId in $containerOverviewCards) {
                    $null = Wait-ForUi { By-Id $cardId } "$cardId overview card"
                }
                Assert-ContainerOverviewAlignment
                Save-DetailsScreenshot "container-details-overview-aligned-$theme"
                $publishedPortPicker = Wait-ForUi { By-Id 'PublishedPortSchemePicker' } 'published-port scheme picker'
                if ($publishedPortPicker.GetSupportedPatterns() -contains
                    [System.Windows.Automation.ScrollItemPattern]::Pattern) {
                    $publishedPortPicker.GetCurrentPattern(
                        [System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView()
                }
            }
            if ($tab -eq 'Inspect') {
                foreach ($cardId in $containerInspectCards) {
                    $null = Wait-ForUi { By-Id $cardId } "$cardId inspect card"
                }
                $null = Wait-ForUi { By-Name 'Container inspect JSON with environment values redacted by default' } 'inspect JSON'
            }
            if ($tab -eq 'Logs') {
                $logsPrompt = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'idle logs Follow prompt'
                if ($logsPrompt.Current.Name -ne 'Start following logs for this container') {
                    throw 'Dialog geometry idle logs prompt accessible name changed.'
                }
                Assert-Calls 2 $trace
            }
            Assert-DialogGeometry "Container details/$tab" $theme -Ids (@('ContainerDetailsTabs') + $containerTabIds + $containerTabs[$tab]) `
                -CheckTheme:$first
            if ($tab -eq 'Logs') {
                Invoke-Button 'ContainerLogsFollowPrompt'
                $trace += ',gate:Logs,info,logs:follow'
                Assert-Calls 2 $trace
                $logSearch = Wait-ForUi {
                    $element = By-Id 'ContainerLogsSearch'
                    if ($element -and $element.Current.IsEnabled) { $element }
                } "$theme enabled synthetic log search"
                $logSearch.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue('needle')
                $null = Wait-ForUi {
                    $count = By-Name 'Log search match count'
                    if ($count -and (Read-ElementText $count) -eq '2 matches') { $count }
                } "$theme two synthetic log matches"
                $null = Wait-ForUi {
                    $output = By-Name 'Container log output with standard output and standard error labels'
                    if ($output) {
                        $text = Read-ElementText $output
                        if ($text.Contains('[stdout] smoke-web ready: needle') -and
                            $text.Contains('[stderr] smoke-web diagnostic: needle')) {
                            $output
                        }
                    }
                } "$theme distinct stdout and stderr log lines"
                Save-DetailsScreenshot "container-details-logs-stream-$($theme.ToLowerInvariant())"
            }
            if ($first) {
                Assert-ReadOnlyDialogCloseIsNeutral 'Container details' $theme $accentButtonFills[$theme]
            }
            $first = $false
        }
        Assert-DetailTabStrip 'Container details' 'ContainerDetailsTabs' $containerTabIds
        Save-DetailsScreenshot "container-details-tabs-$theme"
        Close-Dialog 'Container details' 'ContainerDetails_' -OpenerPrefix -GoneId 'ContainerDetailsTabs'
        $trace += ',details:closed'
        Assert-Calls 2 $trace

        # Image details from the real Images page: five tabs, one image-inspect per open.
        $script:phase = "$theme image details"
        Select-Navigation 'NavigateImages' "Images navigation for $theme image details"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Images'
        } 'Images page for image details'
        $imageList = Assert-InventoryViewport 'ImageInventory'
        $smokeImage = Wait-ForUi {
            $row = Find-RowByText $imageList 'smoke'
            if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
        } 'smoke image row for details'
        (Get-SelectionItemFromAncestor $smokeImage 'The smoke image row').Select()
        $inspectBefore = Get-ImageInspectCount
        Invoke-Button 'ImagesRowActions_' -Prefix
        Invoke-Button 'ImageDetailsAction_' -Prefix -Popup
        $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'the image details tabs'
        $imageTabIds = @('ImageDetailsOverviewTab', 'ImageDetailsConfigurationTab', 'ImageDetailsEnvironmentTab', 'ImageDetailsLayersTab', 'ImageDetailsUsedByTab')
        Assert-DialogGeometry "Image details/Overview" $theme `
            -Ids (@('ImageDetailsTabs') + $imageTabIds) -CheckTheme
        Assert-ReadOnlyDialogCloseIsNeutral 'Image details' $theme $accentButtonFills[$theme]
        $overviewId = Wait-ForUi { By-Id 'ImageDetailsOverviewValue_Id' } 'the full image ID overview value'
        if ($overviewId.Current.Name -cne 'sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210') {
            throw "Image details did not expose the full digest in the ID value."
        }
        $overviewSize = Wait-ForUi { By-Id 'ImageDetailsOverviewValue_Size' } 'the image size overview value'
        if ($overviewSize.Current.Name -cne '1 MB (1,048,576 bytes)') {
            throw "Image details did not expose the readable image size."
        }
        Assert-DetailTabStrip 'Image details' 'ImageDetailsTabs' $imageTabIds
        Assert-DetailDialogPinnedResizeCycle 'Image details' $theme `
            'ImageDetailsHeaderName' 'ImageDetailsTabs'
        Select-DialogTab 'ImageDetailsConfigurationTab'
        $null = Wait-ForUi { By-Id 'ImageDetailsConfigurationValue_Command' } 'the image command configuration value'
        foreach ($tabAndList in @(
                @('ImageDetailsEnvironmentTab', 'ImageDetailsEnvironmentList'),
                @('ImageDetailsLayersTab', 'ImageDetailsLayerList'),
                @('ImageDetailsUsedByTab', 'ImageDetailsUsedByList'))) {
            $tabId = $tabAndList[0]
            $listId = $tabAndList[1]
            Select-DialogTab $tabId
            $list = Wait-ForUi {
                $element = By-Id $listId
                if ($element -and -not [string]::IsNullOrWhiteSpace($element.Current.Name)) {
                    $element
                }
            } "$listId accessible name"
            if ($listId -eq 'ImageDetailsEnvironmentList') {
                $masked = Wait-InViewport {
                    $value = By-Id 'ImageDetailsEnvironmentValue'
                    if ($value -and $value.Current.Name -ceq 'PATH=<redacted>') { $value }
                } 'the masked image environment value' -PreserveFocus
                Assert-VisibleBounds $masked $list.Current.BoundingRectangle `
                    'the masked image environment value'
                $maskedHeight = $masked.Current.BoundingRectangle.Height
                Invoke-Button 'ImageDetailsReveal'
                $null = Wait-ForUi {
                    $reveal = By-Id 'ImageDetailsReveal'
                    if ($reveal -and -not $reveal.Current.IsEnabled -and
                        $reveal.Current.Name -ceq 'Environment values revealed for this image' -and
                        (Test-VisibleBounds $reveal $window.Current.BoundingRectangle)) {
                        $reveal
                    }
                } 'the visible image values-revealed label and state'
                $null = Wait-ForUi { By-Name 'Values revealed' } 'the visible image values-revealed text'
                $revealed = Wait-InViewport {
                    $value = By-Id 'ImageDetailsEnvironmentValue'
                    if ($value -and $value.Current.Name -ceq
                        'PATH=/usr/local/sbin:/usr/local/bin:/usr/sbin:/usr/bin:/sbin:/bin:/opt/podwin/tools:/home/smoke/.local/bin') {
                        $value
                    }
                } 'the revealed image environment value' -PreserveFocus
                Assert-VisibleBounds $revealed $list.Current.BoundingRectangle `
                    'the revealed image environment value'
                $revealedHeight = $revealed.Current.BoundingRectangle.Height
                if ($revealedHeight -le $maskedHeight) {
                    throw 'The long revealed image environment value did not wrap to more than one line.'
                }
                $imageWindow = $window.Current.BoundingRectangle
                Write-Host ('MEASURED: Image details environment values fit ImageDetailsEnvironmentList at window {0:F0}x{1:F0}px; the revealed long value wraps from {2:F0}px to {3:F0}px.' -f
                    $imageWindow.Width, $imageWindow.Height, $maskedHeight, $revealedHeight)
            } elseif ($listId -eq 'ImageDetailsLayerList') {
                $null = Wait-ForUi { By-Name '1' } 'the first numbered image layer'
                $null = Wait-ForUi { By-Name '2' } 'the second numbered image layer'
                $null = Wait-InViewport {
                    $copy = By-Id 'ImageDetailsLayerCopy_1'
                    if ($copy -and $copy.Current.IsKeyboardFocusable -and
                        $copy.Current.Name -ceq 'Copy layer 1 digest') {
                        $copy
                    }
                } 'the accessible inline image layer Copy button'
            } elseif ($listId -eq 'ImageDetailsUsedByList') {
                $viewContainer = Wait-ForUi { By-IdPrefix 'ImageUsedByView_' } 'the View in Containers link'
                if (-not $viewContainer.Current.IsEnabled) { throw 'The current image consumer did not enable View in Containers.' }
            }
        }
        Select-DialogTab 'ImageDetailsOverviewTab'
        # Let the ContentDialog open animation finish so the capture is not a mid-fade composite.
        Start-Sleep -Milliseconds 750
        Save-DetailsScreenshot "image-details-tabs-$theme"
        Select-DialogTab 'ImageDetailsUsedByTab'
        $viewContainer = Wait-ForUi { By-IdPrefix 'ImageUsedByView_' } 'the image consumer navigation link'
        $viewContainer.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            -not (By-Id 'ImageDetailsTabs') -and $title -and $title.Current.Name -eq 'Containers'
        } 'Containers after View in Containers'
        $containerFilter = Wait-ForUi { By-Id 'ContainerFilter' } 'the selected container filter'
        $filterInput = $containerFilter.FindFirst([System.Windows.Automation.TreeScope]::Descendants,
            [System.Windows.Automation.PropertyCondition]::new(
                [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
                [System.Windows.Automation.ControlType]::Edit))
        $filterText = Read-ElementText $(if ($filterInput) { $filterInput } else { $containerFilter })
        if ($filterText -ne 'smoke-container') {
            [Console]::Error.WriteLine("ContainerLinkFilterFailed; Value=$filterText")
            throw 'View in Containers did not select the container in the current snapshot.'
        }
        # PageTitle is hidden from UIA while the modal is open, so count once after navigation closes it.
        if ((Get-ImageInspectCount) -ne $inspectBefore + 1) { throw 'Opening and closing image details must record exactly one image-inspect.' }
        $trace += ',gate:Inspect,info,image-inspect'
        Assert-Calls 2 $trace
        Select-Navigation 'NavigateImages' "Images navigation after $theme View in Containers"
        Assert-ImagePullUnavailable $theme 2 $trace
        Select-Navigation 'NavigateContainers' "Containers navigation after $theme image dialogs"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Containers'
        } 'Containers page after image details'

        # The row's More menu opens from its own button and returns focus there on Esc.
        $script:phase = "$theme container row more menu"
        Invoke-Button 'ContainerActions_' -Prefix
        $null = Wait-ForUi { By-IdPrefix 'ContainerCopyIdAction_' } 'the More menu Copy full container ID action'
        $null = Wait-ForUi { By-IdPrefix 'ContainerLogsAction_' } 'the More menu View container logs action'
        Send-Chord @() ([uint16] 0x1B)
        Assert-FocusedId 'ContainerActions_' 'focus returned to the More button after Esc' -Prefix
        Save-DetailsScreenshot "containers-rows-$($theme.ToLowerInvariant())"

        # The first row must fit its viewport before any selection, then again once a row is selected.
        $script:phase = "$theme container row fit unselected"
        if (By-Id 'ContainerInspectorName') {
            Invoke-Button 'ContainerClearSelection'
            $null = Wait-ForUi { -not (By-Id 'ContainerInspectorName') } 'cleared View in Containers selection'
        }
        $null = & $assertContainerRowFit 'Unselected' $theme
        Save-DetailsScreenshot "containers-row-unselected-$($theme.ToLowerInvariant())"

        # View logs.
        $script:phase = "$theme view logs"
        $list = Wait-ForUi { By-Id 'ContainerInventory' } 'the container inventory'
        $rows = @(Get-ListItems $list)
        $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $rows[0].SetFocus()
        # Capture before the viewport assertions move focus, so the compact pane shows the named inspector.
        $inspectorName = Wait-ForUi { By-Id 'ContainerInspectorName' } 'the container inspector name'
        if ($inspectorName.Current.Name -ne 'smoke-web') {
            throw "The ContainerInspectorName did not show smoke-web; found '$($inspectorName.Current.Name)'."
        }
        $inspectorPane = By-Id 'ContainerSelectionViewport'
        if (-not $inspectorPane) { throw 'ContainerSelectionViewport is required for the selected container inspector.' }
        $paneRect = $inspectorPane.Current.BoundingRectangle
        foreach ($actionId in 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerClearSelection') {
            $action = Wait-ForUi { By-Id $actionId } "the $actionId inspector action"
            $actionRect = $action.Current.BoundingRectangle
            $nameRect = $inspectorName.Current.BoundingRectangle
            $rightOfName = $actionRect.Left -ge $nameRect.Right - 2
            $wrappedBelowName = $actionRect.Top -ge $nameRect.Bottom - 2
            if (-not ($rightOfName -and $actionRect.Right -le $paneRect.Right + 2) -and
                -not ($wrappedBelowName -and $actionRect.Bottom -le $paneRect.Bottom + 2)) {
                throw "$actionId is outside the selection pane bounds; Name=$($inspectorName.Current.BoundingRectangle); Pane=$paneRect; Action=$actionRect"
            }
        }
        Start-Sleep -Milliseconds 500
        Save-DetailsScreenshot "containers-selection-$($theme.ToLowerInvariant())"
        $selectionArrangement = & $assertSelectionBesideList 'Narrow'
        $null = & $assertContainerRowFit 'Selected' $theme
        Invoke-Button 'ContainerInspectorLogs'
        $trace += ',gate:Inspect,info,inspect'
        Assert-Calls 2 $trace
        Assert-DialogGeometry 'View logs' $theme -Ids @('ContainerDetailsTabs', 'ContainerLogsOptions', 'ContainerLogsSearch', 'ContainerLogsFollowPrompt') -CheckTheme
        $viewLogsPrompt = Wait-InViewport { By-Id 'ContainerLogsFollowPrompt' } 'View logs idle Follow prompt'
        if ($viewLogsPrompt.Current.Name -ne 'Start following logs for this container') {
            throw 'View logs idle prompt accessible name changed.'
        }
        Assert-Calls 2 $trace
        Close-Dialog 'View logs' 'ContainerInspectorLogs' -GoneId 'ContainerDetailsTabs'
        $trace += ',details:closed'
        Assert-Calls 2 $trace

        # Clear the selection so the next theme starts unselected.
        $script:phase = "$theme clear selection"
        # Narrow collapses the whole pane once nothing is selected (no empty card); the row keeps Details.
        $beforeClear = Wait-ForUi {
            try {
                $list = By-Id 'ContainerInventory'
                if ($list) { $list.Current.BoundingRectangle }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } 'container inventory before clearing selection'
        $listBeforeClear = $beforeClear
        $paneWasBeside = $selectionArrangement -eq 'Wide'
        Invoke-Button 'ContainerClearSelection'
        $null = Wait-ForUi { -not (By-Id 'ContainerInspectorName') -and
            -not (By-Id 'ContainerSelectionCount') } 'selection pane collapsed after clear'
        foreach ($id in 'ContainerInspectorId', 'ContainerInspectorCopyId', 'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerInspectorLoadHint') {
            if (By-Id $id) { throw "Inspector control $id must not be present after the selection is cleared." }
        }
        $expandedListDescription = if ($paneWasBeside) {
            'container inventory to widen after the Wide selection pane collapses'
        } else {
            'container inventory to grow taller after the Narrow selection pane collapses'
        }
        $listAfterClearElement = Wait-ForUi {
            try {
                $list = By-Id 'ContainerInventory'
                if ($list) {
                    $bounds = $list.Current.BoundingRectangle
                    if (($paneWasBeside -and $bounds.Width -gt $listBeforeClear.Width + 1) -or
                        (-not $paneWasBeside -and $bounds.Height -gt $listBeforeClear.Height + 1)) {
                        $list
                    }
                }
            }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
            }
        } $expandedListDescription
        $listAfterClear = $listAfterClearElement.Current.BoundingRectangle
        if ($paneWasBeside -and $listAfterClear.Width -le $listBeforeClear.Width + 1) {
            throw "The container list must widen when the Wide selection pane collapses ($theme): before=$($listBeforeClear.Width), after=$($listAfterClear.Width)."
        }
        if (-not $paneWasBeside -and $listAfterClear.Height -le $listBeforeClear.Height + 1) {
            throw "The container list must grow taller when the Narrow selection pane collapses ($theme): before=$($listBeforeClear.Height), after=$($listAfterClear.Height)."
        }
        $null = & $assertContainerRowFit 'Cleared' $theme
    }
    Write-Host ('MEASURED: smallest dialog margin across all assertions={0:F1}px (tolerance {1}px)' -f
        ($dialogMargins | Measure-Object -Minimum).Minimum, $dialogTolerance)
    Write-Host "PASS: dialog geometry and theme verified in Light and Dark; $(Get-UiDiagnosticItemStatus)"
}

$assertSelectionBesideList = {
    param([AllowNull()] [string] $Expected)
    $layout = Wait-ForUiOptional {
        try {
            $candidateList = By-Id 'ContainerInventory'
            $candidatePane = By-Id 'ContainerInspectorName'
            if (-not $candidateList -or -not $candidatePane) { return }
            $candidateListRect = $candidateList.Current.BoundingRectangle
            $candidatePaneRect = $candidatePane.Current.BoundingRectangle
            if ($candidateListRect.IsEmpty -or $candidatePaneRect.IsEmpty) { return }
            $candidateWindowHeight = $window.Current.BoundingRectangle.Height
            $candidateArrangement = $null
            $paneBesideList = ($candidatePaneRect.Left -ge $candidateListRect.Right) -or
                ($candidatePaneRect.Right -le $candidateListRect.Left)
            if ($paneBesideList -and
                $candidatePaneRect.Top -lt $candidateListRect.Top + $candidateListRect.Height / 2) {
                $candidateArrangement = 'Wide'
            }
            elseif ($candidatePaneRect.Top -ge $candidateListRect.Bottom -and
                $candidatePaneRect.Top -lt $candidateListRect.Bottom + 0.15 * $candidateWindowHeight) {
                $candidateArrangement = 'Narrow'
            }
            if (-not $Expected -or $candidateArrangement -eq $Expected) {
                [pscustomobject]@{
                    List = $candidateList; Pane = $candidatePane
                    ListRect = $candidateListRect; PaneRect = $candidatePaneRect
                    Arrangement = $candidateArrangement
                }
            }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] {
            return
        }
    } 5000
    if (-not $layout) {
        $listRect = [System.Windows.Rect]::Empty
        $paneRect = [System.Windows.Rect]::Empty
        try {
            $list = By-Id 'ContainerInventory'
            $pane = By-Id 'ContainerInspectorName'
            if ($list) { $listRect = $list.Current.BoundingRectangle }
            if ($pane) { $paneRect = $pane.Current.BoundingRectangle }
        }
        catch [System.Windows.Automation.ElementNotAvailableException] { }
        [Console]::Error.WriteLine("SelectionPaneArrangementFailed; Expected=$Expected; List=$listRect; Pane=$paneRect")
        throw "The container selection pane must settle $Expected beside the container inventory."
    }
    $list = $layout.List
    $listRect = $layout.ListRect
    $paneRect = $layout.PaneRect
    $arrangement = $layout.Arrangement
    if ($Expected -and $arrangement -ne $Expected) {
        throw "The container selection pane must sit $Expected beside the container inventory."
    }
    $null = Wait-ForUi { By-Id 'ContainerInspectorName' } 'one selected container'
    if (By-Id 'ContainerSelectionCount') {
        throw 'ContainerSelectionCount must stay absent for a single selection.'
    }
    # Single selection shows the inspector snapshot; the multi-select summary stays collapsed.
    $ids = @('ContainerClearSelection', 'ContainerInspectorName', 'ContainerInspectorId', 'ContainerInspectorCopyId',
        'ContainerInspectorLogs', 'ContainerInspectorInspect', 'ContainerInspectorLoadHint')
    if ($arrangement -eq 'Wide') { $ids += 'ContainerSelectionHeading' }
    if (By-Id 'ContainerSelectionTarget') {
        throw 'ContainerSelectionTarget must stay absent for the inspector snapshot.'
    }
    foreach ($id in $ids) {
        $null = Wait-InViewport ([scriptblock]::Create("By-Id '$id'")) $id
    }
    foreach ($id in 'ContainerCopyIds', 'ContainerSelectionDetails') {
        $multi = By-Id $id
        if ($multi -and -not $multi.Current.IsOffscreen) { throw "$id is multi-select only and must not show for a single selection." }
    }
    if (($MinimumSize -or $DialogGeometry) -and $arrangement -eq 'Narrow') {
        $scale = Get-NativeScale
        if ($scale.Text -ge 2) {
            $inspectorViewport = Wait-ForUi { By-Id 'ContainerSelectionViewport' } 'the Text200 narrow selection viewport'
            $inspectorTopElement = Wait-ForUi { By-Id 'ContainerInspectorId' } 'the Text200 narrow container inspector top row'
            $viewportRect = $inspectorViewport.Current.BoundingRectangle
            $inspectorTopRect = $inspectorTopElement.Current.BoundingRectangle
            $visibleTop = [Math]::Max($viewportRect.Top, $inspectorTopRect.Top)
            $visibleBottom = $viewportRect.Bottom
            $inspectorHeight = [Math]::Max(0, $visibleBottom - $visibleTop) / $scale.Rasterization
            if ($inspectorHeight -lt 96) {
                throw ('The visible Text200 narrow ContainerInspector is {0:F1} DIP; required at least 96 DIP.' -f
                    $inspectorHeight)
            }
            Write-Host ('MEASURED: Text200 narrow container inspector visible height={0:F1} DIP required=96 DIP' -f
                $inspectorHeight)
        }
    }
    if ($arrangement -eq 'Wide') {
        # The pane shares the list's star row; details must scroll inside the pane rather than be clipped by the row.
        $viewport = Wait-ForUi { By-Id 'ContainerSelectionViewport' } 'the wide selection details viewport'
        $viewportRect = $viewport.Current.BoundingRectangle
        $metrics = [regex]::Match(
            (Get-UiDiagnosticItemStatus), 'ContainerSelectionViewport:[^|;]*').Value
        Write-Host "MEASURED: wide selection viewport bottom=$($viewportRect.Bottom) list bottom=$($listRect.Bottom) $metrics"
        if ($viewportRect.Height -le 0 -or $viewportRect.Bottom -gt $listRect.Bottom + 2) {
            [Console]::Error.WriteLine("SelectionDetailsClipped; List=$listRect; Viewport=$viewportRect; $metrics")
            throw 'The wide selection details extend past the content row instead of scrolling inside the pane.'
        }
    }
    Write-Host ('MEASURED: selection pane arrangement={0} list={1:F0}x{2:F0} pane={3:F0}x{4:F0}' -f
        $arrangement, $listRect.Width, $listRect.Height, $paneRect.Width, $paneRect.Height)
    $arrangement
}

try {
    $path = (Resolve-Path -LiteralPath $Executable).Path
    $crashPreviewDirectory = Join-Path (Split-Path -Parent $path) 'NativeSmokeCrashPreview'
    & (Join-Path $PSScriptRoot 'Test-UiSmokePayload.ps1') -Assembly (Join-Path (Split-Path -Parent $path) 'PodWin.dll') -Mode NativeSmoke
    if ($CrashPreview -and $Maximize) { throw 'CrashPreview cannot be combined with Maximize.' }
    if ($MinimumSize -and $Maximize) { throw 'MinimumSize cannot be combined with Maximize.' }
    if ($DialogGeometry -and $Maximize) { throw 'DialogGeometry cannot be combined with Maximize.' }
    if ($AccessKeyTips -and $Maximize) { throw 'AccessKeyTips cannot be combined with Maximize.' }
    if ($LongSessionName -and $Maximize) { throw 'LongSessionName cannot be combined with Maximize.' }
    if ($PseudoLocale -and $Maximize) { throw 'PseudoLocale cannot be combined with Maximize.' }
    if ($PseudoLocale -and $Language -and $Language -ine 'qps-ploc') {
        throw 'PseudoLocale cannot be combined with a non-qps-ploc -Language override.'
    }
    if ($TitleBar -and $Maximize) { throw 'TitleBar cannot be combined with Maximize.' }
    if ($ConsentPreview -and $Maximize) { throw 'ConsentPreview cannot be combined with Maximize.' }
    if ($UpdateRestart -and $Maximize) { throw 'UpdateRestart cannot be combined with Maximize.' }
    if ($UpdateRestartFailure -and $Maximize) { throw 'UpdateRestartFailure cannot be combined with Maximize.' }
    if ($MissingGuide -and $Maximize) { throw 'MissingGuide cannot be combined with Maximize.' }
    if ($AgentSandboxes -and $Maximize) { throw 'AgentSandboxes cannot be combined with Maximize.' }
    if ($AgentSandboxKill -and $Maximize) { throw 'AgentSandboxKill cannot be combined with Maximize.' }
    if ($AgentSandboxMcpEnable -and $Maximize) { throw 'AgentSandboxMcpEnable cannot be combined with Maximize.' }
    if ($AgentOperationConsent -and $Maximize) { throw 'AgentOperationConsent cannot be combined with Maximize.' }
    if ($RetainedStorage -and $Maximize) { throw 'RetainedStorage cannot be combined with Maximize.' }
    if ($RetainedReusablePlainClose -and $Maximize) { throw 'RetainedReusablePlainClose cannot be combined with Maximize.' }
    if ($RetainedReusableClose -and $Maximize) { throw 'RetainedReusableClose cannot be combined with Maximize.' }
    if ($RetainedReusableSettingsClose -and $Maximize) { throw 'RetainedReusableSettingsClose cannot be combined with Maximize.' }
    if ($RetainedReusableCancelRaceClose -and $Maximize) { throw 'RetainedReusableCancelRaceClose cannot be combined with Maximize.' }
    if ($AltF4Close -and $Maximize) { throw 'AltF4Close cannot be combined with Maximize.' }
    if ($CloseWithDialog -and $Maximize) { throw 'CloseWithDialog cannot be combined with Maximize.' }
    if ($CrashPreview) {
        if (Acquire-CrashPreviewFixture $crashPreviewDirectory) { $crashPreviewOwned = $true }
        [IO.File]::WriteAllText(
            (Join-Path $crashPreviewDirectory 'settings.json'),
            ('{{"SchemaVersion":2,"Appearance":"{0}"}}' -f $CrashPreviewAppearance),
            [Text.UTF8Encoding]::new($false))
    }
    if ($MissingGuide) {
        $phase = 'missing guide payload'
        $path = New-MissingGuidePayload $path
    }
    $phase = 'launch'
    $startInfo = [System.Diagnostics.ProcessStartInfo]::new()
    $startInfo.FileName = $path
    $startInfo.WorkingDirectory = Split-Path -Parent $path
    $startInfo.UseShellExecute = $false
    $startInfo.RedirectStandardError = $true
    if ($PrerequisiteRetry) { $startInfo.Arguments = '--native-smoke-prerequisite-retry' }
    if ($Arm64) { $startInfo.Arguments = '--native-smoke-arm64' }
    if ($OwnedSession) { $startInfo.Arguments = '--native-smoke-owned-session' }
    if ($EmptyPicker) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-empty-picker').Trim()
    }
    if ($Events) { $startInfo.Arguments = '--native-smoke-events' }
    if ($ImagePull) { $startInfo.Arguments = '--native-smoke-owned-session' }
    if ($resolvedScenario -eq 'ImageTag') { $startInfo.Arguments = '--native-smoke-image-tag' }
    if ($AgentSandboxes) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-populated' }
    if ($AgentSandboxKill) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-kill' }
    if ($AgentSandboxMcpEnable) { $startInfo.Arguments = '--native-smoke-agent-sandboxes-mcp-enable' }
    if ($AgentOperationConsent) { $startInfo.Arguments = '--native-smoke-agent-operation-consent' }
    if ($RetainedStorage) { $startInfo.Arguments = '--native-smoke-retained-sandbox-storage' }
    if ($OwnedStartFailure) { $startInfo.Arguments = '--native-smoke-owned-start-failure' }
    if ($LateTermination) { $startInfo.Arguments = '--native-smoke-late-termination' }
    if ($RetainedReusablePlainClose -or $RetainedReusableClose -or $RetainedReusableSettingsClose -or $RetainedReusableCancelRaceClose) { $startInfo.Arguments = '--native-smoke-retained-reusable' }
    if ($LargeInventory) { $startInfo.Arguments = '--native-smoke-large-inventory' }
    if ($ContainerActions) { $startInfo.Arguments = '--native-smoke-container-actions' }
    if ($ContainerStart) { $startInfo.Arguments = '--native-smoke-container-start' }
    if ($Volumes) { $startInfo.Arguments = '--native-smoke-volumes' }
    if ($ImageRemove) { $startInfo.Arguments = '--native-smoke-image-remove' }
    if ($ImagePrune) { $startInfo.Arguments = '--native-smoke-image-prune' }
    if ($LongSessionName) { $startInfo.Arguments = '--native-smoke-long-session-name' }
    if ($SecondInstance) { $startInfo.Arguments = '--native-smoke-single-instance' }
    if ($PseudoLocale -and -not $Arm64) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-pseudo-locale').Trim()
    }
    if ($PseudoLocale -and $Arm64) {
        $startInfo.Arguments = '--native-smoke-arm64 --native-smoke-pseudo-locale'
    }
    if ($RightToLeft -and $TitleBar) {
        Write-Host 'NOTE: -RightToLeft is combined with -TitleBar; TitleBar runs its own right-to-left phase.'
    }
    if ($Language) {
        $startInfo.Arguments = ($startInfo.Arguments +
            " --native-smoke-language=$Language").Trim()
    }
    if ($RightToLeft -and -not $TitleBar) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-rtl').Trim()
    }
    if ($OffscreenPlacement) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-offscreen-placement').Trim()
    }
    if ($ConsentPreview) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-consent-preview').Trim()
    }
    if ($UpdateRestart) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart').Trim()
    }
    if ($UpdateRestartFailure) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-update-restart-failure').Trim()
    }
    if ($CrashPreview) {
        $startInfo.Arguments = ($startInfo.Arguments +
            " --native-smoke-crash-preview=$($CrashPreview.ToLowerInvariant())").Trim()
    }
    if ($CloseDialogOwnedSession) {
        $startInfo.Arguments = ($startInfo.Arguments + ' --native-smoke-owned-session').Trim()
    }
    if ($CloseWithDialog) { $script:closeWithDialogArguments = $startInfo.Arguments }
    $process = Invoke-StartupProcess $startInfo
    $stderr = $process.StandardError.ReadToEndAsync()
    Write-Host "Started PodWin PID $($process.Id): $path"
    if ($CloseWithDialog) { Start-CloseWithDialogWatchdog }

    $window = Wait-ForUi {
        $process.Refresh()
        if ($process.MainWindowHandle -ne [IntPtr]::Zero) {
            [System.Windows.Automation.AutomationElement]::FromHandle($process.MainWindowHandle)
        }
    } 'the native window'
    if ($CrashPreview) {
        $phase = 'crash preview'
        Assert-CrashPreview
        return
    }
    $phase = 'initial shell readiness'
    $null = Wait-ForInitialShellReadiness
    if ($Language) { Assert-LanguageResources $Language }
    Save-DetailsScreenshot '001-environment'
    $phase = 'environment'
    $scale = Get-NativeScale
    $script:highContrast = $scale.HighContrast -eq $true
    Write-Host ('MEASURED: environment HighContrast={0} TextScale={1} RasterizationScale={2}' -f `
        $(if ($null -eq $scale.HighContrast) { 'unreported' } else { $scale.HighContrast }), $scale.TextText, $scale.RasterizationText)
    if ($PSBoundParameters.ContainsKey('ExpectTextScale')) {
        if ([Math]::Abs($scale.Text - $ExpectTextScale) -gt 0.01) {
            throw "Native TextScale $($scale.TextText) does not match -ExpectTextScale $ExpectTextScale."
        }
        Write-Host "PASS: native TextScale $($scale.TextText) matches -ExpectTextScale $ExpectTextScale."
    }
    if ($ExpectHighContrast) {
        if ($scale.HighContrast -ne $true) { throw 'Native HighContrast is not True (or not reported) but -ExpectHighContrast was passed.' }
        Write-Host 'PASS: native HighContrast is True as required by -ExpectHighContrast.'
    }
    if ($PSBoundParameters.ContainsKey('ExpectDisplayScale')) {
        $phase = 'display scale'
        if ([Math]::Abs($scale.Rasterization - $ExpectDisplayScale) -gt 0.01) {
            throw "Native RasterizationScale $($scale.RasterizationText) does not match -ExpectDisplayScale $ExpectDisplayScale."
        }
        Write-Host "PASS: native RasterizationScale $($scale.RasterizationText) matches -ExpectDisplayScale $ExpectDisplayScale."
    }
    $displayScenario = if ($LargeInventory) {
        'LargeInventory'
    }
    elseif ($ContainerDetails) {
        'ContainerDetails'
    }
    elseif ($ContainerActions -or $ContainerStart) {
        'ContainerDetails'
    }
    elseif ($resolvedScenario -eq 'Startup') {
        if ($Maximize) { 'Maximize' } else { 'Default' }
    }
    if ($displayScenario) {
        $phase = 'display preflight'
        Assert-MinimumDisplay $displayScenario $scale.Rasterization $process.MainWindowHandle
    }
    if ($Maximize) {
        $window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).
            SetWindowVisualState([System.Windows.Automation.WindowVisualState]::Maximized)
    }
    if ($MinimumSize -or $DialogGeometry -or $PseudoLocale -or $LongSessionName -or $Arm64) { Set-MinimumWindow }
    if ($RetainedStorage) { Set-MinimumWindow }
    Write-Host "Maximize=$Maximize; Native window bounds: $($window.Current.BoundingRectangle)"
    if ($Maximize) {
        $null = Wait-ForUi { By-Id 'Restore' } 'the maximized caption state'
        Assert-TitleBarCaptionAlignment 'maximized'
    }

    $phase = 'gated startup discovery'
    Assert-Calls 0 $startupTrace
    Write-Host "PASS: startup ran the fake Discover gate before info; zero inventory reads."
    if ($EmptyPicker) {
        $phase = 'disconnected empty session picker'
        Assert-EmptySessionPicker 'Disconnected with no external sessions'
        Close-SessionFlyout
    }

    if ($EmptyPicker -and -not $OwnedSession) {
        $phase = 'disconnected empty-picker journey complete'
        return
    }

    if ($RetainedReusablePlainClose) {
        $phase = 'retained reusable plain close'
        Assert-RetainedReusableClose 'Plain'
        return
    }

    if ($RetainedReusableClose) {
        $phase = 'retained reusable Alt+F close'
        Assert-RetainedReusableClose 'AltF'
        return
    }

    if ($RetainedReusableSettingsClose) {
        $phase = 'retained reusable Settings close'
        Assert-RetainedReusableClose 'Settings'
        return
    }

    if ($RetainedReusableCancelRaceClose) {
        $phase = 'retained reusable cancel-race close'
        Assert-RetainedReusableClose 'CancelRace'
        return
    }

    if ($CloseWithDialog) {
        $phase = 'close with active ContentDialog'
        Assert-CloseWithDialogJourney
        return
    }

    if ($AltF4Close) {
        $phase = 'Alt+F4 close journeys'
        Assert-AltF4CloseJourney
        return
    }

    if ($PrerequisiteRetry) {
        $phase = 'prerequisite failure and retry'
        Assert-PrerequisiteRetry
        return
    }

    if ($Arm64 -and -not $MissingGuide) {
        $phase = 'Arm64 unavailable journey'
        Assert-Arm64Journey
        return
    }

    if ($OwnedSession) {
        $phase = 'owned-session lifecycle journey'
        Assert-OwnedSessionJourney
        return
    }

    if ($Events) {
        $phase = 'owned-session event watch journey'
        Assert-EventsJourney
        return
    }

    if ($OwnedStartFailure) {
        $phase = 'owned-session start failure'
        Assert-OwnedStartFailure
        return
    }

    if ($LateTermination) {
        $phase = 'owned-session late termination'
        Assert-LateTermination
        return
    }

    if ($ImagePull) {
        $phase = 'owned image pull journey'
        Assert-ImagePullJourney
        return
    }

    if ($resolvedScenario -eq 'ImageTag') {
        $phase = 'owned image tag journey'
        Assert-ImageTagJourney
        return
    }

    if ($Volumes) {
        $phase = 'read-only volume inventory and details'
        Assert-VolumesJourney
        return
    }

    if ($ImageRemove) {
        $phase = 'specific image remove consent'
        Assert-ImageRemoveJourney
        return
    }

    if ($ImagePrune) {
        $phase = 'exact image prune consent'
        Assert-ImagePruneJourney
        return
    }

    if ($AgentSandboxes) {
        $phase = 'populated Agent Sandboxes keyboard journey'
        Assert-AgentSandboxesJourney
        return
    }

    if ($RetainedStorage) {
        $phase = 'retained sandbox storage consent journey'
        Assert-RetainedStorageJourney
        return
    }

    if ($AgentSandboxKill) {
        $phase = 'Agent Sandbox Kill Switch action journey'
        Assert-AgentSandboxKillJourney
        return
    }

    if ($AgentSandboxMcpEnable) {
        $phase = 'Agent Sandboxes MCP enable consent journey'
        Assert-AgentSandboxMcpEnableJourney
        return
    }

    if ($AgentOperationConsent) {
        $phase = 'Agent sandbox operation consent journey'
        Assert-AgentOperationConsentJourney
        return
    }

    if ($LargeInventory) {
        $phase = 'large inventory'
        Assert-LargeInventory
        return
    }

    if ($LongSessionName) {
        $phase = 'long session name wrap'
        Assert-LongSessionName
        return
    }

    if ($SecondInstance) {
        $phase = 'second launch redirection'
        Assert-SecondInstance
        return
    }

    if ($OffscreenPlacement) {
        $phase = 'off-screen saved placement'
        Assert-OffscreenPlacement
        return
    }

    if ($TitleBar) {
        $phase = 'title bar dimming and right-to-left'
        Assert-TitleBarJourney
        return
    }

    if ($ConsentPreview) {
        $phase = 'channel consent preview'
        Assert-ConsentPreviewJourney
        return
    }

    if ($UpdateRestart) {
        $phase = 'accepted Direct update restart'
        Assert-UpdateRestartJourney
        return
    }

    if ($UpdateRestartFailure) {
        $phase = 'Direct update restart failure dialog'
        Assert-UpdateRestartFailureJourney
        return
    }

    if ($AccessKeyTips) {
        $phase = 'access-key tip bounds and navigation'
        Assert-AccessKeyTipsJourney
        return
    }

    if ($CommandPalette) {
        $phase = 'command palette keyboard journey'
        if ($PseudoLocale) {
            Assert-CommandPalettePseudoLocale
            return
        }
        Assert-CommandPalette
        return
    }

    if ($DialogGeometry) {
        $phase = 'dialog geometry and theme'
        Assert-DialogGeometryJourney
        return
    }

    if ($ContainerDetails) {
        $phase = 'synthetic container details'
        if ($PseudoLocale) { Assert-PseudoLocaleContainerDetails }
        else { Assert-ContainerDetails }
        return
    }

    if ($ContainerActions) {
        $phase = 'synthetic container actions'
        Assert-ContainerActions
        return
    }
    if ($ContainerStart) {
        $phase = 'synthetic container start'
        Assert-ContainerStart
        return
    }

    if ($MissingGuide) {
        $phase = 'missing user guide'
        Assert-MissingGuideJourney
        return
    }

    # All interactions below require the compiled fake boundary checked before launch.
    $destinations = [ordered]@{
        Containers = 'ContainersPageReady'
        Images = 'ImagesPageReady'
        Volumes = 'VolumesPageReady'
        Networks = 'NetworksPageReady'
        Environment = 'EnvironmentPageReady'
        AgentSandboxes = 'AgentSandboxesPageReady'
        Settings = 'SettingsAppearancePicker'
    }
    $destinationLabels = @{ AgentSandboxes = 'Agent Sandboxes' }
    $composeNavigation = Wait-ForUiOptional { By-Id 'NavigateCompose' } 1000
    if ($composeNavigation) {
        throw 'NavigateCompose must be absent when the Compose capability is unavailable.'
    }
    Write-Host 'PASS: the Compose navigation destination is absent.'
    if ($PseudoLocale) {
        $phase = 'pseudo-localized layout'
        Assert-PseudoLocaleJourney $destinations $destinationLabels
        return
    }
    foreach ($destination in $destinations.Keys) {
        $label = if ($destinationLabels.ContainsKey($destination)) { $destinationLabels[$destination] } else { $destination }
        $phase = "navigation to $destination"
        $item = Wait-ForUi {
            Find-Element ([System.Windows.Automation.AutomationElement]::AutomationIdProperty) "Navigate$destination"
        } "the $destination navigation item"
        $selection = $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        $selection.Select()

        try {
            $null = Wait-ForUi {
                $title = By-Id 'PageTitle'
                $item.Current.Name -eq $label -and $selection.Current.IsSelected -and
                    $title -and $title.Current.Name -eq $label -and
                    (By-Id $destinations[$destination])
            } "the $destination title and ready page"
            $content = Wait-VisiblePageContent $destination $destinations[$destination] `
                "the $destination title and visible page content"
            Assert-VisibleBounds $content $window.Current.BoundingRectangle "$destination page sentinel"
            Assert-InventoryHeaderHidden $destination
            if ($Maximize) {
                $title = Wait-ForUi { By-Id 'PageTitle' } "$destination maximized PageTitle"
                $description = Wait-ForUi { By-Id 'PageDescription' } "$destination maximized first-content PageDescription"
                $scale = Get-NativeScale
                $verticalTitleToDescriptionGapDip = ($description.Current.BoundingRectangle.Top -
                    $title.Current.BoundingRectangle.Bottom) / $scale.Rasterization
                $expectedSmallSpacingDip = 8.0
                $gapToleranceDip = 2.0
                if ([Math]::Abs($verticalTitleToDescriptionGapDip - $expectedSmallSpacingDip) -gt $gapToleranceDip) {
                    throw "$destination maximized vertical PageTitle-to-PageDescription gap $verticalTitleToDescriptionGapDip DIP is outside the 8 ±2 DIP token range."
                }
                Write-Host ('MEASURED: {0} maximize vertical PageTitle-to-PageDescription gap={1:F1} DIP; expected=8 DIP; tolerance=±2 DIP; PASS' -f
                    $destination, $verticalTitleToDescriptionGapDip)
            }
            $disconnectedToolbarIds = switch ($destination) {
                'Containers' { @('ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') }
                'Images' { @('ImagesSearch', 'ImagesRefreshButton', 'ImagesSort', 'ImagesDangling') }
                'Volumes' { @('VolumesSearch', 'VolumesSort', 'VolumesRefreshButton', 'VolumesDetails') }
                'Networks' { @('NetworksSearch', 'NetworksSort', 'NetworksRead') }
                default { @() }
            }
            foreach ($toolbarId in $disconnectedToolbarIds) {
                if (By-Id $toolbarId) {
                    throw "Disconnected $destination exposed toolbar control $toolbarId."
                }
            }
            if ($destination -eq 'Containers') {
                $setupCard = Wait-ForUi {
                    $card = By-Id 'FirstRunSetupCard'
                    if ($card) { $card }
                    elseif ((By-Id 'ContainerInventory') -or (By-Id 'ContainersEmptyStateTitle')) { 'none' }
                } 'Containers setup card or inventory/empty state'
                if ($setupCard -ne 'none') {
                    Assert-VisibleBounds $setupCard $window.Current.BoundingRectangle 'first-run setup card'
                    $null = Wait-ForUi { if (-not (By-Id 'ContainersEmptyStateTitle')) { $true } } 'the first-run setup card hidden the Containers connect empty state'
                    Write-Host "PASS: the first-run setup card is the single Containers CTA; the connect empty state is hidden."
                    if ($MinimumSize -and $EvidenceDirectory) {
                        Save-DetailsScreenshot 'containers-first-run-minimum-size'
                    }
                    if ($MinimumSize) {
                        $firstFocusable = $null
                        try {
                            $focusableCandidates = @($setupCard.FindAll(
                                [System.Windows.Automation.TreeScope]::Descendants,
                                [System.Windows.Automation.Condition]::TrueCondition))
                            foreach ($candidate in $focusableCandidates) {
                                try {
                                    if ($candidate.Current.IsEnabled -and
                                        $candidate.Current.IsKeyboardFocusable) {
                                        $firstFocusable = $candidate
                                        break
                                    }
                                }
                                catch [System.Windows.Automation.ElementNotAvailableException] { }
                            }
                        }
                        catch [System.Windows.Automation.ElementNotAvailableException] { }
                        if (-not $firstFocusable) {
                            throw 'First-run card keyboard reachability failed: no first focusable control was found under FirstRunSetupCard.'
                        }

                        Initialize-KeyboardInput
                        Assert-ForegroundWindow
                        $firstFocusable.SetFocus()
                        $startingFocus = Wait-ForUi {
                            $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                            if ($focused -and
                                (Test-PodWinOwnedElement $focused) -and
                                $focused.Current.HasKeyboardFocus -and
                                [System.Windows.Automation.Automation]::Compare($focused, $firstFocusable)) { $focused }
                        } 'the first-run card first focusable control'
                        $tabPath = [System.Collections.Generic.List[string]]::new()
                        $startingAutomationId = $startingFocus.Current.AutomationId
                        $startingName = $startingFocus.Current.Name
                        $tabPath.Add("Tab0:$startingAutomationId [$startingName]")

                        $createSessionReached = $false
                        for ($tabIndex = 1; $tabIndex -le 8; $tabIndex++) {
                            Send-Chord ([uint16[]] @()) ([uint16] 0x09)
                            Start-Sleep -Milliseconds 150
                            try {
                                $focused = [System.Windows.Automation.AutomationElement]::FocusedElement
                                $focusedDetails = Format-FocusedElementFailureDetails $focused
                                $tabPath.Add("Tab${tabIndex}:$focusedDetails")
                                if ($focused -and (Test-PodWinOwnedElement $focused)) {
                                    $focusedAutomationId = $focused.Current.AutomationId
                                    $focusedName = $focused.Current.Name
                                    if ($focusedAutomationId -eq 'FirstRunSessionAction' -and
                                        $focusedName -eq 'Create session') {
                                        $createSessionReached = $true
                                        break
                                    }
                                }
                            }
                            catch [System.Windows.Automation.ElementNotAvailableException] { }
                        }

                        if (-not $createSessionReached) {
                            throw "Tab reachability failed: FirstRunSessionAction (Name 'Create session') was not reached within 8 Tab presses from the first-run card's first control. Tab path=$($tabPath -join '>>')"
                        }

                        $createSessionVisible = $false
                        $createSessionBounds = [System.Windows.Rect]::Empty
                        $createSessionViewportRect = [System.Windows.Rect]::Empty
                        $createSessionIsOffscreen = $true
                        $visibilityDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
                        while ([DateTime]::UtcNow -lt $visibilityDeadline) {
                            Assert-Running
                            $createSession = By-Id 'FirstRunSessionAction'
                            if ($createSession) {
                                $createSessionViewport = Get-ViewportChain $createSession {
                                    By-Id 'FirstRunSessionAction'
                                } 'Create session after Tab reachability'
                                $createSession = $createSessionViewport.Element
                                $createSessionState = $createSession.Current
                                $createSessionIsOffscreen = $createSessionState.IsOffscreen
                                $createSessionBounds = $createSessionState.BoundingRectangle
                                $createSessionViewportRect = $createSessionViewport.Rect
                                if (-not $createSessionState.IsOffscreen -and
                                    (Test-RectInside $createSessionBounds $createSessionViewportRect)) {
                                    $createSessionVisible = $true
                                    break
                                }
                            }
                            Start-Sleep -Milliseconds 100
                        }
                        if (-not $createSessionVisible) {
                            throw "Create session after Tab reachability must have positive, on-screen bounds wholly inside its card viewport. IsOffscreen=$createSessionIsOffscreen; Bounds=$createSessionBounds; Viewport=$createSessionViewportRect"
                        }

                        Write-Host "PASS: Tab from the first-run card's first control focused Create session and made it fully visible inside the card viewport at 900x640."
                        Write-Host "MEASURED: first-run Tab path=$($tabPath -join '>>'); CreateSession bounds=$createSessionBounds; viewport=$createSessionViewportRect"

                        $scrollPattern = $null
                        $scrollSource = $setupCard
                        if (-not $scrollSource.TryGetCurrentPattern(
                            [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scrollPattern)) {
                            foreach ($scrollCandidate in @($setupCard.FindAll(
                                [System.Windows.Automation.TreeScope]::Descendants,
                                [System.Windows.Automation.Condition]::TrueCondition))) {
                                try {
                                    if ($scrollCandidate.TryGetCurrentPattern(
                                        [System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scrollPattern)) {
                                        $scrollSource = $scrollCandidate
                                        break
                                    }
                                }
                                catch [System.Windows.Automation.ElementNotAvailableException] { }
                            }
                        }
                        if ($scrollPattern) {
                            $verticalScrollable = [bool]$scrollPattern.Current.VerticallyScrollable
                            $verticalPercent = [double]$scrollPattern.Current.VerticalScrollPercent
                            Write-Host ("MEASURED: first-run card VerticallyScrollable={0} VerticalScrollPercent={1}" -f `
                                $verticalScrollable, $verticalPercent.ToString([System.Globalization.CultureInfo]::InvariantCulture))
                        }

                        if ($EvidenceDirectory) {
                            Save-DetailsScreenshot 'containers-first-run-create-session-focused'
                        }
                        try {
                            $firstFocusable.SetFocus()
                        }
                        catch [System.Windows.Automation.ElementNotAvailableException] { }
                    }
                }
                else {
                    $null = Assert-InventoryOrEmptyState 'ContainerInventory' 'ContainersEmptyStateTitle'
                }
            }
            elseif ($destination -eq 'Images') {
                $null = Assert-InventoryOrEmptyState 'ImageInventory' 'ImagesEmptyStateTitle'
            }
            elseif ($destination -eq 'Environment') {
                Assert-EnvironmentContent
            }
            elseif ($destination -eq 'AgentSandboxes') {
                $null = Wait-ForUi { InfoBar-Message 'AgentMcpState' 'NativeSmoke: listener unavailable (fake only).' } 'the Agent Sandboxes MCP status'
                $null = Wait-ForUi {
                    $state = By-Id 'AgentMcpState'
                    $state -and $state.Current.Name -eq 'MCP is unavailable'
                } 'the Agent Sandboxes MCP state reads MCP is unavailable'
                if (By-Id 'AgentMcpEndpoint') { throw 'Agent Sandboxes showed the MCP endpoint preview while MCP is unavailable.' }
                if ($MinimumSize -and $EvidenceDirectory) {
                    foreach ($mcpTheme in 'Light', 'Dark') {
                        Set-DialogAppearance $mcpTheme
                        (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } 'Agent Sandboxes navigation').
                            GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                        $null = Wait-ForUi {
                            $state = By-Id 'AgentMcpState'
                            $state -and $state.Current.Name -eq 'MCP is unavailable' -and -not $state.Current.IsOffscreen
                        } "the $mcpTheme Agent Sandboxes MCP state is visible"
                        $null = Wait-ForUi {
                            $title = By-Id 'PageTitle'
                            $title -and $title.Current.ItemStatus.Contains(";Theme=$mcpTheme;")
                        } "$mcpTheme theme rendering on Agent Sandboxes"
                        Start-Sleep -Milliseconds 300
                        $state = By-Id 'AgentMcpState'
                        Assert-VisibleBounds $state $window.Current.BoundingRectangle "AgentMcpState $mcpTheme"
                        Save-DetailsScreenshot "agentsandboxes-mcp-unavailable-$mcpTheme"
                        $emptyTitle = By-Id 'AgentSandboxesEmptyStateTitle'
                        if (-not $emptyTitle -or $emptyTitle.Current.IsOffscreen) {
                            throw "The $mcpTheme Agent Sandboxes empty-state title is below the fold at 900x640."
                        }
                        Assert-VisibleBounds $emptyTitle $window.Current.BoundingRectangle "AgentSandboxesEmptyStateTitle $mcpTheme"
                    }
                    Set-DialogAppearance 'Light'
                    (Wait-ForUi { By-Id 'NavigateAgentSandboxes' } 'Agent Sandboxes navigation').
                        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $null = Wait-ForUi {
                        $state = By-Id 'AgentMcpState'
                        $state -and $state.Current.Name -eq 'MCP is unavailable'
                    } 'the Agent Sandboxes MCP state after restoring the Light theme'
                }
                Assert-AgentSandboxesSetupGuideJourney
            }
            if ($destination -eq 'Environment' -and -not $MinimumSize) {
                Assert-EnvironmentActions
            }
            if ($destination -eq 'Environment' -and $MinimumSize -and $EvidenceDirectory) {
                foreach ($envTheme in 'Light', 'Dark') {
                    Set-DialogAppearance $envTheme
                    (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation').
                        GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                    $null = Wait-ForUi {
                        $title = By-Id 'PageTitle'
                        $title -and $title.Current.ItemStatus.Contains(";Theme=$envTheme;")
                    } "$envTheme theme rendering on Environment"
                    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } "the $envTheme Environment inventory card is visible"
                    Start-Sleep -Milliseconds 300
                    foreach ($value in 'Not reported', '3.0.4', 'Not read yet') {
                        Assert-VisibleBounds (Visible-Name $value) $window.Current.BoundingRectangle "Environment value '$value' ($envTheme)"
                    }
                    Save-DetailsScreenshot "environment-disconnected-$envTheme"
                }
                Set-DialogAppearance 'Light'
                (Wait-ForUi { By-Id 'NavigateEnvironment' } 'Environment navigation').
                    GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
                $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'Environment inventory card after restoring the Light theme'
            }
            if ($destination -eq 'Networks' -and $MinimumSize) {
                # Network reads are shown only when an owned target exists, so both entry points must be absent here.
                foreach ($readId in 'NetworksRead', 'NetworksEmptyStateRead') {
                    $hiddenRead = Wait-ForUiOptional { By-Id $readId } 1000
                    if ($hiddenRead) {
                        throw "$readId must be absent before an owned session target exists."
                    }
                }
                foreach ($toolbarId in 'NetworksSearch', 'NetworksSort') {
                    if (By-Id $toolbarId) {
                        throw "Disconnected Networks exposed $toolbarId at the minimum size."
                    }
                }
                Write-Host 'PASS: the disconnected Networks toolbar and read actions are absent at the minimum size.'
            }
            if ($Maximize) {
                $title = Wait-ForUi { By-Id 'PageTitle' } "$destination maximized PageTitle"
                $pane = Wait-ForUi { By-Id 'ShellNavigation' } "$destination maximized navigation pane"
                $scale = Get-NativeScale
                $titleRect = $title.Current.BoundingRectangle
                $paneRect = $pane.Current.BoundingRectangle
                $paneEdgeDip = $paneRect.Left / $scale.Rasterization +
                    (Get-NavigationPaneOpenWidth $scale.Text)
                $gapDip = [Math]::Abs(($titleRect.Left / $scale.Rasterization) - $paneEdgeDip)
                Write-Host "MEASURED: $destination PageTitle-to-pane gap=$($gapDip.ToString('F1')) DIP"
                if ([Math]::Abs($gapDip - 24) -gt 4) {
                    throw "$destination PageTitle-to-pane gap was $($gapDip.ToString('F1')) DIP; expected 24 ± 4 DIP."
                }
                Save-DetailsScreenshot "$destination-maximized-gap"
            }
            if (($MinimumSize -or $Maximize) -and $destination -eq 'Settings') {
                $lastSettingsItem = Wait-ForUi { By-Id 'SettingsAboutDetails' } 'last Settings item'
                try { $lastSettingsItem.GetCurrentPattern([System.Windows.Automation.ScrollItemPattern]::Pattern).ScrollIntoView() } catch {}
                $scale = Get-NativeScale
                $clientBottomDip = ($window.Current.BoundingRectangle.Bottom - 4) / $scale.Rasterization
                $lastItemBottomDip = $lastSettingsItem.Current.BoundingRectangle.Bottom / $scale.Rasterization
                $bottomGapDip = $clientBottomDip - $lastItemBottomDip
                Write-Host "MEASURED: Settings last-item bottom clearance=$($bottomGapDip.ToString('F1')) DIP"
                if ($bottomGapDip -lt 8) {
                    throw "The focused last Settings item was only $($bottomGapDip.ToString('F1')) DIP above the window bottom; required at least 8 DIP."
                }
                Save-DetailsScreenshot 'settings-last-item-focus'
            }
            if ($MinimumSize) { Measure-PageLayout $destination $destinations[$destination] }
            if ($MinimumSize -and $destination -eq 'Containers') {
                foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
                    $hiddenToolbarControl = Wait-ForUiOptional { By-Id $toolbarId } 1000
                    if ($hiddenToolbarControl) {
                        throw "Disconnected Containers exposed $toolbarId at the minimum size."
                    }
                }
                Write-Host 'PASS: the disconnected Containers toolbar is absent at the minimum size.'
            }
            elseif (-not $Maximize -and -not $DialogGeometry -and -not $PseudoLocale) {
                Assert-DefaultPageDescription $destination
            }
            $variant = if ($MinimumSize) { 'minimum' } else { 'default' }
            if (-not $MinimumSize) {
                Open-SessionFlyout
                Assert-SessionFlyoutFit "$destination $variant session flyout"
                Close-SessionFlyout
            }
            Assert-SecondarySections $destination
        }
        catch {
            $title = By-Id 'PageTitle'
            $content = By-Id $destinations[$destination]
            [Console]::Error.WriteLine("NameMatches=$($item.Current.Name -eq $label); Selected=$($selection.Current.IsSelected); TitleMatches=$($title -and $title.Current.Name -eq $label); ContentFound=$([bool]$content)")
            [Console]::Error.WriteLine("WindowBounds=$($window.Current.BoundingRectangle); $(Get-UiDiagnosticItemStatus)")
            if ($content) {
                [Console]::Error.WriteLine("ContentAutomationId=$($content.Current.AutomationId); ContentOffscreen=$($content.Current.IsOffscreen); ContentBounds=$($content.Current.BoundingRectangle)")
            }
            throw
        }
        Write-Host "PASS: $destination title and page content are visible."
    }

    if ($MinimumSize) {
        Assert-MinimumSizeContainerToolbar
        Write-Host 'PASS: minimum-size layout measured on all destinations and the connected Containers toolbar.'
        return
    }

    foreach ($theme in 'Light', 'Dark') {
        $phase = "native $theme theme"
        $picker = Wait-ForUi { By-Id 'SettingsAppearancePicker' } "$theme appearance picker"
        $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
        $option = Wait-ForUi { By-Id "SettingsAppearance$theme" } "$theme appearance choice"
        $option.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.ItemStatus.StartsWith(
                "NativeSmoke;Reads=0;Trace=$startupTrace;Theme=$theme;CaptionTheme=$theme;", [StringComparison]::Ordinal)
        } "actual native $theme theme"
        Write-Host "PASS: ActualTheme and native caption theme are $theme; settings remain in memory."
        Assert-CaptionGlyph $theme
    }

    $phase = 'selecting the fake session'
    Select-Navigation 'NavigateContainers' 'Containers navigation after the theme loop'
    # The picker is hosted in the session flyout, which the theme loop left closed.
    Open-SessionFlyout
    $picker = Wait-ForUi { $element = By-Id 'SessionPicker'; if ($element -and $element.Current.IsEnabled) { $element } } 'session picker'
    if ($picker.Current.Name -ne 'Existing WSLc session') { throw 'Session picker accessible name changed.' }
    $picker.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand()
    $session = Wait-ForUi { By-Name 'UI smoke' } 'fake session'
    $session.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    Assert-Calls 0 $startupTrace

    Assert-SessionStatusName 'Not connected'
    Save-ShellStatusScreenshots 'shell-status-disconnected' 'Not connected'

    $phase = 'connection consent cancel'
    Open-SessionFlyout
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Assert-Calls 0 $startupTrace
    Invoke-Button 'CloseButton'
    # Consent hides the flyout; reopen it before reading its controls again.
    Open-SessionFlyout
    $null = Wait-ForUi { $element = By-Id 'ConnectButton'; $element -and $element.Current.IsEnabled } 'canceled connection' {
        Write-ConnectButtonMissDiagnostic
    }
    Assert-Calls 0 $startupTrace
    foreach ($toolbarId in 'ContainerFilter', 'ContainerOnlyRunning', 'ContainerSort', 'RefreshButton') {
        $hiddenToolbarControl = Wait-ForUiOptional { By-Id $toolbarId } 1000
        if ($hiddenToolbarControl) {
            throw "Canceling connection consent exposed $toolbarId."
        }
    }
    Write-Host 'PASS: opening and canceling consent ran no gate, info, or inventory read; the Containers toolbar is absent.'

    $phase = 'confirmed fake inventory'
    Invoke-Button 'ConnectButton'
    $null = Wait-ForUi { Visible-Name 'Connect to UI smoke?' } 'connection consent title'
    Invoke-Button 'PrimaryButton'
    Assert-Calls 2 $connectedTrace
    $null = Wait-ForUi {
        $refresh = By-Id 'RefreshButton'
        if ($refresh -and $refresh.Current.IsEnabled) { $refresh }
    } 'enabled RefreshButton after confirming connection consent'
    $null = Wait-ContainerCaption '1 of 1 container' 'successful one-container count'
    $script:phase = 'footer snapshot assertion'
    Assert-FooterSnapshotText 'Default'
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'synthetic container row'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row inside the container inventory'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row'
    Assert-RowAccessibleName $list 'smoke-web' 'smoke-web, Running, Up, image smoke:latest' 'ContainerSummary' 'smoke-web container row'
    if ($Maximize) {
        Assert-H2cSelectedContainerHeaderAlignment 'Maximize'
    }
    Assert-SessionStatusName 'Connected · UI smoke'
    Save-ShellStatusScreenshots 'shell-status-connected' 'Connected · UI smoke'
    Assert-SessionFlyoutCapability `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalCreate') `
        'external connection without an owned target'
    Close-SessionFlyout
    Assert-SessionFlyoutCapabilityInLight `
        'Connected · UI smoke' `
        (Get-ResourceValue 'SessionCapabilityExternal') `
        (Get-ResourceValue 'SessionFlyoutGuidanceExternalCreate') `
        'external connection without an owned target' `
        'session-flyout-capability-light' `
        'NavigateContainers'

    $script:phase = 'external network session action'
    Select-Navigation 'NavigateNetworks' 'Networks navigation for the external session'
    $externalAction = Wait-ForUi { By-Id 'NetworksOpenSessionControls' } 'Networks external-session empty-state action'
    if ($externalAction.Current.Name -ne 'Open session controls') {
        throw "Networks external-session action name changed: '$($externalAction.Current.Name)'."
    }
    Invoke-Button 'NetworksOpenSessionControls'
    $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } 'session flyout from the Networks empty state'
    Assert-Calls 2 $connectedTrace
    Close-SessionFlyout
    Write-Host "PASS: Networks external-session action opened only the session flyout; $connectedTrace"

    $phase = 'synthetic image inventory'
    Select-Navigation 'NavigateImages' 'Images navigation after synthetic connection'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Images'
    } 'Images page after synthetic connection'
    $imageList = Assert-InventoryViewport 'ImageInventory'
    $imageRow = Wait-ForUi {
        $row = Find-RowByText $imageList 'smoke'
        if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
    } 'smoke image row inside the image inventory'
    Assert-VisibleBounds $imageRow $imageList.Current.BoundingRectangle 'smoke image row'
    Assert-RowAccessibleName $imageList 'smoke' 'smoke:latest, 1 MB, In use by 1 container' 'ImageListItem' 'smoke image row'
    Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $imageRow
    $shortId = Wait-ForUi { By-Name 'fedcba987654' } 'the image row twelve-character digest ID'
    Assert-VisibleBounds $shortId $imageList.Current.BoundingRectangle 'image row short ID'
    $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions'
    $rowActions.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    foreach ($prefix in 'ImageDetailsAction_', 'ImageCopyIdAction_', 'ImageCopyReferenceAction_', 'ImageUsedByAction_') {
        $null = Wait-ForUi { $element = By-IdPrefix $prefix; if ($element -and $element.Current.IsEnabled) { $element } } "$prefix action"
    }
    Initialize-KeyboardInput
    Send-Chord ([uint16[]] @()) ([uint16] 0x1B)
    $null = Wait-ForUi { -not (By-IdPrefix 'ImageCopyIdAction_') } 'the image row menu closed'

    $phase = 'image row actions name and tooltip'
    $expectedRowActionsTooltip = Get-ExpectedUiText ((Get-ResourceValue 'ImagesRowActionTooltip') -f 'smoke', 'latest')
    $expectedRowActionsName = Get-ExpectedUiText ((Get-ResourceValue 'ImagesRowActionName') -f 'smoke', 'latest', 'fedcba987654')
    # Light and Dark are selected through Settings, so return to Images before each hover. The run ends on Dark, as before.
    foreach ($hoverTheme in 'Light', 'Dark') {
        $phase = "image row actions hover tooltip [$hoverTheme]"
        Set-DialogAppearance $hoverTheme
        Select-Navigation 'NavigateImages' "Images navigation after $hoverTheme appearance"
        $null = Wait-ForUi {
            $title = By-Id 'PageTitle'
            $title -and $title.Current.Name -eq 'Images'
        } "Images page after $hoverTheme appearance"
        $hoverInventory = Assert-InventoryViewport 'ImageInventory'
        $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions button'
        if ($rowActions.Current.Name -ne $expectedRowActionsName) {
            throw "Image row actions name was '$($rowActions.Current.Name)', expected '$expectedRowActionsName'."
        }
        Write-Host 'PASS: smoke image row actions button exposes the reference and image ID in its accessible name.'
        Assert-ImagesUsageInfo $hoverTheme 2 $connectedTrace

        # UIA focus does not raise tooltips, so move the real pointer over the button and nudge it to trigger hover.
        if (-not ('PodWinSmoke.Keyboard' -as [type])) { Initialize-KeyboardInput }
        Assert-ForegroundWindow
        $buttonBounds = $rowActions.Current.BoundingRectangle
        $centerX = [int]($buttonBounds.Left + $buttonBounds.Width / 2)
        $centerY = [int]($buttonBounds.Top + $buttonBounds.Height / 2)
        Set-PointerPosition $centerX $centerY
        $toolTip = Wait-ForUiOptional {
            Find-PodWinToolTip $expectedRowActionsTooltip
        } 5000
        if (-not $toolTip) {
            $windowBounds = $window.Current.BoundingRectangle
            $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
            Set-PointerPosition $resetPoint.X $resetPoint.Y
            $null = Wait-ForUi {
                if (-not (Find-PodWinToolTip $expectedRowActionsTooltip)) { $true }
            } "hover tooltip [$hoverTheme] dismissed before retry"
            Set-PointerPosition $centerX $centerY
            $toolTip = Wait-ForUiOptional {
                Find-PodWinToolTip $expectedRowActionsTooltip
            } 5000
        }
        if (-not $toolTip) {
            $diagnosticTheme = ([string] $hoverTheme) -replace '[\r\n;]', ' '
            $podWinForeground = [PodWinSmoke.Keyboard]::GetForegroundWindow() -eq $process.MainWindowHandle
            [Console]::Error.WriteLine(
                "HoverTooltipFailed; Theme=$diagnosticTheme; Attempts=2; PodWinForeground=$podWinForeground")
            throw 'The exact hover tooltip did not appear after one re-hover.'
        }
        # Find-PodWinToolTip matched the exact text; confirm the captured element still reads it.
        if ((Get-PodWinToolTipText $toolTip) -cne $expectedRowActionsTooltip) { throw "Hover tooltip [$hoverTheme] changed before capture." }
        Write-Host "PASS: hover tooltip [$hoverTheme] equals '$expectedRowActionsTooltip'."
        # Let the tooltip fade-in finish so the capture shows it opaque.
        Start-Sleep -Milliseconds 600
        if ((Get-PodWinToolTipText $toolTip) -cne $expectedRowActionsTooltip) { throw "Hover tooltip [$hoverTheme] closed before capture." }
        Save-HoverTooltipScreenshot "images-row-actions-hover-tooltip-$hoverTheme" $toolTip.Current.BoundingRectangle

        # Move away from the button, then wait for the tooltip to close before the next step.
        $windowBounds = $window.Current.BoundingRectangle
        $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
        Set-PointerPosition $resetPoint.X $resetPoint.Y
        $null = Wait-ForUi { if (-not (Find-PodWinToolTip $expectedRowActionsTooltip)) { $true } } "hover tooltip [$hoverTheme] dismissed"

        # Rest on an empty part of the inventory so no control tooltip is expected.
        $inventoryBounds = $hoverInventory.Current.BoundingRectangle
        $emptyPageX = [int]($inventoryBounds.Left + $inventoryBounds.Width / 2)
        $emptyPageY = [int]($inventoryBounds.Bottom - 12)
        Set-PointerPosition $emptyPageX $emptyPageY
        Start-Sleep -Milliseconds 2000
        if (Find-PodWinToolTip 'Ctrl+1') {
            $diagnosticTheme = ([string] $hoverTheme) -replace '[\r\n;]', ' '
            [Console]::Error.WriteLine("UnexpectedKeyboardAcceleratorTooltip; Theme=$diagnosticTheme; Trigger=PointerRest")
            throw 'The shell showed an automatic Ctrl+1 keyboard-accelerator tooltip while the pointer rested on the Images page.'
        }
        $windowBounds = $window.Current.BoundingRectangle
        $resetPoint = Get-WindowPointerResetPoint $process.MainWindowHandle $windowBounds
        Set-PointerPosition $resetPoint.X $resetPoint.Y
    }

    $imageRow = Wait-ForUi {
        $row = Find-RowByText $hoverInventory 'smoke'
        if ($row -and (Test-VisibleBounds $row $hoverInventory.Current.BoundingRectangle)) { $row }
    } 'the smoke image row before double-tap'
    $rowBounds = $imageRow.Current.BoundingRectangle
    $inspectBefore = Get-ImageInspectCount
    $imageRowPoint = Get-RowBodyPointerPoint $rowBounds
    Invoke-PointerDoubleClick $imageRowPoint.X $imageRowPoint.Y
    $null = Wait-ForUi { By-Id 'ImageDetailsTabs' } 'Image details after a row double-tap'
    if ((Get-ImageInspectCount) -ne $inspectBefore + 1) { throw 'Double-tapping an image row did not record exactly one image-inspect.' }
    if ($Maximize) { Assert-MaximizedImageDetailsEnvironmentAndLayers }
    Close-Dialog 'Image details after double-tap' '' -GoneId 'ImageDetailsTabs'
    $imageTrace = "$connectedTrace,gate:Inspect,info,image-inspect"
    Assert-Calls 2 $imageTrace
    $phase = 'image row actions pointer double-click'
    $rowActions = Wait-ForUi { $element = By-IdPrefix 'ImagesRowActions_'; if ($element -and $element.Current.IsEnabled) { $element } } 'smoke image row actions before pointer double-click'
    $actionsBefore = Get-ImageInspectCount
    $actionsBounds = $rowActions.Current.BoundingRectangle
    Invoke-PointerDoubleClick ([int]($actionsBounds.Left + $actionsBounds.Width / 2)) ([int]($actionsBounds.Top + $actionsBounds.Height / 2))
    Start-Sleep -Milliseconds 500
    if (By-Id 'ImageDetailsTabs') { throw 'Pointer double-clicking the image row More button opened Image details.' }
    if ((Get-ImageInspectCount) -ne $actionsBefore) {
        throw 'Pointer double-clicking the image row More button added an image-inspect trace.'
    }
    Assert-Calls 2 $imageTrace
    Save-DetailsScreenshot 'image-row-actions-double-click'
    Write-Host 'PASS: double-clicking the Images row More button opened no dialog and added no image-inspect trace.'
    $failedTrace = "$imageTrace,gate:Inventory,info,containers-fail"

    Select-Navigation 'NavigateContainers' 'Containers navigation after image inventory'
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Containers'
    } 'Containers page after image inventory'
    Assert-Calls 2 $imageTrace
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'container row after returning from Images'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row after returning from Images'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row'

    $rows = $list.FindAll([System.Windows.Automation.TreeScope]::Children,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty,
            [System.Windows.Automation.ControlType]::ListItem))
    if ($rows.Count -ne 1) { throw 'Expected exactly one native container row.' }
    $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $null = Wait-ForUi {
        $logs = By-Id 'ContainerInspectorLogs'
        $logs -and $logs.Current.IsEnabled
    } 'inspector logs enabled for the successful selected row'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'smoke-web row after selection'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'smoke-web row after selection'
    # Wide toolbar: the filter, page filter, sort, and refresh controls share one row with no header band.
    $toolbarScale = Get-NativeScale
    $toolbarCenters = @{}
    foreach ($id in 'ContainerOnlyRunning', 'ContainerSort', 'ContainerFilter', 'RefreshButton') {
        $toolbarElement = Wait-ForUi { By-Id $id } "toolbar control $id"
        $toolbarRect = $toolbarElement.Current.BoundingRectangle
        $toolbarCenters[$id] = ($toolbarRect.Top + $toolbarRect.Height / 2) / $toolbarScale.Rasterization
        if ($id -in 'ContainerOnlyRunning', 'ContainerSort') {
            $null = Assert-ToolbarControlHeight $id $toolbarElement `
                $toolbarScale.Rasterization $toolbarScale.Text
        }
    }
    $toolbarSpread = ($toolbarCenters.Values | Measure-Object -Maximum).Maximum - ($toolbarCenters.Values | Measure-Object -Minimum).Minimum
    if ($toolbarScale.Text -le 1 -and $toolbarSpread -gt 4) {
        throw ('Wide toolbar controls are not vertically centered on one row (spread {0:F1} DIP): {1}' -f
            $toolbarSpread, (($toolbarCenters.GetEnumerator() | Sort-Object Name | ForEach-Object { '{0}={1:F1}' -f $_.Key, $_.Value }) -join ', '))
    }
    Write-Host ('MEASURED: Toolbar vertical spread={0:F1} DIP (single-row gate={1})' -f
        $toolbarSpread, $($toolbarScale.Text -le 1))

    $expectedSelectionArrangement = if ($toolbarScale.Text -le 1) { 'Wide' } else { $null }
    $null = & $assertSelectionBesideList $expectedSelectionArrangement
    Save-DetailsScreenshot 'containers-selection-main'
    Write-Host 'PASS: confirmation ran the Inventory gate and session check before exact container/image reads.'

    $phase = 'failed refresh retains stale inventory'
    Invoke-Button 'RefreshButton'
    Assert-Calls 3 $failedTrace
    $null = Wait-ForUi {
        $title = By-Id 'PageTitle'
        $title -and $title.Current.Name -eq 'Containers'
    } 'Containers page after the on-page refresh failure'
    $failedWarning = Wait-ForUi {
        $warning = By-Id 'ContainersStaleSnapshotWarning'
        if ($warning -and -not $warning.Current.IsOffscreen -and
            -not [string]::IsNullOrWhiteSpace($warning.Current.Name) -and
            $warning.Current.Name.StartsWith(
                'Last refresh failed',
                [StringComparison]::Ordinal)) {
            $warning
        }
    } 'named stale snapshot InfoBar after the on-page refresh failure'
    $null = Wait-ContainerCaption '1 of 1 container' 'stale retained count' -LastKnown
    $null = Wait-ForUi { Visible-Name 'Operation failed' } 'visible failure notice'
    Assert-VisibleBounds (By-Name 'Operation failed') $window.Current.BoundingRectangle 'failure notice'
    if (By-Id 'ContainerInspectorLogs') { throw 'Failed inventory retained inspector logs.' }
    $null = Wait-ForUi { Visible-Name 'smoke-web' } 'retained row after failure'
    $list = Assert-InventoryViewport 'ContainerInventory'
    $containerRow = Wait-ForUi {
        $element = By-Name 'smoke-web'
        if ($element -and (Test-VisibleBounds $element $list.Current.BoundingRectangle)) { $element }
    } 'retained smoke-web row inside the container inventory'
    Assert-VisibleBounds $containerRow $list.Current.BoundingRectangle 'retained smoke-web row'
    Write-Host 'PASS: failed refresh is visible, retains stale rows, and disables logs.'

    $phase = 'post-navigation survival'
    $deadline = [DateTime]::UtcNow.AddSeconds(3)
    while ([DateTime]::UtcNow -lt $deadline) {
        Assert-Running
        Start-Sleep -Milliseconds 200
    }
    Write-Host 'PASS: PodWin remained running after all eight destinations loaded.'
}
catch {
    $failed = $true
    $failure = $_
    if ($window -and $process -and -not $process.HasExited) {
        Write-WindowCloseDiagnostics 'startup smoke failure'
    }
    if ($ContainerDetails -and $window) {
        [Console]::Error.WriteLine((Get-UiDiagnosticItemStatus))
        foreach ($id in 'NavigateSettings', 'SessionPicker', 'ContainerDetailsTabs') {
            $element = By-Id $id
            if ($element) { [Console]::Error.WriteLine("$id offscreen=$($element.Current.IsOffscreen); bounds=$($element.Current.BoundingRectangle)") }
        }
        $rowDetails = By-IdPrefix 'ContainerDetails_'
        if ($rowDetails) { [Console]::Error.WriteLine("ContainerDetails_ row action $($rowDetails.Current.AutomationId) offscreen=$($rowDetails.Current.IsOffscreen); bounds=$($rowDetails.Current.BoundingRectangle)") }
        try { Save-DetailsScreenshot 'details-failure' }
        catch { [Console]::Error.WriteLine('Synthetic window failure capture unavailable.') }
    }
    [Console]::Error.WriteLine("Startup smoke failed during ${phase}; exception details were withheld.")
    $innermostException = $failure.Exception
    while ($innermostException.InnerException) {
        $innermostException = $innermostException.InnerException
    }
    [Console]::Error.WriteLine("SmokeScriptLine=$($failure.InvocationInfo.ScriptLineNumber); HResult=$($failure.Exception.HResult); Type=$($failure.Exception.GetType().Name); InnerType=$($innermostException.GetType().FullName)")
    exit 1
}
finally {
    if (Get-Variable closeWithDialogWatchdog -Scope Script -ErrorAction SilentlyContinue) {
        Stop-CloseWithDialogWatchdog
    }
    if ($script:secondProcess) {
        if (-not $script:secondProcess.HasExited) { $script:secondProcess.Kill() }
        $script:secondProcess.Dispose()
    }
    try {
    if ($process) {
        try {
            if (-not $failed -and -not $CrashPreview) {
                $phase = 'normal close and async teardown'
                if (-not $process.HasExited) {
                    if ($OwnedSession -or $LateTermination) {
                        Write-Host "Final owned-session trace: $(Get-UiDiagnosticItemStatus)"
                        Write-WindowCloseDiagnostics 'before normal close'
                    }
                    if ($OwnedSession -or $LateTermination) {
                        Open-SessionFlyout
                        $null = Wait-ForUi { Find-VisibleSessionFlyoutElement 'SessionFlyout' } `
                            'owned-session flyout before normal close'
                    }
                    if (-not $process.CloseMainWindow()) { throw 'Native smoke could not request normal close.' }
                    if ($OwnedStartFailure) {
                        $unknownExitTitle = Get-ExpectedUiText (
                            Get-ResourceValue 'OwnedSessionUnknownExitTitle')
                        $null = Wait-ForUi { Visible-Name $unknownExitTitle } 'unknown-outcome exit consent'
                        Assert-ConsentTone 'Unknown-outcome exit consent' -Caution
                        Invoke-Button 'PrimaryButton'
                    }
                    elseif ($OwnedSession -or $Events -or $ImagePull -or
                            $resolvedScenario -eq 'ImageTag' -or $LateTermination) {
                        $exitTitle = Get-ExpectedUiText (
                            Get-ResourceValue 'OwnedSessionExitTitle')
                        $null = Wait-ForUi { Visible-Name $exitTitle } 'owned-session exit consent'
                        if ($OwnedSession -or $LateTermination) {
                            $null = Wait-ConsentPrimaryWithoutSessionFlyout 'Owned exit consent'
                            Assert-StoppedOwnedSessionExitConsent 'Owned exit consent'
                        }
                        Assert-ConsentLayout 'Owned exit consent' 'PodWin'
                        Assert-ConsentTone 'Owned exit consent' -Caution
                        if ((Test-Path variable:script:dialogAppearance) -and $script:dialogAppearance) {
                            Assert-DialogGeometry 'Owned exit consent' $script:dialogAppearance -Ids @('ConsentFieldValue0', 'ConsentExplanation') `
                                -Buttons @('PrimaryButton', 'CloseButton') -CheckTheme
                        }
                        Invoke-Button 'PrimaryButton'
                    }
                    $null = $process.WaitForExit($TimeoutSeconds * 1000)
                }
                $hasExited = $process.HasExited
                $exitCode = if ($hasExited) { $process.ExitCode } else { $null }
                $remainingWindows = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                    [System.Windows.Automation.TreeScope]::Children,
                    [System.Windows.Automation.PropertyCondition]::new(
                        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $process.Id)).Count
                Assert-NativeSmokeExit -HasExited $hasExited -ExitCode $exitCode -RemainingWindows $remainingWindows
                Write-Host 'PASS: normal close exited with code zero and no remaining top-level windows.'
            }
        }
        catch {
            $failed = $true
            [Console]::Error.WriteLine("Native smoke failed during ${phase}; non-clean exit recorded before cleanup.")
        }
        finally {
            if (-not $process.HasExited) {
                Stop-Process -Id $process.Id -Force -ErrorAction Stop
                if (-not $process.WaitForExit(5000)) {
                    throw "PodWin PID $($process.Id) did not stop after smoke cleanup."
                }
            }
            if ($failed -and $stderr) {
                [Console]::Error.WriteLine($stderr.GetAwaiter().GetResult())
            }
            $process.Dispose()
        }
    }
    }
    finally {
        if ($crashPreviewOwned) {
            try { Remove-OwnedCrashPreviewFixture $crashPreviewDirectory }
            catch { Write-Warning "Crash preview fixture cleanup failed; inspect and remove it manually: $crashPreviewDirectory" }
        }
        if ($missingGuideOwned) {
            try { Remove-OwnedMissingGuidePayload $missingGuideDirectory }
            catch { Write-Warning "Missing-guide payload cleanup failed; inspect and remove it manually: $missingGuideDirectory" }
        }
    }
    if ($failed) { exit 1 }
}
