using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;
using ClaudeUsage.Usage;
using Drawing = System.Drawing;
using WinForms = System.Windows.Forms;

namespace ClaudeUsage.Tray;

/// <summary>System tray icon with a context menu. All WinForms types live in this folder.</summary>
public sealed partial class TrayIcon : IDisposable
{
    private static readonly MethodInfo? s_showContextMenu =
        typeof(WinForms.NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);

    private readonly WinForms.NotifyIcon _notifyIcon;
    private readonly WinForms.ContextMenuStrip _menu;
    private readonly IStartupRegistration _startup;
    private readonly WinForms.ToolStripMenuItem _refreshItem;
    private readonly WinForms.ToolStripMenuItem _startupItem;
    private readonly List<(ProfileUsage Profile, WinForms.ToolStripMenuItem Session, WinForms.ToolStripMenuItem Week, WinForms.ToolStripMenuItem Model)> _stats = [];
    private readonly List<WinForms.ToolStripItem> _statItems = [];
    private readonly WinForms.ToolStripMenuItem _projectsItem;
    private readonly ProjectCatalog _projects;
    private readonly Drawing.Icon _icon;
    private Drawing.Font? _headerFont;
    private bool _ignoreNextMouseUp;
    private bool _disposed;

    public TrayIcon(IStartupRegistration startup, ProjectCatalog projects)
    {
        _startup = startup;
        _projects = projects;
        _icon = CreateIcon();
        _menu = new WinForms.ContextMenuStrip();

        // The stat lines go above this separator (see SetProfiles).
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add("Show UI", null, (_, _) => ShowUiRequested?.Invoke(this, EventArgs.Empty));
        _projectsItem = new WinForms.ToolStripMenuItem("Claude projects");
        _menu.Items.Add(_projectsItem);
        _refreshItem = (WinForms.ToolStripMenuItem)_menu.Items.Add("Refresh now", null, (_, _) => RefreshRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add("Open data folder", null, (_, _) => OpenDataFolder());
        _startupItem = new WinForms.ToolStripMenuItem("Start with Windows") { CheckOnClick = false };
        _startupItem.Click += OnStartupClick;
        _menu.Items.Add(_startupItem);
        _menu.Items.Add("Settings…", null, (_, _) => SettingsRequested?.Invoke(this, EventArgs.Empty));
        _menu.Items.Add(new WinForms.ToolStripSeparator());
        _menu.Items.Add("Quit", null, (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty));

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icon,
            Text = UsageText.WaitingTooltip,
            ContextMenuStrip = _menu,
            Visible = true,
        };
        _notifyIcon.MouseUp += OnMouseUp;
        _notifyIcon.MouseDoubleClick += OnMouseDoubleClick;
        _menu.Opening += OnMenuOpening;
        _projects.Changed += OnProjectsChanged;
        RefreshStatItems();
        RefreshProjectItems();
    }

    public event EventHandler? ShowUiRequested;

    public event EventHandler? QuitRequested;

    /// <summary>Raised after the user toggles "Start with Windows", with the registration state it ended in.</summary>
    public event EventHandler<bool>? StartWithWindowsChanged;

    public event EventHandler? RefreshRequested;

    public event EventHandler? SettingsRequested;

    /// <summary>Raised when the user picks a project from the "Claude projects" submenu.</summary>
    public event EventHandler<ClaudeProject>? OpenProjectRequested;

    /// <summary>Raised when the user picks "Rescan" in the "Claude projects" submenu.</summary>
    public event EventHandler? RescanProjectsRequested;

    /// <summary>Disables "Refresh now" while a refresh is running.</summary>
    public void SetRefreshing(bool refreshing) => _refreshItem.Enabled = !refreshing;

    /// <summary>Shows stat lines for these profiles (under a name line each when there are several).</summary>
    public void SetProfiles(IReadOnlyList<ProfileUsage> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        foreach (var item in _statItems)
        {
            _menu.Items.Remove(item);
            item.Dispose();
        }

        _statItems.Clear();
        _stats.Clear();
        int index = 0;
        foreach (var profile in profiles)
        {
            if (profiles.Count > 1)
            {
                if (index > 0)
                {
                    Insert(new WinForms.ToolStripSeparator());
                }

                var header = Insert(new WinForms.ToolStripMenuItem(profile.Profile.Name.Replace("&", "&&", StringComparison.Ordinal)));
                header.Font = _headerFont ??= new Drawing.Font(_menu.Font, Drawing.FontStyle.Bold);
            }

            _stats.Add((profile, Insert(new WinForms.ToolStripMenuItem()), Insert(new WinForms.ToolStripMenuItem()), Insert(new WinForms.ToolStripMenuItem())));
        }

        Update();

        T Insert<T>(T item)
            where T : WinForms.ToolStripItem
        {
            _menu.Items.Insert(index++, item);
            _statItems.Add(item);
            return item;
        }
    }

    /// <summary>
    /// Shows each profile's last known snapshot in the tooltip and stat items. After a failed poll the last known
    /// values stay, marked as stale in the tooltip. The icon itself is static.
    /// </summary>
    public void Update()
    {
        string text = UsageText.Truncate(UsageText.ProfilesTooltip(
            [.. _stats.Select(s => (s.Profile.Profile.Name, s.Profile.State.Latest, s.Profile.State.LastError is not null))]));
        if (!string.Equals(_notifyIcon.Text, text, StringComparison.Ordinal))
        {
            _notifyIcon.Text = text;
        }

        RefreshStatItems();
    }

    /// <summary>Hides and disposes the icon. Safe to call more than once (also from the crash handler).</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.MouseUp -= OnMouseUp;
        _notifyIcon.MouseDoubleClick -= OnMouseDoubleClick;
        _menu.Opening -= OnMenuOpening;
        _projects.Changed -= OnProjectsChanged;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
        _headerFont?.Dispose();
    }

    /// <summary>Renders the static icon once at the tray's small icon size.</summary>
    private static Drawing.Icon CreateIcon()
    {
        using var bitmap = TrayIconRenderer.Render(WinForms.SystemInformation.SmallIconSize);

        // Clone so the icon owns its data, then free the GDI handle from GetHicon.
        nint hIcon = bitmap.GetHicon();
        try
        {
            using var temp = Drawing.Icon.FromHandle(hIcon);
            return (Drawing.Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    private static void OpenDataFolder()
    {
        string folder = SettingsStore.DefaultFolder;
        Directory.CreateDirectory(folder);
        using var _ = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", $"\"{folder}\"") { UseShellExecute = true });
    }

    private void OnStartupClick(object? sender, EventArgs e)
    {
        try
        {
            _startup.SetEnabled(!_startup.IsEnabled);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // Leave the checkbox as the registry reports it.
        }

        _startupItem.Checked = _startup.IsEnabled;
        StartWithWindowsChanged?.Invoke(this, _startupItem.Checked);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint handle);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint handle);

    private void OnMenuOpening(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        RefreshStatItems();
        _startupItem.Checked = _startup.IsEnabled;
    }

    /// <summary>
    /// Recomputes the countdowns, so they are current whenever the menu opens. Stat lines are enabled so they render
    /// in normal (readable) text rather than greyed out, but they have no click action.
    /// </summary>
    private void RefreshStatItems()
    {
        var now = DateTimeOffset.Now;
        foreach (var (profile, session, week, model) in _stats)
        {
            var snapshot = profile.State.Latest;
            session.Text = UsageText.MenuLine("Session", snapshot?.Session, now);
            session.Visible = UsageSnapshot.ShowsSession(snapshot);
            week.Text = UsageText.MenuLine("Week", snapshot?.Week, now);
            model.Text = UsageText.MenuLine(snapshot?.ModelWeekLabel ?? UsageSnapshot.DefaultModelWeekLabel, snapshot?.ModelWeek, now);
        }
    }

    private void OnProjectsChanged(object? sender, EventArgs e) => RefreshProjectItems();

    /// <summary>
    /// A submenu per profile (a flat list with only one) with an item per project (full path as tooltip), or a
    /// disabled line while scanning or when none were found; then "Rescan", disabled while a scan runs.
    /// </summary>
    private void RefreshProjectItems()
    {
        DisposeItems(_projectsItem.DropDownItems);
        var groups = _projects.Groups;
        if (groups is [var only])
        {
            AddProjectItems(_projectsItem.DropDownItems, only);
        }
        else
        {
            foreach (var group in groups)
            {
                var item = new WinForms.ToolStripMenuItem(MenuText(group.Profile.Name)) { ToolTipText = group.Profile.ConfigDir };
                AddProjectItems(item.DropDownItems, group);
                _projectsItem.DropDownItems.Add(item);
            }
        }

        _projectsItem.DropDownItems.Add(new WinForms.ToolStripSeparator());
        var rescan = new WinForms.ToolStripMenuItem("Rescan") { Enabled = !_projects.IsScanning };
        rescan.Click += (_, _) => RescanProjectsRequested?.Invoke(this, EventArgs.Empty);
        _projectsItem.DropDownItems.Add(rescan);
    }

    // "&" would otherwise mark the next letter as the access key.
    private static string MenuText(string text) => text.Replace("&", "&&", StringComparison.Ordinal);

    /// <summary>Removes and disposes the items, submenus included (Clear alone leaves them to the finalizer).</summary>
    private static void DisposeItems(WinForms.ToolStripItemCollection items)
    {
        foreach (var item in items.Cast<WinForms.ToolStripItem>().ToList())
        {
            if (item is WinForms.ToolStripDropDownItem { HasDropDownItems: true } dropDown)
            {
                DisposeItems(dropDown.DropDownItems);
            }

            items.Remove(item);
            item.Dispose();
        }
    }

    private void AddProjectItems(WinForms.ToolStripItemCollection items, ProjectGroup group)
    {
        if (group.Projects.Count == 0)
        {
            items.Add(new WinForms.ToolStripMenuItem(MenuText(group.EmptyText)) { Enabled = false });
            return;
        }

        foreach (var project in group.Projects)
        {
            var item = new WinForms.ToolStripMenuItem(MenuText(project.Name)) { ToolTipText = project.Directory };
            item.Click += (_, _) => OpenProjectRequested?.Invoke(this, project);
            items.Add(item);
        }
    }

    private void OnMouseDoubleClick(object? sender, WinForms.MouseEventArgs e)
    {
        // A double click raises MouseUp twice; the first already opened the menu.
        if (e.Button == WinForms.MouseButtons.Left)
        {
            _ignoreNextMouseUp = true;
        }
    }

    private void OnMouseUp(object? sender, WinForms.MouseEventArgs e)
    {
        // Right click already opens the ContextMenuStrip; make left click do the same.
        if (e.Button != WinForms.MouseButtons.Left)
        {
            return;
        }

        if (_ignoreNextMouseUp)
        {
            _ignoreNextMouseUp = false;
            return;
        }

        if (_menu.Visible)
        {
            return;
        }

        if (s_showContextMenu is not null)
        {
            s_showContextMenu.Invoke(_notifyIcon, null);
        }
        else
        {
            // Without foreground activation the menu would not close when the user clicks elsewhere.
            SetForegroundWindow(_menu.Handle);
            _menu.Show(WinForms.Cursor.Position);
        }
    }
}
