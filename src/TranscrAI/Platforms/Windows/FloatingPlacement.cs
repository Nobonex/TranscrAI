using Point = System.Drawing.Point;
using Rectangle = System.Drawing.Rectangle;

namespace TranscrAI.WinUI;

// Keep the anchor in physical desktop pixels. Displays can be left of the
// primary one and have different scale factors and taskbar positions.
internal readonly record struct FloatingPlacement(Rectangle Work, double Scale)
{
    internal static FloatingPlacement ForDisplay(Rectangle screen, Rectangle work, double scale)
    {
        // MoveAndResize uses desktop coordinates. Normalize a display-relative
        // work area without offsetting an already absolute rectangle twice.
        if (!screen.Contains(work))
            work.Offset(screen.Location);
        return new FloatingPlacement(work, scale);
    }

    internal int Pixels(double size) => (int)Math.Round(size * Scale);
    internal int ButtonSize => Pixels(40);

    internal Rectangle Button(Point? saved)
    {
        var position = saved ?? new Point(Work.Right - Pixels(68), Work.Bottom - Pixels(112));
        return Fit(position.X, position.Y, ButtonSize, ButtonSize);
    }

    internal Rectangle Panel(Rectangle button, int width, int height, bool menu)
    {
        var gap = Pixels(10);
        var x = button.Left + width <= Work.Right ? button.Left : button.Right - width;
        var y = menu ? button.Top - height - gap : button.Bottom - height;
        if (y < Work.Top)
            y = menu ? button.Bottom + gap : button.Top;
        return Fit(x, y, width, height);
    }

    private Rectangle Fit(int x, int y, int width, int height)
    {
        width = Math.Min(width, Work.Width);
        height = Math.Min(height, Work.Height);
        return new Rectangle(Math.Clamp(x, Work.Left, Work.Right - width),
            Math.Clamp(y, Work.Top, Work.Bottom - height), width, height);
    }
}

// Keep the same spot on the launcher under the pointer, even when crossing
// onto a differently scaled display. Only fit to the work area on release.
internal readonly record struct FloatingDrag(Point Start, Rectangle Initial)
{
    internal Rectangle At(Point cursor, FloatingPlacement display)
    {
        var size = display.ButtonSize;
        var ratio = (double)size / Initial.Width;
        return new Rectangle(cursor.X - (int)Math.Round((Start.X - Initial.X) * ratio),
            cursor.Y - (int)Math.Round((Start.Y - Initial.Y) * ratio), size, size);
    }
}
