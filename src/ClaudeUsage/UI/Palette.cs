using System.Windows.Media;

namespace ClaudeUsage.UI;

/// <summary>How close a bucket is to its limit; drives the bar colour.</summary>
public enum UsageLevel
{
    Ok,
    Warning,
    Critical,
}

/// <summary>The three /usage buckets, which the chart tells apart by line style.</summary>
public enum UsageKind
{
    Session,
    Week,
    ModelWeek,
}

/// <summary>
/// Colours shared by the rows and the chart. All brushes and pens are frozen. Each profile has its own colour; the
/// bucket is told by the line style, so the chart stays readable with several profiles.
/// </summary>
public static class Palette
{
    public const int WarningThreshold = 70;
    public const int CriticalThreshold = 90;

    /// <summary>The session line's opacity: its 5-hour sawtooth is dense and should not bury the week lines.</summary>
    public const double SessionOpacity = 0.7;

    /// <summary>
    /// One colour per profile, in profile order (blue, orange, aqua first: those three stay apart for colour-blind
    /// readers too on the dark panel). Within a profile the bucket is told by the line: see <see cref="SeriesPen"/>.
    /// </summary>
    private static readonly Brush[] s_profileColors =
    [
        Frozen(0x33, 0x8C, 0xED),
        Frozen(0xE7, 0x66, 0x24),
        Frozen(0x00, 0xA8, 0x88),
        Frozen(0xD2, 0x8E, 0x05),
        Frozen(0xE2, 0x4D, 0x8B),
        Frozen(0x0A, 0xAC, 0x23),
        Frozen(0x98, 0x87, 0xEF),
        Frozen(0xEB, 0x62, 0x63),
    ];

    private static readonly Dictionary<(int Slot, UsageKind Kind), Pen> s_pens = [];

    /// <summary>The colour of the profile in <paramref name="slot"/> (its place in the profile list).</summary>
    public static Brush ProfileColor(int slot) => s_profileColors[((slot % s_profileColors.Length) + s_profileColors.Length) % s_profileColors.Length];

    /// <summary>Dash pattern of a bucket's line (in line widths); null for a solid line.</summary>
    public static DoubleCollection? DashFor(UsageKind kind) => kind == UsageKind.ModelWeek ? s_modelDash : null;

    /// <summary>Opacity of a bucket's line and swatch.</summary>
    public static double OpacityFor(UsageKind kind) => kind == UsageKind.Session ? SessionOpacity : 1;

    /// <summary>
    /// The chart line of a bucket in a profile's colour: session thin and translucent, week solid, model week dashed.
    /// </summary>
    public static Pen SeriesPen(int slot, UsageKind kind)
    {
        lock (s_pens)
        {
            if (!s_pens.TryGetValue((slot, kind), out var pen))
            {
                var brush = ProfileColor(slot);
                if (kind == UsageKind.Session)
                {
                    brush = brush.Clone();
                    brush.Opacity = SessionOpacity;
                    brush.Freeze();
                }

                pen = new Pen(brush, kind == UsageKind.Session ? 1.1 : 1.6)
                {
                    LineJoin = PenLineJoin.Round,
                    StartLineCap = PenLineCap.Round,
                    EndLineCap = PenLineCap.Round,
                    DashCap = PenLineCap.Flat,
                    DashStyle = DashFor(kind) is { } dash ? new DashStyle(dash, 0) : DashStyles.Solid,
                };
                pen.Freeze();
                s_pens[(slot, kind)] = pen;
            }

            return pen;
        }
    }

    public static readonly Brush Ok = Frozen(0x4A, 0xDE, 0x80);
    public static readonly Brush Warning = Frozen(0xFB, 0xBF, 0x24);
    public static readonly Brush Critical = Frozen(0xF8, 0x71, 0x71);

    public static readonly Brush TextPrimary = Frozen(0xF2, 0xF2, 0xF4);
    public static readonly Brush TextMuted = Frozen(0x9A, 0x9A, 0xA5);
    public static readonly Brush Panel = Frozen(0x1F, 0x1F, 0x23);
    public static readonly Brush PanelBorder = Frozen(0x3A, 0x3A, 0x42);

    /// <summary>Chart crosshair read-out: the panel colour, nearly opaque so lines behind it don't show through.</summary>
    public static readonly Brush Tooltip = Frozen(0x1F, 0x1F, 0x23, 0xF0);

    public static readonly Brush GridMajor = Frozen(0x4A, 0x4A, 0x55);
    public static readonly Brush GridMinor = Frozen(0x2E, 0x2E, 0x36);

    /// <summary>Green below 70 %, amber below 90 %, red from 90 %. Values outside 0–100 are clamped first.</summary>
    public static UsageLevel LevelFor(int percent)
    {
        int p = Math.Clamp(percent, 0, 100);
        return p >= CriticalThreshold ? UsageLevel.Critical
            : p >= WarningThreshold ? UsageLevel.Warning
            : UsageLevel.Ok;
    }

    public static Brush BrushFor(UsageLevel level) => level switch
    {
        UsageLevel.Critical => Critical,
        UsageLevel.Warning => Warning,
        _ => Ok,
    };

    public static Brush BrushForPercent(int percent) => BrushFor(LevelFor(percent));

    public static Pen FrozenPen(Brush brush, double thickness)
    {
        var pen = new Pen(brush, thickness)
        {
            LineJoin = PenLineJoin.Round,
            StartLineCap = PenLineCap.Round,
            EndLineCap = PenLineCap.Round,
        };
        pen.Freeze();
        return pen;
    }

    private static readonly DoubleCollection s_modelDash = FrozenDash(3, 2);

    private static DoubleCollection FrozenDash(params double[] dashes)
    {
        var collection = new DoubleCollection(dashes);
        collection.Freeze();
        return collection;
    }

    private static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 0xFF)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
