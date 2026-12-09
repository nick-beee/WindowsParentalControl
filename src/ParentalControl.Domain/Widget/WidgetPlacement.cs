namespace ParentalControl.Domain.Widget;

/// <summary>A rectangle on the screen in DIP (device-independent pixels).</summary>
public readonly record struct ScreenRect(double Left, double Top, double Width, double Height)
{
    public double Right => Left + Width;
    public double Bottom => Top + Height;

    /// <summary>True if this rectangle and <paramref name="other"/> have an area in common.</summary>
    public bool Intersects(ScreenRect other) =>
        Left < other.Right && other.Left < Right && Top < other.Bottom && other.Top < Bottom;

    /// <summary>True if <paramref name="inner"/> is fully inside this rectangle.</summary>
    public bool Contains(ScreenRect inner) =>
        inner.Left >= Left && inner.Top >= Top && inner.Right <= Right && inner.Bottom <= Bottom;

    /// <summary>The area that this rectangle and <paramref name="other"/> have in common.</summary>
    public double OverlapArea(ScreenRect other)
    {
        var width = Math.Min(Right, other.Right) - Math.Max(Left, other.Left);
        var height = Math.Min(Bottom, other.Bottom) - Math.Max(Top, other.Top);
        return width > 0 && height > 0 ? width * height : 0;
    }
}

/// <summary>
/// The pure placement rules of the widget (change <c>widget-break-countdown</c>, design D8, D10): the widget stays inside
/// a work area after a display change, and the Notice Overlay does not cover the widget.
/// </summary>
public static class WidgetPlacement
{
    /// <summary>The distance between the Notice Overlay and the widget, in DIP.</summary>
    public const double NoticeGap = 8;

    /// <summary>
    /// The position of the widget inside a work area. A widget that is fully inside one work area keeps its position.
    /// Else it moves into the work area with the largest overlap, or into the nearest work area if none overlaps.
    /// Without a work area, the position does not change.
    /// </summary>
    public static (double Left, double Top) KeepInside(ScreenRect widget, IReadOnlyList<ScreenRect> workAreas)
    {
        if (workAreas.Count == 0 || workAreas.Any(a => a.Contains(widget))) return (widget.Left, widget.Top);

        var area = workAreas.MaxBy(a => a.OverlapArea(widget));
        if (area.OverlapArea(widget) <= 0)
            area = workAreas.MinBy(a => Distance(a, widget));

        return (Clamp(widget.Left, area.Left, area.Right - widget.Width),
            Clamp(widget.Top, area.Top, area.Bottom - widget.Height));
    }

    /// <summary>
    /// The top of the Notice Overlay. Without a widget, or if the overlay at its normal place does not cover the widget,
    /// it is the normal top. Else the overlay goes below the widget, or above it if it does not fit below it on the
    /// monitor.
    /// </summary>
    /// <param name="notice">The overlay at its normal place.</param>
    /// <param name="widget">The visible card of the widget, or null if the widget is hidden.</param>
    /// <param name="monitor">The monitor of the overlay.</param>
    public static double NoticeTop(ScreenRect notice, ScreenRect? widget, ScreenRect monitor)
    {
        if (widget is not { } w || !notice.Intersects(w)) return notice.Top;

        var below = w.Bottom + NoticeGap;
        if (below + notice.Height <= monitor.Bottom) return below;

        var above = w.Top - NoticeGap - notice.Height;
        return above >= monitor.Top ? above : below;
    }

    private static double Clamp(double value, double min, double max) =>
        max < min ? min : Math.Min(Math.Max(value, min), max);

    /// <summary>The distance between the centers of two rectangles.</summary>
    private static double Distance(ScreenRect a, ScreenRect b)
    {
        var dx = (a.Left + a.Width / 2) - (b.Left + b.Width / 2);
        var dy = (a.Top + a.Height / 2) - (b.Top + b.Height / 2);
        return Math.Sqrt(dx * dx + dy * dy);
    }
}
