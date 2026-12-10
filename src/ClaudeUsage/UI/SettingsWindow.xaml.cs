using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Input;
using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;
using ClaudeUsage.Usage;
using Microsoft.Win32;

namespace ClaudeUsage.UI;

/// <summary>A profile row of the settings window.</summary>
public sealed class ProfileRow : ObservableObject
{
    private string _name = "";
    private string _folder = "";
    private string _insightsEmail = "";

    /// <summary>Raises a change, so the projects folders' drop-downs follow a rename.</summary>
    public string Name { get => _name; set => Set(ref _name, value); }

    public string Folder { get => _folder; set => Set(ref _folder, value); }

    public string InsightsEmail { get => _insightsEmail; set => Set(ref _insightsEmail, value); }
}

/// <summary>A projects folder row of the settings window, linked to one of the profile rows.</summary>
public sealed class FolderRow : ObservableObject
{
    private string _path = "";
    private ProfileRow? _profile;

    public string Path { get => _path; set => Set(ref _path, value); }

    public ProfileRow? Profile { get => _profile; set => Set(ref _profile, value); }
}

/// <summary>
/// Edits the user-facing parts of settings.json. Save raises <see cref="Saved"/> with the new settings and closes;
/// the app applies and writes them. Position is not shown: the widget keeps that up to date itself.
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly AppSettings _settings;
    private readonly IReadOnlyList<ClaudeProfile> _current;
    private readonly Func<IReadOnlyList<ClaudeProfile>> _detect;

    /// <param name="settings">The settings as the app currently has them.</param>
    /// <param name="current">The profiles the app currently watches.</param>
    /// <param name="detect">Finds the profiles on this machine (for "Detect again", and to tell whether to store the list).</param>
    public SettingsWindow(AppSettings settings, IReadOnlyList<ClaudeProfile> current, Func<IReadOnlyList<ClaudeProfile>> detect)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(detect);
        InitializeComponent();
        _settings = settings;
        _current = current;
        _detect = detect;

        foreach (var profile in current)
        {
            ProfileRows.Add(new ProfileRow
            {
                Name = profile.Name,
                Folder = profile.ConfigDir,
                InsightsEmail = settings.InsightsFor(profile, current).Email ?? "",
            });
        }

        foreach (var folder in settings.EffectiveProjectFolders(current))
        {
            FolderRows.Add(new FolderRow { Path = folder.Path, Profile = RowFor(folder.ConfigDir) ?? ProfileRows.FirstOrDefault() });
        }

        DataContext = this;
        ClaudePathBox.Text = settings.ClaudePath ?? string.Empty;
        ProjectsHint.Text =
            $"Scanned for {ProjectScanner.MarkerFileName} files. The projects menu lists them under their profile, and opens Claude Code with that profile.";
        RefreshMinutesBox.Text = settings.RefreshMinutes?.ToString(CultureInfo.InvariantCulture) ?? string.Empty;
        RefreshMinutesHint.Text =
            $"How often /usage is checked, {AppSettings.MinRefreshMinutes} to {AppSettings.MaxRefreshMinutes} minutes. Uses no tokens. Leave blank for {AppSettings.DefaultRefreshMinutes}.";
        TopmostBox.IsChecked = settings.Topmost;
        StartWithWindowsBox.IsChecked = settings.StartWithWindows == true;
    }

    /// <summary>Raised on Save with the edited settings (position fields unchanged).</summary>
    public event EventHandler<AppSettings>? Saved;

    public ObservableCollection<ProfileRow> ProfileRows { get; } = [];

    public ObservableCollection<FolderRow> FolderRows { get; } = [];

    private ProfileRow? RowFor(string? configDir) =>
        configDir is null ? null : ProfileRows.FirstOrDefault(r => ClaudeProfile.SamePath(r.Folder, configDir));

    private void OnBrowseClaudeClick(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Find the Claude CLI",
            Filter = $"Claude CLI|{ClaudeCliUsageSource.ExeName};{ClaudeCliUsageSource.CmdName}|Programs (*.exe, *.cmd)|*.exe;*.cmd",
        };

        // Start where the current (or auto-detected) CLI lives.
        if (ClaudeCliUsageSource.ResolveExe(ClaudePathBox.Text) is { } current)
        {
            dialog.InitialDirectory = System.IO.Path.GetDirectoryName(current);
            dialog.FileName = System.IO.Path.GetFileName(current);
        }

        if (dialog.ShowDialog(this) == true)
        {
            ClaudePathBox.Text = dialog.FileName;
        }
    }

    /// <summary>A folder picker starting at <paramref name="current"/>, or <paramref name="fallback"/>; null when cancelled.</summary>
    private string? PickFolder(string title, string current, string fallback)
    {
        string start = current.Trim().Trim('"');
        var dialog = new OpenFolderDialog { Title = title, InitialDirectory = Directory.Exists(start) ? start : fallback };
        return dialog.ShowDialog(this) == true ? dialog.FolderName : null;
    }

    private void OnBrowseProfileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileRow row }
            && PickFolder("Claude config folder", row.Folder, ClaudeProfile.Home) is { } folder)
        {
            row.Folder = folder;
        }
    }

    private void OnAddProfileClick(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Claude config folder (CLAUDE_CONFIG_DIR)", "", ClaudeProfile.Home) is not { } folder)
        {
            return;
        }

        string name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(folder));
        if (name.StartsWith(ProfileDiscovery.Prefix, StringComparison.OrdinalIgnoreCase) && name.Length > ProfileDiscovery.Prefix.Length)
        {
            name = name[ProfileDiscovery.Prefix.Length..];
        }

        ProfileRows.Add(new ProfileRow { Name = name, Folder = folder });
    }

    private void OnRemoveProfileClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ProfileRow row })
        {
            foreach (var folder in FolderRows.Where(f => f.Profile == row))
            {
                folder.Profile = null;
            }

            ProfileRows.Remove(row);
        }
    }

    /// <summary>Replaces the profile rows with the detected profiles, keeping addresses and folder links by config folder.</summary>
    private void OnDetectProfilesClick(object sender, RoutedEventArgs e)
    {
        var old = ProfileRows.ToList();
        var links = FolderRows.Select(f => (Row: f, f.Profile?.Folder)).ToList();
        ProfileRows.Clear();
        foreach (var profile in _detect())
        {
            ProfileRows.Add(new ProfileRow
            {
                Name = profile.Name,
                Folder = profile.ConfigDir,
                InsightsEmail = old.FirstOrDefault(r => ClaudeProfile.SamePath(r.Folder, profile.ConfigDir))?.InsightsEmail ?? "",
            });
        }

        foreach (var (row, folder) in links)
        {
            row.Profile = RowFor(folder);
        }
    }

    private void OnBrowseFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderRow row }
            && PickFolder("Projects folder", row.Path, AppSettings.DefaultProjectsRoot) is { } folder)
        {
            row.Path = folder;
        }
    }

    private void OnAddFolderClick(object sender, RoutedEventArgs e)
    {
        if (PickFolder("Projects folder", "", AppSettings.DefaultProjectsRoot) is { } folder)
        {
            FolderRows.Add(new FolderRow { Path = folder, Profile = ProfileRows.FirstOrDefault() });
        }
    }

    private void OnRemoveFolderClick(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: FolderRow row })
        {
            FolderRows.Remove(row);
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        List<SettingsForm.ProfileEntry> profiles = [.. ProfileRows.Select(r => new SettingsForm.ProfileEntry(r.Name, r.Folder, r.InsightsEmail))];
        List<SettingsForm.FolderEntry> folders = [.. FolderRows.Select(f => new SettingsForm.FolderEntry(
            f.Path, f.Profile is null ? -1 : ProfileRows.IndexOf(f.Profile)))];
        if (SettingsForm.Validate(ClaudePathBox.Text, RefreshMinutesBox.Text, profiles, folders) is { } error)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        Saved?.Invoke(this, SettingsForm.Apply(
            _settings, ClaudePathBox.Text, RefreshMinutesBox.Text, TopmostBox.IsChecked == true,
            StartWithWindowsBox.IsChecked == true, profiles, folders, _current, _detect()));
        Close();
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => Close();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
            e.Handled = true;
        }
    }
}
