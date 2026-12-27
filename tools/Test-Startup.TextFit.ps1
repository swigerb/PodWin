# The text of a button has to be drawn whole. The name and the bounds of a button are whole even when its text is cut off, so the
# text element in the button is measured, and each of its lines has to lie inside the button.
function Assert-ButtonTextFits($Button, [string] $Label) {
    $walker = [System.Windows.Automation.TreeWalker]::RawViewWalker
    for ($child = $walker.GetFirstChild($Button); $child; $child = $walker.GetNextSibling($child)) {
        $pattern = $null
        if ($child.Current.ControlType -ne [System.Windows.Automation.ControlType]::Text -or
            -not $child.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref] $pattern)) { continue }
        Assert-TextElementFits $child $Label
        $bounds = $Button.Current.BoundingRectangle
        foreach ($line in @($pattern.DocumentRange.GetBoundingRectangles())) {
            # A line that wraps can end with a space that is drawn past the text, so the sides have the tolerance of Test-TextFitDecision.
            if ($line.Left -lt $bounds.Left - 8 -or $line.Right -gt $bounds.Right + 8 -or
                $line.Top -lt $bounds.Top - 1 -or $line.Bottom -gt $bounds.Bottom + 1) {
                throw "The text of $Label has a line at $line, outside the button $bounds."
            }
        }
        Write-Host "PASS: the text of $Label is drawn whole."
        return
    }
    throw "The text of $Label is not exposed to UI Automation, so nothing shows that it is drawn whole."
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
    $textRenderedWidth = [double]::Parse(
        $values['RenderedWidth'], [Globalization.CultureInfo]::InvariantCulture)
    $renderedWidth = $textRenderedWidth
    $scale = [double]::Parse(
        $values['RasterizationScale'], [Globalization.CultureInfo]::InvariantCulture)
    if ($values.ContainsKey('ParentSlotWidth')) {
        $parentSlotWidth = [double]::Parse(
            $values['ParentSlotWidth'], [Globalization.CultureInfo]::InvariantCulture)
        if ($parentSlotWidth -le 0) {
            throw "$Label NativeSmoke text layout probe reported an invalid text layout slot."
        }
        $renderedWidth = $parentSlotWidth
    }
    if ($scale -le 0 -or $naturalWidth -le 0 -or $textRenderedWidth -le 0) {
        throw "$Label NativeSmoke text layout probe reported invalid dimensions."
    }
    $uiaWidthDip = $UiWidthPixels / $scale
    $delta = [Math]::Abs($uiaWidthDip - $renderedWidth)
    $tolerance = 2.0
    if ([Math]::Abs($uiaWidthDip - $renderedWidth) -gt 2) {
        [Console]::Error.WriteLine(
            (("TextLayoutWidthFailed; Label={0}; AutomationId={1}; Name={2}; " +
             "UIAWidthPixels={3:F3}; UIAScale={4:F3}; UIAWidthDip={5:F3}; " +
             "NaturalWidthDip={6:F3}; ComparisonWidthDip={7:F3}; DeltaDip={8:F3}; " +
             "ToleranceDip={9:F3}; UIASource=BoundingRectangle.Width; " +
             "ComparisonSource=NativeSmoke.TextLayoutSlotOrRenderedWidth; " +
             "TextRenderedWidthDip={10:F3}; ProbeInstance={11}") -f
             $Label, $AutomationId, $ElementName, $UiWidthPixels, $scale, $uiaWidthDip,
             $naturalWidth, $renderedWidth, $delta, $tolerance, $textRenderedWidth,
             $values['ProbeInstance']))
        throw "$Label UIA width $uiaWidthDip DIP does not match rendered width $renderedWidth DIP."
    }
    $renderedWidth = $textRenderedWidth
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
