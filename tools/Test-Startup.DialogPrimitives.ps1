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

# UI Automation reports an off-screen element as an empty, infinite rectangle, which overflows as a pixel position.
function Assert-MeasurableBounds([System.Windows.Rect] $Rect, [string] $Label) {
    if (-not $Rect.IsEmpty -and $Rect.Width -gt 0 -and $Rect.Height -gt 0) { return }
    $safeLabel = $Label -replace '[\r\n;]', ' '
    [Console]::Error.WriteLine("MeasurableBoundsFailed; Label=$safeLabel; Bounds=$Rect")
    throw "$safeLabel is off screen, so there is nothing to measure."
}

function Assert-UserGuideHighContrastForeground(
    [System.Windows.Automation.AutomationElement] $Element, [string] $Label,
    [double] $StartRatio, [double] $EndRatio, [string] $ExpectedSystemColor) {
    if (-not $ExpectHighContrast) { return }
    Initialize-DialogCapture
    $outer = $window.Current.BoundingRectangle
    $rect = $Element.Current.BoundingRectangle
    Assert-MeasurableBounds $rect "User guide $Label"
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

function Get-DialogScreenshotName([string] $Label, [string] $Theme) {
    'dialog-{0}-{1}' -f ($Label -replace '[^A-Za-z0-9]+', '-'), $Theme
}

function Measure-DialogBackground($LeafRect, [string] $Theme, [string] $Label) {
    # Dialog padding strip left of the leftmost content element: no content or scroll bar lives there, so it is background only.
    Assert-MeasurableBounds $LeafRect "$Label [$Theme] content"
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
    $savePath = if ($EvidenceDirectory) { Join-Path (Resolve-Path -LiteralPath $EvidenceDirectory).Path "$(Get-DialogScreenshotName $Label $Theme).png" } else { $null }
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
    Assert-MeasurableBounds $buttonRect "$Label [$Theme] button"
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
    Assert-FocusedId 'SessionStatusButton' "$Theme command palette accent anchor focused"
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
    $phaseBefore = $script:phase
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
        if ($script:highContrast) {
            # The luminance check saves the picture of the dialog, so without it the picture is saved here.
            Write-Host "SKIPPED (high contrast): $Label [$Theme] dialog background luminance check"
            Save-DetailsScreenshot (Get-DialogScreenshotName $Label $Theme)
        }
        else { Measure-DialogBackground $outsideScrollingLeaves $Theme $Label }
    }
    # Only a failure in here belongs to this phase. Left in place, it named this dialog for whatever failed next.
    $script:phase = $phaseBefore
}

# The window goes to a state and waits until its bounds hold still inside the work area. Expanded grows it to the target,
# which has to be larger than the window was. Target sets exactly the size of the target, larger or smaller. Minimum puts
# back the window that was there before.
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
    if ($State -in 'Expanded', 'Target') {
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
        } elseif ($State -eq 'Target') {
            [Math]::Abs($now.Width - $ResizeTarget.Width) -le 1 -and [Math]::Abs($now.Height - $ResizeTarget.Height) -le 1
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
    # The title shows before the dialog has its place, and a single look then measures a layout that is still changing. That is the
    # likely cause of one failure at the exit of -ImageLoad on hosted ARM64 (run 52615441542). So two looks must agree.
    $texts = Wait-ForUi {
        $looks = @()
        foreach ($wait in 0, 250) {
            Start-Sleep -Milliseconds $wait
            $found = Get-DialogElements $parts.Root $textType
            if (-not @($found | Where-Object { $_.Current.AutomationId -eq 'ConsentExplanation' }).Count) { return }
            $looks += @($found | Where-Object { $_.Current.AutomationId -like 'Consent*' } |
                ForEach-Object { "$($_.Current.AutomationId)=$($_.Current.BoundingRectangle)" }) -join '; '
        }
        if ($looks[0] -ceq $looks[1]) { $found }
    } "the $Label explanation to scroll into view and the dialog to settle"
    $labels = @($texts | Where-Object { $_.Current.AutomationId -like 'ConsentFieldLabel*' } | Sort-Object { $_.Current.AutomationId })
    $values = @($texts | Where-Object { $_.Current.AutomationId -like 'ConsentFieldValue*' } | Sort-Object { $_.Current.AutomationId })
    $explanation = @($texts | Where-Object { $_.Current.AutomationId -eq 'ConsentExplanation' })[0]
    # A consent that does not fit scrolls, and what is in view is then its end. A row at the top edge can show its value
    # without its label when the value wraps over more lines than the label, so only a row that shows both is measured.
    if (Get-ConsentScroll) {
        $labelRows = @($labels | ForEach-Object { $_.Current.AutomationId.Substring('ConsentFieldLabel'.Length) })
        $valueRows = @($values | ForEach-Object { $_.Current.AutomationId.Substring('ConsentFieldValue'.Length) })
        $labels = @($labels | Where-Object { $valueRows -contains $_.Current.AutomationId.Substring('ConsentFieldLabel'.Length) })
        $values = @($values | Where-Object { $labelRows -contains $_.Current.AutomationId.Substring('ConsentFieldValue'.Length) })
    }
    if ($labels.Count -lt 1 -or $labels.Count -ne $values.Count) {
        throw "$Label shows $($labels.Count) field labels and $($values.Count) field values; expected equal counts of at least 1."
    }
    # The first field is found by its id, not by its place on screen: after a scroll it may be out of view.
    $firstField = By-Id 'ConsentFieldValue0'
    if (-not $firstField -or $firstField.Current.Name -ne $FirstValue) {
        throw "$Label first field value is '$(if ($firstField) { $firstField.Current.Name })'; expected '$FirstValue'."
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

# A consent has to be readable whole at any size of text. Its text scrolls inside the dialog, so the keyboard reaches it and
# the mouse wheel moves it. At the end of the scroll its last line, the explanation, ends inside the area that the dialog
# gives its content. A consent that cannot scroll is cut off below that area, and nothing brings the rest into view.
function Assert-ConsentReadable([string] $Label, [string] $FirstValue) {
    Read-ConsentTextWithKeyboard $Label
    Assert-ConsentLayout $Label $FirstValue
    $parts = Wait-ForUi { Get-DialogParts } "$Label dialog parts"
    $explanation = Wait-ForUi { By-Id 'ConsentExplanation' } "the $Label explanation"
    $area = $parts.Host.Current.BoundingRectangle
    $end = $explanation.Current.BoundingRectangle.Bottom
    if ($end -gt $area.Bottom + $dialogTolerance) {
        [Console]::Error.WriteLine("ConsentCutOffFailed; $Label; ExplanationBottom=$end; ContentAreaBottom=$($area.Bottom); Tolerance=$dialogTolerance")
        throw "$Label is cut off: its explanation ends at $end, below the content area of the dialog at $($area.Bottom), and nothing scrolls it into view."
    }
    Write-Host ('PASS: {0} reads to its end: the explanation ends at {1:F0}, inside the content area that ends at {2:F0}.' -f
        $Label, $end, $area.Bottom)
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
