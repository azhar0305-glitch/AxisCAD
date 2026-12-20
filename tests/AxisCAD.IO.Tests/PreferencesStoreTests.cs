using AxisCAD.IO.Native;

namespace AxisCAD.IO.Tests;

/// <summary>UI-05 preferences: versioned JSON, safe defaults for damaged or newer files, recent list rules.</summary>
public sealed class PreferencesStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "AxisCAD.IO.Tests", Guid.NewGuid().ToString("N"));

    public PreferencesStoreTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string File(string name = "Preferences.json") => Path.Combine(_dir, name);

    [Fact]
    public void Round_trip_keeps_every_value()
    {
        var p = new UserPreferences
        {
            DarkTheme = false,
            Grid = false,
            GridSnap = true,
            Ortho = true,
            Polar = false,
            PolarIncrementDegrees = 15,
            ObjectSnap = false,
            ShowLineweights = true,
            ShowInspector = true,
            RibbonCollapsed = true,
            SnapModes = ["Endpoint", "Nearest"],
            AutosaveMinutes = 2.5,
            CrosshairSizePercent = 5,
            CrosshairColor = "#FFB000",
            ShowAxisIcon = false,
            ZoomToNewObjects = false,
            SelectGroups = false,
        }.WithRecent(File("a.axcad")).WithRecent(File("b.dxf"));
        var path = File("sub/Preferences.json");
        PreferencesStore.Save(path, p); // creates the folder
        var back = PreferencesStore.Load(path, out var problem);
        Assert.Null(problem);
        Assert.Equal(p with { SnapModes = null, RecentFiles = [] }, back with { SnapModes = null, RecentFiles = [] });
        Assert.Equal(["Endpoint", "Nearest"], back.SnapModes!.Value);
        Assert.Equal([File("b.dxf"), File("a.axcad")], back.RecentFiles);
    }

    [Fact]
    public void Recent_list_is_most_recent_first_without_duplicates_and_bounded()
    {
        var p = new UserPreferences();
        for (var i = 0; i < 15; i++)
        {
            p = p.WithRecent(File($"d{i}.axcad"));
        }

        p = p.WithRecent(File("D3.AXCAD")); // same file, other case
        Assert.Equal(UserPreferences.MaxRecentFiles, p.RecentFiles.Length);
        Assert.Equal(File("D3.AXCAD"), p.RecentFiles[0]);
        Assert.DoesNotContain(p.RecentFiles.Skip(1), f => f.EndsWith("d3.axcad", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(UserPreferences.MaxRecentFiles - 1, p.WithoutRecent(File("d14.axcad")).RecentFiles.Length);
    }

    [Theory]
    [InlineData("not json", "could not be read")]
    [InlineData("{\"format\":\"Other\",\"version\":1}", "not recognised")]
    [InlineData("{\"format\":\"AxisCAD.Preferences\",\"version\":99}", "unsupported version")]
    public void Damaged_or_newer_files_give_defaults(string content, string fragment)
    {
        System.IO.File.WriteAllText(File(), content);
        var p = PreferencesStore.Load(File(), out var problem);
        Assert.Equal(new UserPreferences(), p);
        Assert.Contains(fragment, problem, StringComparison.Ordinal);
        Assert.Equal(!content.Contains("99", StringComparison.Ordinal), PreferencesStore.CanOverwrite(File()));
    }

    [Fact]
    public void Bad_values_fall_back_individually_and_relative_paths_are_dropped()
    {
        // A fully qualified path looks different on each system; the core tests also run on Linux.
        var absolute = OperatingSystem.IsWindows() ? @"C:\Drawings\plan.axcad" : "/drawings/plan.axcad";
        var quoted = System.Text.Json.JsonSerializer.Serialize(absolute);
        System.IO.File.WriteAllText(File(), $$"""
            {"format":"AxisCAD.Preferences","version":1,"theme":"light","grid":"yes","polarIncrementDegrees":720,
             "autosaveMinutes":-3,"recentFiles":["relative.axcad", 7, {{quoted}}]}
            """);
        var p = PreferencesStore.Load(File(), out var problem);
        Assert.Null(problem);
        Assert.False(p.DarkTheme);
        Assert.True(p.Grid);
        Assert.Equal(45, p.PolarIncrementDegrees);
        Assert.Equal(5, p.AutosaveMinutes);
        Assert.Equal([absolute], p.RecentFiles);
    }

    [Theory]
    [InlineData("0", "\"red\"", "\"no\"")]
    [InlineData("101", "\"#12345\"", "1")]
    [InlineData("2.5", "7", "null")]
    public void Bad_crosshair_and_axis_icon_values_fall_back_to_the_defaults(string size, string color, string icon)
    {
        System.IO.File.WriteAllText(File(), $$"""
            {"format":"AxisCAD.Preferences","version":1,"crosshairSizePercent":{{size}},"crosshairColor":{{color}},"showAxisIcon":{{icon}}}
            """);
        var p = PreferencesStore.Load(File(), out var problem);
        Assert.Null(problem);
        Assert.Equal(UserPreferences.MaxCrosshairSizePercent, p.CrosshairSizePercent);
        Assert.Null(p.CrosshairColor);
        Assert.True(p.ShowAxisIcon);
    }

    [Fact]
    public void Older_files_without_the_crosshair_settings_get_the_defaults_and_the_colour_is_left_out_when_unset()
    {
        System.IO.File.WriteAllText(File(), """{"format":"AxisCAD.Preferences","version":1,"theme":"dark"}""");
        var p = PreferencesStore.Load(File(), out _);
        Assert.Equal(100, p.CrosshairSizePercent);
        Assert.Null(p.CrosshairColor);
        Assert.True(p.ShowAxisIcon);
        var json = System.Text.Encoding.UTF8.GetString(PreferencesStore.Serialize(p));
        Assert.DoesNotContain("crosshairColor", json, StringComparison.Ordinal);
        Assert.Contains("\"crosshairSizePercent\": 100", json, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_file_gives_defaults_without_a_problem()
    {
        Assert.Equal(new UserPreferences(), PreferencesStore.Load(File("none.json"), out var problem));
        Assert.Null(problem);
        Assert.True(PreferencesStore.CanOverwrite(File("none.json")));
    }
}