# The -ManagedPolicy journey. The organization turned off WSL containers on this fake PC. The policy key is a fake in memory,
# and the fake WSLc accepts the first discovery, as it did before the policy took effect, and refuses every later one with the
# code name that its CLI prints. Nothing real is read, asked or changed.
function Get-ManagedPolicyLongestRegistry {
    # Four labels of 63, 63, 63 and 61 characters: the 253 characters that the fake policy key gives its first registry.
    (('a' * 63), ('b' * 63), ('c' * 63), ('d' * 61)) -join '.'
}

function Get-ManagedPolicyRowName([string] $LabelKey, [string] $StateKey, [string] $DetailText) {
    $label = Get-ResourceValue $LabelKey
    $state = Get-ResourceValue $StateKey
    (Get-ResourceValue 'ManagedPolicyRowNameDetail') -f $label, $state, $DetailText
}

function Assert-ManagedPolicySection {
    $heading = Get-ResourceValue 'ManagedPolicyHeading'
    $longest = Get-ManagedPolicyLongestRegistry
    $null = Wait-InViewport { By-Id 'EnvironmentManagedRefresh' } 'Refresh in Managed by your organization'
    $null = Wait-InViewport { Visible-Name $heading } 'the heading Managed by your organization'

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

    # Two hundred registries scroll inside the page, and the longest name wraps instead of running off the list.
    $list = Wait-InViewport { By-Id 'EnvironmentManagedRegistryList' } 'the list of allowed registries'
    $scrollable = $null
    if (-not $list.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $scrollable) -or
        -not $scrollable.Current.VerticallyScrollable) {
        throw 'The list of 200 allowed registries does not scroll inside the page.'
    }
    $first = Wait-ForUi { By-Name $longest } 'the longest registry name, whole, at the top of the list'
    $short = Wait-ForUi { By-Name 'registry-002.contoso.invalid' } 'the second registry of the list'
    $listBounds = $list.Current.BoundingRectangle
    $firstBounds = $first.Current.BoundingRectangle
    if ($firstBounds.Right -gt $listBounds.Right + 1) {
        throw 'The longest registry name runs past the right edge of the list.'
    }
    if ($firstBounds.Height -lt $short.Current.BoundingRectangle.Height * 1.5) {
        throw 'The longest registry name did not wrap.'
    }

    # Copy list and Refresh say what they did, and neither one asks WSLc anything.
    Invoke-Button 'EnvironmentManagedCopyList'
    $copied = Get-ResourceValue 'ManagedPolicyCopied'
    $null = Wait-InViewport { Visible-Name $copied } 'the status line after Copy list'
    Invoke-Button 'EnvironmentManagedRefresh'
    $readPrefix = (Get-ResourceValue 'ManagedPolicyRead') -replace '\{0\}.*$', ''
    $null = Wait-ForUi {
        $status = By-Id 'EnvironmentManagedStatus'
        if ($status -and $status.Current.Name.StartsWith($readPrefix, [StringComparison]::Ordinal)) { $status }
    } 'the status line after Refresh'
    Assert-Calls 0 $startupTrace
    Write-Host 'PASS: Managed by your organization shows Blocked, Couldn''t read and Allowed on their own rows, scrolls 200 registries, wraps the 253-character name, and Copy list and Refresh dispatch nothing.'
}

# The setup card says first that containers are turned off, and offers no action that could not work, only Check again.
function Assert-ManagedSetupBlocked([string] $Description) {
    $blocked = Get-ResourceValue 'ManagedSetupContainersBlocked'
    $null = Wait-InViewport {
        $element = By-Id 'FirstRunPrerequisiteStatus'
        if ($element -and $element.Current.Name -ceq $blocked) { $element }
    } "${Description}: the first step of the setup card says that containers are turned off"
    Assert-ButtonAbsentOrDisabled 'FirstRunSessionAction' "${Description}: the setup card offers Create session although WSLc refused containers."
    Assert-ButtonAbsentOrDisabled 'FirstRunStorageAction' "${Description}: the setup card offers a storage action although WSLc refused containers."
    $action = Get-FirstRunAccentAction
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
    if (Visible-Name $blocked) { throw 'The setup card said that containers are turned off before WSLc refused anything.' }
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
    if (Visible-Name $blocked) { throw 'Reading the policy again turned the acceptance of WSLc into a refusal.' }
    Assert-Calls 0 $startupTrace

    # Discovery asks WSLc again, and now WSLc refuses. The notice says so plainly, and the card says it first.
    Select-Navigation 'NavigateEnvironment' 'Environment before the discovery that WSLc refuses'
    Invoke-Button 'EnvironmentDiscoverButton'
    $refusedTrace = "$startupTrace,gate:Discover"
    Assert-Calls 0 $refusedTrace
    foreach ($key in 'DiscoveryNoticeContainersBlockedTitle', 'WslcFailureContainersBlocked') {
        $notice = Get-ResourceValue $key
        $null = Wait-InViewport { Visible-Name $notice } "the notice says: $notice"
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
