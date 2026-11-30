using System.Text.Json;
using System.Text.Json.Nodes;
using PodWin.Presentation;

namespace PodWin.Core.Tests;

public sealed class WindowPlacementTests
{
    private static MonitorWorkArea Primary { get; } = new("primary", 0, 0, 3840, 2160, 1, true);
    private static MonitorWorkArea Secondary { get; } = new("secondary", -3840, -2160, 3840, 2160, 1);
    private static MonitorWorkArea Third { get; } = new("third", 3840, 0, 1920, 1080, 1);
    private static MonitorWorkArea[] Monitors { get; } = [Primary, Secondary];
    private static MonitorWorkArea[] PrimaryOnly { get; } = [Primary];
    private static MonitorWorkArea[] SecondaryThenPrimary { get; } = [Secondary, Primary];
    private static MonitorWorkArea[] SecondaryThenThird { get; } = [Secondary, Third];
    private static MonitorWorkArea[] PrimaryAtDpi125 { get; } = [Primary with { DpiScale = 1.25 }];
    private static MonitorWorkArea[] PrimaryAtDpi175 { get; } = [Primary with { DpiScale = 1.75 }];
    private static WindowPlacement Saved { get; } = new(1, 100, 100, 1000, 700, true, Primary);

    [Theory]
    [InlineData(-10000, 100)]
    [InlineData(10000, 100)]
    [InlineData(100, -10000)]
    [InlineData(100, 10000)]
    [InlineData(3500, 100)]
    public void OffScreenAndSpanningWindowsAreFullyReachable(double x, double y)
    {
        var result = Resolve(Saved with { X = x, Y = y }, Monitors);
        Assert.Equal(Math.Clamp(x, 0, 2840), result.X);
        Assert.Equal(Math.Clamp(y, 0, 1460), result.Y);
        Assert.Equal("primary", result.MonitorId);
        AssertSafe(result, Primary);
    }

    [Fact]
    public void NegativeMonitorCoordinatesAndDisconnectedMonitor()
    {
        var saved = Saved with { X = -3740, Y = -2060, Monitor = Secondary };
        var connected = Resolve(saved, Monitors);
        Assert.Equal(-3740, connected.X);
        Assert.Equal(-2060, connected.Y);
        AssertSafe(connected, Secondary);
        var disconnected = Resolve(saved, PrimaryOnly);
        Assert.Equal(100, disconnected.X);
        Assert.Equal(100, disconnected.Y);
        Assert.True(disconnected.IsMaximized);
        AssertSafe(disconnected, Primary);
    }

    [Fact]
    public void WindowSpanningTwoMonitorsIsContainedOnSavedMonitor()
    {
        var left = Secondary with { Y = 0 };
        var result = Resolve(Saved with { X = -400, IsMaximized = false }, [Primary, left]);
        Assert.Equal(0, result.X);
        Assert.Equal(100, result.Y);
        Assert.Equal(1000, result.Width);
        Assert.False(result.IsMaximized);
        AssertSafe(result, Primary);
    }

    [Theory]
    [InlineData(1, 1.5, 1500, 1050, 150)]
    [InlineData(1, 2, 2000, 1400, 200)]
    [InlineData(2, 1, 900, 640, 50)]
    [InlineData(1.5, 1, 900, 640, 100.0 / 1.5)]
    public void DpiChangesPreserveEffectiveGeometry(double from, double to, double width, double height, double offset)
    {
        var target = Primary with { DpiScale = to, X = -1000, Y = -500 };
        var result = Resolve(Saved with { Monitor = Primary with { DpiScale = from } }, [target]);
        Assert.Equal(width, result.Width);
        Assert.Equal(height, result.Height);
        Assert.Equal(target.X + offset, result.X, 8);
        Assert.Equal(target.Y + offset, result.Y, 8);
        Assert.True(result.IsMaximized);
        AssertSafe(result, target);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1.5)]
    [InlineData(2)]
    public void MinimumAndMaximumSizesRespectDpiAndWorkArea(double scale)
    {
        var target = Primary with { DpiScale = scale };
        var small = Resolve(Saved with { Width = 1, Height = 1 }, [target]);
        Assert.Equal(900 * scale, small.Width);
        Assert.Equal(640 * scale, small.Height);
        var large = Resolve(Saved with { Width = 100000, Height = 100000 }, [target]);
        Assert.Equal(target.Width, large.Width);
        Assert.Equal(target.Height, large.Height);
        AssertSafe(small, target);
        AssertSafe(large, target);
        var tinyMonitor = target with { Width = 400, Height = 300 };
        Assert.Equal(new(0, 0, 400, 300, true, "primary"), Resolve(Saved, [tinyMonitor]));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(double.MaxValue)]
    [InlineData(2147483648)]
    public void InvalidDimensionsDiscardWholeRecord(double value)
    {
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Width = value }, PrimaryOnly));
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Height = value }, PrimaryOnly));
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.MaxValue)]
    [InlineData(-2147483649)]
    public void InvalidPositionDiscardsWholeRecord(double value)
    {
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { X = value }, PrimaryOnly));
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Y = value }, PrimaryOnly));
    }

    [Fact]
    public void InvalidContextVersionAndNoMonitorsUseDefaults()
    {
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Version = 2 }, PrimaryOnly));
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Monitor = Primary with { DpiScale = 0 } }, PrimaryOnly));
        Assert.False(Resolve(Saved with { IsMaximized = false }, PrimaryOnly).IsMaximized);
        Assert.Equal(WindowPlacementResolver.Default, Resolve(Saved, []));
        Assert.Equal(WindowPlacementResolver.Default, Resolve(Saved, [Primary with { Width = double.NaN }]));
        var noPrimary = Resolve(null, [Secondary]);
        Assert.Equal("secondary", noPrimary.MonitorId);
        AssertSafe(noPrimary, Secondary);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.MaxValue)]
    public void InvalidMonitorContextIsIgnored(double value)
    {
        Assert.Equal(WindowPlacementResolver.Default, Resolve(Saved, [Primary with { Width = value }]));
        Assert.Equal(WindowPlacementResolver.Default, Resolve(Saved, [Primary with { Height = value }]));
        Assert.Equal(WindowPlacementResolver.Default, Resolve(Saved, [Primary with { DpiScale = value }]));
        Assert.Equal(Resolve(null, PrimaryOnly), Resolve(Saved with { Monitor = Primary with { DpiScale = value } }, PrimaryOnly));
    }

    [Fact]
    public void FractionalDpiScalesRoundSavedSizesUp()
    {
        var saved = new WindowPlacement(1, 101, 101, 1001, 701, false, Primary);
        var at125 = WindowPlacementResolver.Resolve(saved, PrimaryAtDpi125, 900, 640);
        Assert.Equal(new(126.25, 126.25, 1252, 877, false, "primary"), at125);

        var at175 = WindowPlacementResolver.Resolve(saved, PrimaryAtDpi175, 900, 640);
        Assert.Equal(new(176.75, 176.75, 1752, 1227, false, "primary"), at175);
    }

    [Fact]
    public void FractionalSavedDpiScaleRoundsSavedSizesUp()
    {
        var saved = new WindowPlacement(1, 101, 101, 1251, 951, false,
            Primary with { DpiScale = 1.25 });
        var result = WindowPlacementResolver.Resolve(saved, PrimaryOnly, 900, 640);

        Assert.Equal(80.8, result.X, 8);
        Assert.Equal(80.8, result.Y, 8);
        Assert.Equal(1001, result.Width);
        Assert.Equal(761, result.Height);
        Assert.False(result.IsMaximized);
        Assert.Equal("primary", result.MonitorId);
    }

    [Fact]
    public void FractionalDpiScaleRoundsScaledMinimumUp()
    {
        var saved = new WindowPlacement(1, 0, 0, 1, 1, false, Primary);
        var result = WindowPlacementResolver.Resolve(saved, PrimaryAtDpi125, 901, 641);

        Assert.Equal(new(0, 0, 1127, 802, false, "primary"), result);
    }

    [Fact]
    public void MissingSavedMonitorPrefersPrimaryBeforeEarlierValidMonitor()
    {
        var saved = Saved with { Monitor = Primary with { Id = "gone" } };
        var result = WindowPlacementResolver.Resolve(saved, SecondaryThenPrimary, 900, 640);

        Assert.Equal(new(100, 100, 1000, 700, true, "primary"), result);
    }

    [Fact]
    public void MissingSavedMonitorWithoutPrimaryUsesFirstValidMonitor()
    {
        var saved = Saved with { Monitor = Primary with { Id = "gone" } };
        var result = WindowPlacementResolver.Resolve(saved, SecondaryThenThird, 900, 640);

        Assert.Equal(new(-3740, -2060, 1000, 700, true, "secondary"), result);
    }

    [Theory]
    [InlineData(20000, 15000, 2840, 1460)]
    [InlineData(-30000, -30000, 0, 0)]
    public void MissingSavedMonitorClampsFarOffScreenRectOntoPrimary(double x, double y, double expectedX, double expectedY)
    {
        var saved = new WindowPlacement(1, x, y, 1000, 700, false, Secondary);
        var result = Resolve(saved, PrimaryOnly);

        Assert.Equal(new(expectedX, expectedY, 1000, 700, false, "primary"), result);
        AssertSafe(result, Primary);
    }

    [Fact]
    public void MissingSavedMonitorWithDpiChangeKeepsScaledFarOffScreenRectInsideWorkArea()
    {
        var saved = new WindowPlacement(1, 20000, 15000, 2000, 1400, false, Secondary);
        var target = Primary with { DpiScale = 1.5 };
        var result = WindowPlacementResolver.Resolve(saved, [target], 900, 640);

        Assert.Equal(new(840, 60, 3000, 2100, false, "primary"), result);
        AssertSafe(result, target);
    }

    [Fact]
    public void MissingSavedMonitorCapsOversizedRectAndPlacesItAtWorkAreaOrigin()
    {
        var saved = new WindowPlacement(1, 20000, 15000, 100000, 100000, false, Secondary);
        var result = Resolve(saved, PrimaryOnly);

        Assert.Equal(new(0, 0, 3840, 2160, false, "primary"), result);
        AssertSafe(result, Primary);
    }

    [Fact]
    public void NoMonitorDefaultIsAnAbsolutePhysicalPixelPlacement()
    {
        var expected = new ResolvedWindowPlacement(0, 0, 1200, 800, false, null);

        Assert.Equal(expected, WindowPlacementResolver.Default);
        Assert.Equal(expected, WindowPlacementResolver.Resolve(Saved, Array.Empty<MonitorWorkArea>(), 900, 640));
        Assert.Equal(expected, WindowPlacementResolver.Resolve(null, Array.Empty<MonitorWorkArea>(), 900, 640));
    }

    [Fact]
    public void FirstLaunchAndInvalidSavedRecordsUseCenteredNonMaximizedDefault()
    {
        var expected = new ResolvedWindowPlacement(1320, 680, 1200, 800, false, "primary");

        Assert.Equal(expected, WindowPlacementResolver.Resolve(null, PrimaryOnly, 900, 640));
        Assert.Equal(expected,
            WindowPlacementResolver.Resolve(Saved with { Version = 2 }, PrimaryOnly, 900, 640));
        Assert.Equal(expected,
            WindowPlacementResolver.Resolve(Saved with { Width = double.NaN }, PrimaryOnly, 900, 640));
    }

    [Fact]
    public void FirstLaunchDefaultScalesWithDisplayDpi()
    {
        var result = WindowPlacementResolver.Resolve(null, PrimaryAtDpi125, 900, 640);

        Assert.Equal(new ResolvedWindowPlacement(1170, 580, 1500, 1000, false, "primary"), result);
    }

    [Theory]
    [InlineData("placement-x", 10000000, true)]
    [InlineData("placement-x", 10000000.5, false)]
    [InlineData("placement-x", -10000000, true)]
    [InlineData("placement-x", -10000000.5, false)]
    [InlineData("placement-y", 10000000, true)]
    [InlineData("placement-y", 10000000.5, false)]
    [InlineData("placement-y", -10000000, true)]
    [InlineData("placement-y", -10000000.5, false)]
    [InlineData("placement-width", 10000000, true)]
    [InlineData("placement-width", 10000000.5, false)]
    [InlineData("placement-height", 10000000, true)]
    [InlineData("placement-height", 10000000.5, false)]
    [InlineData("monitor-x", 10000000, true)]
    [InlineData("monitor-x", 10000000.5, false)]
    [InlineData("monitor-x", -10000000, true)]
    [InlineData("monitor-x", -10000000.5, false)]
    [InlineData("monitor-y", 10000000, true)]
    [InlineData("monitor-y", 10000000.5, false)]
    [InlineData("monitor-y", -10000000, true)]
    [InlineData("monitor-y", -10000000.5, false)]
    [InlineData("monitor-width", 10000000, true)]
    [InlineData("monitor-width", 10000000.5, false)]
    [InlineData("monitor-height", 10000000, true)]
    [InlineData("monitor-height", 10000000.5, false)]
    public void PlacementAndMonitorCoordinatesRespectValidationBounds(string member, double value, bool expected)
    {
        var placement = member switch
        {
            "placement-x" => Saved with { X = value },
            "placement-y" => Saved with { Y = value },
            "placement-width" => Saved with { Width = value },
            "placement-height" => Saved with { Height = value },
            "monitor-x" => Saved with { Monitor = Primary with { X = value } },
            "monitor-y" => Saved with { Monitor = Primary with { Y = value } },
            "monitor-width" => Saved with { Monitor = Primary with { Width = value } },
            "monitor-height" => Saved with { Monitor = Primary with { Height = value } },
            _ => throw new ArgumentOutOfRangeException(nameof(member), member, "Unknown placement member.")
        };

        Assert.Equal(expected, placement.IsValid);
    }

    [Theory]
    [InlineData(0.5, true)]
    [InlineData(8, true)]
    [InlineData(0.49, false)]
    [InlineData(8.01, false)]
    public void MonitorDpiScaleRespectsValidationBounds(double value, bool expected)
    {
        Assert.Equal(expected, (Saved with { Monitor = Primary with { DpiScale = value } }).IsValid);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankMonitorIdsAreInvalid(string id)
    {
        Assert.False((Saved with { Monitor = Primary with { Id = id } }).IsValid);
    }

    [Fact]
    public void NullMonitorIdIsInvalid()
    {
        Assert.False((Saved with { Monitor = Primary with { Id = null! } }).IsValid);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("absent")]
    [InlineData("null")]
    [InlineData("missing-x")]
    [InlineData("missing-maximized")]
    [InlineData("missing-dpi")]
    [InlineData("version")]
    [InlineData("overflow")]
    [InlineData("nan")]
    [InlineData("zero")]
    [InlineData("negative")]
    [InlineData("wrong-type")]
    [InlineData("null-monitor")]
    public async Task OptionalPlacementRoundTripsOrIsRejectedWithoutLosingAppearance(string scenario)
    {
        var directory = Path.Combine(Path.GetTempPath(), "placement-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            var node = JsonSerializer.SerializeToNode(Saved)!.AsObject();
            switch (scenario)
            {
                case "missing-x": node.Remove("X"); break;
                case "missing-maximized": node.Remove("IsMaximized"); break;
                case "missing-dpi": node["Monitor"]!.AsObject().Remove("DpiScale"); break;
                case "version": node["Version"] = 2; break;
                case "overflow": node["Width"] = double.MaxValue; break;
                case "nan": node["Width"] = "NaN"; break;
                case "zero": node["Height"] = 0; break;
                case "negative": node["Width"] = -1; break;
                case "wrong-type": node["Monitor"] = 3; break;
                case "null-monitor": node["Monitor"] = null; break;
            }
            var root = new JsonObject { ["SchemaVersion"] = 1, ["Appearance"] = "Dark" };
            if (scenario != "absent")
                root["Placement"] = scenario == "null" ? null : node;
            await File.WriteAllTextAsync(Path.Combine(directory, "settings.json"), root.ToJsonString());
            var store = new JsonSettingsStore(directory);
            var loaded = await store.LoadAsync(CancellationToken.None);
            Assert.Equal(Appearance.Dark, loaded.Settings.Appearance);
            Assert.True(loaded.CanSave);
            Assert.Equal(scenario == "valid" ? Saved : null, loaded.Settings.Placement);
            Assert.Equal(scenario is "valid" or "absent" or "null" ? SettingsLoadNotice.None : SettingsLoadNotice.PlacementIgnored,
                loaded.Notice);
            var model = new SettingsViewModel(store, LocalizationTests.English);
            await model.LoadAsync(CancellationToken.None);
            await model.SetAppearanceAsync(Appearance.Light, CancellationToken.None);
            var next = await store.LoadAsync(CancellationToken.None);
            Assert.Equal(Appearance.Light, next.Settings.Appearance);
            Assert.Equal(loaded.Settings.Placement, next.Settings.Placement);
            await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
                store.SaveAsync(new(Appearance.Light, Saved with { Width = double.NaN }), CancellationToken.None));
        }
        finally { Directory.Delete(directory, recursive: true); }
    }

    private static ResolvedWindowPlacement Resolve(WindowPlacement? saved, MonitorWorkArea[] monitors) =>
        WindowPlacementResolver.Resolve(saved, monitors, 900, 640);

    private static void AssertSafe(ResolvedWindowPlacement result, MonitorWorkArea target)
    {
        Assert.Equal(target.Id, result.MonitorId);
        Assert.InRange(result.Width, Math.Min(target.Width, 900 * target.DpiScale), target.Width);
        Assert.InRange(result.Height, Math.Min(target.Height, 640 * target.DpiScale), target.Height);
        Assert.InRange(result.X, target.X, target.X + target.Width - result.Width);
        Assert.InRange(result.Y, target.Y, target.Y + target.Height - result.Height);
    }
}
