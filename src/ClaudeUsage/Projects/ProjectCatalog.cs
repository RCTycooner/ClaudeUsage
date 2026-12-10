using ClaudeUsage.Profiles;

namespace ClaudeUsage.Projects;

/// <summary>
/// The scanned projects, grouped per profile, shared by the tray menu and the window's projects button. Only
/// touched on the UI thread: the scan runs in the background and the result is handed over with
/// <see cref="SetResults"/>, tagged with the <see cref="Generation"/> it was started for so a stale scan is dropped.
/// </summary>
public sealed class ProjectCatalog
{
    private IReadOnlyList<(ProjectFolder Folder, IReadOnlyList<ClaudeProject> Projects)>? _results;

    public ProjectCatalog(IReadOnlyList<ClaudeProfile> profiles, IReadOnlyList<ProjectFolder> folders)
    {
        Configure(profiles, folders);
    }

    public event EventHandler? Changed;

    public IReadOnlyList<ClaudeProfile> Profiles { get; private set; } = [];

    /// <summary>The folders to scan, each linked to one of <see cref="Profiles"/> (an unknown link goes to the first).</summary>
    public IReadOnlyList<ProjectFolder> Folders { get; private set; } = [];

    /// <summary>Changes on every <see cref="BeginScan()"/>; a scan hands it back to <see cref="SetResults"/>.</summary>
    public int Generation { get; private set; }

    public bool IsScanning => _results is null;

    /// <summary>One group per profile, in profile order.</summary>
    public IReadOnlyList<ProjectGroup> Groups { get; private set; } = [];

    /// <summary>Drops the current lists so the menus show "Scanning…" until <see cref="SetResults"/>.</summary>
    public void BeginScan()
    {
        Generation++;
        _results = null;
        Rebuild();
    }

    /// <summary>Switches to other profiles or folders and drops the lists, as <see cref="BeginScan()"/>; the caller scans.</summary>
    public void Reconfigure(IReadOnlyList<ClaudeProfile> profiles, IReadOnlyList<ProjectFolder> folders)
    {
        Configure(profiles, folders);
        BeginScan();
    }

    /// <summary>The projects found per folder; ignored unless <paramref name="generation"/> is the current one.</summary>
    public void SetResults(int generation, IReadOnlyList<(ProjectFolder Folder, IReadOnlyList<ClaudeProject> Projects)> results)
    {
        if (generation != Generation)
        {
            return;
        }

        _results = results;
        Rebuild();
    }

    private void Configure(IReadOnlyList<ClaudeProfile> profiles, IReadOnlyList<ProjectFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        ArgumentNullException.ThrowIfNull(folders);
        Profiles = profiles;
        Folders = [.. folders.Select(f => f with { ConfigDir = ProfileFor(f)?.ConfigDir })];
        Generation++;
        _results = null;
        Groups = BuildGroups();
    }

    private ClaudeProfile? ProfileFor(ProjectFolder folder) =>
        Profiles.FirstOrDefault(p => p.Matches(folder.ConfigDir)) ?? (Profiles.Count > 0 ? Profiles[0] : null);

    private void Rebuild()
    {
        Groups = BuildGroups();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private List<ProjectGroup> BuildGroups()
    {
        var groups = new List<ProjectGroup>(Profiles.Count);
        foreach (var profile in Profiles)
        {
            var folders = Folders.Where(f => profile.Matches(f.ConfigDir)).Select(f => f.Path).ToList();
            if (folders.Count == 0)
            {
                groups.Add(new ProjectGroup(profile, [], "No project folders linked (see Settings)"));
                continue;
            }

            if (_results is null)
            {
                groups.Add(new ProjectGroup(profile, [], $"Scanning for {ProjectScanner.MarkerFileName}…"));
                continue;
            }

            var projects = _results
                .Where(r => profile.Matches(r.Folder.ConfigDir))
                .SelectMany(r => r.Projects)
                .DistinctBy(p => p.Directory, StringComparer.OrdinalIgnoreCase)
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(p => p.Directory, StringComparer.OrdinalIgnoreCase)
                .Select(p => p with { Profile = profile })
                .ToList();
            groups.Add(new ProjectGroup(
                profile, projects, $"No {ProjectScanner.MarkerFileName} found under {string.Join("; ", folders)}"));
        }

        return groups;
    }
}
