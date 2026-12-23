# Listens for LiveRegionChanged, the event a screen reader turns into speech. A TextBlock never raises it by itself, so a
# status line is heard only when LiveText raises it. PowerShell script blocks can't run on the thread that delivers a
# UI Automation event, so a compiled handler records each event and the checks below read the record.
function Initialize-LiveRegionListener {
    if ('PodWinSmoke.LiveRegionListener' -as [type]) { return }
    Add-Type -ReferencedAssemblies 'UIAutomationClient', 'UIAutomationTypes', 'WindowsBase' -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.Windows.Automation;

namespace PodWinSmoke
{
    public sealed class LiveRegionEvent
    {
        public DateTime Utc { get; set; }
        public string AutomationId { get; set; }
        public string Name { get; set; }
    }

    public sealed class LiveRegionListener : IDisposable
    {
        private readonly object gate = new object();
        private readonly List<LiveRegionEvent> events = new List<LiveRegionEvent>();
        private readonly AutomationElement root;
        private readonly AutomationEventHandler handler;
        private bool disposed;

        public LiveRegionListener(AutomationElement root)
        {
            if (root == null)
            {
                throw new ArgumentNullException("root");
            }

            this.root = root;
            handler = new AutomationEventHandler(OnLiveRegionChanged);
            CacheRequest request = new CacheRequest();
            request.Add(AutomationElement.AutomationIdProperty);
            request.Add(AutomationElement.NameProperty);
            using (request.Activate())
            {
                Automation.AddAutomationEventHandler(
                    AutomationElementIdentifiers.LiveRegionChangedEvent, root, TreeScope.Subtree, handler);
            }
        }

        public int Count
        {
            get
            {
                lock (gate)
                {
                    return events.Count;
                }
            }
        }

        public LiveRegionEvent[] Since(int index)
        {
            lock (gate)
            {
                if (index < 0)
                {
                    index = 0;
                }

                if (index >= events.Count)
                {
                    return new LiveRegionEvent[0];
                }

                return events.GetRange(index, events.Count - index).ToArray();
            }
        }

        private void OnLiveRegionChanged(object sender, AutomationEventArgs args)
        {
            string id = string.Empty;
            string name = string.Empty;
            AutomationElement element = sender as AutomationElement;
            if (element != null)
            {
                try
                {
                    id = element.Cached.AutomationId;
                    name = element.Cached.Name;
                }
                catch (InvalidOperationException)
                {
                    try
                    {
                        id = element.Current.AutomationId;
                        name = element.Current.Name;
                    }
                    catch (ElementNotAvailableException)
                    {
                    }
                }
                catch (ElementNotAvailableException)
                {
                }
            }

            lock (gate)
            {
                if (!disposed)
                {
                    events.Add(new LiveRegionEvent { Utc = DateTime.UtcNow, AutomationId = id, Name = name });
                }
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                if (disposed)
                {
                    return;
                }

                disposed = true;
            }

            try
            {
                Automation.RemoveAutomationEventHandler(
                    AutomationElementIdentifiers.LiveRegionChangedEvent, root, handler);
            }
            catch (ElementNotAvailableException)
            {
            }
        }
    }
}
'@
}

function Start-LiveRegionListener {
    Initialize-LiveRegionListener
    # One listener serves a whole journey. A second start keeps the one that runs, so the silent checks and the check
    # that proves the listener alive are made by the same instance. A journey that starts it stops it in a finally.
    $running = Get-Variable -Name liveRegionListener -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    if ($running) { return }
    $script:liveRegionListener = [PodWinSmoke.LiveRegionListener]::new($window)
}

function Stop-LiveRegionListener {
    $listener = Get-Variable -Name liveRegionListener -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    $script:liveRegionListener = $null
    if ($listener) { $listener.Dispose() }
}

function Get-LiveRegionListener {
    $listener = Get-Variable -Name liveRegionListener -Scope Script -ValueOnly -ErrorAction SilentlyContinue
    if (-not $listener) { throw 'The live-region listener was not started.' }
    $listener
}

# A position in the record. Pass it as -Since to look only at what was announced after it.
function Get-LiveRegionMark {
    (Get-LiveRegionListener).Count
}

function Get-LiveRegionEvents([int] $Since = 0) {
    (Get-LiveRegionListener).Since($Since)
}

function Format-LiveRegionEvents($Events) {
    $items = @($Events)
    if ($items.Count -eq 0) { return '<none>' }
    (@($items | ForEach-Object {
        ('{0}="{1}"' -f $_.AutomationId, $_.Name) -replace '[\x00-\x1F\x7F;]', ' '
    }) -join ' | ')
}

function Throw-LiveRegionFailure([string] $Description, [string] $Reason, $Events) {
    $safeDescription = $Description -replace '[\x00-\x1F\x7F;]', ' '
    [Console]::Error.WriteLine(
        "LiveRegionFailed; Description=$safeDescription; Reason=$Reason; Events=$(Format-LiveRegionEvents $Events)")
    throw "$Description : $Reason."
}

# Waits without asking the window for anything, so that an announcement that should not come has time to come.
function Wait-LiveRegionQuiet([int] $Milliseconds) {
    $quietUntil = [DateTime]::UtcNow.AddMilliseconds($Milliseconds)
    while ([DateTime]::UtcNow -lt $quietUntil) {
        Assert-Running
        Start-Sleep -Milliseconds 100
    }
}

# The line said this text once. With -Final it is also the last thing the line said, so the person is left with it.
function Assert-LiveRegionAnnouncedOnce(
    [string] $AutomationId, [string] $ExpectedText, [string] $Description, [int] $Since = 0,
    [int] $QuietMilliseconds = 1500, [switch] $Final) {
    $heardDeadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
    $heard = @()
    while ($heard.Count -eq 0 -and [DateTime]::UtcNow -lt $heardDeadline) {
        Assert-Running
        $heard = @(Get-LiveRegionEvents $Since | Where-Object {
            $_.AutomationId -ceq $AutomationId -and $_.Name -ceq $ExpectedText })
        if ($heard.Count -eq 0) { Start-Sleep -Milliseconds 100 }
    }
    if ($heard.Count -eq 0) {
        Throw-LiveRegionFailure $Description "$AutomationId was never announced with '$ExpectedText'" @(Get-LiveRegionEvents $Since)
    }
    Wait-LiveRegionQuiet $QuietMilliseconds
    $everything = @(Get-LiveRegionEvents $Since)
    $line = @($everything | Where-Object { $_.AutomationId -ceq $AutomationId })
    $same = @($line | Where-Object { $_.Name -ceq $ExpectedText })
    if ($same.Count -ne 1) {
        Throw-LiveRegionFailure $Description "$AutomationId announced '$ExpectedText' $($same.Count) times instead of once" $everything
    }
    if ($Final -and $line[$line.Count - 1].Name -cne $ExpectedText) {
        Throw-LiveRegionFailure $Description "$AutomationId said something else after '$ExpectedText'" $everything
    }
    Write-Host "PASS: $Description was announced once by $AutomationId."
}

# None of these lines announced anything. This is the check that a line which already shows text when its page opens, or
# which shows text that was already announced, stays quiet.
function Assert-LiveRegionSilent(
    [string[]] $AutomationIds, [string] $Description, [int] $Since = 0, [int] $QuietMilliseconds = 1500) {
    Wait-LiveRegionQuiet $QuietMilliseconds
    $heard = @(Get-LiveRegionEvents $Since | Where-Object { $AutomationIds -ccontains $_.AutomationId })
    if ($heard.Count -gt 0) {
        Throw-LiveRegionFailure $Description "$($AutomationIds -join ', ') announced $($heard.Count) time(s) and should have been silent" $heard
    }
    Write-Host "PASS: $Description announced nothing from $($AutomationIds -join ', ')."
}

# The line never said one of these texts. A line that is hidden, or has no text, must not be announced.
function Assert-LiveRegionNeverSaid(
    [string] $AutomationId, [string[]] $Texts, [string] $Description, [int] $Since = 0) {
    $heard = @(Get-LiveRegionEvents $Since | Where-Object {
        $_.AutomationId -ceq $AutomationId -and $Texts -ccontains $_.Name })
    if ($heard.Count -gt 0) {
        Throw-LiveRegionFailure $Description "$AutomationId announced a text it should never announce" $heard
    }
    Write-Host "PASS: $Description was never announced by $AutomationId."
}

# Navigation away from Networks and back leaves the snapshot line showing its old text. That text is not news.
function Assert-NetworksReopenedSilently([string] $Theme) {
    $null = Wait-ForUi {
        $status = By-Id 'NetworksStatus'
        if ($status -and $status.Current.Name.Trim().Length -gt 0) { $status }
    } "$Theme Networks snapshot line with the text it showed before"
    Assert-LiveRegionSilent @('NetworksStatus', 'NetworksCopyStatus', 'NetworksDeleteStatus') `
        "$Theme Networks page opened with its old status"
}

# A read that no result banner reports is said by the count line, once, with the text that is on screen. The check waits for
# the announcement, as a person would, before anything else is pressed, and it proves that the listener hears.
function Assert-VolumesSnapshotAnnouncedOnce([string] $Description, [int] $Since = 0) {
    $count = Wait-ForUi {
        $line = By-Id 'VolumesInventoryCount'
        if ($line -and $line.Current.Name.Trim().Length -gt 0) { $line }
    } 'the Volumes snapshot caption'
    Assert-LiveRegionAnnouncedOnce 'VolumesInventoryCount' $count.Current.Name $Description -Since $Since -Final
}

# The result banner speaks for the read that failed after the Delete, and then for the read that put it right. The status
# line would say that the list is stale a second time, and the count line would say the snapshot, so neither speaks for as
# long as the banner is open. A "refreshing" line may still be read if the read took long, so only the stale and failed
# texts are refused. The check waits out the pause that an announcement would need before it passes, so pressing the next
# button quickly cannot hide a line that was about to speak.
function Assert-VolumesResultSpeaksAlone([string] $Description, [int] $Since = 0, [int] $QuietMilliseconds = 1500) {
    Wait-LiveRegionQuiet $QuietMilliseconds
    Assert-LiveRegionNeverSaid 'VolumesInventoryStatus' `
        @((Get-ExpectedUiText (Get-ResourceValue 'VolumesReadStale')),
            (Get-ExpectedUiText (Get-ResourceValue 'VolumesReadFailed'))) $Description -Since $Since
    Assert-LiveRegionSilent @('VolumesInventoryCount') $Description -Since $Since -QuietMilliseconds 0
}

# A result is open and reports the read that the Delete ended in. A filter is no read, so the line that shows the count says
# what the filter changed, once. The check types the filter as a person does, waits for the count to change, and then
# needs the listener to have heard that exact text, so a listener that hears nothing cannot pass it. It clears the filter,
# which changes the count again: a scenario that ends with this check closes PodWin while that line waits to be read.
function Assert-FilterCountAnnouncedOnce(
    [string] $FilterId, [string] $FilterText, [string] $CountId, [string] $Description) {
    $before = (Wait-ForUi { By-Id $CountId } "$Description count before the filter").Current.Name
    $mark = Get-LiveRegionMark
    Set-UiValue $FilterId $FilterText "$Description filter"
    $changed = Wait-ForUi {
        $line = By-Id $CountId
        if ($line -and $line.Current.Name.Trim().Length -gt 0 -and $line.Current.Name -cne $before) { $line }
    } "$Description count after the filter"
    Assert-LiveRegionAnnouncedOnce $CountId $changed.Current.Name $Description -Since $mark -Final
    Set-StatusLineChanged
    Set-UiValue $FilterId '' "$Description cleared filter"
}

# When a status line last changed. The close at the end of a scenario says how long after it came: a close within the 400 ms
# that the line waits before it speaks is the worst moment for its timer and its queued callbacks. It is marked before the
# change, so that the time that it gives is never shorter than what the line had.
function Set-StatusLineChanged { $script:StatusLineChangedAt = [System.Diagnostics.Stopwatch]::StartNew() }

# Only the tab that is shown speaks. The other two tabs share the same text and stay silent.
function Assert-ImageDetailsStatusAnnounced([string] $Theme) {
    Assert-LiveRegionAnnouncedOnce 'ImageDetailsOverviewStatus' `
        (Get-ExpectedUiText (Get-ResourceValue 'ImageDetailsReady')) "$Theme image details status" -Final
    Assert-LiveRegionSilent @('ImageDetailsConfigurationStatus', 'ImageDetailsEnvironmentStatus') `
        "$Theme image details tabs that are not shown"
}
