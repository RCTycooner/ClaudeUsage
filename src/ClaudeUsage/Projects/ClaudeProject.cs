using ClaudeUsage.Profiles;

namespace ClaudeUsage.Projects;

/// <summary>A folder that holds a CLAUDE.md file.</summary>
/// <param name="Name">The folder's own name, shown in the menus (e.g. "Othello" for D:\Git\Othello).</param>
/// <param name="Directory">Full path of the folder.</param>
/// <param name="Profile">The profile Claude Code is started with for this project; null for the inherited one.</param>
public sealed record ClaudeProject(string Name, string Directory, ClaudeProfile? Profile = null);

/// <summary>A folder scanned for projects, and the profile its projects open with.</summary>
/// <param name="Path">The folder.</param>
/// <param name="ConfigDir">Config folder of the linked profile; null (or an unknown one) means the first profile.</param>
public sealed record ProjectFolder(string Path, string? ConfigDir);

/// <summary>A profile's projects, across all folders linked to it, as the menus show them.</summary>
/// <param name="Profile">The profile (the first menu level).</param>
/// <param name="Projects">Its projects, sorted; empty while scanning or when none were found.</param>
/// <param name="EmptyText">What the menu shows when <paramref name="Projects"/> is empty.</param>
public sealed record ProjectGroup(ClaudeProfile Profile, IReadOnlyList<ClaudeProject> Projects, string EmptyText);
