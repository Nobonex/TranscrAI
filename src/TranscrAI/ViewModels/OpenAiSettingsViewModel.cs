using System.Net;
using System.Text.Json;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using TranscrAI.Services;

namespace TranscrAI.ViewModels;

public sealed record AccountChoice(string ClientId, string Label, bool SignedIn, bool PlanEnabled)
{
    public bool Connected => SignedIn && PlanEnabled;
    public override string ToString() => $"{Label} · {ClientId[^Math.Min(6, ClientId.Length)..]}" +
        (Connected ? "" : SignedIn ? " · toestemming nodig" : " · niet aangemeld");
}

public partial class OpenAiSettingsViewModel(OpenAiConnections connections, DocumentWorkflow workflow) : ObservableObject
{
    private const string InvalidSignInAddress = "Kopieer het volledige 127.0.0.1-adres van deze aanmelding uit je browser en plak het opnieuw.";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccounts))]
    public partial AccountChoice[]? Accounts { get; private set; }

    public bool HasAccounts => Accounts is { Length: > 0 };

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SignInAgainCommand), nameof(SignOutCommand))]
    [NotifyPropertyChangedFor(nameof(AccountStatus), nameof(SignInAgainLabel), nameof(AddOrReconnectLabel))]
    public partial AccountChoice? Account { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddAccountCommand), nameof(SignInAgainCommand), nameof(SignOutCommand),
        nameof(SaveKeyCommand), nameof(RemoveKeyCommand), nameof(AddOrReconnectCommand), nameof(PasteSignInAddressCommand))]
    public partial bool Busy { get; private set; }

    [ObservableProperty]
    public partial string? KeyInput { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveKeyCommand))]
    [NotifyPropertyChangedFor(nameof(HasKey))]
    public partial string? KeyLabel { get; private set; }

    public bool HasKey { get; private set; }

    [ObservableProperty]
    public partial string? Message { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PasteSignInAddressCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsSignInAddress))]
    public partial bool WaitingForBrowser { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(PasteSignInAddressCommand))]
    [NotifyPropertyChangedFor(nameof(ShowsSignInAddress))]
    private partial bool RecoverableSignIn { get; set; }

    public bool ShowsSignInAddress => WaitingForBrowser || RecoverableSignIn;

    public string AccountStatus => Account switch
    {
        { Connected: true } => "ChatGPT-abonnement gekoppeld",
        { SignedIn: true } => "Geef toestemming voor gebruik van je ChatGPT-abonnement",
        not null => "Meld je opnieuw aan met ChatGPT",
        _ => "Geen ChatGPT-account gekoppeld"
    };

    public string SignInAgainLabel => Account is { SignedIn: true, PlanEnabled: false }
        ? "Abonnementstoegang toestaan" : "Opnieuw aanmelden";

    public string AddOrReconnectLabel => Account is null ? "Continue with ChatGPT" : SignInAgainLabel;

    public async Task ReloadAsync()
    {
        try
        {
            await RefreshAsync();
            if (!Busy)
            {
                RecoverableSignIn = await connections.HasRecoverableSignInAsync();
                if (RecoverableSignIn)
                    Message = "Kopieer het volledige 127.0.0.1-adres uit je browser en kies Aanmeldadres plakken.";
            }
        }
        catch (Exception ex) when (IsConnectionError(ex))
        {
            Message = "De opgeslagen koppelingen konden niet worden gelezen.";
        }
    }

    private async Task RefreshAsync(string? active = null)
    {
        var id = active ?? Account?.ClientId ?? Preferences.Default.Get("openai.account", "");
        Accounts = (await connections.AccountsAsync()).Select(account =>
            new AccountChoice(account.ClientId, account.Label, account.AccessToken is not null, account.CanUsePlan)).ToArray();
        Account = Accounts.FirstOrDefault(account => account.ClientId == id) ?? Accounts.FirstOrDefault();
        var key = await connections.GetApiKeyAsync();
        HasKey = !string.IsNullOrWhiteSpace(key);
        KeyLabel = key is { Length: > 4 } ? $"Gekoppeld · •••• {key[^4..]}" :
            key is null ? "Geen API-sleutel gekoppeld" : "API-sleutel gekoppeld";
    }

    partial void OnAccountChanged(AccountChoice? value)
    {
        if (value is not null)
            Preferences.Default.Set("openai.account", value.ClientId);
    }

    private bool CanEdit() => !Busy;
    private bool HasAccount() => !Busy && Account is not null;
    private bool CanSignOut() => !Busy && Account is { SignedIn: true };
    private bool CanRemoveKey() => !Busy && HasKey;
    private bool CanPasteSignInAddress() => WaitingForBrowser || (!Busy && RecoverableSignIn);

    [RelayCommand(CanExecute = nameof(CanPasteSignInAddress))]
    private async Task PasteSignInAddressAsync(CancellationToken token)
    {
        var address = await Clipboard.Default.GetTextAsync();
        if (WaitingForBrowser)
        {
            if (!connections.TrySubmitSignInAddress(address))
                Message = InvalidSignInAddress;
            return;
        }
        if (Busy || !RecoverableSignIn)
            return;

        await RunAsync(async deadline =>
        {
            var account = await connections.ResumeSignInAsync(address, deadline, () =>
            {
                RecoverableSignIn = false;
                Message = "ChatGPT-koppeling afronden…";
            });
            if (account is not null)
                await ShowSignedInAccountAsync(account);
            else
            {
                RecoverableSignIn = await connections.HasRecoverableSignInAsync();
                Message = RecoverableSignIn ? InvalidSignInAddress :
                    "Deze ChatGPT-aanmelding is verlopen. Start de aanmelding opnieuw.";
            }
        }, token, TimeSpan.FromSeconds(30));
    }

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task AddAccountAsync(CancellationToken token) => SignInAsync(null, token);

    [RelayCommand(CanExecute = nameof(HasAccount))]
    private Task SignInAgainAsync(CancellationToken token) => SignInAsync(Account?.ClientId, token);

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task AddOrReconnectAsync(CancellationToken token) => SignInAsync(Account?.ClientId, token);

    [RelayCommand]
    private void CancelConnection()
    {
        AddAccountCommand.Cancel();
        SignInAgainCommand.Cancel();
        AddOrReconnectCommand.Cancel();
        PasteSignInAddressCommand.Cancel();
        SignOutCommand.Cancel();
        SaveKeyCommand.Cancel();
    }

    private async Task SignInAsync(string? id, CancellationToken token)
    {
        RecoverableSignIn = false;
        Message = OperatingSystem.IsAndroid()
            ? "Rond de aanmelding af in je browser. Krijg je een time-out bij 127.0.0.1? Kopieer het volledige adres en kies hier Aanmeldadres plakken."
            : "Rond de ChatGPT-aanmelding af in je browser.";
        var callbackReceived = false;
        await RunAsync(async deadline =>
        {
            ChatGptAccount account;
            WaitingForBrowser = OperatingSystem.IsAndroid();
            try
            {
                account = await connections.SignInAsync(id, deadline, () =>
                {
                    callbackReceived = true;
                    WaitingForBrowser = false;
                    Message = "Browserterugkeer ontvangen. ChatGPT-koppeling afronden…";
                });
            }
            catch (OperationCanceledException) when (!token.IsCancellationRequested && deadline.IsCancellationRequested && !callbackReceived)
            {
                throw new InvalidOperationException("De browser heeft de aanmelding niet teruggestuurd. Start de koppeling opnieuw vanuit TranscrAI.");
            }
            finally { WaitingForBrowser = false; }
            await ShowSignedInAccountAsync(account);
        }, token, OpenAiConnections.SignInTimeout);
    }

    private async Task ShowSignedInAccountAsync(ChatGptAccount account)
    {
        await RefreshAsync(account.ClientId);
        Message = account.CanUsePlan ? "Voor deze koppeling wordt je ChatGPT-abonnement gebruikt." :
            "Aangemeld. Kies Abonnementstoegang toestaan om je abonnement voor documenten te gebruiken.";
    }

    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private Task SignOutAsync(CancellationToken token) => RunAsync(async deadline =>
    {
        var revoked = await connections.SignOutAsync(Account!.ClientId, deadline);
        await RefreshAsync();
        Message = revoked ? "Uitgelogd." : "Lokaal uitgelogd. Intrekking is niet bevestigd; controleer je ChatGPT-instellingen.";
    }, token, TimeSpan.FromSeconds(15));

    [RelayCommand(CanExecute = nameof(CanEdit))]
    private Task SaveKeyAsync(CancellationToken token) => RunAsync(async deadline =>
    {
        var key = KeyInput?.Trim() ?? "";
        await workflow.ValidateKeyAsync(key, deadline);
        await connections.SaveApiKeyAsync(key);
        KeyInput = null;
        await RefreshAsync();
        Message = "API-sleutel gekoppeld. Gebruik wordt via OpenAI Platform afgerekend.";
    }, token, TimeSpan.FromSeconds(30));

    [RelayCommand(CanExecute = nameof(CanRemoveKey))]
    private Task RemoveKeyAsync() => RunAsync(async _ =>
    {
        connections.RemoveApiKey();
        KeyInput = null;
        await RefreshAsync();
        Message = "API-sleutel verwijderd.";
    }, default, TimeSpan.FromSeconds(10));

    [RelayCommand]
    private Task ManageUsageAsync() => Launcher.Default.OpenAsync(new Uri("https://chatgpt.com/settings/usage"));

    private async Task RunAsync(Func<CancellationToken, Task> action, CancellationToken token, TimeSpan timeout)
    {
        Busy = true;
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout);
        try { await action(deadline.Token); }
        catch (OperationCanceledException) { Message = token.IsCancellationRequested ? "Geannuleerd." : "De aanvraag duurde te lang."; }
        catch (InvalidOperationException ex) { Message = ex.Message; }
        catch (Exception ex) when (IsConnectionError(ex)) { Message = "Koppelen mislukt. Controleer je verbinding en systeeminstellingen."; }
        finally { Busy = false; }
    }

    private static bool IsConnectionError(Exception ex) =>
        ex is HttpRequestException or HttpListenerException or IOException or UnauthorizedAccessException or
            JsonException or System.Runtime.InteropServices.COMException or ArgumentException or FormatException;
}
