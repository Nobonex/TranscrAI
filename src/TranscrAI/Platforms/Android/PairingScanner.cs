using ZXing.Net.Maui;
using ZXing.Net.Maui.Controls;

namespace TranscrAI;

internal sealed class PairingScanner : ContentPage
{
    private readonly TaskCompletionSource<string?> _result = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly CameraBarcodeReaderView _camera = new()
    {
        Options = new BarcodeReaderOptions { Formats = BarcodeFormats.TwoDimensional, AutoRotate = true }
    };
    private bool _closing;

    private PairingScanner()
    {
        SafeAreaEdges = SafeAreaEdges.All;
        var dismiss = new Button { Text = "Annuleren" };
        dismiss.Clicked += async (_, _) => await FinishAsync(null);
        var grid = new Grid
        {
            Padding = 16, RowSpacing = 12,
            RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) }
        };
        grid.Add(new Label { Text = "QR-code van de pc", FontFamily = "CaladeaBold", FontSize = 26 });
        grid.Add(_camera, 0, 1);
        grid.Add(dismiss, 0, 2);
        Content = grid;
        _camera.BarcodesDetected += Detected;
    }

    internal static async Task<string?> ReadAsync(bool fromImage)
    {
        if (fromImage)
        {
            var file = await FilePicker.Default.PickAsync(new PickOptions { FileTypes = FilePickerFileType.Images });
            if (file is null)
                return null;
            await using var stream = await file.OpenReadAsync();
            var codes = await BarcodeReader.DecodeAsync(stream,
                new BarcodeReaderOptions { Formats = BarcodeFormats.TwoDimensional, TryHarder = true });
            return codes.FirstOrDefault()?.Value ?? "";
        }
        if (!BarcodeScanning.IsSupported || await Permissions.RequestAsync<Permissions.Camera>() != PermissionStatus.Granted)
            throw new PermissionException("Geen cameratoegang. Kies een afbeelding of geef TranscrAI cameratoegang.");
        var scanner = new PairingScanner();
        await Application.Current!.Windows.First().Page!.Navigation.PushModalAsync(scanner);
        return await scanner._result.Task;
    }

    private void Detected(object? sender, BarcodeDetectionEventArgs e)
    {
        if (e.Results.FirstOrDefault()?.Value is { } code)
            MainThread.BeginInvokeOnMainThread(async () => await FinishAsync(code));
    }

    private async Task FinishAsync(string? code)
    {
        if (_closing)
            return;
        _closing = true;
        await Navigation.PopModalAsync();
        _result.TrySetResult(code);
    }

    protected override void OnDisappearing()
    {
        _camera.BarcodesDetected -= Detected;
        _camera.IsDetecting = false;
        if (!_closing)
        {
            _closing = true;
            _result.TrySetResult(null);
        }
        base.OnDisappearing();
    }
}
