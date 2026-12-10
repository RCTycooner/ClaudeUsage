using System.IO;
using System.Text.Json;

namespace ClaudeUsage.Profiles;

/// <summary>Finds the Claude Code profiles on this machine and the account each one is logged in to.</summary>
public static class ProfileDiscovery
{
    public const string Prefix = ".claude-";

    private static readonly string[] s_loginFiles = [".credentials.json", ".claude.json"];

    /// <summary>
    /// The <c>.claude-*</c> folders in <paramref name="home"/> that hold a login or config file, named after their
    /// suffix and sorted by name; when there are none, the default <c>.claude</c> folder.
    /// </summary>
    public static IReadOnlyList<ClaudeProfile> Discover(string home)
    {
        var found = new List<ClaudeProfile>();
        try
        {
            foreach (var dir in Directory.EnumerateDirectories(home, Prefix + "*"))
            {
                string name = Path.GetFileName(dir)[Prefix.Length..];
                if (name.Length > 0 && s_loginFiles.Any(f => File.Exists(Path.Combine(dir, f))))
                {
                    found.Add(new ClaudeProfile(name, dir));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Unreadable home folder: fall back to the default.
        }

        return found.Count > 0
            ? [.. found.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)]
            : [new ClaudeProfile(ClaudeProfile.DefaultName, Path.Combine(home, ".claude"))];
    }

    /// <summary>The profiles set in settings, or the discovered ones when settings name none.</summary>
    public static IReadOnlyList<ClaudeProfile> Resolve(IReadOnlyList<ClaudeProfile>? configured, string home) =>
        configured is { Count: > 0 } ? configured : Discover(home);

    /// <summary>
    /// The <c>oauthAccount.accountUuid</c> the profile is logged in to, from its <c>.claude.json</c> (for the default
    /// folder that file sits in <paramref name="home"/>); null when unknown.
    /// </summary>
    public static string? AccountId(ClaudeProfile profile, string home)
    {
        ArgumentNullException.ThrowIfNull(profile);
        bool isDefault = ClaudeProfile.SamePath(profile.ConfigDir, Path.Combine(home, ".claude"));
        string file = isDefault ? Path.Combine(home, ".claude.json") : Path.Combine(profile.ConfigDir, ".claude.json");
        try
        {
            if (!File.Exists(file))
            {
                return null;
            }

            using var stream = File.OpenRead(file);
            using var doc = JsonDocument.Parse(stream);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty("oauthAccount", out var account)
                && account.ValueKind == JsonValueKind.Object
                && account.TryGetProperty("accountUuid", out var id)
                && id.ValueKind == JsonValueKind.String
                && id.GetString() is { Length: > 0 } uuid
                    ? uuid
                    : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }
}
