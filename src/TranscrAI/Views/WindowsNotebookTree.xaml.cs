using Microsoft.UI.Xaml.Input;
using TranscrAI.ViewModels;
using DataPackageOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation;
using WinXaml = Microsoft.UI.Xaml;

namespace TranscrAI.Views;

public partial class WindowsNotebookTree : ContentView
{
    private const string PageFormat = "TranscrAI.NotebookPage";
    private NotebookBranch? _dragging;
    private Border? _marker;

    public WindowsNotebookTree()
    {
        InitializeComponent();
        Outline.PropertyChanging += (_, args) =>
        {
            if (args.PropertyName == nameof(Outline.ItemsSource))
                PrepareForRebind();
        };
    }

    private void SetDragSource(object? sender, EventArgs args)
    {
        if (sender is not Button { Handler.PlatformView: WinXaml.UIElement native } button)
            return;
        // Button handles PointerPressed itself, so WinUI's automatic CanDrag
        // gesture never starts. Keep ordinary clicks until the pointer moves.
        (Guid Id, Windows.Foundation.Point Position)? press = null;
        native.AddHandler(WinXaml.UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var point = e.GetCurrentPoint(native);
            press = point.Properties.IsLeftButtonPressed && button.BindingContext is NotebookRow { IsProject: false } row
                ? (row.Id, point.Position) : null;
        }), true);
        native.AddHandler(WinXaml.UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => press = null), true);
        native.AddHandler(WinXaml.UIElement.PointerMovedEvent, new PointerEventHandler(async (_, e) =>
        {
            if (press is not { } start || button.BindingContext is not NotebookRow row || row.Id != start.Id ||
                BindingContext is not WorkspaceViewModel { ShowsNotebook: true, Switching: false } workspace)
                return;
            var point = e.GetCurrentPoint(native);
            if (!point.Properties.IsLeftButtonPressed ||
                Math.Max(Math.Abs(point.Position.X - start.Position.X), Math.Abs(point.Position.Y - start.Position.Y)) < 5)
                return;
            press = null;
            if (workspace.Book.BranchForMove(row.Id) is not { } branch)
                return;
            native.ReleasePointerCapture(e.Pointer);
            _dragging = branch;
            try { await native.StartDragAsync(point); }
            catch (OperationCanceledException) { }
            catch (System.Runtime.InteropServices.COMException) { /* Windows cancelled the drag. */ }
            finally { EndDrag(); }
        }), true);
        native.DragStarting += (_, e) =>
        {
            e.AllowedOperations = DataPackageOperation.Move;
            e.Data.RequestedOperation = DataPackageOperation.Move;
            e.Data.SetData(PageFormat, "page");
        };
    }

    private void SetDropTarget(object? sender, EventArgs args)
    {
        if (sender is not Grid { Handler.PlatformView: WinXaml.FrameworkElement native } grid)
            return;
        native.AllowDrop = true;
        native.DragOver += (_, e) => HandleDrag(grid, native, e, false);
        native.Drop += (_, e) => HandleDrag(grid, native, e, true);
        native.DragLeave += (_, _) =>
        {
            if (_marker?.Parent == grid)
                HideMarker();
        };
    }

    private void HandleDrag(Grid grid, WinXaml.FrameworkElement native, WinXaml.DragEventArgs args, bool dropping)
    {
        if (_dragging is not { } branch || !args.DataView.Contains(PageFormat) ||
            grid.BindingContext is not NotebookRow row || native.ActualHeight <= 0 ||
            BindingContext is not WorkspaceViewModel { ShowsNotebook: true, Switching: false } workspace)
            return;

        args.Handled = true;
        var target = branch.DropTarget(row, args.GetPosition(native).Y / native.ActualHeight);
        if (target is null)
        {
            args.AcceptedOperation = DataPackageOperation.None;
            HideMarker();
            return;
        }
        args.AcceptedOperation = DataPackageOperation.Move;
        if (dropping)
        {
            EndDrag();
            Dispatcher.Dispatch(async () => await workspace.NotebookActionAsync(() => workspace.MovePageAsync(branch.Id, target)));
            return;
        }

        var beside = target.Sibling.HasValue;
        args.DragUIOverride.IsContentVisible = false;
        args.DragUIOverride.Caption = $"{(!beside ? "In" : target.After ? "Na" : "Voor")} {row.Title}";
        var marker = grid.FindByName<Border>("DropMarker");
        if (_marker != marker)
            HideMarker();
        _marker = marker;
        marker.Margin = new Thickness(beside ? row.Indent + 22 : 0, 0, 0, 0);
        marker.HeightRequest = beside ? 2 : -1;
        marker.VerticalOptions = !beside ? LayoutOptions.Fill : target.After ? LayoutOptions.End : LayoutOptions.Start;
        marker.IsVisible = true;
    }

    private void HideMarker()
    {
        if (_marker is not null)
            _marker.IsVisible = false;
        _marker = null;
    }

    private void EndDrag()
    {
        _dragging = null;
        HideMarker();
    }

    // MAUI's keyboard focus helper tries to scroll to the old row while
    // WinUI is recycling it. Allow tabbing back in after the layout pass.
    private void PrepareForRebind()
    {
        EndDrag();
        if (Outline.Handler?.PlatformView is not WinXaml.Controls.ItemsView { IsTabStop: true, IsLoaded: true } list)
            return;
        list.IsTabStop = false;
        list.DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
            () => list.IsTabStop = true);
    }

    private async void NewProject(object? sender, EventArgs args)
    {
        if (Window?.Page is MainPage page)
            await page.ViewModel.NotebookActionAsync(() => EditAsync(page, null));
    }

    private static async Task EditAsync(MainPage page, NotebookRow? row)
    {
        var title = await page.DisplayPromptAsync(row is null ? "Nieuw project" : "Project hernoemen", "",
            row is null ? "Maken" : "Opslaan", "Annuleren", "Projectnaam", 120, initialValue: row?.Title ?? "");
        if (title is not null)
            await page.ViewModel.Book.SaveProjectAsync(row?.Id, title);
    }

    private async void ProjectOptions(object? sender, EventArgs args)
    {
        if (Window?.Page is not MainPage page || sender is not Button { BindingContext: NotebookRow { CanManage: true } row })
            return;
        var workspace = page.ViewModel;
        await workspace.NotebookActionAsync(async () =>
        {
            var choice = await page.DisplayActionSheetAsync(row.Title, "Annuleren", "Project verwijderen", "Project hernoemen");
            if (choice == "Project hernoemen")
                await EditAsync(page, row);
            if (choice == "Project verwijderen" && await page.DisplayAlertAsync("Project verwijderen?",
                $"De pagina’s van ‘{row.Title}’ gaan met hun subpagina’s naar Losse notities. Opnames worden losgekoppeld. Het projectwoordenboek wordt verwijderd. MCP-toegang vervalt.",
                "Verwijderen", "Annuleren"))
                await workspace.Book.DeleteProjectAsync(row.Id);
        });
    }
}
