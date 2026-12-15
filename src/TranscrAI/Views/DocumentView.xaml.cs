using TranscrAI.ViewModels;

namespace TranscrAI.Views;

public partial class DocumentView : ContentView
{
    public DocumentView() => InitializeComponent();

    private void PreviewSizeChanged(object? sender, EventArgs e)
    {
        if (BindingContext is DocumentViewModel model)
            model.ResizePreview(PageList.Width, PageList.Height);
    }

    private void TogglePageSize(object? sender, EventArgs e)
    {
        if (BindingContext is not DocumentViewModel model)
            return;
        var index = model.PageIndex;
        model.ResizePreview(PageList.Width, PageList.Height, toggle: true);
        Dispatcher.Dispatch(() => JumpTo(index));
    }

    private void PagesScrolled(object? sender, ItemsViewScrolledEventArgs e)
    {
        if (BindingContext is DocumentViewModel model)
            model.SetPage(e.CenterItemIndex);
    }

    private void PreviousPage(object? sender, EventArgs e)
    {
        if (BindingContext is DocumentViewModel model)
            JumpTo(model.PageIndex - 1);
    }

    private void NextPage(object? sender, EventArgs e)
    {
        if (BindingContext is DocumentViewModel model)
            JumpTo(model.PageIndex + 1);
    }

    private void PageSelected(object? sender, EventArgs e)
    {
        if (sender is Picker picker && BindingContext is DocumentViewModel model &&
            picker.SelectedIndex != model.PageIndex)
            JumpTo(picker.SelectedIndex);
    }

    private void JumpTo(int index)
    {
        if (BindingContext is not DocumentViewModel model || (uint)index >= model.PreviewPages.Length)
            return;
        model.SetPage(index);
        PageList.ScrollTo(index, position: ScrollToPosition.Start, animate: false);
    }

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
