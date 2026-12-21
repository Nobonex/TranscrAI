using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using TranscrAI.ViewModels;
using Native = Microsoft.UI.Xaml.Controls;

namespace TranscrAI.Views;

// Each notebook owns one lazy WebView2, including across page and tab changes.
// Only the packaged editor can navigate here or send messages to this window.
public sealed class WindowsNoteEditor : ContentView
{
    private const string Host = "notities.transcrai.invalid";
    private const string Address = $"https://{Host}/index.html";
    private WebView? _browser;
    private CoreWebView2? _core;
    private SessionNotesViewModel? _note;
    private string? _key;
    private int _version;
    private bool _ready;
    private bool _focus;
    private bool Dark => Application.Current?.RequestedTheme == AppTheme.Dark;

    public WindowsNoteEditor()
    {
        Loaded += (_, _) =>
        {
            Application.Current!.RequestedThemeChanged += ThemeChanged;
            Show();
        };
        Unloaded += (_, _) => Application.Current!.RequestedThemeChanged -= ThemeChanged;
    }

    internal void Bind(SessionNotesViewModel? note)
    {
        if (_note == note)
            return;
        if (_note is not null)
        {
            _note.Reloaded -= Reopen;
            _note.ReadEditorAsync = null;
        }
        _note = note;
        _focus = false;
        if (_note is not null)
            _note.Reloaded += Reopen;
        Reopen();
    }

    private async void Reopen()
    {
        var old = _key;
        _key = null;
        if (_note is not null)
            _note.ReadEditorAsync = null;
        if (_browser is not null)
            _browser.Opacity = 0;
        if (old is not null && _core is not null)
            await ExecuteAsync($"close('{old}')");
        Show();
    }

    internal void Show()
    {
        if (!IsLoaded || _note is not { ShowsNotes: true, Unreadable: false } note)
            return;
        if (_browser is null)
        {
            _browser = new WebView { Opacity = 0 };
            _browser.Loaded += Initialize;
            Content = _browser;
        }
        else if (_ready && _key is null)
            Open(note);
    }

    private async void Initialize(object? sender, EventArgs e)
    {
        if (sender is not WebView { Handler.PlatformView: Native.WebView2 native } browser || browser != _browser)
            return;
        browser.Loaded -= Initialize;
        try
        {
            await native.EnsureCoreWebView2Async();
            if (browser != _browser)
                return;
            var core = _core = native.CoreWebView2;
            core.Settings.IsWebMessageEnabled = true;
            core.Settings.AreDefaultContextMenusEnabled = false;
            core.Settings.AreBrowserAcceleratorKeysEnabled = false;
            core.Settings.AreDevToolsEnabled = false;
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.AreDefaultScriptDialogsEnabled = false;
            core.Settings.IsPasswordAutosaveEnabled = false;
            core.Settings.IsGeneralAutofillEnabled = false;
            core.Settings.IsStatusBarEnabled = false;
            core.Settings.IsZoomControlEnabled = false;
            core.PermissionRequested += (_, args) => args.State = CoreWebView2PermissionState.Deny;
            core.NewWindowRequested += (_, args) => args.Handled = true;
            core.DownloadStarting += (_, args) => args.Cancel = true;
            core.NavigationStarting += (_, args) => args.Cancel = args.Uri != Address || _ready;
            core.NavigationCompleted += (_, args) =>
            {
                if (_core != core || _ready)
                    return;
                if (!args.IsSuccess || core.Source != Address)
                {
                    Failed();
                    return;
                }
                _ready = true;
                Show();
            };
            core.SetVirtualHostNameToFolderMapping(Host, Path.Combine(AppContext.BaseDirectory, "NoteEditor"),
                CoreWebView2HostResourceAccessKind.Deny);
            core.WebMessageReceived += Message;
            core.Navigate(Address);
        }
        catch (Exception ex) when (IsBrowserError(ex)) { Failed(); }
    }

    private async void Open(SessionNotesViewModel note)
    {
        var key = _key = Guid.NewGuid().ToString("N");
        _version = 0;
        var content = note.Snapshot;
        var data = JsonSerializer.Serialize(new
        {
            key, text = content.Text, markdown = content.Markdown, document = content.Document,
            readOnly = note.ReadOnly, dark = Dark
        });
        var ok = await ExecuteAsync($"open({data})");
        if (key != _key || note != _note)
            return;
        if (ok != "true")
        {
            Failed();
            return;
        }
        note.ReadEditorAsync = () => ReadAsync(note, key);
        _browser!.Opacity = 1;
        Configure();
        if (_focus)
            FocusText();
    }

    private void Failed()
    {
        _key = null;
        _ready = false;
        if (_core is not null)
            _core.WebMessageReceived -= Message;
        _core = null;
        _browser = null;
        var retry = new Button { Text = "Opnieuw proberen", Style = (Style)Application.Current!.Resources["SecondaryButton"] };
        retry.Clicked += (_, _) => Show();
        Content = new VerticalStackLayout
        {
            Spacing = 12, HorizontalOptions = LayoutOptions.Start,
            Children = { new Label { Text = "Schrijfvlak niet geladen. Controleer WebView2 en de notitie." }, retry }
        };
    }

    private async void Message(CoreWebView2 sender, CoreWebView2WebMessageReceivedEventArgs args)
    {
        if (_core is null || args.Source != Address)
            return;
        using var message = JsonDocument.Parse(args.WebMessageAsJson);
        var data = message.RootElement;
        var kind = data.GetProperty("kind").GetString();
        if (_note is not { } note || _key is null || !data.TryGetProperty("key", out var id) || id.GetString() != _key)
            return;
        if (kind == "changed" && data.GetProperty("version").GetInt32() > _version)
            note.DocumentChanged();
        if (Window?.Page is not MainPage page || page.ViewModel.Switching || !note.ShowsNotes)
            return;
        if (kind == "save")
            await page.SaveCurrentAsync();
        if (kind == "new" && page.ViewModel.NewNoteCommand.CanExecute(null))
            await page.ViewModel.NewNoteCommand.ExecuteAsync(null);
        if (kind == "floatingMenu")
            page.FloatingMenu?.OpenWithKeyboard();
        if (kind == "link" && Uri.TryCreate(data.GetProperty("href").GetString(), UriKind.Absolute, out var uri)
            && uri.Scheme is "http" or "https")
        {
            try { await Launcher.Default.OpenAsync(uri); }
            catch (Exception ex) when (IsBrowserError(ex))
            {
                await page.DisplayAlertAsync("Link niet geopend", "Controleer het webadres en de standaardbrowser.", "Sluiten");
            }
        }
    }

    private async Task ReadAsync(SessionNotesViewModel note, string key)
    {
        var json = await ExecuteAsync($"snapshot('{key}',{_version})");
        if (note != _note || _key != key || json is null or "null")
            throw new IOException("Schrijfvlak niet beschikbaar.");
        using var message = JsonDocument.Parse(json);
        var data = message.RootElement;
        var version = data.GetProperty("version").GetInt32();
        if (_version == version)
            return;
        note.UpdateDocument(data.GetProperty("text").GetString()!, data.GetProperty("markdown").GetString()!,
            data.GetProperty("document").GetString()!);
        _version = version;
    }

    private void ThemeChanged(object? sender, AppThemeChangedEventArgs args) => Configure();

    internal async void Configure()
    {
        if (_key is not null && _note is { } note)
            await ExecuteAsync($"configure('{_key}',{JsonSerializer.Serialize(note.ReadOnly)},{JsonSerializer.Serialize(Dark)})");
    }

    internal async void FocusText()
    {
        _focus = true;
        if (_note is not { ReadOnly: false, ShowsNotes: true, ReadEditorAsync: not null } || _key is null)
            return;
        _focus = false;
        _browser?.Focus();
        await ExecuteAsync($"focus('{_key}')");
    }

    internal async Task<bool> BeginDictationAsync() =>
        _key is not null && await ExecuteAsync($"beginDictation('{_key}')") == "true";

    internal async Task InsertAsync(SessionNotesViewModel note, string text, bool timestamp = false)
    {
        if (_key is not { } key || _note != note || note.ReadEditorAsync is null ||
            await ExecuteAsync($"insert('{key}',{JsonSerializer.Serialize(text)},{JsonSerializer.Serialize(timestamp)})") != "true")
            throw new IOException("Tekst invoegen mislukt.");
        if (timestamp)
            FocusText();
    }

    private async Task<string?> ExecuteAsync(string command)
    {
        if (_core is null)
            return null;
        try { return await _core.ExecuteScriptAsync("window.transcrai." + command); }
        catch (Exception ex) when (IsBrowserError(ex)) { return null; }
    }

    private static bool IsBrowserError(Exception ex) =>
        ex is InvalidOperationException or ArgumentException or COMException or IOException or
            UnauthorizedAccessException or NotSupportedException;
}
