using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;
using ClaudeUsage.UI;

namespace ClaudeUsage.Tests;

public sealed class SettingsFormTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "ClaudeUsageTests", Guid.NewGuid().ToString("N"));
    private readonly string _configA;
    private readonly string _configB;

    public SettingsFormTests()
    {
        Directory.CreateDirectory(_folder);
        _configA = Directory.CreateDirectory(Path.Combine(_folder, ".claude-A")).FullName;
        _configB = Directory.CreateDirectory(Path.Combine(_folder, ".claude-B")).FullName;
    }

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private SettingsForm.ProfileEntry[] OneProfile(string email = "") => [new("A", _configA, email)];

    private string? Validate(string claudePath = "", string minutes = "", SettingsForm.ProfileEntry[]? profiles = null, SettingsForm.FolderEntry[]? folders = null) =>
        SettingsForm.Validate(claudePath, minutes, profiles ?? OneProfile(), folders ?? []);

    [Fact]
    public void Validate_accepts_blank_fields()
    {
        Assert.Null(Validate(" ", " ", [new("A", _configA, " ")], [new("  ", -1)]));
    }

    [Fact]
    public void Validate_accepts_an_existing_file_and_folder_even_when_quoted()
    {
        string exe = Path.Combine(_folder, "claude.exe");
        File.WriteAllText(exe, "");

        Assert.Null(Validate($"\"{exe}\"", folders: [new($" \"{_folder}\" ", 0)]));
    }

    [Fact]
    public void Validate_reports_a_missing_cli()
    {
        string exe = Path.Combine(_folder, "nope.exe");

        Assert.Equal($"Claude CLI not found: {exe}", Validate(exe));
    }

    [Fact]
    public void Validate_reports_a_missing_projects_folder()
    {
        string root = Path.Combine(_folder, "missing");

        Assert.Equal($"Projects folder not found: {root}", Validate(folders: [new(root, 0)]));
    }

    [Fact]
    public void Validate_wants_a_profile_for_every_projects_folder()
    {
        Assert.Equal($"Pick a Claude profile for {_folder}", Validate(folders: [new(_folder, -1)]));
    }

    [Fact]
    public void Validate_wants_at_least_one_profile_with_a_name_and_an_existing_folder()
    {
        string missing = Path.Combine(_folder, ".claude-gone");

        Assert.Equal("Add at least one Claude profile.", Validate(profiles: []));
        Assert.Equal("Every Claude profile needs a name.", Validate(profiles: [new(" ", _configA, "")]));
        Assert.Equal($"Claude profile folder not found: {missing}", Validate(profiles: [new("A", missing, "")]));
        Assert.Equal("Two Claude profiles are named A.", Validate(profiles: [new("A", _configA, ""), new(" a ", _configB, "")]));
        Assert.Equal($"Two Claude profiles use {_configA}.", Validate(profiles: [new("A", _configA, ""), new("B", _configA + "\\", "")]));
    }

    [Theory]
    [InlineData("me@example.com")]
    [InlineData(" first.last+tag@sub.example.be ")]
    public void Validate_accepts_an_email_address(string email)
    {
        Assert.Null(Validate(profiles: OneProfile(email)));
    }

    [Theory]
    [InlineData("not an address")]
    [InlineData("Me <me@example.com>")]
    [InlineData("a@example.com; b@example.com")]
    public void Validate_reports_an_invalid_email_address(string email)
    {
        Assert.Equal($"Not a valid email address for A: {email}", Validate(profiles: OneProfile(email)));
    }

    [Theory]
    [InlineData("1")]
    [InlineData(" 5 ")]
    public void Validate_accepts_a_refresh_interval_in_range(string minutes)
    {
        Assert.Null(Validate(minutes: minutes));
    }

    [Theory]
    [InlineData("0")]
    [InlineData("6")]
    [InlineData("-1")]
    [InlineData("1.5")]
    [InlineData("two")]
    public void Validate_reports_a_refresh_interval_out_of_range_or_not_a_number(string minutes)
    {
        Assert.Equal($"Refresh interval must be a whole number of minutes from 1 to 5: {minutes}", Validate(minutes: minutes));
    }

    [Fact]
    public void Apply_stores_blank_fields_as_null_and_keeps_the_position()
    {
        var before = new AppSettings(
            Topmost: false, Left: 10, Top: 20, ClaudePath: @"C:\old\claude.exe", StartWithWindows: false, RefreshMinutes: 3);
        ClaudeProfile[] detected = [new("A", _configA)];

        var after = SettingsForm.Apply(
            before, " ", " ", topmost: true, startWithWindows: true, OneProfile(" "), [new(" ", 0)], detected, detected);

        Assert.Null(after.ClaudePath);
        Assert.Null(after.RefreshMinutes);
        Assert.Equal((10.0, 20.0), (after.Left!.Value, after.Top!.Value));
        Assert.True(after.Topmost);
        Assert.True(after.StartWithWindows);
        Assert.Empty(after.ProjectFolders!);
        Assert.Null(after.ProjectsRoot);
        Assert.Equal(TimeSpan.FromMinutes(1), after.EffectiveRefreshInterval);
        Assert.Null(after.InsightsFor(detected[0], detected).Email);
    }

    [Fact]
    public void Apply_trims_quotes_and_spaces_and_links_folders_to_profiles()
    {
        ClaudeProfile[] detected = [new("A", _configA)];

        var after = SettingsForm.Apply(
            new AppSettings(), " \"C:\\bin\\claude.exe\" ", " 4 ", topmost: false, startWithWindows: false,
            [new(" A ", $" \"{_configA}\" ", " me@example.com "), new("B", _configB, "")],
            [new(" E:\\Code ", 1), new(@"D:\", 0)], detected, detected);

        Assert.Equal(@"C:\bin\claude.exe", after.ClaudePath);
        Assert.Equal(4, after.RefreshMinutes);
        Assert.Equal([new ClaudeProfile("A", _configA), new ClaudeProfile("B", _configB)], after.Profiles!);
        Assert.Equal([new ProjectFolder(@"E:\Code", _configB), new ProjectFolder(@"D:\", _configA)], after.ProjectFolders!);
        Assert.Equal("me@example.com", after.InsightsFor(after.Profiles![0], after.Profiles).Email);
    }

    [Fact]
    public void Apply_keeps_detecting_profiles_when_the_list_is_the_detected_one()
    {
        ClaudeProfile[] detected = [new("A", _configA)];

        var after = SettingsForm.Apply(new AppSettings(), "", "", false, false, OneProfile(), [], detected, detected);

        Assert.Null(after.Profiles);
    }

    [Fact]
    public void Apply_keeps_the_week_each_insights_report_was_sent_for()
    {
        var sentFor = new DateTimeOffset(2026, 10, 30, 10, 0, 0, TimeSpan.FromHours(1));
        ClaudeProfile[] current = [new("A", _configA), new("B", _configB)];
        var before = new AppSettings().WithInsightsSentFor(current[1], current, sentFor);

        var after = SettingsForm.Apply(
            before, "", "", false, false, [new("A", _configA, "a@example.com"), new("B", _configB, "b@example.com")], [], current, current);

        Assert.Equal(("b@example.com", (DateTimeOffset?)sentFor), after.InsightsFor(current[1], current));
        Assert.Equal(("a@example.com", (DateTimeOffset?)null), after.InsightsFor(current[0], current));
    }
}
