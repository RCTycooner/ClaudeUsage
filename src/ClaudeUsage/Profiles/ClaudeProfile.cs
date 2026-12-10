using System.IO;
using System.Text.Json.Serialization;

namespace ClaudeUsage.Profiles;

/// <summary>
/// A Claude Code configuration folder, and with it a login (subscription). Claude Code picks the folder from
/// <c>CLAUDE_CONFIG_DIR</c>; without it, it uses <c>%USERPROFILE%\.claude</c> (with its global config in
/// <c>%USERPROFILE%\.claude.json</c>).
/// </summary>
/// <param name="Name">Shown in the widget, the tray and the projects menus ("Calidos" for <c>.claude-Calidos</c>).</param>
/// <param name="ConfigDir">Full path of the configuration folder.</param>
public sealed record ClaudeProfile(string Name, string ConfigDir)
{
    public const string ConfigDirVariable = "CLAUDE_CONFIG_DIR";

    public const string DefaultName = "Default";

    public static string Home { get; } = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    /// <summary><c>%USERPROFILE%\.claude</c>: the folder Claude Code uses without <c>CLAUDE_CONFIG_DIR</c>.</summary>
    public static string DefaultConfigDir { get; } = Path.Combine(Home, ".claude");

    public static ClaudeProfile Default { get; } = new(DefaultName, DefaultConfigDir);

    /// <summary>True for <see cref="DefaultConfigDir"/>, which runs without <c>CLAUDE_CONFIG_DIR</c>.</summary>
    [JsonIgnore]
    public bool IsDefault => SamePath(ConfigDir, DefaultConfigDir);

    /// <summary>Whether <paramref name="configDir"/> is this profile's folder (case and a trailing separator ignored).</summary>
    public bool Matches(string? configDir) => configDir is not null && SamePath(ConfigDir, configDir);

    /// <summary>
    /// Points a child process at this profile: sets <c>CLAUDE_CONFIG_DIR</c>, or removes an inherited one for the
    /// default folder (setting it to <c>~\.claude</c> would move the global config into that folder).
    /// </summary>
    public void ApplyTo(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        foreach (var name in environment.Keys.Where(k => string.Equals(k, ConfigDirVariable, StringComparison.OrdinalIgnoreCase)).ToList())
        {
            environment.Remove(name);
        }

        if (!IsDefault)
        {
            environment[ConfigDirVariable] = ConfigDir;
        }
    }

    public static bool SamePath(string a, string b) =>
        string.Equals(Normalize(a), Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Trim().Trim('"')));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path.Trim();
        }
    }
}

/// <summary>A profile with its usage state, and its colour slot in the chart (its place in the profile list).</summary>
public sealed record ProfileUsage(ClaudeProfile Profile, Usage.UsageState State, int Slot);
