using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;

namespace ClaudeUsage.Storage;

/// <param name="StartWithWindows">Saved Start-with-Windows choice; null until first saved (see <see cref="StartupSync"/>).</param>
/// <param name="ProjectsRoot">Older single projects folder; only read when <see cref="ProjectFolders"/> is null.</param>
/// <param name="InsightsEmail">Older single insights address, now the first profile's (see <see cref="InsightsFor"/>).</param>
/// <param name="InsightsSentFor">Older single "mailed for" week, now the first profile's.</param>
/// <param name="RefreshMinutes">Minutes between /usage polls; null means <see cref="DefaultRefreshMinutes"/>.</param>
/// <param name="WindowOpen">Whether the widget window was open when last shown or hidden; restored at start.</param>
/// <param name="Profiles">The Claude profiles to watch; null detects them (see <see cref="ProfileDiscovery"/>).</param>
/// <param name="ProjectFolders">Folders scanned for CLAUDE.md files, each linked to a profile; null uses <see cref="ProjectsRoot"/>.</param>
/// <param name="ProfileInsights">Per profile: where its weekly /insights report goes and the week last mailed.</param>
public sealed record AppSettings(
    bool Topmost = false,
    double? Left = null,
    double? Top = null,
    string? ClaudePath = null,
    bool? StartWithWindows = null,
    string? ProjectsRoot = AppSettings.DefaultProjectsRoot,
    string? InsightsEmail = null,
    DateTimeOffset? InsightsSentFor = null,
    int? RefreshMinutes = null,
    bool WindowOpen = false,
    IReadOnlyList<ClaudeProfile>? Profiles = null,
    IReadOnlyList<ProjectFolder>? ProjectFolders = null,
    IReadOnlyList<ProfileInsights>? ProfileInsights = null)
{
    public const string DefaultProjectsRoot = @"D:\";

    public const int DefaultRefreshMinutes = 1;

    public const int MinRefreshMinutes = 1;

    /// <summary>The chart joins samples up to three of these apart (<c>ChartMath.MaxGap</c>); keep the two in step.</summary>
    public const int MaxRefreshMinutes = 5;

    /// <summary><see cref="ProjectsRoot"/>, or the default when the file sets it to null or blank.</summary>
    public string EffectiveProjectsRoot => string.IsNullOrWhiteSpace(ProjectsRoot) ? DefaultProjectsRoot : ProjectsRoot;

    /// <summary><see cref="RefreshMinutes"/> as a poll interval: the default when unset, clamped to the allowed range.</summary>
    public TimeSpan EffectiveRefreshInterval => TimeSpan.FromMinutes(
        RefreshMinutes is int minutes ? Math.Clamp(minutes, MinRefreshMinutes, MaxRefreshMinutes) : DefaultRefreshMinutes);

    /// <summary>
    /// Whether to show the window at start: always unless started with --hidden (logon, or the daily restart, which
    /// goes through the logon task); then only if it was open before, so a restart puts back an open window.
    /// </summary>
    public bool ShowWindowAtStart(bool startHidden) => !startHidden || WindowOpen;

    /// <summary><see cref="ProjectFolders"/>; for an older file, its <see cref="ProjectsRoot"/> linked to the first profile.</summary>
    public IReadOnlyList<ProjectFolder> EffectiveProjectFolders(IReadOnlyList<ClaudeProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        return ProjectFolders ?? [new ProjectFolder(EffectiveProjectsRoot, profiles.Count > 0 ? profiles[0].ConfigDir : null)];
    }

    /// <summary>
    /// Where <paramref name="profile"/>'s weekly /insights report is mailed (null: not at all) and the reset it was last
    /// mailed for. The older single address and week belong to the first of <paramref name="profiles"/>.
    /// </summary>
    public (string? Email, DateTimeOffset? SentFor) InsightsFor(ClaudeProfile profile, IReadOnlyList<ClaudeProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(profiles);
        if (ProfileInsights?.FirstOrDefault(i => profile.Matches(i.ConfigDir)) is { } entry)
        {
            return (entry.Email, entry.SentFor);
        }

        return profiles.Count > 0 && profiles[0].Matches(profile.ConfigDir) ? (InsightsEmail, InsightsSentFor) : (null, null);
    }

    /// <summary>Records that <paramref name="profile"/>'s report was mailed for <paramref name="reset"/>.</summary>
    public AppSettings WithInsightsSentFor(ClaudeProfile profile, IReadOnlyList<ClaudeProfile> profiles, DateTimeOffset reset)
    {
        var (email, _) = InsightsFor(profile, profiles);
        var moved = WithLegacyInsightsMoved(profiles);
        var entries = (moved.ProfileInsights ?? []).Where(i => !profile.Matches(i.ConfigDir)).ToList();
        entries.Add(new ProfileInsights(profile.ConfigDir, email, reset));
        return moved with { ProfileInsights = entries };
    }

    /// <summary>
    /// One insights entry per profile, with the given addresses (blank: off) and the weeks already mailed. Entries
    /// of profiles not in the list are dropped.
    /// </summary>
    public AppSettings WithInsightsEmails(IReadOnlyList<ClaudeProfile> profiles, IReadOnlyList<string?> emails)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(emails);
        var entries = profiles
            .Select((p, i) => new ProfileInsights(
                p.ConfigDir,
                string.IsNullOrWhiteSpace(emails[i]) ? null : emails[i]!.Trim(),
                InsightsFor(p, profiles).SentFor))
            .ToList();
        return this with { ProfileInsights = entries, InsightsEmail = null, InsightsSentFor = null };
    }

    /// <summary>Moves the older single address and week into an entry for the first profile.</summary>
    public AppSettings WithLegacyInsightsMoved(IReadOnlyList<ClaudeProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        if ((InsightsEmail is null && InsightsSentFor is null) || profiles.Count == 0)
        {
            return this;
        }

        var first = profiles[0];
        var entries = (ProfileInsights ?? []).ToList();
        if (!entries.Any(i => first.Matches(i.ConfigDir)))
        {
            entries.Add(new ProfileInsights(first.ConfigDir, InsightsEmail, InsightsSentFor));
        }

        return this with { ProfileInsights = entries, InsightsEmail = null, InsightsSentFor = null };
    }
}

/// <param name="ConfigDir">The profile's config folder.</param>
/// <param name="Email">Where its weekly /insights report is mailed; null turns its weekly run off.</param>
/// <param name="SentFor">The weekly reset its last report was mailed for, so each week is sent once.</param>
public sealed record ProfileInsights(string ConfigDir, string? Email, DateTimeOffset? SentFor);
