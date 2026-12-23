using Android.App;
using TranscrAI.ViewModels;

namespace TranscrAI;

internal static class TransferSelection
{
    internal static async Task<SavedSessionRow[]> ChooseAsync(SavedSessionRow[] rows)
    {
        if (Platform.CurrentActivity is not MainActivity activity)
            return [];
        var result = new TaskCompletionSource<SavedSessionRow[]>(TaskCreationOptions.RunContinuationsAsynchronously);
        var selected = new bool[rows.Length];
        using var builder = new AlertDialog.Builder(activity);
        builder.SetTitle("Transcripties zonder audio");
        builder.SetMultiChoiceItems(rows.Select(r => $"{r.Title}\n{r.Date}").ToArray(), selected,
            (_, e) => selected[e.Which] = e.IsChecked);
        builder.SetPositiveButton("Naar pc", (_, _) => result.TrySetResult(rows.Where((_, i) => selected[i]).ToArray()));
        builder.SetNegativeButton("Annuleren", (_, _) => result.TrySetResult([]));
        using var dialog = builder.Create()!;
        dialog.DismissEvent += (_, _) => result.TrySetResult([]);
        dialog.Show();
        return await result.Task;
    }
}
