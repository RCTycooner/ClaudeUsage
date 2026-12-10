using System.Globalization;
using System.IO;
using System.Net.Mail;
using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;

namespace ClaudeUsage.UI;

/// <summary>Checks and applies the settings window's fields; kept out of the window so it can be tested.</summary>
public static class SettingsForm
{
    /// <summary>A profile as entered: name, config folder and the address its weekly /insights report goes to.</summary>
    public sealed record ProfileEntry(string Name, string Folder, string InsightsEmail);

    /// <summary>A projects folder as entered, with the index of its profile in the profile list (-1: none picked).</summary>
    public sealed record FolderEntry(string Path, int ProfileIndex);

    /// <summary>
    /// What is wrong with the entered values, or null when they can be saved. Blank fields are fine (defaults); a
    /// projects folder row left blank is dropped.
    /// </summary>
    public static string? Validate(
        string claudePath, string refreshMinutes, IReadOnlyList<ProfileEntry> profiles, IReadOnlyList<FolderEntry> folders)
    {
        ArgumentNullException.ThrowIfNull(claudePath);
        ArgumentNullException.ThrowIfNull(refreshMinutes);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(folders);

        string path = Clean(claudePath);
        if (path.Length > 0 && !File.Exists(Environment.ExpandEnvironmentVariables(path)))
        {
            return $"Claude CLI not found: {path}";
        }

        string minutes = refreshMinutes.Trim();
        if (minutes.Length > 0 && ParseMinutes(minutes) is not (>= AppSettings.MinRefreshMinutes and <= AppSettings.MaxRefreshMinutes))
        {
            return $"Refresh interval must be a whole number of minutes from {AppSettings.MinRefreshMinutes} to {AppSettings.MaxRefreshMinutes}: {minutes}";
        }

        if (ValidateProfiles(profiles) is { } profileError)
        {
            return profileError;
        }

        foreach (var folder in folders)
        {
            string root = Clean(folder.Path);
            if (root.Length == 0)
            {
                continue;
            }

            if (!Directory.Exists(root))
            {
                return $"Projects folder not found: {root}";
            }

            if (folder.ProfileIndex < 0 || folder.ProfileIndex >= profiles.Count)
            {
                return $"Pick a Claude profile for {root}";
            }
        }

        return null;
    }

    /// <summary>
    /// <paramref name="settings"/> with the entered values; a blank field is stored as null (the default). The
    /// profile list is stored only when it differs from <paramref name="detected"/>, so new profiles keep being
    /// found. Insights addresses are stored per profile, keeping the week each was last mailed for (the older single
    /// values belong to the first of <paramref name="current"/>).
    /// </summary>
    public static AppSettings Apply(
        AppSettings settings,
        string claudePath,
        string refreshMinutes,
        bool topmost,
        bool startWithWindows,
        IReadOnlyList<ProfileEntry> profiles,
        IReadOnlyList<FolderEntry> folders,
        IReadOnlyList<ClaudeProfile> current,
        IReadOnlyList<ClaudeProfile> detected)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(claudePath);
        ArgumentNullException.ThrowIfNull(refreshMinutes);
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(detected);

        List<ClaudeProfile> edited = [.. profiles.Select(p => new ClaudeProfile(p.Name.Trim(), Clean(p.Folder)))];
        List<ProjectFolder> projectFolders = [.. folders
            .Where(f => Clean(f.Path).Length > 0)
            .Select(f => new ProjectFolder(
                Clean(f.Path), f.ProfileIndex >= 0 && f.ProfileIndex < edited.Count ? edited[f.ProfileIndex].ConfigDir : null))];

        return (settings with
        {
            ClaudePath = NullIfEmpty(Clean(claudePath)),
            RefreshMinutes = ParseMinutes(refreshMinutes.Trim()),
            Topmost = topmost,
            StartWithWindows = startWithWindows,
            Profiles = SameProfiles(edited, detected) ? null : edited,
            ProjectFolders = projectFolders,
            ProjectsRoot = null,
        })
            .WithLegacyInsightsMoved(current)
            .WithInsightsEmails(edited, [.. profiles.Select(p => p.InsightsEmail)]);
    }

    /// <summary>Same names and folders, in the same order.</summary>
    public static bool SameProfiles(IReadOnlyList<ClaudeProfile> a, IReadOnlyList<ClaudeProfile> b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        return a.Count == b.Count
            && a.Zip(b).All(p => string.Equals(p.First.Name, p.Second.Name, StringComparison.Ordinal) && p.First.Matches(p.Second.ConfigDir));
    }

    private static string? ValidateProfiles(IReadOnlyList<ProfileEntry> profiles)
    {
        if (profiles.Count == 0)
        {
            return "Add at least one Claude profile.";
        }

        for (int i = 0; i < profiles.Count; i++)
        {
            string name = profiles[i].Name.Trim();
            string folder = Clean(profiles[i].Folder);
            if (name.Length == 0)
            {
                return "Every Claude profile needs a name.";
            }

            if (!Directory.Exists(folder))
            {
                return $"Claude profile folder not found: {folder}";
            }

            for (int j = 0; j < i; j++)
            {
                if (string.Equals(profiles[j].Name.Trim(), name, StringComparison.OrdinalIgnoreCase))
                {
                    return $"Two Claude profiles are named {profiles[j].Name.Trim()}.";
                }

                if (ClaudeProfile.SamePath(Clean(profiles[j].Folder), folder))
                {
                    return $"Two Claude profiles use {Clean(profiles[j].Folder)}.";
                }
            }

            // A bare address only: no display name ("Me <me@x.com>") and no list.
            string email = profiles[i].InsightsEmail.Trim();
            if (email.Length > 0 && !(MailAddress.TryCreate(email, out var address) && address.Address == email))
            {
                return $"Not a valid email address for {name}: {email}";
            }
        }

        return null;
    }

    private static string Clean(string value) => value.Trim().Trim('"').Trim();

    private static string? NullIfEmpty(string value) => value.Length == 0 ? null : value;

    private static int? ParseMinutes(string value) =>
        int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) ? minutes : null;
}
