namespace TranscrAI.Views;

// Each bar shows a measured peak from the last few seconds of this source.
public sealed class WindowsLevelMeter : GraphicsView, IDrawable
{
    private const int Capacity = 64;
    private readonly float[] _samples = new float[Capacity];
    private int _next;

    public static readonly BindableProperty InkProperty = BindableProperty.Create(
        nameof(Ink), typeof(Color), typeof(WindowsLevelMeter), Colors.Transparent,
        propertyChanged: (view, _, _) => ((WindowsLevelMeter)view).Invalidate());

    public Color Ink
    {
        get => (Color)GetValue(InkProperty);
        set => SetValue(InkProperty, value);
    }

    public WindowsLevelMeter() => Drawable = this;

    internal void Reset(bool show)
    {
        IsVisible = show;
        Array.Clear(_samples);
        _next = 0;
        Invalidate();
    }

    internal void Sample(double level)
    {
        _samples[_next] = (float)Math.Sqrt(Math.Clamp(level, 0, 1));
        _next = (_next + 1) % Capacity;
        Invalidate();
    }

    void IDrawable.Draw(ICanvas canvas, RectF bounds)
    {
        var count = Math.Clamp((int)(bounds.Width / 7), 1, Capacity);
        var spacing = bounds.Width / count;
        canvas.FillColor = Ink;
        for (var i = 0; i < count; i++)
        {
            var sample = _samples[(_next + Capacity - count + i) % Capacity];
            var height = 3 + sample * (bounds.Height - 3);
            canvas.FillRoundedRectangle(bounds.X + i * spacing, bounds.Center.Y - height / 2, 3, height, 1.5f);
        }
    }
}
