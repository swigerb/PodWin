# "Pull & run": from a starter in the Pull image dialog to a running app, in two steps that each need their own confirmation.
# The fixture (--native-smoke-pull-and-run) pulls nine starters that each end in their own way. The exact fake trace is the oracle:
# owned:image-pull, owned:image-pull-fail and owned:image-pull-unknown count the pulls, and owned:run-create and owned:run-start count what a Run dispatched.
# Nothing is created before the second confirmation, so every journey that ends before it must leave the creates as they were.

# The shipped catalog, read once. The harness reads it from the package, so it sees exactly what the dialog lists.
function Get-PullAndRunCatalogItems {
    $cached = Get-Variable -Name PullAndRunItems -Scope Script -ErrorAction SilentlyContinue
    if ($cached -and $cached.Value) { return $cached.Value }
    $catalogPath = Join-Path $PSScriptRoot '..\src\PodWin.App\Assets\Catalog\safe-starters.json'
    $script:PullAndRunItems = @((Get-Content -LiteralPath $catalogPath -Raw -Encoding UTF8 | ConvertFrom-Json).items)
    $script:PullAndRunItems
}

function Get-PullAndRunStarter([string] $PullReference) {
    $found = @(Get-PullAndRunCatalogItems | Where-Object { $_.pullReference -ceq $PullReference })
    if ($found.Count -ne 1) {
        throw "The shipped catalog has $($found.Count) starters for $PullReference, and the Pull and run journey needs exactly one."
    }
    $found[0]
}

# A starter that no fixture pulls, and that never keeps running: Pull & run is not offered for it.
function Get-PullAndRunStarterWithoutRun {
    $found = @(Get-PullAndRunCatalogItems | Where-Object { $_.launchKind -cne 'service' })
    if ($found.Count -eq 0) { throw 'The shipped catalog has no starter that stops by itself.' }
    $found[0]
}

# The entries of the smoke trace. The page title reports them, so no dialog may be open when this runs.
function Get-PullAndRunTrace {
    $status = Wait-ForUi {
        try {
            $title = By-Id 'PageTitle'
            if ($title) { $title.Current.ItemStatus }
        }
        catch {
            if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        }
    } 'the smoke trace'
    if ($status -notmatch ';Trace=(?<trace>[^;]*);') { throw "The smoke trace was missing from: $status" }
    @($Matches['trace'] -split ',')
}

function Get-PullAndRunCounts {
    $trace = @(Get-PullAndRunTrace)
    [pscustomobject]@{
        Pulls = @($trace | Where-Object { $_ -ceq 'owned:image-pull' }).Count
        PullFailures = @($trace | Where-Object { $_ -ceq 'owned:image-pull-fail' }).Count
        PullUnknowns = @($trace | Where-Object { $_ -ceq 'owned:image-pull-unknown' }).Count
        Creates = @($trace | Where-Object { $_ -ceq 'owned:run-create' }).Count
        Starts = @($trace | Where-Object { $_ -ceq 'owned:run-start' }).Count
    }
}

# A container that was created was also asked to start, so the starts follow the creates.
function Assert-PullAndRunCounts([int] $Pulls, [int] $PullFailures, [int] $Creates, [string] $Step, [int] $PullUnknowns = 0) {
    Start-Sleep -Milliseconds 500
    $now = Get-PullAndRunCounts
    if ($now.Pulls -ne $Pulls -or $now.PullFailures -ne $PullFailures -or $now.PullUnknowns -ne $PullUnknowns -or
        $now.Creates -ne $Creates -or $now.Starts -ne $Creates) {
        throw ("$Step changed state: pulls=$($now.Pulls) (expected $Pulls), failed pulls=$($now.PullFailures) (expected $PullFailures), " +
            "pulls without an answer=$($now.PullUnknowns) (expected $PullUnknowns), " +
            "creates=$($now.Creates) and starts=$($now.Starts) (expected $Creates of each).")
    }
}

function Get-PullAndRunStepTitle([int] $Step, [string] $Title) {
    (Get-ResourceValue 'StarterLaunchStepTitle') -f $Step, 2, $Title
}

# The line above the buttons is a Border, and a Border has no UI Automation element of its own, so By-Id finds nothing for
# ImagePickerReview at any text size. The line is what its texts cover, read as the picker journey reads it. The parts of the dialog
# that the layout check compares are read together, and each part that was not found, or is off screen, is named, so a wait that does
# not end says what it was waiting for.
function Measure-PullAndRunLayout {
    $rects = [ordered]@{}
    $missing = [System.Collections.Generic.List[string]]::new()
    $offscreen = [System.Collections.Generic.List[string]]::new()
    try {
        $parts = Get-DialogParts
        if ($parts) { $rects['Card'] = $parts.Host.Current.BoundingRectangle } else { $missing.Add('the card of the dialog') }
        $line = Get-ImagePickerLineBounds
        if ($line.IsEmpty) { $missing.Add('the line above the buttons (a text of it on screen)') } else { $rects['Line'] = $line }
        foreach ($buttonId in 'ImagePullAndRun', 'ImagePullStart', 'CloseButton') {
            $button = By-Id $buttonId
            if (-not $button) { $missing.Add("the $buttonId button"); continue }
            $rects[$buttonId] = $button.Current.BoundingRectangle
            if ($button.Current.IsOffscreen) { $offscreen.Add($buttonId) }
        }
    }
    catch {
        if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
        $missing.Add('an element of the dialog that went away while it was read')
    }
    [pscustomobject]@{ Rects = $rects; Missing = @($missing); Offscreen = @($offscreen) }
}

# What is wrong with a measure, as sentences, or nothing when the line above the buttons and the three buttons are whole, inside the
# window, and apart. A part that was not read is the only thing said while it is missing: nothing else can be judged without it.
function Get-PullAndRunLayoutProblems($Measure, [System.Windows.Rect] $WindowRect) {
    if (@($Measure.Missing).Count -gt 0) { return @($Measure.Missing | ForEach-Object { "$_ was not found" }) }
    $problems = [System.Collections.Generic.List[string]]::new()
    $rects = $Measure.Rects
    if (-not (Test-RectInside $rects['Line'] $rects['Card'])) {
        $problems.Add("the line above the buttons $($rects['Line']) is not inside the card $($rects['Card'])")
    }
    $buttonIds = @('ImagePullAndRun', 'ImagePullStart', 'CloseButton')
    foreach ($buttonId in $buttonIds) {
        if (@($Measure.Offscreen) -contains $buttonId) { $problems.Add("$buttonId is off screen") }
        elseif (-not (Test-RectInside $rects[$buttonId] $WindowRect)) {
            $problems.Add("$buttonId $($rects[$buttonId]) is not inside the window $WindowRect")
        }
    }
    for ($first = 0; $first -lt $buttonIds.Count; $first++) {
        if ($rects['Line'].IntersectsWith($rects[$buttonIds[$first]])) {
            $problems.Add("the line above the buttons overlaps $($buttonIds[$first])")
        }
        for ($second = $first + 1; $second -lt $buttonIds.Count; $second++) {
            if ($rects[$buttonIds[$first]].IntersectsWith($rects[$buttonIds[$second]])) {
                $problems.Add("$($buttonIds[$first]) and $($buttonIds[$second]) overlap")
            }
        }
    }
    @($problems)
}

# What moved between two reads of the dialog, as sentences, or nothing when every part is where it was: the layout stood still between them.
# Only reads that are whole are compared, so every part is in both.
function Get-PullAndRunLayoutMoves($Before, $After) {
    $moves = @(foreach ($part in @($After.Rects.Keys)) {
        if (-not $Before.Rects.Contains($part)) { "$part was not in the read before" }
        elseif (-not $Before.Rects[$part].Equals($After.Rects[$part])) {
            "$part moved from $($Before.Rects[$part]) to $($After.Rects[$part])"
        }
    })
    @($moves)
}

# The three buttons of the Pull image dialog and the line above them are whole, inside the window, and do not overlap. The buttons
# wrap their text and the body of the dialog is fitted after the row of buttons has its height, so a layout that is right before it has
# settled can pass. A read is returned only when its rectangles equal those of the read before it, which has to be whole too: a read
# with a problem forgets the one before it. A wait that never ends names what is wrong, or what kept moving.
function Assert-PullAndRunLayout([string] $Label) {
    $seen = @{ Reason = @('nothing was read'); Clean = $null }
    try {
        $measure = Wait-ForUi {
            $read = Measure-PullAndRunLayout
            $problems = @(Get-PullAndRunLayoutProblems $read $window.Current.BoundingRectangle)
            $previous = $seen.Clean
            $seen.Clean = $null
            if ($problems.Count -gt 0) { $seen.Reason = $problems; return }
            $seen.Clean = $read
            if (-not $previous) { $seen.Reason = @('the dialog was whole in one read, and has to be whole and unchanged in the next'); return }
            $moves = @(Get-PullAndRunLayoutMoves $previous $read)
            if ($moves.Count -gt 0) { $seen.Reason = $moves; return }
            $read
        } "the $Label dialog with its line above the buttons and its three buttons whole, inside the window, apart and standing still"
    }
    catch {
        if ($_.Exception.Message -notmatch 'timed out') { throw }
        $reason = $seen.Reason -join '; '
        [Console]::Error.WriteLine("PullAndRunLayoutFailed; Label=$Label; $reason")
        throw "The $Label dialog never had its line above the buttons and its three buttons whole, inside the window, apart and standing still: $reason."
    }
    $rects = $measure.Rects
    Write-Host "MEASURED: $Label card=$($rects['Card']); line=$($rects['Line']); run=$($rects['ImagePullAndRun']); only=$($rects['ImagePullStart']); cancel=$($rects['CloseButton'])."
    Write-Host "PASS: the $Label line above the buttons and the three buttons are whole, inside the window, do not overlap, and stood still between two reads."
}

# Opens the Pull image dialog on Safe starters and chooses a starter with the keyboard, as a person without a mouse does.
function Open-PullAndRunChoice($Starter) {
    Open-ImagePickerDialog
    Set-ImagePickerFilter $Starter.pullReference
    $null = Wait-ForUi { By-Id "ImagePickerRow_$($Starter.id)" } "the $($Starter.displayName) row"
    Choose-ImagePickerRow $Starter.id
    Wait-ImagePickerChosen $Starter.pullReference
}

# While a starter that keeps running is chosen, the first button is Pull & run and the second is Pull only. Each says what it does.
function Wait-PullAndRunButtons {
    $runText = Get-ResourceValue 'StarterLaunchPullAndRunText'
    $onlyText = Get-ResourceValue 'StarterLaunchPullOnlyText'
    $null = Wait-ForUi {
        $runButton = By-Id 'ImagePullAndRun'
        $onlyButton = By-Id 'ImagePullStart'
        if ($runButton -and $onlyButton -and $runButton.Current.IsEnabled -and $onlyButton.Current.IsEnabled -and
            $runButton.Current.Name -ceq $runText -and $onlyButton.Current.Name -ceq $onlyText) { $true }
    } "Pull & run and Pull only on, named '$runText' and '$onlyText'"
    $runHelp = Get-ResourceValue 'StarterLaunchPullAndRunHelp'
    $onlyHelp = Get-ResourceValue 'StarterLaunchPullOnlyHelp'
    $null = Wait-ForUi { $button = By-Id 'ImagePullAndRun'; $button -and $button.Current.HelpText -ceq $runHelp } `
        'Pull & run to announce that a second review follows the pull'
    $null = Wait-ForUi { $button = By-Id 'ImagePullStart'; $button -and $button.Current.HelpText -ceq $onlyHelp } `
        'Pull only to announce that it starts no container'
}

# Anything else has Review pull only, and no second button.
function Wait-PullAndRunReviewOnly([string] $Description) {
    $reviewText = Get-ResourceValue 'ImagePullDialog.PrimaryButtonText'
    $null = Wait-ForUi {
        $review = By-Id 'ImagePullStart'
        if ($review -and $review.Current.IsEnabled -and $review.Current.Name -ceq $reviewText) { $true }
    } "Review pull on, named '$reviewText', for $Description"
    if (By-Id 'ImagePullAndRun') { throw "Pull & run was offered for $Description." }
}

# The review of step 1. It names the exact reference and the environment, has Cancel as its default, and says which step it is.
# With -CheckFit it also requires that the text that the person confirms can be read to its end: it is whole, or the scroll area that
# holds it takes it to the end, and both buttons of the dialog are inside the window.
function Confirm-PullAndRunStepOne($Starter, [switch] $Decline, [switch] $CheckFit) {
    $stepTitle = Get-PullAndRunStepTitle 1 (Get-ResourceValue 'ImagePullConfirmationTitle')
    $stepMessage = (Get-ResourceValue 'StarterLaunchPullMessage') -f $Starter.pullReference, 'PodWin'
    $null = Restore-PodWinForegroundForUiCheck 'open the step 1 review of Pull & run'
    Invoke-Button 'ImagePullAndRun'
    $null = Wait-ForUi { Visible-Name $stepTitle } 'the step 1 review of the pull'
    $null = Wait-ForUi { By-Name $stepMessage } 'the step 1 review naming the exact reference and the environment'
    Assert-ConsentFocusedId 'CloseButton' 'the keyboard focus on Cancel in the step 1 review'
    if ($CheckFit) { Assert-PullAndRunStepOneReadable 'step 1 review' $stepMessage }
    if ($Decline) {
        Invoke-Button 'CloseButton'
        $null = Wait-ForUi { -not (Visible-Name $stepTitle) } 'the step 1 review to close'
    }
    else {
        Save-DetailsScreenshot 'pull-and-run-step-1'
        Invoke-Button 'PrimaryButton'
    }
}

# The text of the review of step 1 is the content of a scroll area, because at 200 percent text in a small window it is taller than
# the dialog. The end of the message must be reachable: after the scroll area is taken to its end, the message ends inside it.
function Assert-PullAndRunStepOneReadable([string] $Label, [string] $Message) {
    $scroll = Wait-ForUi { By-Id 'ReviewTextScroll' } "the scroll area of the $Label text"
    $windowRect = $window.Current.BoundingRectangle
    foreach ($buttonId in @('PrimaryButton', 'CloseButton')) {
        $button = Wait-ForUi { By-Id $buttonId } "the $Label $buttonId button"
        Assert-VisibleBounds $button $windowRect "the $Label $buttonId button"
    }
    $pattern = $null
    $scrollable = $scroll.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref] $pattern) -and
        $pattern.Current.VerticallyScrollable
    if ($scrollable) { $pattern.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 100) }
    $null = Wait-ForUi {
        $area = By-Id 'ReviewTextScroll'
        $text = By-Name $Message
        if ($area -and $text -and
            $text.Current.BoundingRectangle.Bottom -le $area.Current.BoundingRectangle.Bottom + 3) { $true }
    } "the end of the $Label text inside its scroll area"
    Save-DetailsScreenshot 'pull-and-run-step-1-readable'
    Write-Host "PASS: the $Label text can be read to its end; its scroll area scrolls=$scrollable."
}

# The form of step 2 opens once the pull is done and the list was read. It has the step in its title and the name of the starter.
function Wait-PullAndRunForm([string] $ContainerName) {
    $null = Wait-ForUi { By-Id 'ContainerRunDialog' } 'the Run form of step 2'
    $formTitle = Get-PullAndRunStepTitle 2 (Get-ResourceValue 'StarterLaunchRunFormTitle')
    $null = Wait-ForUi { Visible-Name $formTitle } 'the title of the Run form saying step 2 of 2'
    $null = Wait-ForUi { (Get-ContainerRunField 'ContainerRunName') -ceq $ContainerName } "the name $ContainerName that the form suggests"
}

# The form must not close by itself, and Review must be on, before the person goes on.
function Wait-PullAndRunReviewOn {
    $null = Wait-ForUi { $review = By-Id 'ContainerRunReview'; if ($review -and $review.Current.IsEnabled) { $review } } 'Review on in the Run form'
}

function Close-PullAndRunForm {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunDialog') } 'the Run form to close'
}

# The review of step 2: the exact name and port, the explanation that the image is the one that step 1 pulled, and Cancel as the default.
function Open-PullAndRunRunReview([string] $ContainerName, [int] $HostPort, [int] $ContainerPort) {
    $reviewTitle = Get-PullAndRunStepTitle 2 ((Get-ResourceValue 'ContainerRunConsentTitle') -f $ContainerName)
    Wait-PullAndRunReviewOn
    Invoke-Button 'ContainerRunReview'
    $null = Wait-ForUi { By-Id 'ContainerRunReviewDialog' } 'the step 2 review of the run'
    $null = Wait-ForUi { Visible-Name $reviewTitle } 'the title of the review saying step 2 of 2'
    $explanation = (Get-ResourceValue 'ContainerRunConsentExplanation') + "`r`n`r`n" + (Get-ResourceValue 'StarterLaunchReviewImage')
    Assert-ContainerRunReviewTexts @($ContainerName, ((Get-ResourceValue 'ContainerRunPortExplicit') -f $HostPort, $ContainerPort), $explanation) 'the step 2 review'
    Assert-ConsentFocusedId 'CloseButton' 'the keyboard focus on Cancel in the step 2 review'
}

function Close-PullAndRunRunReview {
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (By-Id 'ContainerRunReviewDialog') } 'the step 2 review to close'
}

# The review shows the environment as one block of text with a line for each value, in the order of the starter, so a text that is looked
# for by its name is the whole block and never one of its lines. A hidden value is only named, and a value that is not hidden is shown.
function Get-PullAndRunEnvironmentReviewText($Starter) {
    $lines = foreach ($variable in @($Starter.runPreset.environment)) {
        if ($variable.isSecret) { (Get-ResourceValue 'ContainerRunReviewEnvironmentHidden') -f $variable.name }
        else { (Get-ResourceValue 'ContainerRunReviewEnvironmentVisible') -f $variable.name, $variable.defaultValue }
    }
    @($lines) -join "`r`n"
}

# A form that opens with a refusal in a group shows the message beside its field only after the person scrolls to it: the field is in the
# part of the form that scrolls, below the fields above it, and the reason next to Review is what is in view. The message is brought into
# view first, as a person scrolls to it, and is then read as the Run journey reads a refusal, on screen, beside its field and next to Review.
function Assert-PullAndRunRefusal([string] $MessageId, [string] $BesideField, [string] $NextToReview, [string] $What) {
    $null = Wait-ContainerRunFormElement $MessageId "the $What message beside its field"
    Assert-ContainerRunRefusal $MessageId $BesideField $NextToReview $What
}

# A result from an earlier launch must not satisfy the check of the next one.
function Close-PullAndRunBanner {
    if (-not (By-Id 'ImagesOutcome')) { return }
    $close = Wait-ForUi {
        $bar = By-Id 'ImagesOutcome'
        if ($bar) { Find-OutcomeCloseButton $bar }
    } 'the Close button of the result of the earlier launch'
    $close.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
    $null = Wait-ForUi { -not (By-Id 'ImagesOutcome') } 'the result of the earlier launch to close'
}

function Test-PullAndRunBannerPart($Bar, [string] $Part) {
    $texts = $Bar.FindAll([System.Windows.Automation.TreeScope]::Descendants,
        [System.Windows.Automation.PropertyCondition]::new(
            [System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text))
    foreach ($text in @($texts)) {
        try { if ($text.Current.Name.Contains($Part)) { return $true } }
        catch { if (-not (Test-UiElementUnavailable $_.Exception)) { throw } }
    }
    $false
}

# The page brings a result into view by itself, and the journey never scrolls to it: a title that is not inside its scrolling area is a
# finding about the app, and is said with both rectangles. Nothing here scrolls.
function Get-PullAndRunBannerViewProblem($TitleElement, [System.Windows.Rect] $View, [string] $Title) {
    if (Test-VisibleBounds $TitleElement $View) { return }
    $bounds = if ($TitleElement) { $TitleElement.Current.BoundingRectangle } else { [System.Windows.Rect]::Empty }
    "the title '$Title' inside its scrolling area, which the page should have scrolled to by itself (the title is at $bounds, the area is $View)"
}

# What a banner of the Images page still lacks, as sentences, or nothing once it has the title, the severity and every part of its
# message that was asked for, and its title is inside its scrolling area. The bar is looked up again on each read, because it is gone
# for a moment while it is replaced.
function Get-PullAndRunBannerMissing([string] $Severity, [string] $Title, [string[]] $MessageParts, [string] $Label = 'banner') {
    $bar = By-Id 'ImagesOutcome'
    if (-not $bar) { return @('the banner') }
    $missing = [System.Collections.Generic.List[string]]::new()
    if (-not (Test-ElementText $bar $Title)) { $missing.Add("the title '$Title'") }
    if (-not (Test-OutcomeSeverity $bar $Severity)) { $missing.Add("the $Severity icon") }
    foreach ($part in $MessageParts) {
        if (-not (Test-PullAndRunBannerPart $bar $part)) { $missing.Add("the text '$part'") }
    }
    if ($missing.Count -eq 0) {
        $view = (Get-ViewportChain $bar { By-Id 'ImagesOutcome' } "the $Label banner").Rect
        $problem = Get-PullAndRunBannerViewProblem (Find-DescendantByExactName $bar $Title) $view $Title
        if ($problem) { $missing.Add($problem) }
    }
    @($missing)
}

# Every exit after a pull ends in one banner. Its title names what happened to the image and to the container, so a person who reads
# only the title has both facts, and its severity says how it ended. The message carries the reasons and the words about the list.
# The banner has to be in view, with its title inside its scrolling area, without the journey scrolling to it: the result of an
# operation brings itself into view, and a banner that does not is a finding about the app. A banner that never is as it should be
# says what it lacks.
function Assert-PullAndRunBanner([string] $Severity, [string] $Title, [string[]] $MessageParts, [string] $Label, [switch] $OffersRefresh) {
    $seen = @{ Missing = @('the banner') }
    try {
        $null = Wait-ForUi {
            try { $seen.Missing = @(Get-PullAndRunBannerMissing $Severity $Title $MessageParts $Label) }
            catch {
                if (-not (Test-UiElementUnavailable $_.Exception)) { throw }
                $seen.Missing = @('the banner (it went away while it was read)')
            }
            if ($seen.Missing.Count -eq 0) { $true }
        } "the $Label banner on screen: $Severity, '$Title'"
    }
    catch {
        if ($_.Exception.Message -notmatch 'timed out') { throw }
        $reason = $seen.Missing -join '; '
        [Console]::Error.WriteLine("PullAndRunBannerFailed; Label=$Label; Missing=$reason")
        throw "The $Label banner never had all that it was asked for ($Severity, '$Title'). It lacks: $reason."
    }
    Set-OutcomeSeen
    # The button is part of the bar, but it is looked for with a wait when it is expected, and an absence is looked for after a pause.
    if ($OffersRefresh) {
        $null = Wait-ForUi { By-Id 'ImagesOutcomeRefresh' } "the Refresh inventory button of the $Label banner"
    }
    else {
        Start-Sleep -Milliseconds 400
        if (By-Id 'ImagesOutcomeRefresh') { throw "The $Label banner offered a refresh, but the list was read." }
    }
    Write-Host "PASS: the $Label banner shows $Severity and '$Title'; refresh offered=$([bool] $OffersRefresh)."
}

# The launch of one starter up to the form of step 2: the starter is chosen, Pull & run is pressed and the pull is confirmed.
function Start-PullAndRunToForm($Starter, [string] $ContainerName) {
    Close-PullAndRunBanner
    Open-PullAndRunChoice $Starter
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $Starter
    Wait-PullAndRunForm $ContainerName
}

function Assert-PullAndRunJourney {
    Initialize-KeyboardInput
    $nginx = Get-PullAndRunStarter 'docker.io/library/nginx:alpine'
    $caddy = Get-PullAndRunStarter 'docker.io/library/caddy:alpine'
    $apache = Get-PullAndRunStarter 'docker.io/library/httpd:alpine'
    $prometheus = Get-PullAndRunStarter 'quay.io/prometheus/prometheus:latest'
    $redis = Get-PullAndRunStarter 'docker.io/library/redis:7-alpine'
    $valkey = Get-PullAndRunStarter 'docker.io/valkey/valkey:8-alpine'
    $memcached = Get-PullAndRunStarter 'docker.io/library/memcached:alpine'
    $postgres = Get-PullAndRunStarter 'docker.io/library/postgres:17-alpine'
    $mongo = Get-PullAndRunStarter 'docker.io/library/mongo:8'
    $stopsByItself = Get-PullAndRunStarterWithoutRun
    $refreshed = Get-ResourceValue 'OutcomeRefreshed'
    $refreshFailed = Get-ResourceValue 'OutcomeRefreshFailed'
    $inUseNote = (Get-ResourceValue 'ContainerRunPortMovedInUse') -f 8080, 8081
    # The fixture says that port 8080 is in use, and that a container named nginx-web exists once a starter was pulled.
    $nginxName = 'nginx-web-2'
    $declinedTitle = Get-ResourceValue 'StarterLaunchOutcomeDeclinedTitle'
    $declinedParts = @((Get-ResourceValue 'StarterLaunchOutcomeDeclinedMessage'), $refreshed)

    $script:phase = 'create and connect the owned session'
    Connect-ContainerRunOwnedSession
    Select-Navigation 'NavigateImages' 'Images for the Pull and run journey'
    Assert-PullAndRunCounts 0 0 0 'Creating and connecting the owned session'

    $script:phase = 'the buttons of the Pull image dialog'
    Open-PullAndRunChoice $nginx
    Wait-PullAndRunButtons
    Assert-PullAndRunLayout 'Safe starters with Pull & run'
    Save-DetailsScreenshot 'pull-and-run-buttons'
    Close-ImagePickerDialog
    Open-PullAndRunChoice $stopsByItself
    Wait-PullAndRunReviewOnly "the starter $($stopsByItself.displayName), which stops by itself"
    Close-ImagePickerDialog
    Open-ImagePickerDialog
    Select-ImagePickerSource 'ImagePickerSourceDirect'
    Set-ImagePickerReference $nginx.pullReference
    Wait-ImagePickerChosen $nginx.pullReference
    Wait-PullAndRunReviewOnly 'a typed reference'
    Close-ImagePickerDialog
    Assert-PullAndRunCounts 0 0 0 'Choosing and closing the Pull image dialog'
    Write-Host 'PASS: Pull & run and Pull only are offered for a starter that keeps running, and only Review pull for any other image or a typed reference.'

    $script:phase = 'Pull only is the review of the pull, and has no second step'
    Open-PullAndRunChoice $nginx
    Wait-PullAndRunButtons
    $plainTitle = Get-ResourceValue 'ImagePullConfirmationTitle'
    $null = Restore-PodWinForegroundForUiCheck 'open the review of Pull only'
    Invoke-Button 'ImagePullStart'
    $null = Wait-ForUi { Visible-Name $plainTitle } 'the review of Pull only, without a step'
    if (Visible-Name (Get-PullAndRunStepTitle 1 $plainTitle)) { throw 'Pull only showed the review of step 1 of a launch that has no second step.' }
    Assert-ConsentFocusedId 'CloseButton' 'the keyboard focus on Cancel in the review of Pull only'
    Invoke-Button 'CloseButton'
    $null = Wait-ForUi { -not (Visible-Name $plainTitle) } 'the review of Pull only to close'
    Assert-PullAndRunCounts 0 0 0 'Cancel on the review of Pull only'

    $script:phase = 'decline the review of the pull'
    Close-PullAndRunBanner
    Open-PullAndRunChoice $nginx
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $nginx -Decline
    Assert-PullAndRunCounts 0 0 0 'Cancel on the review of step 1'
    if (By-Id 'ImagesOutcome') { throw 'Declining the pull showed a result, but nothing was pulled.' }
    Write-Host 'PASS: declining the review of step 1 pulled nothing, created nothing and showed no result.'

    $script:phase = 'decline the form of step 2'
    Start-PullAndRunToForm $nginx $nginxName
    if (-not (Test-ContainerRunToggle 'ContainerRunPublish' $true)) { throw 'The form of NGINX did not publish its port.' }
    if ((Get-ContainerRunNumber 'ContainerRunContainerPort') -ne 80) { throw 'The form of NGINX did not take container port 80.' }
    if ((Get-ContainerRunNumber 'ContainerRunHostPort') -ne 8081) { throw 'The form of NGINX did not move from the port in use (8080) to 8081.' }
    Assert-ContainerRunNote 'ContainerRunHostPortNote' $inUseNote 'the note that PodWin moved the host port'
    Wait-PullAndRunReviewOn
    Save-DetailsScreenshot 'pull-and-run-step-2-form'
    Close-PullAndRunForm
    Assert-PullAndRunBanner 'Success' $declinedTitle $declinedParts 'declined form'
    Assert-PullAndRunCounts 1 0 0 'Cancel on the form of step 2'
    Write-Host 'PASS: the form of step 2 had the step in its title, the name and the moved port with its note; declining it kept the image and created nothing.'

    $script:phase = 'decline the review of step 2'
    Start-PullAndRunToForm $nginx $nginxName
    Open-PullAndRunRunReview $nginxName 8081 80
    Close-PullAndRunRunReview
    Assert-PullAndRunBanner 'Success' $declinedTitle $declinedParts 'declined review'
    Assert-PullAndRunCounts 2 0 0 'Cancel on the review of step 2'
    Write-Host 'PASS: declining the review of step 2 kept the image and created nothing.'

    $script:phase = 'a started container with a link'
    Start-PullAndRunToForm $nginx $nginxName
    Open-PullAndRunRunReview $nginxName 8081 80
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome @{ Name = 'pull and run'; Id = $true; Link = $true; Texts = @('ContainerRunOutcomeRunningTitle') }
    Assert-PullAndRunBanner 'Success' ((Get-ResourceValue 'StarterLaunchOutcomeStartedTitle') -f $nginxName) @($refreshed) 'started container'
    Save-DetailsScreenshot 'pull-and-run-started'
    Assert-PullAndRunCounts 3 0 1 'Confirming step 2'
    Write-Host 'PASS: the second confirmation created and started one container from the pulled image, with its link, and one banner named both facts.'

    $script:phase = 'a container that exits at once'
    Start-PullAndRunToForm $caddy 'caddy-web'
    Open-PullAndRunRunReview 'caddy-web' 8081 80
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome @{ Name = 'pull and run quick exit'; Id = $true; Link = $false; ExitCode = 3; Texts = @('ContainerRunOutcomeExitedQuicklyTitle') }
    Assert-PullAndRunBanner 'Warning' (Get-ResourceValue 'StarterLaunchOutcomeExitedTitle') @((Get-ResourceValue 'StarterLaunchOutcomeExitedMessage').Split('{')[0].Trim(), $refreshed) 'quick exit'
    Assert-PullAndRunCounts 4 0 2 'The quick exit'

    $script:phase = 'a container that is created and cannot start'
    Start-PullAndRunToForm $apache 'apache-web'
    Open-PullAndRunRunReview 'apache-web' 8081 80
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome @{ Name = 'pull and run port conflict'; Id = $true; Link = $false; Step = 'Start'; Code = '0x80072740'
        Texts = @('ContainerRunOutcomeCreatedStartFailedTitle', 'ContainerRunOutcomeCreatedStartFailedMessage') }
    Assert-PullAndRunBanner 'Error' (Get-ResourceValue 'StarterLaunchOutcomeNotStartedTitle') @(
        (Get-ResourceValue 'ContainerRunOutcomeCreatedStartFailedTitle'), (Get-ResourceValue 'ContainerRunOutcomeCreatedStartFailedMessage'),
        ((Get-ResourceValue 'ContainerRunOutcomeWslcSaid') -f (Get-ContainerRunWslcText))) 'run failure'
    Assert-PullAndRunCounts 5 0 3 'The run failure'

    $script:phase = 'an image whose ID changes before the run'
    Start-PullAndRunToForm $memcached 'memcached'
    Open-PullAndRunRunReview 'memcached' 11211 11211
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome @{ Name = 'pull and run image changed'; Id = $false; Link = $false
        Texts = @('ContainerRunOutcomeImageChangedTitle', 'ContainerRunOutcomeImageChangedMessage') }
    Assert-PullAndRunBanner 'Error' (Get-ResourceValue 'StarterLaunchOutcomeNotStartedTitle') @(
        (Get-ResourceValue 'ContainerRunOutcomeImageChangedTitle'), (Get-ResourceValue 'ContainerRunOutcomeImageChangedMessage')) 'changed image'
    Assert-PullAndRunCounts 6 0 3 'The image whose ID changed'
    Write-Host 'PASS: a changed image ID stopped the run before a container was created.'

    $script:phase = 'a pull that fails'
    Close-PullAndRunBanner
    Open-PullAndRunChoice $prometheus
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $prometheus
    Assert-PullAndRunBanner 'Error' (Get-ResourceValue 'ImagePullOutcomeFailedTitle') @((Get-ResourceValue 'ImagePullFailed')) 'failed pull' -OffersRefresh
    if (By-Id 'ContainerRunDialog') { throw 'The form of step 2 opened for a pull that failed.' }
    Assert-PullAndRunCounts 6 1 3 'The failed pull'

    # The runtime stopped answering, so nobody can say whether the pull finished. The fixture did pull the image, and its list has it:
    # a flow that went on after an unknown pull would find the row and open step 2 for an image that this pull may not have made.
    $script:phase = 'a pull whose outcome is unknown'
    Close-PullAndRunBanner
    Open-PullAndRunChoice $mongo
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $mongo
    Assert-PullAndRunBanner 'Warning' (Get-ResourceValue 'OutcomeUnknownTitle') @(
        ((Get-ResourceValue 'OutcomeUnknownMessage') -f $mongo.pullReference), (Get-ResourceValue 'OutcomeRefreshNeeded')) 'unknown pull' -OffersRefresh
    if (By-Id 'ContainerRunDialog') { throw 'The form of step 2 opened for a pull whose outcome is unknown.' }
    Assert-PullAndRunCounts 6 1 3 'The pull whose outcome is unknown' -PullUnknowns 1
    Write-Host 'PASS: a pull whose outcome is unknown showed its own result, asked for a look at the list and went no further.'

    $script:phase = 'an image that is not in the list'
    Close-PullAndRunBanner
    Open-PullAndRunChoice $valkey
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $valkey
    Assert-PullAndRunBanner 'Warning' (Get-ResourceValue 'StarterLaunchOutcomeNotIdentifiedTitle') @(
        (Get-ResourceValue 'StarterLaunchOutcomeNotIdentifiedMessage'), $refreshed) 'image not in the list'
    if (By-Id 'ContainerRunDialog') { throw 'The form of step 2 opened for an image that PodWin could not identify.' }
    Assert-PullAndRunCounts 7 1 3 'The image that is not in the list' -PullUnknowns 1

    $script:phase = 'a list that cannot be read after the pull'
    Close-PullAndRunBanner
    Open-PullAndRunChoice $redis
    Wait-PullAndRunButtons
    Confirm-PullAndRunStepOne $redis
    Assert-PullAndRunBanner 'Warning' (Get-ResourceValue 'StarterLaunchOutcomeNotIdentifiedTitle') @(
        (Get-ResourceValue 'StarterLaunchOutcomeNotIdentifiedMessage'), $refreshFailed) 'unreadable list' -OffersRefresh
    if (By-Id 'ContainerRunDialog') { throw 'The form of step 2 opened although the list could not be read.' }
    Assert-PullAndRunCounts 8 1 3 'The list that could not be read' -PullUnknowns 1
    Write-Host 'PASS: an image that PodWin could not identify, in a list that was read or was not, stopped before the second review and created nothing.'

    $script:phase = 'a password that the person has to enter'
    $secret = 'smoke-secret-5d27b1'
    $postgresName = 'postgres-dev'
    Start-PullAndRunToForm $postgres $postgresName
    Open-ContainerRunGroup 'ContainerRunGroupEnvironment'
    if (By-Id 'ContainerRunHostPortNote') { throw 'A port that was free carried a note that PodWin moved it.' }
    $required = (Get-ResourceValue 'ContainerRunErrorEnvironmentValueRequired') -f 'POSTGRES_PASSWORD'
    $requiredLine = Get-ContainerRunRowLine 'ContainerRunRowLabelEnvironment' 1 $required
    Assert-PullAndRunRefusal (Get-ContainerRunRowId 'EnvValueError' 1) $required $requiredLine 'the PostgreSQL password that the person has not entered'
    Save-DetailsScreenshot 'pull-and-run-password-needed'
    Send-ContainerRunHiddenValue (Get-ContainerRunRowId 'EnvValue' 1) $secret
    Assert-ContainerRunFixed (Get-ContainerRunRowId 'EnvValueError' 1) $required $requiredLine 'the PostgreSQL password'
    Assert-NoSecretInWindow $secret 'after the password was typed'
    # No text of UI Automation holds the password, and the box shows only bullets, as in the captures that a success saves.
    Resume-FailureCapture
    Open-PullAndRunRunReview $postgresName 5432 5432
    Assert-ContainerRunReviewTexts @((Get-PullAndRunEnvironmentReviewText $postgres)) 'the step 2 review of PostgreSQL'
    Assert-NoSecretInWindow $secret 'in the review'
    Invoke-Button 'PrimaryButton'
    Assert-ContainerRunOutcome @{ Name = 'pull and run database'; Id = $true; Link = $false; Texts = @('ContainerRunOutcomeRunningTitle') }
    Assert-PullAndRunBanner 'Success' ((Get-ResourceValue 'StarterLaunchOutcomeStartedTitle') -f $postgresName) @($refreshed) 'database'
    Assert-NoSecretInWindow $secret 'after the Run'
    Assert-PullAndRunCounts 9 1 4 'The database run' -PullUnknowns 1
    Write-Host 'PASS: a required password kept Review off, with its reason beside the field and next to Review, until the person typed it, and no UI Automation text held it.'

    # The smallest window comes last: it is not undone, and the dialog has to keep its three buttons whole there. Run it at 200 percent
    # text (-ExpectTextScale 2) and in high contrast (-ExpectHighContrast) for the 900 x 640 requirement.
    $script:phase = 'the Pull image dialog and the review of step 1 at the minimum window'
    Close-PullAndRunBanner
    Set-MinimumWindow
    Open-PullAndRunChoice $nginx
    Wait-PullAndRunButtons
    Assert-PullAndRunLayout 'Safe starters with Pull & run at 900 x 640'
    Assert-ImagePickerOneWholeRow 'Safe starters at 900 x 640'
    Save-DetailsScreenshot 'pull-and-run-minimum'
    # The review of step 1 is only text. It scrolls when it does not fit, so what the person confirms can always be read to its end.
    Confirm-PullAndRunStepOne $nginx -Decline -CheckFit
    Assert-PullAndRunCounts 9 1 4 'Cancel on the review of step 1 at the minimum window' -PullUnknowns 1
    Write-Host 'PASS: at the 900 x 640 minimum window the dialog kept Pull & run, Pull only, Cancel and the line above them whole, with one whole row of the list, and the review of step 1 could be read to its end.'
}
