using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;

namespace ClaudeUsage.Tests;

public sealed class ClaudeProfileTests : IDisposable
{
    private readonly string _home = Path.Combine(Path.GetTempPath(), "ClaudeUsageTests-" + Guid.NewGuid().ToString("N"));

    public ClaudeProfileTests() => Directory.CreateDirectory(_home);

    public void Dispose()
    {
        if (Directory.Exists(_home))
        {
            Directory.Delete(_home, recursive: true);
        }
    }

    [Fact]
    public void Discover_finds_logged_in_claude_dash_folders_named_after_their_suffix()
    {
        AddConfig(".claude", ".credentials.json");
        AddConfig(".claude-RC-Tech", ".credentials.json");
        AddConfig(".claude-Calidos", ".claude.json");
        Directory.CreateDirectory(Path.Combine(_home, ".claude-empty"));
        AddConfig(".azure-claude", ".credentials.json");

        var found = ProfileDiscovery.Discover(_home);

        Assert.Equal(
            [new ClaudeProfile("Calidos", Path.Combine(_home, ".claude-Calidos")), new ClaudeProfile("RC-Tech", Path.Combine(_home, ".claude-RC-Tech"))],
            found);
    }

    [Fact]
    public void Discover_falls_back_to_the_default_folder()
    {
        AddConfig(".claude", ".credentials.json");

        var found = ProfileDiscovery.Discover(_home);

        Assert.Equal([new ClaudeProfile(ClaudeProfile.DefaultName, Path.Combine(_home, ".claude"))], found);
    }

    [Fact]
    public void Discover_falls_back_to_the_default_folder_even_when_it_does_not_exist()
    {
        Assert.Equal([new ClaudeProfile(ClaudeProfile.DefaultName, Path.Combine(_home, ".claude"))], ProfileDiscovery.Discover(_home));
    }

    [Fact]
    public void Resolve_prefers_configured_profiles_and_detects_when_there_are_none()
    {
        AddConfig(".claude-A", ".credentials.json");
        ClaudeProfile[] configured = [new("Work", @"E:\claude-work")];

        Assert.Equal(configured, ProfileDiscovery.Resolve(configured, _home));
        Assert.Equal([new ClaudeProfile("A", Path.Combine(_home, ".claude-A"))], ProfileDiscovery.Resolve([], _home));
        Assert.Equal([new ClaudeProfile("A", Path.Combine(_home, ".claude-A"))], ProfileDiscovery.Resolve(null, _home));
    }

    [Fact]
    public void AccountId_reads_the_oauth_account_from_the_profile_config()
    {
        string dir = AddConfig(".claude-A", ".claude.json", """{"numStartups":3,"oauthAccount":{"accountUuid":"abc-123","organizationName":"X"}}""");

        Assert.Equal("abc-123", ProfileDiscovery.AccountId(new ClaudeProfile("A", dir), _home));
    }

    [Fact]
    public void AccountId_of_the_default_folder_comes_from_the_home_config_file()
    {
        // Without CLAUDE_CONFIG_DIR, Claude Code keeps its global config next to the folder, in ~\.claude.json.
        File.WriteAllText(Path.Combine(_home, ".claude.json"), """{"oauthAccount":{"accountUuid":"home-1"}}""");
        string dir = AddConfig(".claude", ".claude.json", """{"oauthAccount":{"accountUuid":"inside"}}""");

        Assert.Equal("home-1", ProfileDiscovery.AccountId(new ClaudeProfile("Default", dir), _home));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("not json")]
    [InlineData("""{"oauthAccount":null}""")]
    [InlineData("""{"oauthAccount":{"accountUuid":""}}""")]
    public void AccountId_is_null_when_unknown(string? content)
    {
        string dir = content is null ? Path.Combine(_home, ".claude-A") : AddConfig(".claude-A", ".claude.json", content);

        Assert.Null(ProfileDiscovery.AccountId(new ClaudeProfile("A", dir), _home));
    }

    [Fact]
    public void ApplyTo_sets_the_config_dir_for_a_named_profile()
    {
        var env = new Dictionary<string, string?>();

        new ClaudeProfile("A", @"C:\Users\me\.claude-A").ApplyTo(env);

        Assert.Equal(@"C:\Users\me\.claude-A", env["CLAUDE_CONFIG_DIR"]);
    }

    [Fact]
    public void ApplyTo_clears_an_inherited_config_dir_for_the_default_folder()
    {
        // Setting it to ~\.claude would move the global config from ~\.claude.json to ~\.claude\.claude.json.
        var env = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase) { ["claude_config_dir"] = @"C:\other" };

        new ClaudeProfile("Default", ClaudeProfile.DefaultConfigDir + @"\").ApplyTo(env);

        Assert.Empty(env);
    }

    [Fact]
    public void Matches_ignores_case_and_trailing_separators()
    {
        var profile = new ClaudeProfile("A", @"C:\Users\me\.claude-A");

        Assert.True(profile.Matches(@"c:\users\ME\.claude-a\"));
        Assert.False(profile.Matches(@"C:\Users\me\.claude-B"));
        Assert.False(profile.Matches(null));
    }

    [Fact]
    public void Launcher_starts_claude_with_the_profile_config_dir()
    {
        var psi = ProjectLauncher.CreateStartInfo(@"D:\Git\Othello", new ClaudeProfile("A", @"C:\Users\me\.claude-A"));

        Assert.Equal(@"C:\Users\me\.claude-A", psi.Environment["CLAUDE_CONFIG_DIR"]);
        Assert.Equal(@"D:\Git\Othello", psi.WorkingDirectory);
    }

    [Fact]
    public void History_file_is_named_after_the_account_or_else_the_folder()
    {
        Assert.Equal("history-abc-123.jsonl", HistoryFiles.FileName(new ClaudeProfile("A", @"C:\x\.claude-A"), "abc-123"));
        Assert.Equal("history-claude-RC-Tech.jsonl", HistoryFiles.FileName(new ClaudeProfile("RC", @"C:\x\.claude-RC-Tech\"), null));
        Assert.Equal("history-a_b.jsonl", HistoryFiles.FileName(new ClaudeProfile("A", @"C:\x\.claude-A"), "a/b"));
    }

    [Fact]
    public void MigrateLegacy_moves_the_old_history_to_the_given_file_once()
    {
        File.WriteAllText(Path.Combine(_home, HistoryFiles.LegacyFileName), "old\n");

        HistoryFiles.MigrateLegacy(_home, "history-abc.jsonl");

        Assert.False(File.Exists(Path.Combine(_home, HistoryFiles.LegacyFileName)));
        Assert.Equal("old\n", File.ReadAllText(Path.Combine(_home, "history-abc.jsonl")));

        // A later legacy file (an older build run since) does not overwrite the migrated history.
        File.WriteAllText(Path.Combine(_home, HistoryFiles.LegacyFileName), "newer\n");
        HistoryFiles.MigrateLegacy(_home, "history-abc.jsonl");
        Assert.Equal("old\n", File.ReadAllText(Path.Combine(_home, "history-abc.jsonl")));
    }

    [Fact]
    public void History_store_writes_to_the_given_file_name()
    {
        var store = new UsageHistoryStore(_home, fileName: "history-abc.jsonl");

        Assert.Equal(Path.Combine(_home, "history-abc.jsonl"), store.Path);
    }

    private string AddConfig(string folder, string file, string content = "{}")
    {
        string dir = Path.Combine(_home, folder);
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), content);
        return dir;
    }
}
