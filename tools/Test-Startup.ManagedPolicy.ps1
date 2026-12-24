# The -ManagedPolicy journey. The organization turned off WSL containers on this fake PC. The policy key is a fake in memory,
# and the fake WSLc accepts the first discovery, as it did before the policy took effect, and refuses every later call with the
# code name that its CLI prints. Nothing real is read, asked or changed.
#
# It reads the page the way UI Automation sees it at 200% text in 900 x 640: an element that is off screen has no rectangle,
# so the harness reads down the page until some of it shows, and it waits for what it needs instead of looking once. A
# text that is longer than the viewport (the long registry name, the message of the card) is read by name and never
# required to lie wholly inside the viewport.
function Get-ManagedPolicyLongestRegistry {
    # Four labels of 63, 63, 63 and 61 characters: the 253 characters that the fake policy key gives its first registry.
    (('a' * 63), ('b' * 63), ('c' * 63), ('d' * 61)) -join '.'
}

function Get-ManagedPolicyRowName([string] $LabelKey, [string] $StateKey, [string] $DetailText) {
    $label = Get-ResourceValue $LabelKey
    $state = Get-ResourceValue $StateKey
    (Get-ResourceValue 'ManagedPolicyRowNameDetail') -f $label, $state, $DetailText
}

# UI Automation has no rectangle for an element that is off screen, so there is no direction to scroll to until some of it
# shows. This reads down the page from where it is, a screen at a time, until some of the element is on screen, and then
# puts it in view. -FromTop starts at the top of the page, for an element above the reading position. -SomeOfIt stops
# when some of the element shows, for an element that can be taller than the viewport.
function Show-ManagedPolicyElement([scriptblock] $Find, [string] $Description, [switch] $FromTop, [switch] $SomeOfIt) {
    $anchor = Wait-ForUi { By-Id 'EnvironmentManagedRefresh' } 'Refresh, which anchors the page of Environment'
    $page = Get-ScrollViewport $anchor
    $scroll = $null
    if ($page -and $page.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scroll) -and
        $scroll.Current.VerticallyScrollable) {
        if ($FromTop) { $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0) }
        $deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
        while ([DateTime]::UtcNow -lt $deadline) {
            Assert-Running
            Start-Sleep -Milliseconds 100
            $element = & $Find
            if ($element -and -not $element.Current.IsOffscreen) { break }
            if ($scroll.Current.VerticalScrollPercent -ge 99) { break }
            $scroll.ScrollVertical([System.Windows.Automation.ScrollAmount]::LargeIncrement)
        }
    }
    if ($SomeOfIt) {
        return Wait-ForUi {
            $element = & $Find
            if ($element -and -not $element.Current.IsOffscreen -and $element.Current.BoundingRectangle.Height -gt 0) { $element }
        } $Description
    }
    Wait-InViewport $Find $Description
}

# The Text element of a registry in the list, which is what a person reads. The list item around a name is a ListViewItem with a
# minimum height of its own, so at 100% text the item of a name of three lines is only about 1.4 times as tall as the item of a name
# of one line (the hosted run of 100% text failed there, with the whole name on screen), and the heights of the items say nothing
# about wrapping. The text has no minimum: its height is its lines.
function Find-ManagedPolicyRegistryText([string] $Name) {
    $condition = [System.Windows.Automation.AndCondition]::new(
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text),
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::NameProperty, $Name))
    try { $window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $condition) }
    catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
}

# The text of a name once the page has stopped moving: its rectangle is the same on three reads in a row, so it is the rectangle that
# a person sees, and not one that the scrolling still changes.
function Wait-ManagedPolicyRegistryTextAtRest([string] $Name, [string] $Description) {
    $seen = @{ Bounds = $null; Reads = 0 }
    Wait-ForUi {
        $text = Find-ManagedPolicyRegistryText $Name
        if ($text -and -not $text.Current.IsOffscreen) {
            $bounds = $text.Current.BoundingRectangle
            $seen.Reads = if ($null -ne $seen.Bounds -and $bounds.Equals($seen.Bounds)) { $seen.Reads + 1 } else { 1 }
            $seen.Bounds = $bounds
            if ($seen.Reads -ge 3) { $text }
        }
        else { $seen.Bounds = $null; $seen.Reads = 0 }
    } $Description
}

# The one element with this id says exactly this name. The name is what a screen reader reads, so it is not a question of
# where the element is.
function Wait-ManagedPolicyName([string] $Id, [string] $Name, [string] $Description) {
    Wait-ForUi {
        $element = By-Id $Id
        if ($element -and $element.Current.Name -ceq $Name) { $element }
    } $Description
}

# The button is not on the card or is not enabled. A card that applies a change takes a moment, so this waits for it.
function Wait-ManagedPolicyButtonAbsentOrDisabled([string] $Id, [string] $Description) {
    $null = Wait-ForUi {
        $button = By-Id $Id
        if (-not $button -or -not $button.Current.IsEnabled) { $true }
    } $Description
}

function Assert-ManagedPolicySection {
    $heading = Get-ResourceValue 'ManagedPolicyHeading'
    $longest = Get-ManagedPolicyLongestRegistry
    # The section is the last on the page, below the tiles and the capabilities, so it starts off screen: read down from the top
    # until the heading shows, and then bring Refresh wholly into view.
    $null = Show-ManagedPolicyElement { By-Name $heading } 'the heading Managed by your organization' -FromTop -SomeOfIt
    $null = Wait-InViewport { By-Id 'EnvironmentManagedRefresh' } 'Refresh in Managed by your organization'

    # Three rows, three states that are never merged: Blocked, Couldn't read (a value that is text) and Allowed (a list).
    $unreadable = (Get-ResourceValue 'ManagedPolicyCouldNotRead') + ' ' + (Get-ResourceValue 'ManagedPolicyReasonWrongType')
    $listed = (Get-ResourceValue 'ManagedPolicyRegistriesAllowedMany') -f 200
    $rows = @(
        @('EnvironmentManagedContainers', (Get-ManagedPolicyRowName 'ManagedPolicyContainersLabel' 'ManagedPolicyStateBlocked' (Get-ResourceValue 'ManagedPolicyContainersBlocked'))),
        @('EnvironmentManagedPrivileged', (Get-ManagedPolicyRowName 'ManagedPolicyPrivilegedLabel' 'ManagedPolicyStateCouldNotRead' $unreadable)),
        @('EnvironmentManagedRegistries', (Get-ManagedPolicyRowName 'ManagedPolicyRegistriesLabel' 'ManagedPolicyStateAllowed' $listed))
    )
    foreach ($expected in $rows) {
        $row = Wait-InViewport { By-Id $expected[0] } "$($expected[0]) row"
        if ($row.Current.Name -cne $expected[1]) {
            throw "$($expected[0]) exposed '$($row.Current.Name)' instead of '$($expected[1])'."
        }
    }

    # The list of 200 registries has no scroll bar of its own: it continues down the page, which scrolls to its last name.
    # The longest name wraps instead of running off the list, and it can be taller than the viewport at 200% text.
    $list = Wait-ForUi { By-Id 'EnvironmentManagedRegistryList' } 'the list of allowed registries'
    $own = $null
    if ($list.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $own) -and
        $own.Current.VerticallyScrollable) {
        throw 'The list of allowed registries scrolls inside itself instead of continuing down the page.'
    }
    # The wrap is read from the text of the name and never from its list item, which has a minimum height (see Find-ManagedPolicyRegistryText).
    $null = Show-ManagedPolicyElement { Find-ManagedPolicyRegistryText $longest } 'the text of the longest registry name, at the top of the list' -FromTop -SomeOfIt
    # The item around the name takes the focus, so the page scrolls to show all of the name when it fits, and as much as the viewport
    # holds when it does not. Then the text is measured where it rests.
    $item = Wait-ForUi { By-Name $longest } 'the list item of the longest registry name'
    if ($item.Current.IsKeyboardFocusable) { Show-Element $item }
    $first = Wait-ManagedPolicyRegistryTextAtRest $longest 'the text of the longest registry name, at rest'
    $firstBounds = $first.Current.BoundingRectangle
    $listBounds = (Wait-ForUi { By-Id 'EnvironmentManagedRegistryList' } 'the list of allowed registries').Current.BoundingRectangle
    if ($firstBounds.Right -gt $listBounds.Right + 1) {
        throw 'The longest registry name runs past the right edge of the list.'
    }
    $short = Show-ManagedPolicyElement { Find-ManagedPolicyRegistryText 'registry-002.contoso.invalid' } 'the text of the second registry of the list' -SomeOfIt
    $shortHeight = $short.Current.BoundingRectangle.Height
    if ($firstBounds.Height -lt $shortHeight * 1.5) {
        throw "The longest registry name did not wrap: its text is $($firstBounds.Height) DIP tall and the text of a short name $shortHeight DIP."
    }
    Write-Host ('MEASURED: the text of the longest registry name is {0:F0} DIP tall and ends at {1:F0}, the text of a short name is {2:F0} DIP tall, and the list ends at {3:F0}.' -f
        $firstBounds.Height, $firstBounds.Right, $shortHeight, $listBounds.Right)
    $lastName = 'registry-{0:D3}.contoso.invalid' -f 200
    $null = Show-ManagedPolicyElement { By-Name $lastName } 'the last registry of the list, reached by scrolling the page'

    # Copy list and Refresh say what they did, and neither one asks WSLc anything.
    Invoke-Button 'EnvironmentManagedCopyList'
    $null = Wait-ManagedPolicyName 'EnvironmentManagedStatus' (Get-ResourceValue 'ManagedPolicyCopied') 'the status line after Copy list'
    Invoke-Button 'EnvironmentManagedRefresh'
    $readPrefix = (Get-ResourceValue 'ManagedPolicyRead') -replace '\{0\}.*$', ''
    $null = Wait-ForUi {
        $status = By-Id 'EnvironmentManagedStatus'
        if ($status -and $status.Current.Name.StartsWith($readPrefix, [StringComparison]::Ordinal)) { $status }
    } 'the status line after Refresh'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Managed by your organization shows Blocked, Couldn''t read and Allowed on their own rows, continues 200 registries down the page, wraps the 253-character name, and Copy list and Refresh dispatch nothing.'
}

# The setup card says first that containers are turned off, and offers no action that could not work, only Check again.
# The message is longer than the card at 200% text, so it is read by name and never required to lie in the viewport.
function Assert-ManagedSetupBlocked([string] $Description) {
    $null = Wait-ManagedPolicyName 'FirstRunPrerequisiteStatus' (Get-ResourceValue 'ManagedSetupContainersBlocked') `
        "${Description}: the first step of the setup card says that containers are turned off"
    Wait-ManagedPolicyButtonAbsentOrDisabled 'FirstRunSessionAction' "${Description}: the setup card offers Create session although WSLc refused containers."
    Wait-ManagedPolicyButtonAbsentOrDisabled 'FirstRunStorageAction' "${Description}: the setup card offers a storage action although WSLc refused containers."
    $action = Wait-ForUi {
        $enabled = @(@('FirstRunCheckAgain', 'FirstRunStorageAction', 'FirstRunSessionAction') |
            ForEach-Object { By-Id $_ } | Where-Object { $_ -and $_.Current.IsEnabled })
        if ($enabled.Count -eq 1) { $enabled[0] }
    } "${Description}: the setup card has exactly one action"
    if ($action.Current.AutomationId -cne 'FirstRunCheckAgain' -or
        $action.Current.Name -cne (Get-ResourceValue 'FirstRunActionCheckAgain')) {
        throw "${Description}: the one action of the setup card is '$($action.Current.Name)' ($($action.Current.AutomationId)), not Check again."
    }
}

function Assert-ManagedPolicyJourney {
    if ($Language) { throw '-ManagedPolicy compares the English text of the pages; run it without -Language.' }
    $blocked = Get-ResourceValue 'ManagedSetupContainersBlocked'

    # The policy says Blocked, and WSLc accepts the first discovery. WSLc wins, so setup offers Create session.
    $null = Wait-ForUi { By-Id 'FirstRunSetupCard' } 'the setup card at startup'
    $create = Wait-InViewport {
        $element = By-Id 'FirstRunSessionAction'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Create session, because WSLc accepted although the policy says Blocked'
    if ($create.Current.Name -cne (Get-ResourceValue 'FirstRunActionCreate')) {
        throw "The setup card offered '$($create.Current.Name)' instead of Create session."
    }
    if (By-Name $blocked) { throw 'The setup card said that containers are turned off before WSLc refused anything.' }
    Assert-Calls 0 $startupTrace

    # Opening Environment, Copy list and Refresh read only the policy. They change nothing that WSLc said.
    Select-Navigation 'NavigateEnvironment' 'Environment with a managed policy'
    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'the Environment page'
    Assert-ManagedPolicySection
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateEnvironment' "Environment in the $theme theme"
        $null = Wait-ForUi {
            $page = By-Id 'PageTitle'
            $page -and $page.Current.ItemStatus.Contains(";Theme=$theme;")
        } "$theme theme rendering on Environment"
        $null = Wait-InViewport { By-Id 'EnvironmentManagedRefresh' } "Refresh in the $theme theme"
        Save-DetailsScreenshot "environment-managed-policy-$theme"
    }
    Set-DialogAppearance 'Light'
    Select-Navigation 'NavigateContainers' 'Containers after the policy was read again'
    $null = Wait-InViewport {
        $element = By-Id 'FirstRunSessionAction'
        if ($element -and $element.Current.IsEnabled) { $element }
    } 'Create session after the policy was read again, because WSLc has not said anything new'
    if (By-Name $blocked) { throw 'Reading the policy again turned the acceptance of WSLc into a refusal.' }
    Assert-Calls 0 $startupTrace

    # Discovery reads the policy too, so the line that says when Refresh read it goes: it would name a read that is no
    # longer the last one. Then discovery asks WSLc again, and now WSLc refuses.
    Select-Navigation 'NavigateEnvironment' 'Environment before the discovery that WSLc refuses'
    Invoke-Button 'EnvironmentManagedRefresh'
    $readPrefix = (Get-ResourceValue 'ManagedPolicyRead') -replace '\{0\}.*$', ''
    $null = Wait-ForUi {
        $status = By-Id 'EnvironmentManagedStatus'
        if ($status -and $status.Current.Name.StartsWith($readPrefix, [StringComparison]::Ordinal)) { $status }
    } 'the line that says when Refresh read the policy'
    Invoke-Button 'EnvironmentDiscoverButton'
    $refusedTrace = "$startupTrace,gate:Discover"
    $null = Wait-ForUi { if (-not (By-Id 'EnvironmentManagedStatus')) { $true } } 'the line that said when the policy was read goes when discovery reads it again'
    Assert-Calls 0 $refusedTrace
    # The notice says so plainly, and the card says it first.
    foreach ($key in 'DiscoveryNoticeContainersBlockedTitle', 'WslcFailureContainersBlocked') {
        $notice = Get-ResourceValue $key
        $null = Wait-InViewport { By-Name $notice } "the notice says: $notice"
    }
    Select-Navigation 'NavigateContainers' 'Containers after WSLc refused containers'
    Assert-ManagedSetupBlocked 'After the discovery that WSLc refused'
    foreach ($theme in 'Light', 'Dark') {
        Set-DialogAppearance $theme
        Select-Navigation 'NavigateContainers' "Containers in the $theme theme"
        Assert-ManagedSetupBlocked "In the $theme theme"
        Save-DetailsScreenshot "setup-containers-blocked-$theme"
    }
    Set-DialogAppearance 'Light'
    Select-Navigation 'NavigateContainers' 'Containers before Check again'

    # Check again asks WSLc again. It refuses again, so nothing changes, and nothing that could not work appears.
    Invoke-Button 'FirstRunCheckAgain'
    Assert-Calls 0 "$refusedTrace,gate:Discover"
    Assert-ManagedSetupBlocked 'After Check again'
    Write-Host "PASS: WSLc's answer wins on both sides: the card offered Create session while WSLc accepted, said first that containers are turned off once WSLc refused, and offered only Check again; $refusedTrace,gate:Discover"
}

# A policy that is not set is neither Allowed nor Blocked. The -ImagePicker fixture sets only a list of registries (three), so on
# Environment the two switches say Not configured and the list says Allowed. It runs at the end of that journey, where the
# fake runtime stays untouched: reading the policy asks WSLc nothing.
function Assert-ManagedPolicyNotConfigured {
    Select-Navigation 'NavigateEnvironment' 'Environment with only a list of registries set'
    $null = Wait-ForUi { By-Id 'EnvironmentPageReady' } 'the Environment page with only a list of registries set'
    $null = Wait-InViewport { By-Id 'EnvironmentManagedRefresh' } 'Refresh in Managed by your organization'
    $listed = (Get-ResourceValue 'ManagedPolicyRegistriesAllowedMany') -f 3
    $rows = @(
        @('EnvironmentManagedContainers', (Get-ManagedPolicyRowName 'ManagedPolicyContainersLabel' 'ManagedPolicyStateNotConfigured' (Get-ResourceValue 'ManagedPolicyContainersNotConfigured'))),
        @('EnvironmentManagedPrivileged', (Get-ManagedPolicyRowName 'ManagedPolicyPrivilegedLabel' 'ManagedPolicyStateNotConfigured' (Get-ResourceValue 'ManagedPolicyPrivilegedNote'))),
        @('EnvironmentManagedRegistries', (Get-ManagedPolicyRowName 'ManagedPolicyRegistriesLabel' 'ManagedPolicyStateAllowed' $listed))
    )
    foreach ($expected in $rows) {
        $row = Wait-InViewport { By-Id $expected[0] } "$($expected[0]) row"
        if ($row.Current.Name -cne $expected[1]) {
            throw "$($expected[0]) exposed '$($row.Current.Name)' instead of '$($expected[1])'."
        }
    }
    Write-Host 'PASS: Managed by your organization says Not configured for the two switches that are not set and Allowed for the list that is.'
}
