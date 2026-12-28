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
    $null = Wait-InViewport { By-Id 'ImagesLoadOpenButton' } 'pseudo-localized Load archive button' -PreserveFocus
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

    # The row itself, with the long text: name, identifier and actions whole and in reading order, no squeezed cell and
    # no overlap, and its other fields open and close with their pseudo-localized labels.
    $script:phase = 'pseudo image row cells'
    $cellRow = Wait-ForUi {
        $row = Find-RowByText $imageList 'smoke'
        if ($row -and (Test-VisibleBounds $row $imageList.Current.BoundingRectangle)) { $row }
    } 'pseudo image row after its details closed'
    Assert-InventoryHeaderColumnsAligned 'ImageInventoryHeader' $imageList $cellRow
}

function Assert-PseudoLocaleUserGuide {
    # The guide isn't localized, so the pseudo-locale shows the English text. What to look for in it is read from the
    # section that the app ships, so a rewrite of the guide doesn't leave this check looking for words that are gone.
    $shipped = Get-UserGuideSectionSamples 'Getting started'
    $samples = [ordered]@{ Paragraph = $shipped.Start; List = $shipped.Bullet; Monospace = $shipped.Literal }
    foreach ($sample in $samples.Keys) {
        if (-not $samples[$sample]) {
            throw "The Getting started section of the shipped guide has no $sample content, so the pseudo guide can't be asked to show it."
        }
    }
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
    Assert-UserGuideTopicWhole -Last
    Save-DetailsScreenshot 'pseudo-user-guide-topics'
    Send-Chord ([uint16[]] @()) ([uint16] 0x24)
    $sections = By-Id 'UserGuideSections'
    $gettingStarted = Find-DescendantByExactName $sections 'Getting started'
    if (-not $gettingStarted) { throw 'The user guide Getting started section is missing.' }
    $gettingStarted.GetCurrentPattern(
        [System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
    $guideText = Wait-ForUi {
        $element = By-Id 'UserGuideText'
        if ($element -and
            (Remove-UserGuideLinkGlyphs (Read-ElementText $element)).StartsWith(
                $samples['Paragraph'], [StringComparison]::Ordinal)) { $element }
    } 'pseudo guide list and paragraph content'
    $document = $guideText.GetCurrentPattern(
        [System.Windows.Automation.TextPattern]::Pattern).DocumentRange
    $body = Remove-UserGuideLinkGlyphs (Read-ElementText $guideText)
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
