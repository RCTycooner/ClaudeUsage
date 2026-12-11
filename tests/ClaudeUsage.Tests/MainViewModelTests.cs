using ClaudeUsage.Profiles;
using ClaudeUsage.Storage;
using ClaudeUsage.UI;
using ClaudeUsage.Usage;

namespace ClaudeUsage.Tests;

public sealed class MainViewModelTests
{
    private static readonly DateTimeOffset s_now = new(2026, 10, 18, 21, 5, 0, TimeSpan.FromHours(2));

    private static UsageSnapshot Snapshot(int s, int w, int? f) => new(
        s_now.AddSeconds(-12),
        new UsageBucket(s, s_now.AddMinutes(4 * 60 + 55)),
        new UsageBucket(w, s_now.AddHours(38)),
        f is { } fv ? new UsageBucket(fv, null) : null,
        "raw");

    [Theory]
    [InlineData(-5, UsageLevel.Ok)]
    [InlineData(0, UsageLevel.Ok)]
    [InlineData(69, UsageLevel.Ok)]
    [InlineData(70, UsageLevel.Warning)]
    [InlineData(89, UsageLevel.Warning)]
    [InlineData(90, UsageLevel.Critical)]
    [InlineData(130, UsageLevel.Critical)]
    public void Level_thresholds(int percent, UsageLevel expected)
    {
        Assert.Equal(expected, Palette.LevelFor(percent));
    }

    [Fact]
    public void Brushes_follow_levels()
    {
        Assert.Same(Palette.Ok, Palette.BrushForPercent(10));
        Assert.Same(Palette.Warning, Palette.BrushForPercent(75));
        Assert.Same(Palette.Critical, Palette.BrushForPercent(95));
        Assert.True(Palette.Ok.IsFrozen);
    }

    [Fact]
    public void Row_formats_percent_bar_and_countdown()
    {
        var row = new BucketRow("Week", Palette.ProfileColor(0));

        row.Update(new UsageBucket(130, s_now.AddHours(38)), s_now);

        Assert.Equal("100 %", row.PercentText);
        Assert.Equal(100, row.BarValue);
        Assert.Same(Palette.Critical, row.BarBrush);
        Assert.Equal("resets in 1d 14h", row.Countdown);
    }

    [Fact]
    public void Missing_bucket_shows_a_dash()
    {
        var row = new BucketRow("Fable week", Palette.ProfileColor(0));
        row.Update(new UsageBucket(50, null), s_now);

        row.Update(null, s_now);

        Assert.Equal("—", row.PercentText);
        Assert.Equal(0, row.BarValue);
        Assert.Equal("", row.Countdown);
    }

    [Fact]
    public void Rows_and_footer_reflect_the_latest_snapshot()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);

        state.SetSnapshot(Snapshot(3, 17, null), []);

        Assert.Equal(["Session", "Week", "Model week"], vm.Sections[0].Rows.Select(r => r.Label));
        Assert.Equal("3 %", vm.Sections[0].Session.PercentText);
        Assert.Equal("resets in 4h 55m", vm.Sections[0].Session.Countdown);
        Assert.Equal("—", vm.Sections[0].ModelWeek.PercentText);
        Assert.Equal("updated 12 s ago", vm.FooterText);
        Assert.False(vm.IsError);
        Assert.Equal("", vm.FooterHint);
    }

    [Fact]
    public void Session_row_is_hidden_when_the_plan_has_no_session_limit()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);
        Assert.True(vm.Sections[0].Session.IsVisible); // no data yet: assume a session limit

        state.SetSnapshot(Snapshot(3, 17, 20) with { Session = null }, []);

        Assert.False(vm.Sections[0].Session.IsVisible);
        Assert.True(vm.Sections[0].Week.IsVisible);
        Assert.True(vm.Sections[0].ModelWeek.IsVisible);
    }

    [Fact]
    public void Session_is_shown_unless_a_snapshot_lacks_it()
    {
        Assert.True(UsageSnapshot.ShowsSession(null));
        Assert.True(UsageSnapshot.ShowsSession(Snapshot(3, 17, 20)));
        Assert.False(UsageSnapshot.ShowsSession(Snapshot(3, 17, 20) with { Session = null }));
    }

    [Fact]
    public void Session_row_shows_again_when_the_session_line_returns()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);
        state.SetSnapshot(Snapshot(3, 17, 20) with { Session = null }, []);

        state.SetSnapshot(Snapshot(5, 17, 20), []);

        Assert.True(vm.Sections[0].Session.IsVisible);
        Assert.Equal("5 %", vm.Sections[0].Session.PercentText);
    }

    [Fact]
    public void Missing_week_rows_stay_visible()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);

        state.SetSnapshot(Snapshot(3, 17, null) with { Week = null }, []);

        Assert.True(vm.Sections[0].Week.IsVisible);
        Assert.True(vm.Sections[0].ModelWeek.IsVisible);
        Assert.True(vm.Sections[0].Session.IsVisible);
    }

    [Fact]
    public void Model_row_is_labelled_with_the_model_name()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);

        state.SetSnapshot(Snapshot(3, 17, 40) with { ModelName = "Opus" }, []);

        Assert.Equal("Opus week", vm.Sections[0].ModelWeek.Label);
        Assert.Equal("40 %", vm.Sections[0].ModelWeek.PercentText);
    }

    [Fact]
    public void Countdowns_and_footer_advance_on_refresh_without_new_data()
    {
        var now = s_now;
        var state = new UsageState();
        var vm = new MainViewModel(state, () => now);
        state.SetSnapshot(Snapshot(3, 17, 22), []);

        now = now.AddMinutes(5);
        vm.Refresh();

        Assert.Equal("updated 5 min ago", vm.FooterText);
        Assert.Equal("resets in 4h 50m", vm.Sections[0].Session.Countdown);
    }

    [Fact]
    public void Chart_moves_only_when_a_poll_brings_new_data()
    {
        var now = s_now;
        var state = new UsageState();
        var vm = new MainViewModel(state, () => now);
        state.SetSnapshot(Snapshot(3, 17, 22), []);
        var samples = vm.Series[0].Samples;
        Assert.Equal(s_now, vm.Now);

        // Timer tick: text only, the chart keeps its window.
        now = now.AddMinutes(5);
        vm.Refresh();
        Assert.Equal(s_now, vm.Now);
        Assert.Same(samples, vm.Series[0].Samples);

        // A failed poll brings no data either.
        state.SetFailure(new UsagePollFailure(now, "boom", null, new InvalidOperationException()));
        Assert.Equal(s_now, vm.Now);

        // A new snapshot moves it.
        var history = new List<UsageSample>();
        state.SetSnapshot(Snapshot(4, 17, 22), history);
        Assert.Equal(now, vm.Now);
        Assert.Same(history, vm.Series[0].Samples);
    }

    [Fact]
    public void Failure_shows_error_and_copies_raw_text()
    {
        var state = new UsageState();
        string? copied = null;
        var vm = new MainViewModel(state, () => s_now, text =>
        {
            copied = text;
            return true;
        });
        state.SetSnapshot(Snapshot(3, 17, 22), []);

        state.SetFailure(new UsagePollFailure(s_now, "Could not parse /usage output.\nmore", "garbled", new InvalidOperationException()));

        Assert.True(vm.IsError);
        Assert.True(vm.CanCopy);
        Assert.Equal("Could not parse /usage output.", vm.FooterText);
        Assert.Equal(FooterFormat.CopyHint, vm.FooterHint);
        Assert.Equal("3 %", vm.Sections[0].Session.PercentText);

        vm.CopyRawText();

        Assert.Equal("garbled", copied);
        Assert.Equal(FooterFormat.Copied, vm.FooterHint);
    }

    [Fact]
    public void Failed_copy_says_so()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now, _ => false);
        state.SetFailure(new UsagePollFailure(s_now, "bad", "raw", new InvalidOperationException()));

        vm.CopyRawText();

        Assert.Equal(FooterFormat.CopyFailed, vm.FooterHint);
    }

    [Fact]
    public void Failure_without_raw_text_cannot_copy()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now, _ => throw new InvalidOperationException("must not copy"));
        state.SetFailure(new UsagePollFailure(s_now, "claude.exe not found", null, new InvalidOperationException()));

        vm.CopyRawText();

        Assert.False(vm.CanCopy);
        Assert.Equal("claude.exe not found", vm.FooterText);
        Assert.Equal("", vm.FooterHint);
    }

    [Fact]
    public void Samples_track_history()
    {
        var state = new UsageState();
        var vm = new MainViewModel(state, () => s_now);
        var history = new[] { UsageSample.FromSnapshot(Snapshot(3, 17, 22)) };

        state.SetSnapshot(Snapshot(3, 17, 22), history);

        Assert.Same(history, vm.Series[0].Samples);
    }

    [Theory]
    [InlineData(0, "updated 0 s ago")]
    [InlineData(59, "updated 59 s ago")]
    [InlineData(60, "updated 1 min ago")]
    [InlineData(3599, "updated 59 min ago")]
    [InlineData(7200, "updated 2 h ago")]
    [InlineData(90000, "updated 1 d ago")]
    [InlineData(-30, "updated 0 s ago")]
    public void Footer_age(int secondsAgo, string expected)
    {
        Assert.Equal(expected, FooterFormat.Updated(s_now.AddSeconds(-secondsAgo), s_now));
    }

    [Fact]
    public void Footer_without_data_is_waiting()
    {
        Assert.Equal(FooterFormat.Waiting, FooterFormat.Updated(null, s_now));
    }

    [Fact]
    public void One_section_per_profile_with_headers_only_when_there_are_several()
    {
        var a = new UsageState();
        var b = new UsageState();
        var single = new MainViewModel([new ProfileUsage(new ClaudeProfile("A", @"C:\a"), a, 0)], () => s_now);
        var vm = new MainViewModel(
            [new ProfileUsage(new ClaudeProfile("A", @"C:\a"), a, 0), new ProfileUsage(new ClaudeProfile("B", @"C:\b"), b, 1)], () => s_now);

        a.SetSnapshot(Snapshot(3, 17, 22), []);
        b.SetSnapshot(Snapshot(50, 60, null), []);

        Assert.False(single.ShowSectionHeaders);
        Assert.True(vm.ShowSectionHeaders);
        Assert.Equal(["A", "B"], vm.Sections.Select(s => s.Name));
        Assert.Equal("3 %", vm.Sections[0].Session.PercentText);
        Assert.Equal("50 %", vm.Sections[1].Session.PercentText);
        Assert.Equal("—", vm.Sections[1].ModelWeek.PercentText);
        Assert.NotSame(vm.Sections[0].Session.Swatch, vm.Sections[1].Session.Swatch);
    }

    [Fact]
    public void Chart_has_a_series_per_profile_and_moves_when_any_profile_gets_data()
    {
        var now = s_now;
        var a = new UsageState();
        var b = new UsageState();
        var vm = new MainViewModel(
            [new ProfileUsage(new ClaudeProfile("A", @"C:\a"), a, 0), new ProfileUsage(new ClaudeProfile("B", @"C:\b"), b, 1)], () => now);
        var historyA = new List<UsageSample>();
        var historyB = new List<UsageSample>();
        a.SetSnapshot(Snapshot(3, 17, 22), historyA);

        now = now.AddMinutes(1);
        b.SetSnapshot(Snapshot(5, 6, 7), historyB);

        Assert.Equal(now, vm.Now);
        Assert.Equal([("A", 0), ("B", 1)], vm.Series.Select(s => (s.Name, s.Slot)));
        Assert.Same(historyA, vm.Series[0].Samples);
        Assert.Same(historyB, vm.Series[1].Samples);
    }

    [Fact]
    public void Footer_names_the_profile_whose_poll_failed_and_copies_its_output()
    {
        string? copied = null;
        var a = new UsageState();
        var b = new UsageState();
        var vm = new MainViewModel(
            [new ProfileUsage(new ClaudeProfile("A", @"C:\a"), a, 0), new ProfileUsage(new ClaudeProfile("B", @"C:\b"), b, 1)],
            () => s_now,
            text =>
            {
                copied = text;
                return true;
            });
        a.SetSnapshot(Snapshot(3, 17, 22), []);
        b.SetSnapshot(Snapshot(3, 17, 22) with { Taken = s_now.AddMinutes(-3) }, []);
        Assert.Equal("updated 3 min ago", vm.FooterText);

        b.SetFailure(new UsagePollFailure(s_now, "Could not parse /usage output.", "garbled", new InvalidOperationException()));

        Assert.True(vm.IsError);
        Assert.Equal("B: Could not parse /usage output.", vm.FooterText);
        vm.CopyRawText();
        Assert.Equal("garbled", copied);
    }

    [Fact]
    public void SetProfiles_replaces_the_sections_and_stops_following_the_old_states()
    {
        var a = new UsageState();
        var b = new UsageState();
        var vm = new MainViewModel([new ProfileUsage(new ClaudeProfile("A", @"C:\a"), a, 0)], () => s_now);

        vm.SetProfiles([new ProfileUsage(new ClaudeProfile("B", @"C:\b"), b, 0)]);
        a.SetFailure(new UsagePollFailure(s_now, "old profile", null, new InvalidOperationException()));
        b.SetSnapshot(Snapshot(9, 17, 22), []);

        Assert.Equal("B", Assert.Single(vm.Sections).Name);
        Assert.False(vm.IsError);
        Assert.Equal("9 %", vm.Sections[0].Session.PercentText);
    }

    [Fact]
    public void Synthetic_history_covers_the_week_with_gaps()
    {
        var samples = SnapshotRenderer.SyntheticHistory(s_now);

        Assert.True(samples.Count > 5000);
        Assert.All(samples, s => Assert.InRange(s.Taken, s_now - ChartMath.Range, s_now));
        Assert.True(ChartMath.Segment(samples, s => s.Week, s_now - ChartMath.Range, s_now, ChartMath.MaxGap).Count >= 3);
    }
}
