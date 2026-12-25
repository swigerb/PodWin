using System.Globalization;
using System.Xml.Linq;
using PodWin.Core;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ImageMutationUiTests
{
    private static readonly string imageId =
        "sha256:fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";
    private static readonly RuntimeSession session = new(69, "UI smoke");
    private static readonly RuntimeCapabilityContext capabilities =
        new("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct);

    [Fact]
    public void RemoveConsentNamesExactImageSessionAndForceState()
    {
        var inventory = new Inventory(
            [new("container", "web", "smoke:latest", "running", "Up", "")],
            [new(imageId, "smoke", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId], force: true);

        var consent = ImageConsentText.Mutation(
            LocalizationTests.English, new(69, "UI smoke"), inventory, plan);

        Assert.Equal("Cancel", consent.CloseButton);
        Assert.Equal("Remove with force", consent.PrimaryButton);
        Assert.Equal("smoke:latest (fedcba987654)", consent.Fields[0].Value);
        Assert.Equal([true, false, false, false],
            consent.Fields.Select(field => field.Monospace));
        Assert.Equal("UI smoke", consent.Fields[1].Value);
        Assert.Equal("fedcba987654: In use by 1 container", consent.Fields[2].Value);
        Assert.Equal("Yes (--force)", consent.Fields[3].Value);
        Assert.Contains("smoke:latest (fedcba987654)", consent.Title, StringComparison.Ordinal);
        Assert.Contains("--force", consent.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveConsentForceToggleUpdatesFieldExplanationAndPrimaryButton()
    {
        var inventory = new Inventory(
            [new("container", "web", "smoke:latest", "running", "Up", "")],
            [new(imageId, "smoke", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);
        var initial = ImageConsentText.Mutation(
            LocalizationTests.English, session, inventory, plan);

        var forced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, initial, true, 1);
        Assert.Equal("Yes (--force)", forced.Fields[3].Value);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveForceExplanationOne"),
            forced.Explanation);
        Assert.Equal("Remove with force", forced.PrimaryButton);

        var notForced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, forced, false, 1);
        Assert.Equal("No", notForced.Fields[3].Value);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveExplanationOne"),
            notForced.Explanation);
        Assert.Equal("Remove image", notForced.PrimaryButton);

        var dialog = SourceTree.Read(@"src\PodWin.App\ImageMutationDialog.cs")
            .ReplaceLineEndings("\n");
        Assert.Contains(
            "force.Checked += (_, _) => UpdateForceConsent(true);",
            dialog, StringComparison.Ordinal);
        Assert.Contains(
            "force.Unchecked += (_, _) => UpdateForceConsent(false);",
            dialog, StringComparison.Ordinal);
        Assert.Contains(
            "ImageMutationResultMapping.ForceSelected(force?.IsChecked)",
            dialog, StringComparison.Ordinal);
        Assert.DoesNotContain("new(result == ContentDialogResult.Primary, force", dialog,
            StringComparison.Ordinal);
    }

    [Fact]
    public void RemoveConsentForOneImageUsesSingularWording()
    {
        var inventory = new Inventory(
            [],
            [new(imageId, "smoke", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);

        var consent = ImageConsentText.Mutation(
            LocalizationTests.English, session, inventory, plan);

        Assert.Equal("Image", consent.Fields[0].Label);
        Assert.Equal("Container usage", consent.Fields[2].Label);
        Assert.Equal("Remove image", consent.PrimaryButton);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveForceOptionOne"),
            ImageConsentText.RemoveForceOption(LocalizationTests.English, 1));
        Assert.Equal(
            "Remove smoke:latest (fedcba987654)?",
            consent.Title);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveExplanationOne"),
            consent.Explanation);

        var forced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, consent, true, 1);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveForceExplanationOne"),
            forced.Explanation);

        var notForced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, forced, false, 1);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveExplanationOne"),
            notForced.Explanation);
    }

    [Fact]
    public void RemoveConsentForSeveralImagesUsesPluralWording()
    {
        var secondId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var inventory = new Inventory(
            [],
            [
                new(imageId, "smoke", "latest", "1 MB"),
                new(secondId, "other", "v1", "2 MB")
            ],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId, secondId]);

        var consent = ImageConsentText.Mutation(
            LocalizationTests.English, session, inventory, plan);

        Assert.Equal("Images", consent.Fields[0].Label);
        Assert.Equal("Container usage", consent.Fields[2].Label);
        Assert.Equal("Remove images", consent.PrimaryButton);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveForceOption"),
            ImageConsentText.RemoveForceOption(LocalizationTests.English, 2));
        Assert.Equal(
            "Remove smoke:latest (fedcba987654), other:v1 (aaaaaaaaaaaa)?",
            consent.Title);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveExplanation"),
            consent.Explanation);

        var forced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, consent, true, 2);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveForceExplanation"),
            forced.Explanation);

        var notForced = ImageConsentText.WithRemoveForce(
            LocalizationTests.English, forced, false, 2);
        Assert.Equal("Remove images", notForced.PrimaryButton);
        Assert.Equal(
            LocalizationTests.English.GetString("ImagesRemoveExplanation"),
            notForced.Explanation);
    }

    [Fact]
    public void RemoveConsentForAMultiTagImageListsEveryReferenceAndLocalizedUsage()
    {
        var otherId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var inventory = new Inventory(
            [],
            [
                new(imageId, "smoke", "latest", "1 MB"),
                new(imageId, "smoke", "v2", "1 MB"),
                new(otherId, "other", "latest", "1 MB")
            ],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);

        Assert.Single(plan.Targets);

        var consent = ImageConsentText.Mutation(
            LocalizationTests.English, session, inventory, plan);

        Assert.Equal("Image", consent.Fields[0].Label);
        Assert.Equal(
            "smoke:latest (fedcba987654), smoke:v2 (fedcba987654)",
            consent.Fields[0].Value);
        Assert.DoesNotContain("other:", consent.Fields[0].Value, StringComparison.Ordinal);
        Assert.Equal(
            "Remove smoke:latest (fedcba987654), smoke:v2 (fedcba987654)?",
            consent.Title);
        Assert.Equal("fedcba987654: Not in use (0 containers)", consent.Fields[2].Value);
    }

    [Theory]
    [InlineData(0, "Not in use (0 containers)")]
    [InlineData(1, "In use by 1 container")]
    [InlineData(2, "In use by 2 containers")]
    [InlineData(1234, "In use by 1,234 containers")]
    [InlineData(null, "Usage unknown")]
    public void RemoveConsentFormatsContainerUsageAsLocalizedSentence(
        int? referencingContainerCount, string expectedUsage)
    {
        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            var containers = referencingContainerCount is null
                ? [new ContainerSummary("unresolved", "legacy", "unresolved-image", "exited", "", "")]
                : Enumerable.Range(1, referencingContainerCount.Value)
                    .Select(index => new ContainerSummary(
                        $"container-{index}", "legacy", imageId, "exited", "", ""))
                    .ToArray();
            var inventory = new Inventory(
                containers,
                [new(imageId, "smoke", "latest", "1 MB")],
                DateTimeOffset.UtcNow);
            var plan = ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]);

            var consent = ImageConsentText.Mutation(
                LocalizationTests.English, session, inventory, plan);

            Assert.Equal(
                $"fedcba987654: {expectedUsage}",
                consent.Fields[2].Value);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void RemoveAndPruneConsentUseTheSameUsageFormatterAsImageRows()
    {
        var inventory = new Inventory(
            [],
            [new(imageId, "<none>", "<none>", "1 MB")],
            DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(LocalizationTests.English);
        model.Apply(inventory.Images, inventory.Containers);
        var usage = Assert.Single(model.Items).Usage;

        var remove = ImageConsentText.Mutation(
            LocalizationTests.English,
            session,
            inventory,
            ImageMutationPlanner.CreateRemovePlan(inventory, [imageId]));
        var prune = ImageConsentText.Mutation(
            LocalizationTests.English,
            session,
            inventory,
            ImageMutationPlanner.CreatePrunePreview(inventory));

        Assert.EndsWith(usage, remove.Fields[2].Value, StringComparison.Ordinal);
        Assert.EndsWith(usage, prune.Fields[2].Value, StringComparison.Ordinal);
    }

    [Fact]
    public void ImageMutationDialogPassesPromptTargetCountToForceTextCalls()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImageMutationDialog.cs")
            .ReplaceLineEndings("\n");

        Assert.DoesNotContain(
            "GetString(\"ImagesRemoveForceOption\")",
            source,
            StringComparison.Ordinal);
        AssertTargetCountArgument(source, "RemoveForceOption");
        AssertTargetCountArgument(source, "WithRemoveForce");
    }

    [Fact]
    public void NewImageRemoveResourcesAreLocalizedInEveryLocale()
    {
        var keys = new[]
        {
            "ImagesRemoveForceOption", "ImagesRemoveForceOptionOne",
            "ImagesRemoveConfirm", "ImagesRemoveConfirmOne"
        };
        var resourceRoot = Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings");
        var english = Resources(resourceRoot, "en-US");

        foreach (var locale in new[] { "de-DE", "es-ES", "fr-FR", "ja-JP" })
        {
            var localized = Resources(resourceRoot, locale);
            foreach (var key in keys)
            {
                Assert.False(string.IsNullOrWhiteSpace(localized[key]), $"{locale}: {key}");
                Assert.NotEqual(english[key], localized[key]);
            }
        }
    }

    [Theory]
    [InlineData("en-US", "Container usage", "Not in use (0 containers)",
        "In use by 1 container", "In use by {0:N0} containers", "Usage unknown")]
    [InlineData("de-DE", "Containernutzung", "Nicht verwendet (0 Container)",
        "Von 1 Container verwendet", "Von {0:N0} Containern verwendet", "Verwendung unbekannt")]
    [InlineData("es-ES", "Uso de contenedores", "Sin usar (0 contenedores)",
        "En uso por 1 contenedor", "En uso por {0:N0} contenedores", "Uso desconocido")]
    [InlineData("fr-FR", "Utilisation des conteneurs", "Non utilisée (0 conteneur)",
        "Utilisée par 1 conteneur", "Utilisée par {0:N0} conteneurs", "Utilisation inconnue")]
    [InlineData("ja-JP", "コンテナーの使用状況", "未使用 (コンテナー 0 個)",
        "コンテナー 1 個で使用中", "コンテナー {0:N0} 個で使用中", "使用状況は不明")]
    public void ImageUsageConsentResourcesMatchApprovedCopy(
        string locale,
        string fieldLabel,
        string unused,
        string singular,
        string plural,
        string unknown)
    {
        var resourceRoot = Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Strings");
        var localized = Resources(resourceRoot, locale);

        Assert.Equal(fieldLabel, localized["ImagesMutationFieldContainers"]);
        Assert.Equal(unused, localized["ImagesUsageUnused"]);
        Assert.Equal(singular, localized["ImagesUsageSingular"]);
        Assert.Equal(plural, localized["ImagesUsagePlural"]);
        Assert.Equal(unknown, localized["ImagesUsageUnknown"]);
    }

    private static void AssertTargetCountArgument(string source, string methodName)
    {
        var argumentsByCall = InvocationArguments(source, methodName);
        var call = Assert.Single(argumentsByCall);
        var targetCountArgument = call.SingleOrDefault(argument =>
        {
                var named = argument.Split(':', 2);
                var expression = named.Length == 2 &&
                                 NormalizeExpression(named[0]) == "targetCount"
                    ? named[1]
                    : argument;
                return NormalizeExpression(expression) == "prompt.TargetCount";
        });

        Assert.False(
                string.IsNullOrWhiteSpace(targetCountArgument),
                $"{methodName} must pass prompt.TargetCount as its targetCount argument.");
    }

    private static List<List<string>> InvocationArguments(string source, string methodName)
    {
        var pattern = new System.Text.RegularExpressions.Regex(
                @"(?<!\w)" + methodName + @"\s*\(",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        var calls = new List<List<string>>();

        foreach (System.Text.RegularExpressions.Match match in pattern.Matches(source))
        {
                var openParen = source.IndexOf('(', match.Index);
                var arguments = SplitArguments(source, openParen);
                calls.Add(arguments);
        }

        return calls;
    }

    private static List<string> SplitArguments(string source, int openParen)
    {
        var arguments = new List<string>();
        var start = openParen + 1;
        var depth = 0;
        var inString = false;
        var escaped = false;

        for (var index = start; index < source.Length; index++)
        {
                var character = source[index];
                if (inString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (character == '\\')
                    {
                        escaped = true;
                    }
                    else if (character == '"')
                    {
                        inString = false;
                    }
                    continue;
                }

                if (character == '"')
                {
                    inString = true;
                }
                else if (character is '(' or '[' or '{')
                {
                    depth++;
                }
                else if (character is ')' or ']' or '}')
                {
                    if (character == ')' && depth == 0)
                    {
                        arguments.Add(source[start..index]);
                        break;
                    }
                    depth--;
                }
                else if (character == ',' && depth == 0)
                {
                    arguments.Add(source[start..index]);
                    start = index + 1;
                }
        }

        return arguments;
    }

    private static string NormalizeExpression(string expression)
    {
        var normalized = new string(expression
                .Where(character => !char.IsWhiteSpace(character))
                .ToArray());
        if (normalized.Length >= 2 &&
                normalized[0] == '(' &&
                normalized[^1] == ')')
        {
                normalized = normalized[1..^1];
        }
        return normalized;
    }

    [Fact]
    public void ImageReferenceValueUsesTheSharedMonospaceFontContract()
    {
        var text = SourceTree.Read(@"src\PodWin.Presentation\ImageConsentText.cs")
            .ReplaceLineEndings("\n");
        var layout = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ConsentLayoutView.xaml"));
        XNamespace xaml = "http://schemas.microsoft.com/winfx/2006/xaml";
        var fontSetter = Assert.Single(layout.Descendants(), element =>
            (string?)element.Attribute(xaml + "Key") ==
                "ConsentFieldMonospaceValueStyle")
            .Descendants().Single(element =>
                element.Name.LocalName == "Setter" &&
                (string?)element.Attribute("Property") == "FontFamily");

        Assert.Contains(
            "string.Join(Environment.NewLine, targets), Monospace: true)",
            text, StringComparison.Ordinal);
        Assert.Equal("{StaticResource PodWinMonospaceFont}",
            (string?)fontSetter.Attribute("Value"));
    }

    [Fact]
    public void SharedConsentPresenterDefaultsConfirmationDialogsToCancel()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", source, StringComparison.Ordinal);
        Assert.Contains("ContentDialogPresenter.ConfirmAsync(xamlRoot, content, cancellation)",
            SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ImageMutationDialogDefaultsToCancelNotPrimary()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImageMutationDialog.cs")
            .ReplaceLineEndings("\n");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ContentDialogButton.Primary", source, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ImageRemoveHarnessSettlesCheckedAnimationBeforeCapture()
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_HARNESS, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) {
                throw "Harness parse failed: $($errors -join '; ')"
            }
            $journeys = @($ast.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                    $node.Name -ieq 'Assert-ImageRemoveJourney'
            }, $true))
            if ($journeys.Count -ne 1) {
                $offender = if ($journeys.Count -gt 0) {
                    $journeys | Sort-Object { $_.Extent.StartOffset } |
                        ForEach-Object { "line $($_.Extent.StartLineNumber): $($_.Extent.Text)" } |
                        Select-Object -First 5
                } else { 'none' }
                throw "Duplicate/unique function check failed: expected exactly one Assert-ImageRemoveJourney, found $($journeys.Count); $($offender -join ' | ')"
            }
            $journey = $journeys[0]

            $togglePatternAssignments = @($journey.FindAll({
                param($node)
                if ($node -isnot [System.Management.Automation.Language.AssignmentStatementAst]) { return $false }
                $left = $node.Left
                while ($left -is [System.Management.Automation.Language.ConvertExpressionAst]) {
                    $left = $left.Child
                }
                $left -is [System.Management.Automation.Language.VariableExpressionAst] -and
                    $left.VariablePath.UserPath -ieq 'togglePattern'
            }, $true))
            if ($togglePatternAssignments.Count -ne 1) {
                $offender = $togglePatternAssignments | Sort-Object { $_.Extent.StartOffset } |
                    ForEach-Object { "line $($_.Extent.StartLineNumber): $($_.Extent.Text)" } |
                    Select-Object -First 5
                throw "TogglePattern rebinding check failed: expected exactly one togglePattern assignment, found $($togglePatternAssignments.Count); $($offender -join ' | ')"
            }
            $togglePatternAssignment = $togglePatternAssignments[0]
            if (($togglePatternAssignment.Right.Extent.Text -replace '\s+', ' ').Trim() -cne
                '$force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)') {
                throw "Canonical togglePattern assignment check failed at line $($togglePatternAssignment.Extent.StartLineNumber): $($togglePatternAssignment.Extent.Text)"
            }

            $toggles = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.InvokeMemberExpressionAst]
            }, $true) | Where-Object {
                (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                    '$force.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()'
            })
            if ($toggles.Count -eq 0) { throw 'The first force Toggle() call was not found.' }
            $toggle = $toggles | Sort-Object { $_.Extent.StartOffset } | Select-Object -First 1

            $guards = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.IfStatementAst]
            }, $true) | Where-Object {
                $guard = $_
                $guard.Clauses.Count -eq 1 -and
                    $null -eq $guard.ElseClause -and
                    (($guard.Clauses[0].Item1.Extent.Text -replace '\s+', ' ').Trim() -ceq
                        '$togglePattern.Current.ToggleState -ne [System.Windows.Automation.ToggleState]::On') -and
                    ($guard.Clauses[0].Item2.FindAll({
                        param($node)
                        $node -is [System.Management.Automation.Language.ThrowStatementAst]
                    }, $true).Count -gt 0)
            })
            if ($guards.Count -ne 1) {
                throw 'Guard/throw check failed: the exact live ToggleState=On guard was not found (expected one clause, no else, and a throw).'
            }
            $guard = $guards[0]
            $guardThrows = @($guard.Clauses[0].Item2.Statements | Where-Object {
                $_ -is [System.Management.Automation.Language.ThrowStatementAst]
            })
            if ($guardThrows.Count -ne 1) {
                throw "Direct guard throw check failed at line $($guard.Extent.StartLineNumber): $($guard.Extent.Text)"
            }
            $ancestor = $guard.Parent
            while ($null -ne $ancestor -and $ancestor -ne $journey.Body) {
                if ($ancestor -isnot [System.Management.Automation.Language.PipelineAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.StatementBlockAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.NamedBlockAst]) {
                    throw "Guard liveness check failed at line $($guard.Extent.StartLineNumber): $($guard.Extent.Text)"
                }
                $ancestor = $ancestor.Parent
            }

            $ancestor = $togglePatternAssignment.Parent
            while ($null -ne $ancestor -and $ancestor -ne $journey.Body) {
                if ($ancestor -isnot [System.Management.Automation.Language.PipelineAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.StatementBlockAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.NamedBlockAst]) {
                    throw "TogglePattern assignment liveness check failed at line $($togglePatternAssignment.Extent.StartLineNumber): $($togglePatternAssignment.Extent.Text)"
                }
                $ancestor = $ancestor.Parent
            }
            if ($togglePatternAssignment.Extent.StartOffset -ge $guard.Extent.StartOffset) {
                throw "TogglePattern rebinding order check failed: assignment at line $($togglePatternAssignment.Extent.StartLineNumber) does not precede guard at line $($guard.Extent.StartLineNumber)."
            }

            $traps = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TrapStatementAst]
            }, $true))
            if ($traps.Count -ne 0) {
                $trap = $traps[0]
                throw "Trap rebinding check failed at line $($trap.Extent.StartLineNumber): $($trap.Extent.Text)"
            }
            $containingTry = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.TryStatementAst] -and
                    $node.Extent.StartOffset -le $guard.Extent.StartOffset -and
                    $node.Extent.EndOffset -ge $guard.Extent.EndOffset
            }, $true))
            if ($containingTry.Count -ne 0) {
                $tryNode = $containingTry[0]
                throw "Try/catch guard check failed at line $($tryNode.Extent.StartLineNumber): $($tryNode.Extent.Text)"
            }

            $sleeps = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Start-Sleep'
            }, $true) | Where-Object {
                (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                    'Start-Sleep -Milliseconds 1200'
            })
            if ($sleeps.Count -ne 1) {
                throw 'A live Start-Sleep -Milliseconds 1200 command was not found.'
            }
            $sleep = $sleeps[0]
            $ancestor = $sleep.Parent
            while ($null -ne $ancestor -and $ancestor -ne $journey.Body) {
                if ($ancestor -isnot [System.Management.Automation.Language.PipelineAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.StatementBlockAst] -and
                    $ancestor -isnot [System.Management.Automation.Language.NamedBlockAst]) {
                    throw 'The settle sleep is nested in a dead or conditional AST branch.'
                }
                $ancestor = $ancestor.Parent
            }

            $captures = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.CommandAst] -and
                    $node.GetCommandName() -ceq 'Save-DetailsScreenshot'
            }, $true) | Where-Object {
                (($_.Extent.Text -replace '\s+', ' ').Trim()) -ceq
                    "Save-DetailsScreenshot 'image-remove-confirm-dark'"
            })
            if ($captures.Count -ne 1) {
                throw "The image-remove-confirm-dark capture was not found."
            }
            $capture = $captures[0]

            if ($toggle.Extent.StartOffset -ge $guard.Extent.StartOffset) {
                throw 'The force Toggle() call must precede the ToggleState guard.'
            }
            if ($guard.Extent.StartOffset -ge $sleep.Extent.StartOffset) {
                throw 'The ToggleState guard must precede the settle sleep.'
            }
            if ($sleep.Extent.StartOffset -ge $capture.Extent.StartOffset) {
                throw 'The settle sleep must precede the dark image Remove capture.'
            }
            $terminators = @($journey.FindAll({
                param($node)
                $node -is [System.Management.Automation.Language.ReturnStatementAst] -or
                    $node -is [System.Management.Automation.Language.ThrowStatementAst] -or
                    $node -is [System.Management.Automation.Language.ExitStatementAst] -or
                    $node -is [System.Management.Automation.Language.BreakStatementAst] -or
                    $node -is [System.Management.Automation.Language.ContinueStatementAst]
            }, $true) | Where-Object {
                $_.Extent.StartOffset -lt $capture.Extent.StartOffset
            })
            $badTerminators = @($terminators | Where-Object {
                $node = $_
                if ($node -isnot [System.Management.Automation.Language.ThrowStatementAst]) { $true }
                else {
                    $allowedThrow = $false
                    foreach ($ifNode in @($journey.FindAll({
                        param($candidate)
                        $candidate -is [System.Management.Automation.Language.IfStatementAst]
                    }, $true))) {
                        foreach ($statement in $ifNode.Clauses[0].Item2.Statements) {
                            if ($statement -is [System.Management.Automation.Language.ThrowStatementAst] -and
                                $statement.Extent.StartOffset -eq $node.Extent.StartOffset) {
                                $allowedThrow = $true
                            }
                        }
                    }
                    -not $allowedThrow
                }
            })
            if ($badTerminators.Count -ne 0) {
                $bad = $badTerminators[0]
                throw "Preceding terminator check failed at line $($bad.Extent.StartLineNumber): $($bad.Extent.Text)"
            }
            """;

        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_HARNESS"] = HarnessSource.ExpandedSourcePath();
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(cancellation.Token);
        Assert.True(
            process.ExitCode == 0,
            $"PowerShell 5.1 harness AST validation failed:\n{await error}\n{await output}");
    }

    [Fact]
    public async Task NativeSmokeUsageExpectationsMatchTheLocalizedConsentText()
    {
        const string script = """
            $ErrorActionPreference = 'Stop'
            $tokens = $null
            $errors = $null
            $ast = [System.Management.Automation.Language.Parser]::ParseFile(
                $env:PODWIN_SMOKE_SCRIPT, [ref]$tokens, [ref]$errors)
            if ($errors.Count -ne 0) { throw "Parse failed: $($errors -join '; ')" }
            foreach ($name in 'Assert-ImageRemoveJourney', 'Assert-ImagePruneJourney') {
                $functions = @($ast.FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and
                        $node.Name -ieq $name
                }, $true))
                if ($functions.Count -ne 1) { throw "Expected one $name, found $($functions.Count)." }
                $comparisons = @($functions[0].FindAll({
                    param($node)
                    $node -is [System.Management.Automation.Language.BinaryExpressionAst] -and
                        $node.Operator -eq [System.Management.Automation.Language.TokenKind]::Cne -and
                        $node.Left.Extent.Text -ceq "(Read-ElementText (By-Id 'ConsentFieldValue2'))" -and
                        $node.Right -is [System.Management.Automation.Language.StringConstantExpressionAst]
                }, $true))
                if ($comparisons.Count -ne 1) {
                    throw "Expected one ConsentFieldValue2 -cne literal in $name, found $($comparisons.Count)."
                }
                "$name=$($comparisons[0].Right.Value)"
            }
            """;

        var start = new System.Diagnostics.ProcessStartInfo(Path.Combine(
            Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.Environment["PODWIN_SMOKE_SCRIPT"] = HarnessSource.ExpandedSourcePath();
        foreach (var argument in new[]
        {
            "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command", script
        })
            start.ArgumentList.Add(argument);

        using var process = System.Diagnostics.Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await process.WaitForExitAsync(cancellation.Token);
        var text = await output;
        Assert.True(process.ExitCode == 0,
            $"PowerShell 5.1 smoke AST extraction failed:\n{await error}\n{text}");
        var expected = text
            .Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts[1], StringComparer.Ordinal);

        var previousCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US");
            Inventory InventoryWith(int containers, string repository, string tag) => new(
                Enumerable.Range(1, containers)
                    .Select(index => new ContainerSummary(
                        $"container-{index}", "legacy", imageId, "exited", "", ""))
                    .ToArray(),
                [new(imageId, repository, tag, "1 MB")],
                DateTimeOffset.UtcNow);

            var used = InventoryWith(1, "smoke", "latest");
            var remove = ImageConsentText.Mutation(
                LocalizationTests.English, session, used,
                ImageMutationPlanner.CreateRemovePlan(used, [imageId]));
            var unused = InventoryWith(0, "<none>", "<none>");
            var prune = ImageConsentText.Mutation(
                LocalizationTests.English, session, unused,
                ImageMutationPlanner.CreatePrunePreview(unused));

            // Pinned literals keep an altered en-US resource from silently re-baselining the smoke.
            Assert.Equal("fedcba987654: In use by 1 container", remove.Fields[2].Value);
            Assert.Equal("fedcba987654: Not in use (0 containers)", prune.Fields[2].Value);
            Assert.Equal(remove.Fields[2].Value, expected["Assert-ImageRemoveJourney"]);
            Assert.Equal(prune.Fields[2].Value, expected["Assert-ImagePruneJourney"]);
        }
        finally
        {
            CultureInfo.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void ImageRemoveForceCheckBoxUsesStandardFluentGlyphDefaults()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImageMutationDialog.cs")
            .ReplaceLineEndings("\n");
        var initializerStart = source.IndexOf("force = new CheckBox", StringComparison.Ordinal);
        var initializerEnd = source.IndexOf("};", initializerStart, StringComparison.Ordinal);
        Assert.True(initializerStart >= 0 && initializerEnd > initializerStart);
        var initializer = source[initializerStart..(initializerEnd + 2)];

        Assert.Contains("IsChecked = false", initializer, StringComparison.Ordinal);
        Assert.Contains("AutomationProperties.SetAutomationId(force, \"ImageRemoveForce\")",
            source, StringComparison.Ordinal);
        foreach (var overrideName in new[]
                 {
                     "Style =", "Padding =", "Width =", "Height =", "MinWidth =", "MinHeight =",
                     "FontSize =", "Template ="
                 })
        {
            Assert.DoesNotContain(overrideName, initializer, StringComparison.Ordinal);
        }
        foreach (var overrideName in new[]
                 {
                     "Style", "Padding", "Width", "Height", "MinWidth", "MinHeight",
                     "FontSize", "Template"
                 })
        {
            var pattern = new System.Text.RegularExpressions.Regex(
                @"(?<!\w)force\." + overrideName + @"\s*=",
                System.Text.RegularExpressions.RegexOptions.CultureInvariant);
            Assert.DoesNotMatch(pattern, source);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(null, false)]
    public void ImageMutationDialogMapsForceFromCheckedState(bool? isChecked, bool expected)
    {
        Assert.Equal(expected, ImageMutationResultMapping.ForceSelected(isChecked));
    }

    private static Dictionary<string, string> Resources(string root, string locale) =>
        XDocument.Load(Path.Combine(root, locale, "Resources.resw"))
            .Root!.Elements("data")
            .ToDictionary(
                data => (string)data.Attribute("name")!,
                data => (string)data.Element("value")!);

    [Theory]
    [InlineData(ImageMutationErrorCodes.InUse, "ImagesMutationItemInUse")]
    [InlineData(ImageMutationErrorCodes.ImageNotFound, "ImagesMutationItemMissing")]
    [InlineData(ImageMutationErrorCodes.SessionNotFound, "ImagesMutationItemSessionMissing")]
    [InlineData(ImageMutationErrorCodes.MultipleReferences, "ImagesMutationItemMultipleReferences")]
    [InlineData("ImageRemovalConflict", "ImagesMutationItemFailed")]
    public async Task FailedMutationItemsUseLocalizedFailureNeverSuccess(string errorCode, string resourceKey)
    {
        var (model, row, inventory) = ReadyRemoveModel();

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => Task.FromResult(new ImageMutationExecutionResult(
                [new(imageId, ImageMutationItemStatus.Failed, errorCode)], false)),
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        var name = "fedcba987654 <none>:<none>";
        var expected = LocalizationTests.English.GetString(resourceKey).Replace("{0}", name);
        Assert.Equal(new(OutcomeSeverity.Error, "Image not removed", expected + " Inventory refreshed.", false),
            model.Outcome.Current);
    }

    [Fact]
    public async Task PartialFailurePruneHasOneRemovedAndOneFailureLine()
    {
        var secondId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var inventory = new Inventory(
            [],
            [
                new(imageId, "<none>", "<none>", "1 MB"),
                new(secondId, "<none>", "<none>", "2 MB")
            ],
            DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(LocalizationTests.English);
        model.SetMutationContext(inventory, session, capabilities);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.DanglingOnly = false;

        await model.MutateAsync(null, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => Task.FromResult(new ImageMutationExecutionResult(
                [
                    new(imageId, ImageMutationItemStatus.Succeeded),
                    new(secondId, ImageMutationItemStatus.Failed, "ImageRemovalConflict")
                ],
                false)),
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        // The title counts what was removed, so only the image that needs an explanation gets a line.
        Assert.Equal(OutcomeSeverity.Warning, model.Outcome.Severity);
        Assert.Equal("1 of 2 images removed", model.Outcome.Title);
        Assert.Matches("^[0-9a-f]{12} [^ ]+: removal failed. Inventory refreshed.$", model.Outcome.Message);
    }

    [Fact]
    public async Task CallerCancellationPropagatesWithoutReportingRemoved()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        using var cancellation = new CancellationTokenSource();
        var callerToken = cancellation.Token;
        var reads = 0;

        await Assert.ThrowsAsync<OperationCanceledException>(() =>
            model.MutateAsync(row, session, capabilities,
                (_, _) => Task.FromResult(new ImageMutationConsent(true)),
                (_, token) =>
                {
                    Assert.Equal(callerToken, token);
                    cancellation.Cancel();
                    throw new OperationCanceledException(callerToken);
                },
                _ => { reads++; return Task.FromResult(inventory); },
                callerToken));

        Assert.Equal(0, reads);
        Assert.False(model.Outcome.IsOpen);
    }

    [Fact]
    public void PruneConsentListsEveryPreviewedImageAndNeverUsesForce()
    {
        var secondId = "sha256:aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
        var inventory = new Inventory(
            [],
            [
                new(imageId, "<none>", "<none>", "1 MB"),
                new(secondId, "<none>", "<none>", "2 MB")
            ],
            DateTimeOffset.UtcNow);
        var plan = ImageMutationPlanner.CreatePrunePreview(inventory);

        var consent = ImageConsentText.Mutation(
            LocalizationTests.English, new(69, "UI smoke"), inventory, plan);

        Assert.Equal("<none>:<none> (aaaaaaaaaaaa)\n<none>:<none> (fedcba987654)",
            consent.Fields[0].Value.ReplaceLineEndings("\n"));
        Assert.Equal(
            "aaaaaaaaaaaa: Not in use (0 containers)\nfedcba987654: Not in use (0 containers)",
            consent.Fields[2].Value.ReplaceLineEndings("\n"));
        Assert.Equal("No", consent.Fields[3].Value);
        Assert.Equal("Cancel", consent.CloseButton);
        Assert.DoesNotContain("--force", consent.Explanation, StringComparison.Ordinal);
    }

    [Fact]
    public void ConnectedEligibleImageCanOpenRemoveConsent()
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        var inventory = new Inventory(
            [],
            [new(imageId, "smoke", "latest", "1 MB")],
            DateTimeOffset.UtcNow);
        model.SetMutationContext(
            inventory,
            new(69, "UI smoke"),
            new("3.0.4", null, null, 26300, RuntimeArchitecture.X64, RuntimeChannel.Direct));
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = true;

        var row = Assert.Single(model.Items);

        Assert.True(model.CanRemove(row));
    }

    [Fact]
    public async Task RemoveCancelDoesNotExecute()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        var confirms = 0;
        var executions = 0;
        var reads = 0;

        await model.MutateAsync(row, session, capabilities,
            (_, _) => { confirms++; return Task.FromResult(new ImageMutationConsent(false)); },
            (_, _) => { executions++; return Task.FromResult(Success(inventory)); },
            _ => { reads++; return Task.FromResult(inventory); },
            CancellationToken.None);

        Assert.Equal(1, confirms);
        Assert.Equal(0, executions);
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task PruneCancelDoesNotExecute()
    {
        var (model, inventory) = ReadyPruneModel();
        var executions = 0;

        await model.MutateAsync(null, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(false)),
            (_, _) => { executions++; return Task.FromResult(Success(inventory)); },
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        Assert.Equal(0, executions);
    }

    [Fact]
    public async Task UnusedRemoveDefaultsToNoForce()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        ImageMutationPlan? executed = null;

        await model.MutateAsync(row, session, capabilities,
            (prompt, _) =>
            {
                Assert.False(prompt.ShowForce);
                return Task.FromResult(new ImageMutationConsent(true));
            },
            (plan, _) =>
            {
                executed = plan;
                return Task.FromResult(Success(inventory));
            },
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        Assert.NotNull(executed);
        Assert.False(executed.Force);
    }

    // Found with real WSLc: it refuses to remove an image that has several tags, "referenced in multiple repositories", unless it is
    // forced. PodWin offered no way to do that. The review now names every tag and says what happens, and no choice leads into the refusal.
    [Fact]
    public async Task AnUnusedImageWithSeveralTagsIsRemovedWithForceAndTheReviewSaysSo()
    {
        var inventory = new Inventory([],
            [new(imageId, "smoke", "1.0", "1 MB"), new(imageId, "smoke", "latest", "1 MB")], DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(LocalizationTests.English);
        model.SetMutationContext(inventory, session, capabilities);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = true;
        ImageMutationPrompt? shown = null;
        ImageMutationPlan? executed = null;

        await model.MutateAsync(model.Items[0], session, capabilities,
            (prompt, _) => { shown = prompt; return Task.FromResult(new ImageMutationConsent(true)); },
            (plan, _) => { executed = plan; return Task.FromResult(Success(inventory)); },
            _ => Task.FromResult(new Inventory([], [], DateTimeOffset.UtcNow)),
            CancellationToken.None);

        Assert.NotNull(shown);
        Assert.False(shown.ShowForce);
        Assert.Contains("smoke:1.0 (fedcba987654), smoke:latest (fedcba987654)", shown.Content.Title, StringComparison.Ordinal);
        Assert.Equal("Yes (--force)", shown.Content.Fields[3].Value);
        Assert.Equal("Remove with force", shown.Content.PrimaryButton);
        Assert.Equal("Cancel", shown.Content.CloseButton);
        Assert.Equal(LocalizationTests.English.GetString("ImagesRemoveSeveralTagsExplanation"), shown.Content.Explanation);
        Assert.NotNull(executed);
        Assert.True(executed.Force);
        Assert.Equal(imageId, Assert.Single(executed.Targets).ImageId);
        Assert.Equal("Image removed", model.Outcome.Title);
    }

    // Several tags are no way around the protection of an image that a container uses.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnImageWithSeveralTagsThatIsInUseStillNeedsTheChoiceOfThePerson(bool force)
    {
        var inventory = new Inventory([new("container", "web", "smoke:latest", "exited", "Exited (0)", "")],
            [new(imageId, "smoke", "1.0", "1 MB"), new(imageId, "smoke", "latest", "1 MB")], DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(LocalizationTests.English);
        model.SetMutationContext(inventory, session, capabilities);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = true;
        ImageMutationPlan? executed = null;

        await model.MutateAsync(model.Items[0], session, capabilities,
            (prompt, _) =>
            {
                Assert.True(prompt.ShowForce);
                Assert.Equal("No", prompt.Content.Fields[3].Value);
                Assert.Equal("Remove image", prompt.Content.PrimaryButton);
                Assert.Equal(LocalizationTests.English.GetString("ImagesRemoveExplanationOne"), prompt.Content.Explanation);
                return Task.FromResult(new ImageMutationConsent(true, Force: force));
            },
            (plan, _) => { executed = plan; return Task.FromResult(Success(inventory)); },
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        Assert.NotNull(executed);
        Assert.Equal(force, executed.Force);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task InUseRemoveRequiresExplicitForceOptIn(bool force, bool usageUnknown)
    {
        var inventory = Inventory(
            [new(
                "container",
                "web",
                usageUnknown ? "missing/image:latest" : "smoke:latest",
                "running",
                "Up",
                "")],
            used: true);
        var (model, row) = ReadyModel(inventory);
        var runner = new FakeRunner();

        await model.MutateAsync(row, session, capabilities,
            (prompt, _) =>
            {
                Assert.True(prompt.ShowForce);
                return Task.FromResult(new ImageMutationConsent(true, Force: force));
            },
            async (plan, cancellation) =>
            {
                var target = Assert.Single(plan.Targets);
                Assert.Equal(usageUnknown, target.IsUsageUnknown);
                Assert.Equal(!usageUnknown, target.IsInUse);
                var portResult = await new WslcImageMutationPort(
                    runner, session, capabilities)
                    .RemoveImageAsync(target.ImageId, plan.Force, cancellation);
                return new ImageMutationExecutionResult(
                    [new(target.ImageId, portResult.Status, portResult.ErrorCode)], false);
            },
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        var expected = new List<string>
            { "--session", session.Name, "image", "remove", imageId, "--no-prune" };
        if (force)
            expected.Add("--force");
        var arguments = Assert.Single(runner.Arguments);
        Assert.Equal(expected, arguments);
        Assert.Equal(force ? 1 : 0, arguments.Count(argument => argument == "--force"));
        if (force)
        {
            Assert.Equal("Image removed", model.Outcome.Title);
        }
        else
        {
            AssertNotAttempted(model);
        }
    }

    [Fact]
    public async Task EmptyPrunePreviewShowsNothingToRemoveWithoutConsentOrExecution()
    {
        var inventory = new Inventory([], [], DateTimeOffset.UtcNow);
        var model = new ImagesViewModel(LocalizationTests.English);
        model.SetMutationContext(inventory, session, capabilities);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = false;
        var confirms = 0;
        var executions = 0;

        Assert.True(model.CanPruneImages);
        await model.MutateAsync(null, session, capabilities,
            (_, _) => { confirms++; return Task.FromResult(new ImageMutationConsent(true)); },
            (_, _) => { executions++; return Task.FromResult(Success(inventory)); },
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        Assert.Equal(0, confirms);
        Assert.Equal(0, executions);
        Assert.Equal(new(OutcomeSeverity.Informational, "Nothing to remove",
            "This removes only untagged images that no container uses, and there are none. " +
            "Remove a tagged image with the … menu in its row.", false), model.Outcome.Current);
    }

    [Fact]
    public async Task UnknownMutationOutcomeIsNeverReportedAsRemoved()
    {
        var (model, row, inventory) = ReadyRemoveModel();

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => Task.FromResult(new ImageMutationExecutionResult(
                [new(imageId, ImageMutationItemStatus.Unknown,
                    ImageMutationErrorCodes.UnknownRuntimeOutcome)], false)),
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        Assert.Equal("Result unknown", model.Outcome.Title);
        Assert.Contains("outcome unknown", model.Outcome.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CapabilityAndUnknownArchitectureGatesDisableRemoveAndPrune(bool unknownArchitecture)
    {
        var context = unknownArchitecture
            ? capabilities with { Architecture = RuntimeArchitecture.Unknown }
            : capabilities with { ClientVersion = "missing" };
        var (model, inventory) = ReadyPruneModel(context);

        Assert.All(model.Items, row => Assert.False(model.CanRemove(row)));
        Assert.False(model.CanPruneImages);
        Assert.NotEmpty(model.RemoveUnavailableReason(Assert.Single(model.Items)));
        Assert.NotEmpty(model.PruneUnavailableReason);
        Assert.NotEmpty(inventory.Images);
    }

    [Fact]
    public async Task StalePlanIsNotAttemptedAndInventoryIsReadAgain()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        var reads = 0;

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => throw new ImageMutationPlanStaleException(),
            _ => { reads++; return Task.FromResult(inventory); },
            CancellationToken.None);

        Assert.Equal(1, reads);
        AssertNotAttempted(model);
    }

    [Fact]
    public async Task InventoryChangeDuringConsentRefusesBeforeExecutionAndRereads()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        var changed = inventory with
        {
            Images = [new(imageId, "changed", "latest", "1 MB")]
        };
        var executions = 0;
        var reads = 0;

        await model.MutateAsync(row, session, capabilities,
            (_, _) =>
            {
                model.SetMutationContext(changed, session, capabilities);
                model.Apply(changed.Images, changed.Containers, changed.CapturedAt);
                return Task.FromResult(new ImageMutationConsent(true));
            },
            (_, _) => { executions++; return Task.FromResult(Success(changed)); },
            _ => { reads++; return Task.FromResult(changed); },
            CancellationToken.None);

        Assert.Equal(0, executions);
        Assert.Equal(1, reads);
        AssertNotAttempted(model);
    }

    [Fact]
    public async Task FailedRefreshReportsUnknownCurrentInventory()
    {
        var (model, row, inventory) = ReadyRemoveModel();

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => Task.FromResult(Success(inventory)),
            _ => throw new IOException("fake refresh failure"),
            CancellationToken.None);

        Assert.Equal(OutcomeSeverity.Warning, model.Outcome.Severity);
        Assert.Equal("Image removed. Inventory refresh failed.", model.Outcome.Title);
        Assert.True(model.Outcome.OffersRefresh);
        Assert.Equal(ContainerInventoryState.Stale, model.InventoryState);
    }

    [Fact]
    public async Task PreDispatchInUseRefusalIsHonestNotAttempted()
    {
        var (model, row, inventory) = ReadyRemoveModel();

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => throw new ImageMutationInUseException(),
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        AssertNotAttempted(model);
    }

    [Fact]
    public async Task PreDispatchConfirmationRefusalIsHonestNotAttempted()
    {
        var (model, row, inventory) = ReadyRemoveModel();

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => throw new ImageMutationConfirmationRequiredException("fake"),
            _ => Task.FromResult(inventory),
            CancellationToken.None);

        AssertNotAttempted(model);
    }

    [Fact]
    public async Task MutationRequiresReadyInventory()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        model.Apply(null);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            model.MutateAsync(row, session, capabilities,
                (_, _) => Task.FromResult(new ImageMutationConsent(true)),
                (_, _) => Task.FromResult(Success(inventory)),
                _ => Task.FromResult(inventory), CancellationToken.None));
    }

    [Fact]
    public async Task ReadyMutationToleratesOperationBusyDisablingRefresh()
    {
        var (model, row, inventory) = ReadyRemoveModel();
        model.CanRefresh = false;
        var executions = 0;

        await model.MutateAsync(row, session, capabilities,
            (_, _) => Task.FromResult(new ImageMutationConsent(true)),
            (_, _) => { executions++; return Task.FromResult(Success(inventory)); },
            _ => Task.FromResult(inventory), CancellationToken.None);

        Assert.Equal(1, executions);
    }

    [Fact]
    public void ImageMenuHandlersRestoreCurrentRowGuards()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ImagesPage.xaml.cs");

        Assert.Contains(
            """!ViewModel.CanRemove(row)""",
            source, StringComparison.Ordinal);
        Assert.Contains(
            """!ViewModel.CanUseIdentity(row))""",
            source, StringComparison.Ordinal);
    }

    private static (ImagesViewModel Model, ImageListItem Row, Inventory Inventory) ReadyRemoveModel()
    {
        var inventory = Inventory([]);
        var (model, row) = ReadyModel(inventory);
        return (model, row, inventory);
    }

    private static (ImagesViewModel Model, Inventory Inventory) ReadyPruneModel(
        RuntimeCapabilityContext? context = null)
    {
        var inventory = Inventory([]);
        var (model, _) = ReadyModel(inventory, context ?? capabilities);
        model.DanglingOnly = false;
        return (model, inventory);
    }

    private static (ImagesViewModel Model, ImageListItem Row) ReadyModel(
        Inventory inventory, RuntimeCapabilityContext? context = null)
    {
        var model = new ImagesViewModel(LocalizationTests.English);
        context ??= capabilities;
        model.SetMutationContext(inventory, session, context);
        model.Apply(inventory.Images, inventory.Containers, inventory.CapturedAt);
        model.CanRefresh = true;
        return (model, Assert.Single(model.Items));
    }

    private static Inventory Inventory(
        IReadOnlyList<ContainerSummary> containers, bool used = false) =>
        new(containers,
            [new(imageId, used ? "smoke" : "<none>", used ? "latest" : "<none>", "1 MB")],
            DateTimeOffset.UtcNow);

    private static ImageMutationExecutionResult Success(Inventory inventory) =>
        new([new(inventory.Images[0].Id, ImageMutationItemStatus.Succeeded)], false);

    private sealed class FakeRunner : ICommandRunner
    {
        public List<IReadOnlyList<string>> Arguments { get; } = [];

        public Task<CommandResult> RunAsync(
            IReadOnlyList<string> arguments, CancellationToken cancellationToken)
        {
            Arguments.Add(arguments.ToArray());
            if (!arguments.Contains("--force"))
                return Task.FromResult(new CommandResult(1, "", "image is in use"));
            return Task.FromResult(new CommandResult(0, $"Deleted: {imageId}\n", ""));
        }
    }

    private static void AssertNotAttempted(ImagesViewModel model)
    {
        Assert.Equal(OutcomeSeverity.Informational, model.Outcome.Severity);
        Assert.Equal("Image not removed", model.Outcome.Title);
        Assert.Contains("not attempted", model.Outcome.Message, StringComparison.Ordinal);
        Assert.False(model.Outcome.OffersRefresh);
    }
}
