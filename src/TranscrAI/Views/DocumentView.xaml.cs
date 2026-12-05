namespace TranscrAI.Views;

public partial class DocumentView : ContentView
{
    public DocumentView() => InitializeComponent();

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        if (SetupFields is null || WorkflowFields is null || ConnectionFields is null || width <= 0)
            return;

        var compact = width < 800;
        SetupFields.SetColumnSpan(WorkflowFields, compact ? 2 : 1);
        SetupFields.SetColumnSpan(ConnectionFields, compact ? 2 : 1);
        SetupFields.SetColumn(ConnectionFields, compact ? 0 : 1);
        SetupFields.SetRow(ConnectionFields, compact ? 1 : 0);
        SetupFields.RowSpacing = compact ? 20 : 0;
    }
}
