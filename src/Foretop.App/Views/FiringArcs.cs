using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Foretop.Core.GameData;

namespace Foretop.App.Views;

/// <summary>
/// A ship from above, bow to the right, with the mounts of one armament where the hull model has them and the sector
/// each can fire into: its training sector from the game data, turned to the way the mount faces at rest, without its
/// dead zones. Where sectors overlap the tint adds up, so the darkest water is where the most mounts bear.
/// Mounts without a place (the model could not be read) are not drawn; <see cref="HasPlaces"/> tells.
/// </summary>
public sealed class FiringArcs : FrameworkElement
{
    public static readonly DependencyProperty MountsProperty =
        DependencyProperty.Register(nameof(Mounts), typeof(IEnumerable), typeof(FiringArcs),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((FiringArcs)d).Forget()));

    public static readonly DependencyProperty HullProperty =
        DependencyProperty.Register(nameof(Hull), typeof(HullBox), typeof(FiringArcs),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>What one mount is called in the tooltip: "Turret", "Launcher".</summary>
    public static readonly DependencyProperty MountNameProperty =
        DependencyProperty.Register(nameof(MountName), typeof(string), typeof(FiringArcs), new PropertyMetadata("Turret"));

    public IEnumerable? Mounts { get => (IEnumerable?)GetValue(MountsProperty); set => SetValue(MountsProperty, value); }
    public HullBox? Hull { get => (HullBox?)GetValue(HullProperty); set => SetValue(HullProperty, value); }
    public string MountName { get => (string)GetValue(MountNameProperty); set => SetValue(MountNameProperty, value); }

    private readonly List<(Point At, GunMount Mount, int Number)> _drawn = [];
    private readonly ToolTip _tip = new() { Placement = PlacementMode.Mouse };
    private int _hover = -1;

    public FiringArcs()
    {
        ToolTip = _tip;
        ToolTipService.SetInitialShowDelay(this, 0);
        ToolTipService.SetBetweenShowDelay(this, 0);
        ToolTipService.SetShowDuration(this, 60_000);
        _tip.Opened += (_, _) => { if (_hover < 0) _tip.IsOpen = false; };
        ClipToBounds = true;
    }

    private void Forget()
    {
        _hover = -1;
        _tip.IsOpen = false;
    }

    private List<GunMount> Placed => Mounts?.OfType<GunMount>().Where(m => m is { X: not null, Z: not null, Yaw: not null }).ToList() ?? [];

    /// <summary>The parts of a mount's sector it can fire into, as (from, width) in degrees from its rest direction.</summary>
    internal static List<(double From, double Width)> FreeParts(GunMount m)
    {
        var sweep = m.Sweep;
        var parts = new List<(double From, double Width)> { (m.SectorFrom, sweep) };
        foreach (var zone in m.DeadZones)
        {
            var next = new List<(double From, double Width)>();
            foreach (var (from, width) in parts)
            {
                // The dead zone, as an offset from the start of this part.
                var start = Norm(zone.From - from);
                var dead = SectorRange.Width(zone.From, zone.To);
                if (dead >= 360) continue;
                if (start >= width && start + dead <= 360) { next.Add((from, width)); continue; }   // wholly outside
                if (start + dead > 360)
                {
                    // It runs through the start of the part: what is left lies between its end and its start.
                    var a = start + dead - 360;
                    var b = Math.Min(start, width);
                    if (b - a > 0.01) next.Add((from + a, b - a));
                    continue;
                }
                if (start > 0.01) next.Add((from, start));
                if (width - (start + dead) > 0.01) next.Add((from + start + dead, width - (start + dead)));
            }
            parts = next;
        }
        return parts;
    }

    private static double Norm(double degrees)
    {
        var d = degrees % 360;
        return d < 0 ? d + 360 : d;
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
        _drawn.Clear();
        var mounts = Placed;
        if (mounts.Count == 0 || ActualWidth < 40 || ActualHeight < 40) return;

        // The hull: its model's box, or where that is missing a hull drawn around the mounts.
        double stern, bow, beam;
        if (Hull is { } box && box.BowX > box.SternX)
            (stern, bow, beam) = (box.SternX, box.BowX, box.Beam);
        else
        {
            var (a, b) = (mounts.Min(m => m.X!.Value), mounts.Max(m => m.X!.Value));
            var span = Math.Max(40, b - a);
            (stern, bow) = (a - span * 0.2, b + span * 0.2);
            beam = Math.Max((bow - stern) / 8, mounts.Max(m => Math.Abs(m.Z!.Value)) * 2 + 6);
        }
        var length = bow - stern;
        var reach = length * 0.2; // how far a sector is drawn: not the range, only its direction

        // Everything drawn must be inside: the hull and the full circle of every sector.
        var minX = Math.Min(stern, mounts.Min(m => m.X!.Value) - reach);
        var maxX = Math.Max(bow, mounts.Max(m => m.X!.Value) + reach);
        var half = Math.Max(beam / 2, mounts.Max(m => Math.Abs(m.Z!.Value)) + reach);
        const double pad = 6, foot = 16;
        var scale = Math.Min((ActualWidth - 2 * pad) / (maxX - minX), (ActualHeight - 2 * pad - foot) / (2 * half));
        if (scale <= 0) return;
        var cx = ActualWidth / 2 - (minX + maxX) / 2 * scale;
        var cy = (ActualHeight - foot) / 2;
        Point At(double x, double z) => new(cx + x * scale, cy + z * scale);
        // Degrees from the bow, positive to starboard; on screen the bow is to the right and starboard is down.
        static Vector Dir(double degrees) => new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));

        var accent = Res("Accent");
        var hull = new StreamGeometry();
        using (var g = hull.Open())
        {
            var b = beam / 2;
            g.BeginFigure(At(bow, 0), true, true);
            g.BezierTo(At(bow - length * 0.10, b * 0.55), At(bow - length * 0.22, b), At(bow - length * 0.38, b), true, true);
            g.LineTo(At(stern + length * 0.16, b), true, true);
            g.BezierTo(At(stern + length * 0.04, b), At(stern, b * 0.6), At(stern, 0), true, true);
            g.BezierTo(At(stern, -b * 0.6), At(stern + length * 0.04, -b), At(stern + length * 0.16, -b), true, true);
            g.LineTo(At(bow - length * 0.38, -b), true, true);
            g.BezierTo(At(bow - length * 0.22, -b), At(bow - length * 0.10, -b * 0.55), At(bow, 0), true, true);
        }
        hull.Freeze();
        dc.DrawGeometry(Res("Border2"), new Pen(Res("TextFaint"), 1), hull);

        // Sectors first, so no turret is under another one's tint.
        var edge = new Pen(accent, 1);
        var r = reach * scale;
        for (var i = 0; i < mounts.Count; i++)
        {
            var m = mounts[i];
            var at = At(m.X!.Value, m.Z!.Value);
            foreach (var (from, width) in FreeParts(m))
            {
                var wedge = Wedge(at, r, m.Yaw!.Value + from, width);
                dc.PushOpacity(i == _hover ? 0.34 : 0.13);
                dc.DrawGeometry(accent, null, wedge);
                dc.Pop();
                dc.PushOpacity(i == _hover ? 0.9 : 0.4);
                dc.DrawGeometry(null, edge, wedge);
                dc.Pop();
            }
        }

        var body = Res("TextDim");
        var size = Math.Clamp(length * 0.022 * scale, 4.5, 10);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var face = new Typeface(TryFindResource("UiFont") as FontFamily ?? new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        for (var i = 0; i < mounts.Count; i++)
        {
            var m = mounts[i];
            var at = At(m.X!.Value, m.Z!.Value);
            var forward = Dir(m.Yaw!.Value);
            var across = new Vector(-forward.Y, forward.X);
            var barrel = new Pen(i == _hover ? accent : body, Math.Max(1, size * 0.28)) { StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Round };
            var barrels = Math.Clamp(m.Barrels, 1, 6);
            for (var k = 0; k < barrels; k++)
            {
                var off = (k - (barrels - 1) / 2.0) * size * 0.62;
                dc.DrawLine(barrel, at + across * off, at + across * off + forward * size * 2.6);
            }
            dc.DrawEllipse(i == _hover ? accent : body, new Pen(Res("Panel"), 1), at, size, size);
            _drawn.Add((at, m, i + 1));
            if (size < 6.5) continue; // too small for a figure
            var label = new FormattedText((i + 1).ToString(CultureInfo.CurrentCulture), CultureInfo.CurrentCulture, FlowDirection.LeftToRight, face, Math.Min(10.5, size * 1.35),
                Res("Panel"), dpi);
            dc.DrawText(label, new Point(at.X - label.Width / 2, at.Y - label.Height / 2));
        }

        var dim = Res("TextFaint");
        var plain = new Typeface(face.FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        var sternText = new FormattedText("Stern", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, plain, 10.5, dim, dpi);
        var bowText = new FormattedText("Bow", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, plain, 10.5, dim, dpi);
        dc.DrawText(sternText, new Point(Math.Max(0, At(stern, 0).X), ActualHeight - foot + 1));
        dc.DrawText(bowText, new Point(Math.Min(ActualWidth - bowText.Width, At(bow, 0).X - bowText.Width), ActualHeight - foot + 1));
    }

    /// <summary>A pie slice: from a direction, clockwise on screen through a width, both in degrees.</summary>
    private static Geometry Wedge(Point at, double radius, double fromDegrees, double widthDegrees)
    {
        if (widthDegrees >= 359.99) return new EllipseGeometry(at, radius, radius);
        static Vector Dir(double degrees) => new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(at, true, true);
            ctx.LineTo(at + Dir(fromDegrees) * radius, true, true);
            ctx.ArcTo(at + Dir(fromDegrees + widthDegrees) * radius, new Size(radius, radius), 0, widthDegrees > 180, SweepDirection.Clockwise, true, true);
        }
        g.Freeze();
        return g;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var pos = e.GetPosition(this);
        var best = -1;
        var nearest = 16.0;
        for (var i = 0; i < _drawn.Count; i++)
        {
            var d = (_drawn[i].At - pos).Length;
            if (d < nearest) (nearest, best) = (d, i);
        }
        if (best == _hover) return;
        _hover = best;
        if (best >= 0)
        {
            _tip.Content = Describe(_drawn[best].Mount, _drawn[best].Number);
            _tip.IsOpen = true;
        }
        else _tip.IsOpen = false;
        InvalidateVisual();
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Forget();
        InvalidateVisual();
    }

    private string Describe(GunMount m, int number)
    {
        var c = CultureInfo.CurrentCulture;
        var faces = Norm(m.Yaw!.Value) switch
        {
            < 1 or > 359 => "faces the bow",
            > 179 and < 181 => "faces the stern",
            > 89 and < 91 => "faces starboard",
            > 269 and < 271 => "faces port",
            var a when a < 180 => $"faces {a.ToString("0", c)}° to starboard of the bow",
            var a => $"faces {(360 - a).ToString("0", c)}° to port of the bow",
        };
        var tubes = MountName == "Launcher" ? (m.Barrels == 1 ? "tube" : "tubes") : m.Barrels == 1 ? "gun" : "guns";
        var blocked = m.Sweep - m.Arc;
        return $"{MountName} {number} · {m.Barrels} {tubes} · {faces}\nFires into {m.Arc.ToString("0", c)}°" +
               (blocked > 0.5 ? $" ({blocked.ToString("0", c)}° of its sector are blocked)" : "");
    }
}
