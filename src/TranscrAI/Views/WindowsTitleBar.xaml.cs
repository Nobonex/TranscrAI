using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

public partial class WindowsTitleBar : TitleBar
{
    internal WindowsTitleBar(ColumnDefinition menuColumn)
    {
        InitializeComponent();
        BrandColumn.SetBinding(ColumnDefinition.WidthProperty, static (ColumnDefinition column) => column.Width, source: menuColumn);

        // Leave the brand and breadcrumb draggable; only the actions handle clicks.
        PassthroughElements.Clear();
        PassthroughElements.Add(Actions);

        Loaded += OnLoaded;
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        if (Window?.Handler?.PlatformView is not WinXaml.Window window ||
            window.Content.XamlRoot is not { } root)
            return;

        // Windows reports the caption button insets in physical pixels.
        void UpdateInsets(WinXaml.XamlRoot source, WinXaml.XamlRootChangedEventArgs? args)
        {
            var bar = window.AppWindow.TitleBar;
            var scale = source.RasterizationScale;
            Header.Margin = new Thickness(bar.LeftInset / scale, 0, bar.RightInset / scale, 0);
        }

        UpdateInsets(root, null);
        root.Changed += UpdateInsets;
        Unloaded += OnUnloaded;

        void OnUnloaded(object? sender, EventArgs e)
        {
            root.Changed -= UpdateInsets;
            Unloaded -= OnUnloaded;
        }
    }
}
