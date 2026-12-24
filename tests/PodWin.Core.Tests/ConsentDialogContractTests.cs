using System.Text.RegularExpressions;
using System.Xml.Linq;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class ConsentDialogContractTests
{
    [Fact]
    public void InitialCloseFocusRetriesAfterTheButtonMaterializes()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var attempt = ExtractMethodBody(source, "private void Attempt()");
        var detach = ExtractMethodBody(source, "private void Detach()");
        var tracker = SourceTree.Read(
            @"src\PodWin.Presentation\ConsentDialogInitialFocusTracker.cs");

        Assert.Contains("dialog.LayoutUpdated += Dialog_LayoutUpdated;", source);
        Assert.Contains("Dialog_LayoutUpdated", source);
        Assert.Contains("var closeButton = FindCloseButton(current);", attempt);
        Assert.Contains(
            "focusTracker.Advance(focus, closeButton is not null)", attempt);
        Assert.Contains(
            "case ConsentDialogInitialFocusAction.FocusClose:", attempt);
        Assert.Contains("focusTracker.CompleteFocusAttempt(", attempt);
        Assert.Contains("closeButton.Focus(FocusState.Programmatic)", attempt);
        Assert.Contains("ConsentDialogInitialFocusPolicy.ShouldMoveToClose(", tracker);
        Assert.Contains("current.LayoutUpdated -= Dialog_LayoutUpdated;", detach);
    }

    [Fact]
    public void InitialFocusExpiryStartsOnlyAfterCloseReceivesFocus()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var opened = ExtractMethodBody(source,
            "private void Dialog_Opened(ContentDialog sender, ContentDialogOpenedEventArgs args)");
        var attempt = ExtractMethodBody(source, "private void Attempt()");

        Assert.DoesNotContain("expiryTimer.Start();", opened);
        var complete = attempt.IndexOf(
            "CompleteFocusAttempt(", StringComparison.Ordinal);
        var timerAfterComplete = attempt.IndexOf(
            "StartExpiryTimerIfNeeded();", complete, StringComparison.Ordinal);
        Assert.True(complete >= 0 && timerAfterComplete > complete);
    }

    [Fact]
    public void InitialFocusDetachStopsAndUnsubscribesExpiryTimer()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var detach = ExtractMethodBody(source, "private void Detach()");

        Assert.Contains("expiryTimer.Stop();", detach);
        Assert.Contains("expiryTimer.Tick -= ExpiryTimer_Tick;", detach);
    }

    [Fact]
    public void PresenterReassertsLateInitialFocusWithoutStealingUserInput()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");

        Assert.Contains("dialog.Opened += Dialog_Opened;", source);
        Assert.Contains("dialog.GotFocus += Dialog_GotFocus;", source);
        Assert.Contains("dialog.LosingFocus += Dialog_LosingFocus;", source);
        Assert.Contains("Dialog_PreviewKeyDown", source);
        Assert.Contains("Dialog_PointerPressed", source);
        Assert.Contains("ConsentDialogInitialFocusTracker", source);
        Assert.Contains("var action = focusTracker.Advance(", source);
        Assert.Contains("case ConsentDialogInitialFocusAction.Detach:", source);
        var tracker = SourceTree.Read(
            @"src\PodWin.Presentation\ConsentDialogInitialFocusTracker.cs");
        Assert.Contains(
            "ConsentDialogInitialFocusPolicy.ShouldMoveToClose(", tracker);
        var policy = SourceTree.Read(
            @"src\PodWin.Presentation\ConsentDialogInitialFocusPolicy.cs");
        Assert.Contains("elapsedSinceOpened < AbsoluteFocusExpiry", policy);
        Assert.Contains("focusTracker.UserInteracted();", source);
        Assert.Contains("Focus(FocusState.Programmatic)", source);
        Assert.DoesNotContain("?.Focus(FocusState.Programmatic) == true)", source);
    }

    // The sandbox trial review has a list, and UI Automation's Expand opens it with no key and no pointer press, which are the only
    // two things that the dialog counts as a person's. The list takes the focus, and a hold that reads that as a stray move gives
    // it back to Close, which closes the list. So an open control is classified first, before the focus is, and Close in focus
    // does not hide it.
    [Fact]
    public void AControlThatIsOpenInTheContentIsAPersonsAndTheFocusItTookIsNotPulledBack()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var classify = ExtractMethodBody(source,
            "private static ConsentDialogFocus ClassifyFocus(ContentDialog dialog)");
        var isOpen = ExtractMethodBody(source, "private static bool IsControlOpen(ContentDialog dialog)");
        var dropDown = ExtractMethodBody(source, "private static bool HasOpenDropDown(DependencyObject parent)");

        var open = classify.IndexOf("IsControlOpen(dialog)", StringComparison.Ordinal);
        var focused = classify.IndexOf("FocusManager.GetFocusedElement", StringComparison.Ordinal);
        Assert.True(open >= 0 && focused > open, "An open control is classified before the focus is read.");
        Assert.Contains("return ConsentDialogFocus.OpenControl;", classify);
        Assert.Contains("VisualTreeHelper.GetOpenPopupsForXamlRoot(dialog.XamlRoot)", isOpen);
        Assert.Contains("IsDescendantOrSelf(popup, content)", isOpen);
        Assert.Contains("HasOpenDropDown(content)", isOpen);
        Assert.Contains("ComboBox { IsDropDownOpen: true }", dropDown);
    }

    [Fact]
    public void CloseDefaultShowAsyncInstallsDialogScopedInitialCloseFocus()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var confirm = ExtractMethodBody(source,
            "public static async Task<bool> ConfirmAsync(");
        var core = ExtractMethodBody(source,
            "private static async Task<ContentDialogResult?> ShowAsyncCore(");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", confirm);
        Assert.Contains("ContentDialogPresentationKind.Consent", confirm);
        Assert.DoesNotContain("InitialCloseFocus", confirm);
        Assert.Matches(
            @"using var initialCloseFocus = ContentDialogInitialCloseFocusAttachment\.Attach\(\s*" +
            @"kind,\s*dialog\.DefaultButton == ContentDialogButton\.Close,\s*" +
            @"\(\) => InitialCloseFocus\.Attach\(dialog, cancellationToken\)\);",
            core);
        Assert.Contains("dialog.Opened += Dialog_Opened;", source);
        Assert.Contains("FindCloseButton(current)", source);
        Assert.DoesNotContain("VisualTreeHelper.GetParent(root)", source);
    }

    // Closed never fires for a dialog that never opens: another dialog stays open past the gate's wait, the presentation
    // can't show, the call is canceled, or ShowAsync throws. LayoutUpdated reaches every layout pass in the process, so a
    // description that only Closed releases keeps describing that dialog until PodWin exits.
    [Fact]
    public void TheConsentDescriptionIsReleasedOnEveryExitEvenWhenTheDialogNeverOpens()
    {
        var source = SourceTree.ReadCode(@"src\PodWin.App\ContentDialogPresenter.cs");
        var confirm = ExtractMethodBody(source,
            "public static async Task<bool> ConfirmAsync(");

        var attach = Regex.Match(confirm,
            @"\busing\s+var\s+\w+\s*=\s*ConsentDescription\.Attach\(dialog,\s*content\);");
        Assert.True(attach.Success,
            "ConfirmAsync must hold the ConsentDescription in a using declaration.");
        // At the top level of the method, so that it ends after the awaited show and also covers a failing prepare callback.
        var preceding = confirm[..attach.Index];
        Assert.Equal(1, preceding.Count(c => c == '{') - preceding.Count(c => c == '}'));
        var prepare = confirm.IndexOf("prepare?.Invoke(dialog);", StringComparison.Ordinal);
        var show = confirm.IndexOf("await ShowAsync(", StringComparison.Ordinal);
        Assert.True(attach.Index < prepare && prepare < show,
            "The using declaration comes before the caller's preparation and the awaited show.");

        var start = source.IndexOf("private sealed class ConsentDescription", StringComparison.Ordinal);
        var description = source[start..source.IndexOf(
            "private sealed class InitialCloseFocus", start, StringComparison.Ordinal)];
        Assert.Matches(@"class ConsentDescription\s*:\s*IDisposable", description);
        Assert.Matches(@"public void Dispose\(\)\s*=>\s*Unsubscribe\(\);", description);
        var unsubscribe = ExtractMethodBody(description, "private void Unsubscribe()");
        foreach (var handler in new[] { "Opened", "LayoutUpdated", "Closed" })
            Assert.Contains($"dialog.{handler} -= Dialog_{handler};", unsubscribe);
    }

    [Fact]
    public void SessionSetupKeepsItsExplicitNameFieldInitialFocus()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");
        var dialog = SourceTree.Read(@"src\PodWin.App\SessionSetupDialog.xaml.cs");
        var xaml = SourceTree.Read(@"src\PodWin.App\SessionSetupDialog.xaml");

        Assert.Contains("DefaultButton=\"Close\"", xaml);
        Assert.Matches(
            @"ContentDialogPresenter\.ShowAsync\(\s*dialog,\s*" +
            @"ContentDialogPresentationKind\.SessionSetup,\s*callbacks\.LifetimeToken\)",
            presenter);
        Assert.Contains(
            "SessionNameBox.Focus(FocusState.Programmatic);",
            dialog);
        Assert.Contains("Opened=\"Dialog_Opened\"", xaml);
    }

    [Theory]
    [InlineData("ImageMutationDialog.cs", ContentDialogPresentationKind.ImageMutation)]
    [InlineData("ContainerMutationDialog.cs", ContentDialogPresentationKind.ContainerMutation)]
    public void CloseDefaultMutationDialogsUsePresenterManagedInitialCloseFocus(
        string fileName, ContentDialogPresentationKind kind)
    {
        var dialog = SourceTree.Read(Path.Combine("src", "PodWin.App", fileName));
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var show = ExtractMethodBody(presenter,
            "private static async Task<ContentDialogResult?> ShowAsyncCore(");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", dialog);
        Assert.Contains(
            $"ContentDialogPresentationKind.{kind}",
            dialog);
        Assert.True(
            Regex.IsMatch(
                show,
                @"using var initialCloseFocus = ContentDialogInitialCloseFocusAttachment\.Attach\(\s*" +
                @"kind,\s*dialog\.DefaultButton == ContentDialogButton\.Close,\s*" +
                @"\(\) => InitialCloseFocus\.Attach\(dialog, cancellationToken\)\);"),
            $"{fileName}: a ShowAsync consent or mutation dialog with DefaultButton.Close " +
            "must attach the presenter's InitialCloseFocus tracker.");
        Assert.DoesNotContain("Task.Delay(50)", dialog);
        Assert.DoesNotContain("FocusClose(", dialog);
    }

    [Theory]
    [InlineData(ContentDialogPresentationKind.Standard, false)]
    [InlineData(ContentDialogPresentationKind.Consent, true)]
    [InlineData(ContentDialogPresentationKind.ContainerMutation, true)]
    [InlineData(ContentDialogPresentationKind.ImageMutation, true)]
    [InlineData(ContentDialogPresentationKind.SessionSetup, false)]
    public void PresenterPolicyAttachesInitialCloseFocusOnlyWhenExplicitlyRequested(
        ContentDialogPresentationKind kind, bool expected)
    {
        var attachCount = 0;
        var disposable = new TestDisposable();

        var actual = ContentDialogInitialCloseFocusAttachment.Attach(
            kind, closeIsDefault: true, () =>
            {
                attachCount++;
                return disposable;
            });

        Assert.Equal(expected ? 1 : 0, attachCount);
        Assert.Same(expected ? disposable : null, actual);
    }

    [Fact]
    public void PresenterPolicyRequiresAnOptedInCloseDefaultDialog()
    {
        var attachCount = 0;

        var result = ContentDialogInitialCloseFocusAttachment.Attach(
            ContentDialogPresentationKind.Consent,
            closeIsDefault: false,
            () =>
            {
                attachCount++;
                return new TestDisposable();
            });

        Assert.Null(result);
        Assert.Equal(0, attachCount);
    }

    [Fact]
    public void ConfirmAsyncDefaultsToCloseAndFollowsTheXamlRootTheme()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");

        Assert.Contains("DefaultButton = ContentDialogButton.Close", source);
        Assert.Contains("RequestedTheme = DialogTheme.Of(xamlRoot)", source);
        Assert.Contains("Content = ConsentLayout.Build(content)", source);
        Assert.Contains("AutomationProperties.SetName(dialog, content.Title)", source);
        Assert.Matches(
            @"await ShowAsync\(\s*dialog,\s*ContentDialogPresentationKind\.Consent,\s*" +
            @"cancellationToken\)\s*==\s*ContentDialogResult\.Primary",
            source);
        // A default string title wraps only at word boundaries, so a long unbroken session name would clip mid-token.
        Assert.Matches(@"Title = content\.Tone == ConsentTone\.Caution\s*\?\s*new ConsentDialogTitle\(content\.Title\)\s*:\s*new TextBlock \{ Text = content\.Title, TextWrapping = TextWrapping\.Wrap \}", source);
    }

    [Fact]
    public void ConfirmationDialogsMergeNeutralButtonResourcesAfterThemeApplication()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var applyTheme = source.IndexOf("DialogTheme.Apply(dialog, xamlRoot);", StringComparison.Ordinal);
        var applyResources = source.IndexOf("ApplyConfirmationButtonResources(dialog);", StringComparison.Ordinal);
        var show = source.IndexOf("return await dialog.ShowAsync();", StringComparison.Ordinal);

        Assert.True(applyTheme >= 0 && applyResources > applyTheme && show > applyResources);
        Assert.Contains("dialog.DefaultButton != ContentDialogButton.Close", source);
        Assert.Contains("string.IsNullOrWhiteSpace(dialog.PrimaryButtonText)", source);
        Assert.Contains("dialog.Resources.MergedDictionaries.Add", source);
        Assert.Contains("ms-appx:///Styles/ConsentDialogResources.xaml", source);
        Assert.DoesNotContain("CloseButtonStyle", source);

        var pullImage = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var pullStart = pullImage.IndexOf("private async Task PullImageAsync()", StringComparison.Ordinal);
        var pullEnd = pullImage.IndexOf("\n    private ", pullStart + 1, StringComparison.Ordinal);
        var pull = pullImage[pullStart..(pullEnd < 0 ? pullImage.Length : pullEnd)];
        Assert.Contains("DefaultButton = ContentDialogButton.Close", pull);
        Assert.Contains("ContentDialogPresenter.ShowAsync(dialog, token)", pull);
    }

    [Fact]
    public void ShowAsyncCoreNeutralizesCloseDefaultDialogsWithoutRequiringAPrimaryButton()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var core = ExtractMethodBody(source,
            "private static async Task<ContentDialogResult?> ShowAsyncCore(");
        var applyStart = source.IndexOf("    private static void ApplyConfirmationButtonResources(",
            StringComparison.Ordinal);
        var applyEnd = source.IndexOf("    private static async Task BeforeShowAsync(", applyStart,
            StringComparison.Ordinal);
        var apply = source[applyStart..applyEnd];

        Assert.Contains("DialogTheme.Apply(dialog, xamlRoot);", core);
        Assert.Contains("ApplyConfirmationButtonResources(dialog);", core);
        Assert.Contains("dialog.DefaultButton != ContentDialogButton.Close", apply);
        Assert.DoesNotContain("PrimaryButtonText", apply);

        var theme = core.IndexOf("DialogTheme.Apply(dialog, xamlRoot);", StringComparison.Ordinal);
        var neutral = core.IndexOf("ApplyConfirmationButtonResources(dialog);", StringComparison.Ordinal);
        var beforeShow = core.IndexOf("beforeShow?.Invoke();", StringComparison.Ordinal);
        var show = core.IndexOf("await dialog.ShowAsync();", StringComparison.Ordinal);
        Assert.True(theme >= 0 && neutral > theme,
            "ShowAsyncCore must call DialogTheme.Apply before ApplyConfirmationButtonResources(dialog).");
        Assert.True(neutral >= 0 && beforeShow > neutral,
            "ShowAsyncCore must call ApplyConfirmationButtonResources(dialog) before beforeShow?.Invoke().");
        Assert.True(beforeShow >= 0 && show > beforeShow,
            "ShowAsyncCore must call beforeShow?.Invoke() before await dialog.ShowAsync().");
    }

    [Fact]
    public void ShowOwnedAsyncNeutralizesOnlyPrimarylessCloseDefaultDialogs()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var owned = ExtractMethodBody(source,
            "public static async Task<bool> ShowOwnedAsync<T>(");

        Assert.Contains("DialogTheme.Apply(dialog, xamlRoot);", owned);
        Assert.Matches(
            @"if \(string\.IsNullOrWhiteSpace\(dialog\.PrimaryButtonText\)\)\s*" +
            @"ApplyConfirmationButtonResources\(dialog\);",
            owned);

        var theme = owned.IndexOf("DialogTheme.Apply(dialog, xamlRoot);", StringComparison.Ordinal);
        var prepare = owned.IndexOf("prepare?.Invoke(dialog);", StringComparison.Ordinal);
        var neutral = owned.IndexOf("ApplyConfirmationButtonResources(dialog);", StringComparison.Ordinal);
        var show = owned.IndexOf("await dialog.ShowAsync();", StringComparison.Ordinal);
        Assert.True(theme >= 0 && prepare > theme,
            "ShowOwnedAsync must call DialogTheme.Apply before prepare?.Invoke(dialog).");
        Assert.True(prepare >= 0 && neutral > prepare,
            "ShowOwnedAsync must call prepare?.Invoke(dialog) before ApplyConfirmationButtonResources(dialog).");
        Assert.True(neutral >= 0 && show > neutral,
            "ShowOwnedAsync must call ApplyConfirmationButtonResources(dialog) before await dialog.ShowAsync().");
    }

    // The dialog of Load archive is shown for its owner, and WinUI gives the first focus to the scrolling area of its content when it
    // opens. So the presenter holds the focus on Cancel for it, as it does for a consent, but only for a dialog that is shown with a
    // kind that asks for it and has Cancel as its default. The kind of every other owned dialog is Standard.
    [Fact]
    public void ShowOwnedAsyncHoldsTheFocusOnCancelOnlyForADialogOfAKindThatAsksForIt()
    {
        var source = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var owned = ExtractMethodBody(source,
            "public static async Task<bool> ShowOwnedAsync<T>(");

        Assert.Matches(
            @"public static async Task<bool> ShowOwnedAsync<T>\([^{]*bool givesResult = false,\s*" +
            @"ContentDialogPresentationKind kind = ContentDialogPresentationKind\.Standard\)",
            source);
        Assert.Matches(
            @"using var initialCloseFocus = ContentDialogInitialCloseFocusAttachment\.Attach\(\s*" +
            @"kind,\s*dialog\.DefaultButton == ContentDialogButton\.Close,\s*" +
            @"\(\) => InitialCloseFocus\.Attach\(dialog, cancellationToken\)\);",
            owned);
        // The hold is in place before the dialog opens, because the first focus is given when it does.
        Assert.True(
            owned.IndexOf("using var initialCloseFocus", StringComparison.Ordinal) is var attach and > 0 &&
            attach < owned.IndexOf("await dialog.ShowAsync();", StringComparison.Ordinal),
            "ShowOwnedAsync attaches the hold of the focus before it opens the dialog.");
    }

    [Fact]
    public void SessionEventsDialogOwnsNeutralButtonResourcesWithoutChangingShowOwnedCallers()
    {
        var dialog = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "SessionEventsDialog.xaml"));
        var neutralResources = dialog.Root!.Descendants()
            .Single(element => element.Name.LocalName == "ResourceDictionary" &&
                (string?)element.Attribute("Source") ==
                    "ms-appx:///Styles/ConsentDialogResources.xaml");

        Assert.Contains(neutralResources.Ancestors(), element =>
            element.Name.LocalName == "ContentDialog.Resources");
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var owned = ExtractMethodBody(presenter,
            "public static async Task<bool> ShowOwnedAsync<T>(");
        Assert.Matches(
            @"if \(string\.IsNullOrWhiteSpace\(dialog\.PrimaryButtonText\)\)\s*" +
            @"ApplyConfirmationButtonResources\(dialog\);",
            owned);
        Assert.DoesNotContain("SessionEventsDialog", presenter);
    }

    [Fact]
    public void RestartFailureDialogUsesADecorativeCriticalErrorIconBesideAccessibleMessage()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var report = ExtractMethodBody(source,
            "async Task DirectUpdates.IUpdateConsent.ReportRestartFailedAsync(");
        var contentSource = SourceTree.Read(@"src\PodWin.App\RestartFailureDialogContent.xaml.cs");
        var constructor = ExtractMethodBody(contentSource,
            "public RestartFailureDialogContent(string message)");
        var content = XDocument.Parse(
            SourceTree.Read(@"src\PodWin.App\RestartFailureDialogContent.xaml"));
        var layout = content.Root!;
        var grid = Assert.Single(layout.Descendants(),
            element => element.Name.LocalName == "Grid" &&
                element.Attribute("ColumnSpacing") is not null);
        var icon = Assert.Single(layout.Descendants(),
            element => element.Name.LocalName == "FontIcon");
        var message = Assert.Single(layout.Descendants(),
            element => element.Name.LocalName == "TextBlock");

        Assert.Contains("Content = new RestartFailureDialogContent(", report);
        Assert.Equal("\uEA39", (string?)icon.Attribute("Glyph"));
        Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("{ThemeResource SystemFillColorCriticalBrush}",
            (string?)icon.Attribute("Foreground"));
        Assert.Equal("{StaticResource PodWinSettingsIconSize}", (string?)icon.Attribute("FontSize"));
        Assert.Equal("Content", (string?)message.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("{StaticResource PodWinSpaceSmall}", (string?)grid.Attribute("ColumnSpacing"));

        Assert.Contains("MessageText.Text = message;", constructor);
        Assert.Contains(
            "var message = strings.GetString(\"ShellUpdateRestartFailedMessage\");",
            report);
        Assert.Contains("Content = new RestartFailureDialogContent(message),", report);
        Assert.Contains("DefaultButton = ContentDialogButton.Close", report);
        Assert.DoesNotContain("ContentDialogButton.Primary", report);
        Assert.DoesNotContain("PrimaryButtonText", report);
        Assert.DoesNotContain("CloseButtonStyle", report);
    }

    [Fact]
    public void RestartFailureDialogExposesItsMessageAsTheAccessibleDescription()
    {
        var source = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var report = ExtractMethodBody(source,
            "async Task DirectUpdates.IUpdateConsent.ReportRestartFailedAsync(");

        Assert.Contains(
            "var message = strings.GetString(\"ShellUpdateRestartFailedMessage\");",
            report);
        Assert.Contains("Content = new RestartFailureDialogContent(message)", report);
        Assert.Contains("AutomationProperties.SetFullDescription(dialog, message);", report);
        Assert.True(
            report.IndexOf("AutomationProperties.SetFullDescription(dialog, message);",
                StringComparison.Ordinal) <
            report.IndexOf("await ContentDialogPresenter.ShowAsync(dialog, cancellationToken);",
                StringComparison.Ordinal),
            "The restart failure description must be set before the dialog is shown.");
        Assert.Contains("DefaultButton = ContentDialogButton.Close", report);
        Assert.DoesNotContain("ContentDialogButton.Primary", report);
        Assert.DoesNotContain("PrimaryButtonText", report);
    }

    [Fact]
    public void ConfirmationButtonOverridesAliasEveryAccentStateToStandardButtonResources()
    {
        var ns = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var document = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "Styles", "ConsentDialogResources.xaml"));
        var dictionaries = document.Descendants()
            .Single(element => element.Name.LocalName == "ResourceDictionary.ThemeDictionaries")
            .Elements().ToArray();
        Assert.Equal(["Default", "Light", "HighContrast"],
            dictionaries.Select(dictionary => (string?)dictionary.Attribute(ns + "Key")));

        var mappings = new[]
        {
            ("AccentButtonBackground", "ButtonBackground"),
            ("AccentButtonBackgroundPointerOver", "ButtonBackgroundPointerOver"),
            ("AccentButtonBackgroundPressed", "ButtonBackgroundPressed"),
            ("AccentButtonBackgroundDisabled", "ButtonBackgroundDisabled"),
            ("AccentButtonForeground", "ButtonForeground"),
            ("AccentButtonForegroundPointerOver", "ButtonForegroundPointerOver"),
            ("AccentButtonForegroundPressed", "ButtonForegroundPressed"),
            ("AccentButtonForegroundDisabled", "ButtonForegroundDisabled"),
            ("AccentButtonBorderBrush", "ButtonBorderBrush"),
            ("AccentButtonBorderBrushPointerOver", "ButtonBorderBrushPointerOver"),
            ("AccentButtonBorderBrushPressed", "ButtonBorderBrushPressed"),
            ("AccentButtonBorderBrushDisabled", "ButtonBorderBrushDisabled"),
        };
        foreach (var dictionary in dictionaries)
        {
            var actual = dictionary.Elements().Select(element =>
                ((string?)element.Attribute(ns + "Key"), (string?)element.Attribute("ResourceKey"))).ToArray();
            Assert.Equal(mappings.Length, actual.Length);
            for (var index = 0; index < mappings.Length; index++)
                Assert.Equal(mappings[index], actual[index]);
        }
    }

    [Fact]
    public void CautionTitleUsesAThemeAwareWarningGlyphAndWrappingText()
    {
        var title = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ConsentDialogTitle.xaml")).Root!;
        var icon = Assert.Single(title.Descendants(), element => element.Name.LocalName == "FontIcon");
        var text = Assert.Single(title.Descendants(), element => element.Name.LocalName == "TextBlock");

        Assert.Null(title.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("ConsentCautionTitle", (string?)text.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("\uE7BA", (string?)icon.Attribute("Glyph"));
        Assert.Equal("16", (string?)icon.Attribute("FontSize"));
        Assert.Equal("Raw", (string?)icon.Attribute("AutomationProperties.AccessibilityView"));
        Assert.Equal("{ThemeResource SystemFillColorCautionBrush}", (string?)icon.Attribute("Foreground"));
        Assert.Equal("Wrap", (string?)text.Attribute("TextWrapping"));
    }

    [Fact]
    public void ConsentLayoutSeparatesScopeFromExplanationWithThemeStyles()
    {
        // ColumnDefinition widths are grid geometry, not fixed dialog sizes, so they are excluded from the width check.
        var layout = string.Concat(
            SourceTree.Read(@"src\PodWin.App\ConsentLayout.cs"),
            SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml"),
            SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml.cs"));
        var withoutGrid = Regex.Replace(layout, @"<ColumnDefinition[^>]*/>", string.Empty);

        Assert.Contains("ConsentFieldLabel", layout);
        Assert.Contains("ConsentFieldValue", layout);
        Assert.Contains("ConsentExplanation", layout);
        Assert.Contains("SetLabeledBy", layout);
        Assert.Contains("ConsentFieldMonospaceValueWellStyle", layout);
        Assert.Contains("PodWinValueWellStyle", layout);
        Assert.Contains("new Border", layout);
        Assert.Contains("Child = value", layout);
        Assert.Contains("Grid.SetRow(valueContainer, n)", layout);
        Assert.Contains("Grid.SetColumn(valueContainer, 1)", layout);
        // Without an explicit name, LabeledBy makes the value's UIA name the label text.
        Assert.Contains("AutomationProperties.SetName(value, field.Value);", layout);
        Assert.Contains("PodWinDescriptionStyle", layout);
        Assert.Contains("ScrollViewer", layout);
        Assert.DoesNotContain("Brush", layout);
        Assert.DoesNotContain("Colors.", layout);
        Assert.DoesNotContain("Application.Current", layout);
        Assert.DoesNotMatch(@"\bWidth\s*=", withoutGrid);
    }

    [Fact]
    public void ConsentLayoutScrollsSharedContentAndKeepsAKeyboardReachableName()
    {
        var xaml = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var document = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ConsentLayoutView.xaml"));
        var scroll = Assert.Single(document.Descendants(), element => element.Name.LocalName == "ScrollViewer");

        Assert.Same(document.Root, scroll.Parent);
        Assert.Equal("ConsentContentScroll", (string?)scroll.Attribute(xaml + "Uid"));
        Assert.Equal("ConsentContentScroll",
            (string?)scroll.Attribute("AutomationProperties.AutomationId"));
        Assert.Equal("True", (string?)scroll.Attribute("IsTabStop"));
        Assert.Equal("Auto", (string?)scroll.Attribute("VerticalScrollBarVisibility"));
        Assert.Contains(scroll.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "RootPanel");

        foreach (var language in new[] { "en-US", "es-ES", "fr-FR", "ja-JP", "de-DE" })
        {
            var resources = XDocument.Load(Path.Combine(
                SourceTree.Root(), "src", "PodWin.App", "Strings", language, "Resources.resw"));
            var name = resources.Root!.Elements("data").Single(element =>
                (string?)element.Attribute("name") == "ConsentContentScroll.AutomationProperties.Name")
                .Element("value")?.Value;
            Assert.False(string.IsNullOrWhiteSpace(name));
        }
    }

    // The gate measures the end of the text, whatever that is: the last element of the layout, chosen by its place and not by
    // its name. A gate that measured the end of the list of hosts would open before the sentence about data was in view.
    [Fact]
    public void TheGateMeasuresTheLastElementOfTheLayoutAndThatElementIsTheExplanation()
    {
        var xaml = XNamespace.Get("http://schemas.microsoft.com/winfx/2006/xaml");
        var document = XDocument.Load(Path.Combine(
            SourceTree.Root(), "src", "PodWin.App", "ConsentLayoutView.xaml"));
        var panel = Assert.Single(document.Descendants(), element =>
            (string?)element.Attribute(xaml + "Name") == "RootPanel");
        var last = panel.Elements().Last();

        Assert.Equal("ExplanationText", (string?)last.Attribute(xaml + "Name"));
        Assert.Equal("ConsentExplanation", (string?)last.Attribute("AutomationProperties.AutomationId"));
        Assert.Contains(
            "internal FrameworkElement EndOfText => (FrameworkElement)RootPanel.Children[RootPanel.Children.Count - 1];",
            SourceTree.Read(@"src\PodWin.App\ConsentLayoutView.xaml.cs"), StringComparison.Ordinal);
        // The layout removes parts that a dialog does not have. A control that a caller brings (the choice of a shell) goes in front
        // of the explanation, so that nothing is added after it and the explanation stays the last element.
        var code = SourceTree.ReadCode(@"src\PodWin.App\ConsentLayoutView.xaml.cs");
        Assert.DoesNotMatch(@"RootPanel\.Children\.Add\(", code);
        foreach (Match insert in Regex.Matches(code, @"RootPanel\.Children\.Insert\((?<at>[^,]+),"))
            Assert.Equal("RootPanel.Children.IndexOf(ExplanationText)", insert.Groups["at"].Value.Trim());
    }

    // The part of the gate that WinUI has to run: a text that asks to be read but has no end to measure is not left without a
    // gate. It keeps its primary button off, so that only Cancel is left.
    [Fact]
    public void ATextThatAsksToBeReadButHasNoEndToMeasureKeepsItsPrimaryButtonOff()
    {
        var code = SourceTree.ReadCode(@"src\PodWin.App\ConsentReadToEnd.cs");
        var start = code.IndexOf("public static ConsentReadToEnd? AttachIfRequired(", StringComparison.Ordinal);
        Assert.True(start >= 0, "AttachIfRequired was not found.");
        var attach = code[start..code.IndexOf("public void Dispose()", start, StringComparison.Ordinal)];

        Assert.Contains("ConsentReadGating.Decide(content, view is not null)", attach, StringComparison.Ordinal);
        Assert.Matches(
            @"case ConsentReadGateMode\.Closed:\s*dialog\.IsPrimaryButtonEnabled\s*=\s*false;\s*return null;", attach);
        Assert.Matches(
            @"case ConsentReadGateMode\.Measured:\s*return new ConsentReadToEnd\(dialog, view!, content\);", attach);
    }

    // A content dialog never scrolls its content, and the consent view scrolls itself only when its parent gives it a height
    // that ends. A vertical StackPanel does not: it gave the view all the height that it asked for, so at large text the review
    // of a sandbox trial cut off its command, limits and explanation with nothing to scroll to them, and the two removal
    // dialogs could do the same. The panel gives each control its own height and the view the rest.
    [Fact]
    public void AControlBesideTheConsentViewNeverTakesTheLimitOnItsHeightAway()
    {
        var panel = SourceTree.ReadCode(@"src\PodWin.App\ConsentLayout.cs");

        Assert.Matches(@"class ConsentPanel\s*:\s*Grid\b", panel);
        Assert.DoesNotContain("StackPanel", panel);
        Assert.Equal(1, Regex.Count(panel, @"GridUnitType\.Star"));
        Assert.Matches(@"Add\(ConsentLayout\.Build\(content\),\s*new GridLength\(1,\s*GridUnitType\.Star\)\)", panel);
        Assert.Matches(@"Add\(above,\s*GridLength\.Auto\)", panel);
        Assert.Matches(@"Add\(control,\s*GridLength\.Auto\)", panel);
        // The row and the place in the Tab order belong to the view, so a new view takes both of the old one.
        var show = ExtractMethodBody(panel, "public void Show(ConsentContent content)");
        Assert.Contains("SetRow(view, viewRow);", show);
        Assert.Contains("Children[viewIndex] = view;", show);

        foreach (var path in new[]
                 {
                     @"src\PodWin.App\HumanSandboxTrialReview.cs", @"src\PodWin.App\ImageMutationDialog.cs",
                     @"src\PodWin.App\ContainerMutationDialog.cs"
                 })
        {
            var code = SourceTree.ReadCode(path);
            Assert.Contains("ConsentLayout.Around(", code);
            Assert.DoesNotContain("StackPanel", code);
            Assert.DoesNotContain("ConsentLayout.Build(", code);
        }
        // Everything else puts the view straight into its dialog, as the content of the dialog with nothing beside it. A control that
        // belongs with the view goes into the view: the shell choice of the Open shell review sits between the facts and the
        // explanation, inside the part that scrolls.
        var builders = Directory.EnumerateFiles(
                Path.Combine(SourceTree.Root(), "src", "PodWin.App"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains(@"\obj\", StringComparison.Ordinal) &&
                !path.Contains(@"\bin\", StringComparison.Ordinal))
            .Where(path => Regex.IsMatch(
                SourceTree.StripCommentsAndLiterals(File.ReadAllText(path)), @"\bConsentLayout\.Build\("))
            .OrderBy(path => Path.GetFileName(path), StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            ["ConsentLayout.cs", "ContentDialogPresenter.cs", "ShellReviewDialog.cs"],
            builders.Select(path => Path.GetFileName(path)!).ToArray());
        foreach (var path in builders.Where(path => Path.GetFileName(path) != "ConsentLayout.cs"))
        {
            var code = SourceTree.StripCommentsAndLiterals(File.ReadAllText(path));
            Assert.Matches(@"Content\s*=\s*ConsentLayout\.Build\(", code);
            Assert.DoesNotContain("StackPanel", code);
        }
    }

    [Fact]
    public void ConsentCallersUseTheSharedHelper()
    {
        var mainWindow = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var networks = SourceTree.Read(@"src\PodWin.App\NetworksPage.xaml.cs");
        var sandbox = SourceTree.Read(@"src\PodWin.App\AgentSandboxes\WinUiSandboxConsent.cs");

        Assert.Contains("SessionConsentText.ConnectOrSwitch(", mainWindow);
        Assert.Contains("SessionConsentText.NetworkRead(", networks);
        Assert.Matches(@"ContentDialogPresenter\.ConfirmAsync\(\s*XamlRoot,", networks);
        Assert.Matches(@"ContentDialogPresenter\.ConfirmAsync\(\s*xamlRoot,", sandbox);
        Assert.DoesNotContain("new ContentDialog", sandbox);
        Assert.DoesNotContain("ScrollViewer", sandbox);
    }

    [Fact]
    public void EveryDialogAwaitsTheRegisteredBeforeShowHookAfterEnteringTheGate()
    {
        var presenter = SourceTree.Read(@"src\PodWin.App\ContentDialogPresenter.cs");
        var owned = Regex.Match(presenter,
            @"var shown = await gate\.ShowOwnedAsync\(create, async dialog =>\s*\{(?<body>.*?)\}, cancellationToken\);",
            RegexOptions.Singleline);
        var regular = Regex.Match(presenter,
            @"if \(!await gate\.TryEnterAsync\(cancellationToken\)\).*?try\s*\{(?<body>.*?)\}\s*finally\s*\{(?<cleanup>.*?)gate\.Exit\(\);",
            RegexOptions.Singleline);

        Assert.True(owned.Success);
        Assert.True(regular.Success);
        Assert.Contains("RegisterBeforeShow", presenter);
        Assert.Contains("await gate.TryEnterAsync(cancellationToken)", presenter);
        var gate = SourceTree.Read(@"src\PodWin.Presentation\DialogGate.cs");
        Assert.Contains("await TryEnterAsync(cancellationToken)", gate);
        Assert.Contains("await WaitForExitAsync(cancellationToken)", gate);
        Assert.Contains("await BeforeShowAsync(xamlRoot, cancellationToken);", owned.Groups["body"].Value);
        Assert.Contains("await BeforeShowAsync(xamlRoot, cancellationToken);", regular.Groups["body"].Value);
        Assert.Contains("active?.Dispose();", regular.Groups["cleanup"].Value);
        Assert.True(
            owned.Groups["body"].Value.IndexOf("await BeforeShowAsync", StringComparison.Ordinal) <
            owned.Groups["body"].Value.IndexOf("await dialog.ShowAsync()", StringComparison.Ordinal));
        Assert.True(
            regular.Groups["body"].Value.IndexOf("await BeforeShowAsync", StringComparison.Ordinal) <
            regular.Groups["body"].Value.IndexOf("await dialog.ShowAsync()", StringComparison.Ordinal));
    }

    [Fact]
    public void MainWindowRegistersAOneTickBoundedSessionFlyoutDismissal()
    {
        var mainWindow = SourceTree.Read(@"src\PodWin.App\MainWindow.xaml.cs");
        var presenter = SourceTree.Read(@"src\PodWin.App\Shell\SessionFlyoutPresenter.cs");

        Assert.Matches(
            @"ContentDialogPresenter\.RegisterBeforeShow\(root, sessionFlyout\.DismissAsync\);",
            mainWindow);
        Assert.Contains("public async Task DismissAsync(CancellationToken cancellationToken)", presenter);
        Assert.Contains("parts.Flyout.IsOpen", presenter);
        Assert.Contains("parts.Flyout.Closed +=", presenter);
        Assert.Contains("parts.Flyout.AreOpenCloseAnimationsEnabled = false;", presenter);
        Assert.Matches(@"CancelAfter\(TimeSpan\.FromMilliseconds\(500\)\);", presenter);
        Assert.Contains("parts.Flyout.Hide();", presenter);
        Assert.Contains("await closed.Task.WaitAsync", presenter);
        Assert.Contains("parts.Flyout.Closed -=", presenter);
        Assert.Contains("DispatcherQueuePriority.Low", presenter);
    }

    private sealed class TestDisposable : IDisposable
    {
        public void Dispose()
        {
        }
    }

    private static string ExtractMethodBody(string source, string signature)
    {
        var signatureIndex = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(signatureIndex >= 0,
            $"Consent dialog source must contain the {signature.Trim()} method or constructor.");
        var openBrace = source.IndexOf('{', signatureIndex);
        Assert.True(openBrace >= 0,
            $"Consent dialog source must contain an opening brace after {signature.Trim()}.");

        var depth = 0;
        for (var index = openBrace; index < source.Length; index++)
        {
            if (source[index] == '{')
                depth++;
            else if (source[index] == '}')
            {
                depth--;
                if (depth == 0)
                    return source[openBrace..(index + 1)];
            }
        }

        throw new Xunit.Sdk.XunitException(
            $"Consent dialog source has an unterminated body after {signature.Trim()}.");
    }
}
