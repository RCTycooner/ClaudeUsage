using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;

namespace ClaudeUsage.Tests;

public sealed class ProjectCatalogTests
{
    private static readonly ClaudeProfile s_a = new("Calidos", @"C:\Users\me\.claude-Calidos");
    private static readonly ClaudeProfile s_b = new("RC-Tech", @"C:\Users\me\.claude-RC-Tech");

    [Fact]
    public void Starts_scanning_and_BeginScan_returns_to_scanning_after_a_result()
    {
        var catalog = new ProjectCatalog([s_a], [new ProjectFolder(@"D:\", s_a.ConfigDir)]);
        int changes = 0;
        catalog.Changed += (_, _) => changes++;

        Assert.True(catalog.IsScanning);
        var group = Assert.Single(catalog.Groups);
        Assert.Empty(group.Projects);
        Assert.Equal("Scanning for CLAUDE.md…", group.EmptyText);

        catalog.SetResults(catalog.Generation, [(catalog.Folders[0], [new ClaudeProject("Othello", @"D:\Git\Othello")])]);
        Assert.False(catalog.IsScanning);

        catalog.BeginScan();
        Assert.True(catalog.IsScanning);
        Assert.Empty(catalog.Groups[0].Projects);
        Assert.Equal(2, changes);
    }

    [Fact]
    public void Groups_projects_per_profile_across_its_folders_sorted_and_tagged_with_the_profile()
    {
        var catalog = new ProjectCatalog(
            [s_a, s_b],
            [new ProjectFolder(@"D:\Calidos", s_a.ConfigDir), new ProjectFolder(@"D:\RC", s_b.ConfigDir), new ProjectFolder(@"E:\More", s_a.ConfigDir)]);

        catalog.SetResults(catalog.Generation, [
            (catalog.Folders[0], [new ClaudeProject("Zeta", @"D:\Calidos\Zeta")]),
            (catalog.Folders[1], [new ClaudeProject("Widget", @"D:\RC\Widget")]),
            (catalog.Folders[2], [new ClaudeProject("Alpha", @"E:\More\Alpha"), new ClaudeProject("Zeta", @"D:\Calidos\Zeta")]),
        ]);

        Assert.Equal([s_a, s_b], catalog.Groups.Select(g => g.Profile));
        Assert.Equal(["Alpha", "Zeta"], catalog.Groups[0].Projects.Select(p => p.Name));
        Assert.All(catalog.Groups[0].Projects, p => Assert.Equal(s_a, p.Profile));
        Assert.Equal(s_b, Assert.Single(catalog.Groups[1].Projects).Profile);
    }

    [Fact]
    public void A_folder_linked_to_an_unknown_profile_goes_to_the_first_profile()
    {
        var catalog = new ProjectCatalog([s_a, s_b], [new ProjectFolder(@"D:\", @"C:\gone"), new ProjectFolder(@"E:\", null)]);

        Assert.All(catalog.Folders, f => Assert.Equal(s_a.ConfigDir, f.ConfigDir));
    }

    [Fact]
    public void EmptyText_tells_apart_no_folders_and_nothing_found()
    {
        var catalog = new ProjectCatalog([s_a, s_b], [new ProjectFolder(@"E:\Code", s_a.ConfigDir)]);

        catalog.SetResults(catalog.Generation, [(catalog.Folders[0], [])]);

        Assert.Equal(@"No CLAUDE.md found under E:\Code", catalog.Groups[0].EmptyText);
        Assert.Equal("No project folders linked (see Settings)", catalog.Groups[1].EmptyText);
    }

    [Fact]
    public void Results_of_an_older_scan_are_dropped()
    {
        var catalog = new ProjectCatalog([s_a], [new ProjectFolder(@"D:\", s_a.ConfigDir)]);
        int stale = catalog.Generation;

        catalog.Reconfigure([s_b], [new ProjectFolder(@"E:\", s_b.ConfigDir)]);
        catalog.SetResults(stale, [(new ProjectFolder(@"D:\", s_a.ConfigDir), [new ClaudeProject("Old", @"D:\Old")])]);

        Assert.True(catalog.IsScanning);
        Assert.Equal(s_b, Assert.Single(catalog.Groups).Profile);
    }
}
