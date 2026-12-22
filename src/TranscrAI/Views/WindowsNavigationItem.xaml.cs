using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class WindowsNavigationItem : ContentView
{
    public static readonly BindableProperty SelectedProperty =
        BindableProperty.Create(nameof(Selected), typeof(bool), typeof(WindowsNavigationItem), false);
    public static readonly BindableProperty TextProperty =
        BindableProperty.Create(nameof(Text), typeof(string), typeof(WindowsNavigationItem));

    public WindowsNavigationItem() => InitializeComponent();

    public bool Selected
    {
        get => (bool)GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    public string Glyph { get => Icon.Text; set => Icon.Text = value; }
    public WorkspaceSection Destination
    {
        get => (WorkspaceSection)Link.CommandParameter;
        set => Link.CommandParameter = value;
    }

    private void AlignLeft(object? sender, EventArgs e)
    {
        if (Link.Handler?.PlatformView is Microsoft.UI.Xaml.Controls.Button native)
            native.HorizontalContentAlignment = Microsoft.UI.Xaml.HorizontalAlignment.Left;
    }
}
