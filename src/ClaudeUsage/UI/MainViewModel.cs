using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ClaudeUsage.Profiles;
using ClaudeUsage.Storage;
using ClaudeUsage.Usage;

namespace ClaudeUsage.UI;

/// <summary>Minimal INotifyPropertyChanged base.</summary>
public abstract class ObservableObject : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Raise(name);
        return true;
    }

    /// <summary>Notifies a change of a computed property.</summary>
    protected void Raise(string? name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One stats row: label with its chart line, bar, "NN %", "resets in …" and where the bucket is heading.</summary>
/// <param name="label">Row label.</param>
/// <param name="swatch">The profile's colour.</param>
/// <param name="kind">The bucket, which sets the swatch's line style as in the chart.</param>
public sealed class BucketRow(string label, Brush swatch, UsageKind kind = UsageKind.Week) : ObservableObject
{
    public const string Missing = "—";

    private string _label = label;
    private string _percentText = Missing;
    private double _barValue;
    private Brush _barBrush = Palette.Ok;
    private string _countdown = "";
    private string _forecast = "";
    private Brush _forecastBrush = Palette.TextMuted;
    private bool _isVisible = true;

    /// <summary>Row label; the per-model row follows the model name in the latest snapshot ("Fable week").</summary>
    public string Label { get => _label; set => Set(ref _label, value); }

    /// <summary>Series colour; the swatch makes the rows double as the chart legend.</summary>
    public Brush Swatch { get; } = swatch;

    /// <summary>False hides the row (the session row on a plan without a session limit).</summary>
    public bool IsVisible { get => _isVisible; set => Set(ref _isVisible, value); }

    /// <summary>Dash pattern of the swatch line, as the chart draws this bucket; null for solid.</summary>
    public DoubleCollection? SwatchDash { get; } = Palette.DashFor(kind);

    public double SwatchOpacity { get; } = Palette.OpacityFor(kind);

    public string PercentText { get => _percentText; private set => Set(ref _percentText, value); }

    /// <summary>0–100, clamped for display.</summary>
    public double BarValue { get => _barValue; private set => Set(ref _barValue, value); }

    public Brush BarBrush { get => _barBrush; private set => Set(ref _barBrush, value); }

    public string Countdown { get => _countdown; private set => Set(ref _countdown, value); }

    /// <summary>
    /// " · 100 % in 3h 10m", or " · ~85 % at reset" when the reset comes first (separator only after a countdown);
    /// empty without an estimate.
    /// </summary>
    public string Forecast { get => _forecast; private set => Set(ref _forecast, value); }

    /// <summary>Red when 100 % would be hit before the reset, muted otherwise.</summary>
    public Brush ForecastBrush { get => _forecastBrush; private set => Set(ref _forecastBrush, value); }

    /// <param name="estimate">Where the bucket is heading (see <see cref="LimitForecast"/>), if known.</param>
    public void Update(UsageBucket? bucket, DateTimeOffset now, LimitEstimate? estimate = null)
    {
        if (bucket is null)
        {
            PercentText = Missing;
            BarValue = 0;
            BarBrush = Palette.Ok;
            Countdown = "";
            Forecast = "";
            ForecastBrush = Palette.TextMuted;
            return;
        }

        int shown = UsageText.DisplayPercent(bucket.Percent);
        PercentText = string.Create(CultureInfo.InvariantCulture, $"{shown} %");
        BarValue = shown;
        BarBrush = Palette.BrushForPercent(bucket.Percent);
        Countdown = CountdownFormatter.Format(bucket.ResetsAt, now) is { } c ? "resets " + c : "";
        string? forecast = estimate switch
        {
            { FullAt: { } full } => "100 % " + CountdownFormatter.Format(full, now),
            { AtReset: { } atReset } => string.Create(CultureInfo.InvariantCulture, $"~{atReset} % at reset"),
            _ => null,
        };
        Forecast = forecast is null ? "" : (Countdown.Length > 0 ? " · " : "") + forecast;
        ForecastBrush = estimate?.FullAt < bucket.ResetsAt ? Palette.Critical : Palette.TextMuted;
    }
}

/// <summary>One series group of the chart: a profile's history, drawn in its colour.</summary>
/// <param name="Name">The profile name, for the crosshair read-out.</param>
/// <param name="Samples">The profile's history, oldest first.</param>
/// <param name="Slot">The profile's colour slot (see <see cref="Palette.ProfileColor"/>).</param>
public sealed record ChartSeries(string Name, IReadOnlyList<UsageSample> Samples, int Slot);

/// <summary>A profile's block in the widget: its name and its three rows, which double as the chart legend.</summary>
public sealed class ProfileSection : ObservableObject
{
    public ProfileSection(ProfileUsage usage)
    {
        ArgumentNullException.ThrowIfNull(usage);
        Usage = usage;
        var color = Palette.ProfileColor(usage.Slot);
        Session = new BucketRow("Session", color, UsageKind.Session);
        Week = new BucketRow("Week", color, UsageKind.Week);
        ModelWeek = new BucketRow(UsageSnapshot.DefaultModelWeekLabel, color, UsageKind.ModelWeek);
        Rows = [Session, Week, ModelWeek];
    }

    public ProfileUsage Usage { get; }

    public string Name => Usage.Profile.Name;

    public Brush Color => Palette.ProfileColor(Usage.Slot);

    public BucketRow Session { get; }

    public BucketRow Week { get; }

    public BucketRow ModelWeek { get; }

    public IReadOnlyList<BucketRow> Rows { get; }

    internal UsageState State => Usage.State;

    // The chart follows this snapshot; a different one in the state means a poll delivered new data.
    internal UsageSnapshot? ChartSnapshot { get; set; }

    internal bool ChartSet { get; set; }

    // History samples within LimitForecast.WeeklyWindow of the last data refresh: a superset of what the weekly
    // forecasts read at any later tick, so the timer does not rescan the whole history.
    internal IReadOnlyList<UsageSample> Recent { get; set; } = [];

    internal void Refresh(DateTimeOffset now)
    {
        var latest = State.Latest;
        Session.IsVisible = UsageSnapshot.ShowsSession(latest);
        Session.Update(latest?.Session, now, LimitForecast.Session(latest?.Session, now));
        Week.Update(latest?.Week, now, LimitForecast.Weekly(latest?.Week, Recent, s => s.Week, now));
        ModelWeek.Update(latest?.ModelWeek, now, LimitForecast.Weekly(latest?.ModelWeek, Recent, s => s.ModelWeek, now));
        if (latest is not null)
        {
            ModelWeek.Label = latest.ModelWeekLabel;
        }
    }
}

/// <summary>
/// Window view model over the <see cref="UsageState"/> of each profile. The chart (<see cref="Series"/>,
/// <see cref="Now"/>) only moves when a poll delivers a new snapshot: the widget window is layered (transparent, drop
/// shadow), so every chart redraw is costly. The countdowns, forecasts and "updated … ago" footer are text and are
/// re-rendered on a 15 s timer, so they stay current between polls and while polls fail.
/// </summary>
public sealed class MainViewModel : ObservableObject
{
    public static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(15);

    private static readonly TimeSpan s_hintDuration = TimeSpan.FromSeconds(2);

    private readonly Func<DateTimeOffset> _clock;
    private readonly Func<string, bool> _copy;
    private DispatcherTimer? _tick;
    private DispatcherTimer? _hintTimer;
    private string? _transientHint;

    private string _footerText = FooterFormat.Waiting;
    private string? _footerToolTip;
    private string _footerHint = "";
    private bool _isError;
    private bool _canCopy;
    private string? _copyText;
    private IReadOnlyList<ProfileSection> _sections = [];
    private IReadOnlyList<ChartSeries> _series = [];
    private DateTimeOffset _now;

    /// <summary>A single profile (the default one) over <paramref name="state"/>.</summary>
    public MainViewModel(UsageState state, Func<DateTimeOffset>? clock = null, Func<string, bool>? copy = null)
        : this([new ProfileUsage(ClaudeProfile.Default, state ?? throw new ArgumentNullException(nameof(state)), 0)], clock, copy)
    {
    }

    public MainViewModel(IReadOnlyList<ProfileUsage> profiles, Func<DateTimeOffset>? clock = null, Func<string, bool>? copy = null)
    {
        _clock = clock ?? (() => DateTimeOffset.Now);
        _copy = copy ?? CopyToClipboard;
        SetProfiles(profiles);
    }

    /// <summary>One per profile, in profile order.</summary>
    public IReadOnlyList<ProfileSection> Sections { get => _sections; private set => Set(ref _sections, value); }

    /// <summary>Profile names are shown above their rows only when there is more than one profile.</summary>
    public bool ShowSectionHeaders => Sections.Count > 1;

    public string FooterText { get => _footerText; private set => Set(ref _footerText, value); }

    /// <summary>Full error message when the footer shows a shortened one.</summary>
    public string? FooterToolTip { get => _footerToolTip; private set => Set(ref _footerToolTip, value); }

    /// <summary>"click to copy", briefly "copied" after a click; empty when there is nothing to copy.</summary>
    public string FooterHint { get => _footerHint; private set => Set(ref _footerHint, value); }

    public bool IsError { get => _isError; private set => Set(ref _isError, value); }

    /// <summary>True when a profile's last poll failed and left raw output that can be copied.</summary>
    public bool CanCopy { get => _canCopy; private set => Set(ref _canCopy, value); }

    /// <summary>One per profile; replaced (never mutated) when a poll brings new data.</summary>
    public IReadOnlyList<ChartSeries> Series { get => _series; private set => Set(ref _series, value); }

    public DateTimeOffset Now { get => _now; private set => Set(ref _now, value); }

    /// <summary>Switches to another set of profiles: new sections and chart series, following the new states only.</summary>
    public void SetProfiles(IReadOnlyList<ProfileUsage> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        foreach (var section in _sections)
        {
            section.State.Changed -= OnStateChanged;
        }

        var sections = profiles.Select(p => new ProfileSection(p)).ToList();
        foreach (var section in sections)
        {
            section.State.Changed += OnStateChanged;
        }

        Sections = sections;
        Raise(nameof(ShowSectionHeaders));
        UpdateChart(force: true);
        Refresh();
    }

    /// <summary>Starts the 15 s text re-render timer on the current dispatcher.</summary>
    public void Start()
    {
        if (_tick is not null)
        {
            return;
        }

        _tick = new DispatcherTimer(DispatcherPriority.Background) { Interval = TickInterval };
        _tick.Tick += (_, _) => Refresh();
        _tick.Start();
    }

    /// <summary>
    /// Re-renders the text (rows and footer) for the current time. Leaves the chart alone: <see cref="Series"/> and
    /// <see cref="Now"/> only change when a state gets a new snapshot.
    /// </summary>
    public void Refresh()
    {
        var now = _clock();
        foreach (var section in Sections)
        {
            section.Refresh(now);
        }

        if (Sections.FirstOrDefault(s => s.State.LastError is not null) is { } failed)
        {
            var error = failed.State.LastError!;
            string message = ShowSectionHeaders ? $"{failed.Name}: {error.Message}" : error.Message;
            IsError = true;
            FooterText = FooterFormat.Error(message);
            FooterToolTip = message;
            _copyText = error.RawText;
            CanCopy = !string.IsNullOrEmpty(error.RawText);
        }
        else
        {
            // The stalest profile: "updated 3 min ago" holds for all of them.
            var updated = Sections.Select(s => s.State.LastUpdated).ToList();
            IsError = false;
            FooterText = FooterFormat.Updated(updated.Any(u => u is null) ? null : updated.Min(), now);
            FooterToolTip = null;
            _copyText = null;
            CanCopy = false;
        }

        FooterHint = _transientHint ?? (CanCopy ? FooterFormat.CopyHint : "");
    }

    /// <summary>Copies the raw output of the failed poll and briefly confirms in the footer.</summary>
    public void CopyRawText()
    {
        if (_copyText is not { Length: > 0 } raw)
        {
            return;
        }

        _transientHint = _copy(raw) ? FooterFormat.Copied : FooterFormat.CopyFailed;
        FooterHint = _transientHint;

        _hintTimer ??= CreateHintTimer();
        _hintTimer.Stop();
        _hintTimer.Start();
    }

    /// <summary>A poll finished: moves the chart when it brought a new snapshot (not on a failure), then the text.</summary>
    private void OnStateChanged(object? sender, EventArgs e)
    {
        UpdateChart(force: false);
        Refresh();
    }

    private void UpdateChart(bool force)
    {
        bool changed = force;
        var now = _clock();
        foreach (var section in Sections)
        {
            if (!section.ChartSet || !ReferenceEquals(section.State.Latest, section.ChartSnapshot))
            {
                var from = now - LimitForecast.WeeklyWindow;
                section.Recent = section.State.History.Where(s => s.Taken >= from).ToList();
                section.ChartSnapshot = section.State.Latest;
                section.ChartSet = true;
                changed = true;
            }
        }

        if (changed)
        {
            Series = [.. Sections.Select(s => new ChartSeries(s.Name, s.State.History, s.Usage.Slot))];
            Now = now;
        }
    }

    private DispatcherTimer CreateHintTimer()
    {
        var timer = new DispatcherTimer { Interval = s_hintDuration };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _transientHint = null;
            Refresh();
        };
        return timer;
    }

    private static bool CopyToClipboard(string text)
    {
        try
        {
            Clipboard.SetText(text);
            return true;
        }
        catch (ExternalException)
        {
            // Another process holds the clipboard open.
            return false;
        }
    }
}
