using System.Windows.Threading;
using ClaudeUsage.Insights;
using ClaudeUsage.Storage;
using ClaudeUsage.Usage;

namespace ClaudeUsage.Profiles;

/// <summary>
/// Everything the app runs for one profile: its /usage poller, its history file, its usage state and its weekly
/// /insights mailer. Polls never overlap within a profile; profiles poll independently.
/// </summary>
public sealed class ProfileMonitor : IDisposable
{
    /// <param name="usage">The profile, its (new) state and its colour slot.</param>
    /// <param name="dataFolder">The app's data folder: history files, and where claude runs.</param>
    /// <param name="historyFileName">This profile's history file (see <see cref="HistoryFiles"/>).</param>
    /// <param name="claudePath">Claude CLI override from settings, or null.</param>
    /// <param name="interval">Time between polls.</param>
    /// <param name="dispatcher">The UI thread, where poll results are raised.</param>
    /// <param name="nameInMail">Whether the insights mail names the profile (when there are several).</param>
    public ProfileMonitor(
        ProfileUsage usage, string dataFolder, string historyFileName, string? claudePath, TimeSpan interval, Dispatcher dispatcher, bool nameInMail)
    {
        ArgumentNullException.ThrowIfNull(usage);
        Usage = usage;
        History = new UsageHistoryStore(dataFolder, fileName: historyFileName);
        Source = new ClaudeCliUsageSource(dataFolder, claudePath, usage.Profile);
        InsightsSource = new ClaudeInsightsReportSource(dataFolder, claudePath, usage.Profile);
        Insights = new InsightsMailer(InsightsSource, new OutlookMailSender(), profileName: nameInMail ? usage.Profile.Name : null);
        Poller = new UsagePoller(Source, dispatcher, interval);
    }

    public ProfileUsage Usage { get; }

    public ClaudeProfile Profile => Usage.Profile;

    public UsageState State => Usage.State;

    public UsageHistoryStore History { get; }

    public ClaudeCliUsageSource Source { get; }

    public ClaudeInsightsReportSource InsightsSource { get; }

    public InsightsMailer Insights { get; }

    public UsagePoller Poller { get; }

    /// <summary>The settings' Claude CLI override; a change applies from the next run.</summary>
    public string? ClaudePath
    {
        set
        {
            Source.ClaudePathOverride = value;
            InsightsSource.ClaudePathOverride = value;
        }
    }

    /// <summary>Reads the history file and shows its last reading until the first poll comes in.</summary>
    public void LoadHistory()
    {
        var history = History.Load();
        if (history.Count > 0)
        {
            State.SetSnapshot(history[^1].ToSnapshot(), history);
        }
    }

    /// <summary>Stops polling and any /insights run (killing their claude.exe), then lets queued history writes finish.</summary>
    public void Dispose()
    {
        Poller.Dispose();
        Insights.Dispose();
        History.Flush();
    }
}
