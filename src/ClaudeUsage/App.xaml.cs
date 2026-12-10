using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Threading;
using ClaudeUsage.Insights;
using ClaudeUsage.Profiles;
using ClaudeUsage.Projects;
using ClaudeUsage.Storage;
using ClaudeUsage.Tray;
using ClaudeUsage.UI;
using ClaudeUsage.Usage;

namespace ClaudeUsage;

public partial class App : Application, IDisposable
{
    private const string MutexName = @"Local\ClaudeUsageWidget";
    private const string ShowEventName = @"Local\ClaudeUsageWidget.Show";

    private Mutex? _instanceMutex;
    private EventWaitHandle? _showEvent;
    private CancellationTokenSource? _listenerCts;
    private SettingsStore? _settingsStore;
    private TrayIcon? _tray;
    private MainWindow? _window;
    private FileLogger? _logger;
    private MainViewModel? _viewModel;
    private RunKeyStartupRegistration? _startup;
    private ProjectCatalog? _projects;
    private SettingsWindow? _settingsWindow;
    private readonly string _dataFolder = SettingsStore.DefaultFolder;

    // The profiles watched, and one monitor (poller, history, insights) per profile, in the same order.
    private IReadOnlyList<ClaudeProfile> _profiles = [];
    private List<ProfileMonitor> _monitors = [];

    /// <summary>True once the app is really exiting, so the window's Closing handler lets it close.</summary>
    public bool IsQuitting { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Debug aid: --snapshot <path.png> renders the window with synthetic data and exits (see SnapshotRenderer).
        if (e.Args is ["--snapshot", var snapshotPath])
        {
            SnapshotRenderer.Render(snapshotPath);
            Shutdown();
            return;
        }

        // --snapshot-history <path.png> [days]: the same for the history window, showing all or the last [days].
        if (e.Args is ["--snapshot-history", var historySnapshotPath, .. var rest] && rest.Length <= 1)
        {
            SnapshotRenderer.RenderHistory(
                historySnapshotPath,
                rest is [var days] && double.TryParse(days, CultureInfo.InvariantCulture, out double d) ? TimeSpan.FromDays(d) : null);
            Shutdown();
            return;
        }

        // --snapshot-settings <path.png>: the settings window with two example profiles.
        if (e.Args is ["--snapshot-settings", var settingsSnapshotPath])
        {
            SnapshotRenderer.RenderSettings(settingsSnapshotPath);
            Shutdown();
            return;
        }

        var folder = _dataFolder;
        _logger = new FileLogger(folder);
        HookLastChanceHandlers();

        if (!TryBecomeFirstInstance())
        {
            Shutdown();
            return;
        }

        // --hidden (used by the Start-with-Windows entry): start in the tray without showing the window.
        bool startHidden = e.Args.Contains(RunKeyStartupRegistration.HiddenArgument, StringComparer.OrdinalIgnoreCase);

        _settingsStore = new SettingsStore(folder);
        var startup = _startup = new RunKeyStartupRegistration();
        var settings = ApplyStartWithWindows(startup, _settingsStore.Load());

        // Show the last known values straight away; polling starts once the window and tray exist.
        _profiles = ProfileDiscovery.Resolve(settings.Profiles, ClaudeProfile.Home);
        _monitors = CreateMonitors(_profiles, settings);
        var viewModel = _viewModel = new MainViewModel([.. _monitors.Select(m => m.Usage)]);
        viewModel.Start();
        var projects = _projects = new ProjectCatalog(_profiles, settings.EffectiveProjectFolders(_profiles));
        _window = new MainWindow(_settingsStore, settings, viewModel, projects);
        _window.OpenProjectRequested += (_, project) => OpenProject(project);
        _window.RescanProjectsRequested += (_, _) => RescanProjects(projects);
        _window.SettingsRequested += (_, _) => ShowSettings();
        _tray = new TrayIcon(startup, projects);
        _tray.SetProfiles([.. _monitors.Select(m => m.Usage)]);
        _tray.OpenProjectRequested += (_, project) => OpenProject(project);
        _tray.RescanProjectsRequested += (_, _) => RescanProjects(projects);
        _ = ScanProjectsAsync(projects);
        _tray.StartWithWindowsChanged += (_, enabled) => _window.SetStartWithWindows(enabled);
        _tray.ShowUiRequested += (_, _) => ShowWindow();
        _tray.QuitRequested += (_, _) => Quit();
        _tray.RefreshRequested += (_, _) => _ = RefreshNowAsync();
        _tray.SettingsRequested += (_, _) => ShowSettings();

        // First poll of each profile runs immediately.
        StartMonitors(_monitors);

        StartListeningForSecondInstance();
        if (settings.ShowWindowAtStart(startHidden))
        {
            _window.Show();
        }
    }

    /// <summary>Windows is signing out or shutting down: close for real, keeping the window's open/closed state.</summary>
    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        IsQuitting = true;
        _window?.SaveNow();
        base.OnSessionEnding(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        Dispose();
        base.OnExit(e);
    }

    public void Dispose()
    {
        GC.SuppressFinalize(this);
        _listenerCts?.Cancel();

        // Stops the pollers and /insights runs and lets the history writes finish (no polls follow).
        StopMonitors(_monitors);
        _tray?.Dispose();
        _settingsStore?.Dispose();
        _showEvent?.Dispose();
        _listenerCts?.Dispose();

        // Log writes run in the background; let them finish.
        _logger?.Flush();
        if (_instanceMutex is not null)
        {
            _instanceMutex.ReleaseMutex();
            _instanceMutex.Dispose();
            _instanceMutex = null;
        }
    }

    /// <summary>
    /// Takes the single-instance mutex. If another instance holds it, or the mutex or event cannot be created or
    /// opened (e.g. created by an elevated instance, access denied), asks the other instance to show its window and
    /// returns false, rather than crashing.
    /// </summary>
    private bool TryBecomeFirstInstance()
    {
        try
        {
            _instanceMutex = new Mutex(initiallyOwned: true, MutexName, out bool isFirst);
            if (!isFirst)
            {
                _instanceMutex.Dispose();
                _instanceMutex = null;
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            _logger?.Log("Could not create the single-instance mutex; assuming another instance is running.", ex);
            _instanceMutex = null;
        }

        try
        {
            _showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or WaitHandleCannotBeOpenedException or IOException)
        {
            _logger?.Log("Could not create the show-window event.", ex);
            _showEvent = null;
        }

        if (_instanceMutex is not null)
        {
            return true;
        }

        _showEvent?.Set();
        _showEvent?.Dispose();
        _showEvent = null;
        return false;
    }

    /// <summary>
    /// Makes the Run key match the saved Start-with-Windows choice; a first run with an older settings file adopts
    /// the current registration and saves it. A registry failure is logged and the settings are kept as they are.
    /// </summary>
    private AppSettings ApplyStartWithWindows(IStartupRegistration startup, AppSettings settings)
    {
        try
        {
            var applied = StartupSync.Apply(startup, settings);
            if (applied != settings)
            {
                _settingsStore?.Save(applied);
            }

            return applied;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            _logger?.Log("Could not apply the saved Start-with-Windows setting.", ex);
            return settings;
        }
    }

    /// <summary>Logs anything that would otherwise vanish or kill the app silently.</summary>
    private void HookLastChanceHandlers()
    {
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnDomainUnhandledException;
        TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
    }

    private void OnDispatcherUnhandledException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        // A widget should survive a bad event handler; log it and keep running.
        _logger?.Log("Unhandled exception on the UI thread (ignored).", e.Exception, e.Exception.StackTrace);
        e.Handled = true;
    }

    private void OnDomainUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        var error = e.ExceptionObject as Exception;
        _logger?.Log($"Fatal unhandled exception (terminating: {e.IsTerminating}).", error, error?.StackTrace);
        _logger?.Flush();

        // The process is going down; remove the tray icon so no ghost icon is left behind.
        try
        {
            _tray?.Dispose();
        }
        catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException or System.ComponentModel.Win32Exception)
        {
            // Best effort.
        }
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        _logger?.Log("Unobserved task exception.", e.Exception, e.Exception.StackTrace);
        e.SetObserved();
    }

    /// <summary>
    /// A monitor per profile, with the history file of the account it is logged in to. An older single history.jsonl
    /// is first handed to the account of the default ~\.claude login, which is the one older versions polled.
    /// </summary>
    private List<ProfileMonitor> CreateMonitors(IReadOnlyList<ClaudeProfile> profiles, AppSettings settings)
    {
        string home = ClaudeProfile.Home;
        HistoryFiles.MigrateLegacy(
            _dataFolder, HistoryFiles.FileName(ClaudeProfile.Default, ProfileDiscovery.AccountId(ClaudeProfile.Default, home)));

        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var monitors = new List<ProfileMonitor>(profiles.Count);
        for (int i = 0; i < profiles.Count; i++)
        {
            var profile = profiles[i];

            // Two profiles logged in to the same account must not share (and both append to) one file.
            string file = HistoryFiles.FileName(profile, ProfileDiscovery.AccountId(profile, home));
            if (!used.Add(file))
            {
                file = HistoryFiles.FileName(profile, null);
                used.Add(file);
            }

            var monitor = new ProfileMonitor(
                new ProfileUsage(profile, new UsageState(), i), _dataFolder, file, settings.ClaudePath,
                settings.EffectiveRefreshInterval, Dispatcher, nameInMail: profiles.Count > 1);
            monitor.LoadHistory();
            monitors.Add(monitor);
        }

        return monitors;
    }

    private void StartMonitors(IEnumerable<ProfileMonitor> monitors)
    {
        foreach (var monitor in monitors)
        {
            monitor.Poller.Updated += (_, snapshot) => OnUsageUpdated(monitor, snapshot);
            monitor.Poller.Failed += (_, failure) => OnUsageFailed(monitor, failure);
            monitor.Poller.Start();
        }
    }

    private static void StopMonitors(IEnumerable<ProfileMonitor> monitors)
    {
        foreach (var monitor in monitors)
        {
            monitor.Dispose();
        }
    }

    /// <summary>"RC-Tech: message" when there are several profiles, so the log says whose poll it was.</summary>
    private string ForProfile(ProfileMonitor monitor, string message) =>
        _monitors.Count > 1 ? $"{monitor.Profile.Name}: {message}" : message;

    private void OnUsageUpdated(ProfileMonitor monitor, UsageSnapshot snapshot)
    {
        // Comparing with the previous snapshot logs a disappearing line once, not on every poll.
        var gone = UsageSnapshot.DisappearedBuckets(monitor.State.Latest, snapshot);
        if (gone.Count > 0)
        {
            _logger?.Log(ForProfile(monitor, $"Usage line(s) no longer in /usage output: {string.Join(", ", gone)}."), detail: snapshot.RawText);
        }

        monitor.History.Append(snapshot);
        monitor.State.SetSnapshot(snapshot, monitor.History.Samples);
        _tray?.Update();
        _ = SendInsightsIfDueAsync(monitor, snapshot);
    }

    /// <summary>
    /// Mails the profile's weekly /insights report when its week has reset (see <see cref="InsightsMailer"/>), to the
    /// profile's own address; failures are logged.
    /// </summary>
    private async Task SendInsightsIfDueAsync(ProfileMonitor monitor, UsageSnapshot snapshot)
    {
        if (_window is null)
        {
            return;
        }

        var profiles = _profiles;
        var (email, sentFor) = _window.Settings.InsightsFor(monitor.Profile, profiles);
        try
        {
            if (await monitor.Insights.SendIfDueAsync(snapshot, email, sentFor) is { } reset)
            {
                _window.SetInsightsSentFor(monitor.Profile, profiles, reset);
                _logger?.Log(ForProfile(monitor, $"Mailed the weekly insights report to {email}."));
            }
        }
        catch (InsightsException ex)
        {
            _logger?.Log(ForProfile(monitor, "Could not mail the weekly insights report."), ex, ex.RawOutput);
        }
        catch (OperationCanceledException)
        {
            // Shutting down, or the profile was removed.
        }
    }

    private void OnUsageFailed(ProfileMonitor monitor, UsagePollFailure failure)
    {
        _logger?.Log(ForProfile(monitor, failure.Message), failure.Error, failure.RawText);
        monitor.State.SetFailure(failure);
        _tray?.Update();
    }

    private async Task RefreshNowAsync()
    {
        _tray?.SetRefreshing(true);
        try
        {
            await Task.WhenAll(_monitors.Select(m => m.Poller.RefreshNowAsync()));
        }
        finally
        {
            _tray?.SetRefreshing(false);
        }
    }

    /// <summary>
    /// Scans the projects folders off the UI thread; the menus show "Scanning…" until it finishes. The result is
    /// dropped if the folders changed or a rescan started meanwhile (a newer scan is running then).
    /// </summary>
    private async Task ScanProjectsAsync(ProjectCatalog catalog)
    {
        int generation = catalog.Generation;
        var folders = catalog.Folders;
        var found = await Task.Run(() => folders.Select(f => (f, Scan(f.Path))).ToList());
        catalog.SetResults(generation, found);

        IReadOnlyList<ClaudeProject> Scan(string root)
        {
            try
            {
                return ProjectScanner.Scan(root);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                _logger?.Log($"Could not scan {root} for projects.", ex);
                return [];
            }
        }
    }

    /// <summary>Starts a fresh scan unless one is already running (the menus disable "Rescan" meanwhile).</summary>
    private void RescanProjects(ProjectCatalog catalog)
    {
        if (catalog.IsScanning)
        {
            return;
        }

        catalog.BeginScan();
        _ = ScanProjectsAsync(catalog);
    }

    private void OpenProject(ClaudeProject project)
    {
        try
        {
            ProjectLauncher.Open(project);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _logger?.Log($"Could not open PowerShell in {project.Directory}.", ex);
            MessageBox.Show($"Could not open PowerShell in {project.Directory}:\n{ex.Message}", "Claude usage",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>Opens the settings window, or brings the open one forward.</summary>
    private void ShowSettings()
    {
        if (_window is null)
        {
            return;
        }

        if (_settingsWindow is null)
        {
            // On top of the widget when the widget stays on top.
            _settingsWindow = new SettingsWindow(_window.Settings, _profiles, () => ProfileDiscovery.Discover(ClaudeProfile.Home))
            {
                Topmost = _window.Topmost,
            };
            _settingsWindow.Saved += (_, settings) => ApplySettings(settings);
            _settingsWindow.Closed += (_, _) => _settingsWindow = null;
            _settingsWindow.Show();
        }

        _settingsWindow.Activate();
    }

    /// <summary>Applies settings from the settings window straight away (no restart needed) and saves them.</summary>
    private void ApplySettings(AppSettings settings)
    {
        if (_window is null)
        {
            return;
        }

        var previous = _window.Settings;
        var previousProfiles = _profiles;

        // The form was filled when the window opened; a report mailed, or the widget shown or hidden, since then
        // must not be forgotten.
        settings = settings with
        {
            WindowOpen = previous.WindowOpen,
            ProfileInsights = settings.ProfileInsights?
                .Select(i => i with { SentFor = previous.InsightsFor(new ClaudeProfile("", i.ConfigDir), previousProfiles).SentFor })
                .ToList(),
        };
        if (_startup is not null && settings.StartWithWindows is bool wanted && wanted != _startup.IsEnabled)
        {
            try
            {
                _startup.SetEnabled(wanted);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
            {
                _logger?.Log("Could not change the Start-with-Windows registration.", ex);
            }

            // Keep what the registry ended up with, as the tray toggle does.
            settings = settings with { StartWithWindows = _startup.IsEnabled };
        }

        _window.ApplySettings(settings);

        var profiles = ProfileDiscovery.Resolve(settings.Profiles, ClaudeProfile.Home);
        if (!SettingsForm.SameProfiles(profiles, previousProfiles))
        {
            // New monitors poll straight away, so the claude path and interval below need no extra care.
            StopMonitors(_monitors);
            _profiles = profiles;
            _monitors = CreateMonitors(profiles, settings);
            List<ProfileUsage> usages = [.. _monitors.Select(m => m.Usage)];
            _viewModel?.SetProfiles(usages);
            _tray?.SetProfiles(usages);
            StartMonitors(_monitors);
        }
        else
        {
            if (!string.Equals(previous.ClaudePath, settings.ClaudePath, StringComparison.Ordinal))
            {
                foreach (var monitor in _monitors)
                {
                    monitor.ClaudePath = settings.ClaudePath;
                }

                _ = RefreshNowAsync();
            }

            if (previous.EffectiveRefreshInterval != settings.EffectiveRefreshInterval)
            {
                foreach (var monitor in _monitors)
                {
                    monitor.Poller.Interval = settings.EffectiveRefreshInterval;
                }
            }
        }

        var folders = settings.EffectiveProjectFolders(profiles);
        if (_projects is not null
            && (!SettingsForm.SameProfiles(_projects.Profiles, profiles) || !SameFolders(_projects.Folders, folders)))
        {
            _projects.Reconfigure(profiles, folders);
            _ = ScanProjectsAsync(_projects);
        }
    }

    private static bool SameFolders(IReadOnlyList<ProjectFolder> a, IReadOnlyList<ProjectFolder> b) =>
        a.Count == b.Count
        && a.Zip(b).All(p => ClaudeProfile.SamePath(p.First.Path, p.Second.Path)
            && string.Equals(p.First.ConfigDir, p.Second.ConfigDir, StringComparison.OrdinalIgnoreCase));

    private void ShowWindow() => _window?.ShowAndActivate();

    private void Quit()
    {
        IsQuitting = true;
        _window?.SaveNow();
        Shutdown();
    }

    private void StartListeningForSecondInstance()
    {
        if (_showEvent is null)
        {
            return;
        }

        _listenerCts = new CancellationTokenSource();
        var token = _listenerCts.Token;
        var showEvent = _showEvent;

        _ = Task.Factory.StartNew(() =>
        {
            var handles = new[] { showEvent, token.WaitHandle };
            while (WaitHandle.WaitAny(handles) == 0)
            {
                Dispatcher.BeginInvoke(ShowWindow);
            }
        }, TaskCreationOptions.LongRunning);
    }
}
