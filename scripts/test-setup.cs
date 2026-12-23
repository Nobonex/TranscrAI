#!/usr/bin/env dotnet
#:property PublishAot=false
#:property DefineConstants=WINDOWS
#:package CommunityToolkit.Mvvm@8.4.2
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Services/AudioCapture.cs
#:include ../src/TranscrAI/Platforms/Windows/ModelAdvice.cs
#:include ../src/TranscrAI/Platforms/Windows/SetupPlan.cs
#:include ../src/TranscrAI/Platforms/Windows/SetupWizardViewModel.cs
#:include ../src/TranscrAI/Platforms/Windows/AudioLevelTest.cs
#:include ../src/TranscrAI/Platforms/Windows/RecordingSetupViewModel.cs
#:include ../src/TranscrAI/ViewModels/RecordingSetupViewModel.cs
#:include ../src/TranscrAI/ViewModels/SpeechModelViewModel.cs
#:include ../src/TranscrAI/ViewModels/SpeakerSettingsViewModel.cs

using System.Security.Cryptography;
using TranscrAI.Services;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

static SpeechModelOption Fixture(string id, byte[] payload) =>
    new(id, id, "", "", null, "https://example.invalid/",
        new SpeechModelFile(id, payload.Length, Convert.ToHexString(SHA256.HashData(payload))));

using var handler = new TestDownloads();
using var http = new HttpClient(handler);
var files = new LocalSpeechModel(http);
var root = FileSystem.AppDataDirectory;
try
{
    var speech = Fixture("speech", [1, 2, 3]);
    var assistant = Fixture("assistant", [4, 5, 6, 7]);
    var segmentation = Fixture("segment", [8]);
    var embedding = Fixture("embed", [9, 10]);
    var external = Path.Combine(root, "external.gguf");
    Directory.CreateDirectory(files.Folder);
    await File.WriteAllBytesAsync(external, [4, 5, 6, 7]);
    await File.WriteAllBytesAsync(Path.Combine(files.Folder, "speech"), [1, 2, 0]);
    await File.WriteAllBytesAsync(Path.Combine(files.Folder, "segment"), [8]);
    var plan = await SetupPlan.CheckAsync(files, speech, assistant, external, [segmentation, embedding], default);
    Check(plan.UseExternalAssistant && plan.DownloadBytes == 5 && plan.Missing.SequenceEqual([speech, embedding]) &&
        handler.Requests.Count == 0, "VerifyBeforeQuotingPartialDownload");
    await File.WriteAllBytesAsync(external, [4, 5, 6, 0]);
    plan = await SetupPlan.CheckAsync(files, speech, assistant, external, [segmentation, embedding], default);
    Check(!plan.UseExternalAssistant && plan.DownloadBytes == 9 &&
        plan.Missing.SequenceEqual([speech, assistant, embedding]), "InvalidExternalRequiresDownload");

    handler.Files["speech"] = [1, 2, 3];
    handler.Files["assistant"] = [0, 0, 0, 0];
    handler.Files["embed"] = [9, 10];
    try
    {
        await plan.InstallAsync(files, (_, _) => { }, default);
        throw new Exception("Corrupt download accepted");
    }
    catch (InvalidDataException) { }
    Check(handler.Requests.SequenceEqual(["speech", "assistant"]) && await files.CheckAsync(speech, default) &&
        !File.Exists(Path.Combine(files.Folder, "assistant")) &&
        !Directory.EnumerateDirectories(files.Folder, "*.download").Any(), "KeepVerifiedModelsOnFailure");
    handler.Files["assistant"] = [4, 5, 6, 7];
    handler.Requests.Clear();
    plan = await SetupPlan.CheckAsync(files, speech, assistant, external, [segmentation, embedding], default);
    Check(plan.DownloadBytes == 6, "RetryOnlyMissingBytes");
    double done = 0;
    await plan.InstallAsync(files, (_, progress) => done = progress, default);
    plan = await SetupPlan.CheckAsync(files, speech, assistant, external, [segmentation, embedding], default);
    Check(handler.Requests.SequenceEqual(["assistant", "embed"]) && done == 1 && plan.DownloadBytes == 0 &&
        !plan.UseExternalAssistant && await files.CheckAsync(embedding, default), "ReuseVerifiedDownloads");
    files.Remove([speech]);
    plan = await SetupPlan.CheckAsync(files, speech, assistant, external, [segmentation, embedding], default);
    Check(plan.Missing.SequenceEqual([speech]) && files.InstalledBytes([speech]) is null &&
        File.Exists(external), "RemoveOnlySelectedModelInSharedDirectory");
    handler.Requests.Clear();
    await plan.InstallAsync(files, (_, _) => { }, default);
    Check(handler.Requests.SequenceEqual(["speech"]) && await files.CheckAsync(speech, default),
        "ReinstallOnlyRemovedModel");

    var multi = new SpeechModelOption("multi", "multi", "", "", "onnx", speech.Source,
        speech.Files[0], assistant.Files[0]);
    var folder = Directory.CreateDirectory(files.ModelFolder(multi)).FullName;
    await File.WriteAllBytesAsync(Path.Combine(folder, "speech"), [1, 2, 3]);
    await File.WriteAllTextAsync(Path.Combine(folder, "other.txt"), "keep");
    Check(files.InstalledBytes([multi]) == 3, "CountOnlyExistingModelFilesInPartialSet");
    files.Remove([multi]);
    Check(files.InstalledBytes([multi]) is null && File.ReadAllText(Path.Combine(folder, "other.txt")) == "keep",
        "PreserveUnknownFilesInModelSubfolder");
    await files.InstallAsync(multi, new Progress<string>(), default);
    Check(await files.CheckAsync(multi, default) && File.ReadAllText(Path.Combine(folder, "other.txt")) == "keep",
        "ReinstallMultiFileModelWithoutDeletingOtherFiles");
    files.Remove([multi]);
    Check(files.InstalledBytes([multi]) is null, "RemoveAllFilesFromMultiFileModel");
    files.Remove([segmentation, embedding]);
    Check(files.InstalledBytes([segmentation, embedding]) is null && await files.CheckAsync(speech, default),
        "RemoveSpeakerPairTogether");
    try
    {
        files.RequireSpace(long.MaxValue);
        throw new Exception("Space check missing");
    }
    catch (InsufficientModelStorageException) { Console.WriteLine("OK: InsufficientSpace"); }

    var audio = new TestAudio();
    var preferences = new IPreferences();
    var current = new RecordingSetupViewModel(audio, audio, preferences);
    var draft = new RecordingSetupViewModel(audio, audio, preferences);
    var models = new ModelsViewModel(new SpeechModelViewModel(files, new LocalTranscription(files), preferences));
    var teams = new TeamsRecordingViewModel();
    bool? applied = null;
    var wizard = new SetupWizardViewModel(models, teams, current, draft, files, success =>
    {
        applied = success;
        return Task.CompletedTask;
    });
    wizard.Open(firstRun: true);
    wizard.ModelsReady();
    Check(wizard.ShowsSpeech && wizard.UsingAdvice && wizard.LanguageIndex == 0 &&
        wizard.SpeechIndex == SpeechModelCatalog.IndexOf(SpeechModelCatalog.ParakeetUltra) &&
        wizard.AssistantIndex == 2 && !wizard.Chat && !wizard.Grammar &&
        !wizard.Speakers && !wizard.Teams && !wizard.CanGoBack, "FirstRunAdviceAndOptIns");
    wizard.LanguageIndex = 1;
    Check(wizard.SpeechIndex == 5 && wizard.Recommended == "Whisper large-v3", "FixedLanguageUpdatesAdvice");
    wizard.SpeechIndex = 1;
    wizard.LanguageIndex = 2;
    Check(wizard.SpeechIndex == 1 && !wizard.UsingAdvice, "ManualWhisperSurvivesLanguageChange");
    wizard.SpeechIndex = 6;
    Check(wizard.LanguageIndex == 0, "ParakeetRequiresAutomatic");
    wizard.LanguageIndex = 1;
    wizard.SpeechIndex = SpeechModelCatalog.IndexOf(SpeechModelCatalog.ParakeetUltra);
    Check(wizard.LanguageIndex == 0 && wizard.UsingAdvice, "UltraRequiresAutomatic");
    wizard.LanguageIndex = 2;
    wizard.SpeechIndex = SpeechModelCatalog.IndexOf(SpeechModelCatalog.Voxtral);
    Check(wizard.LanguageIndex == 0 && !wizard.UsingAdvice, "VoxtralRequiresAutomatic");
    wizard.LanguageIndex = 1;
    Check(wizard.SpeechIndex == 5, "FixedLanguageRestoresWhisper");
    wizard.SpeechIndex = 0;
    await wizard.NextCommand.ExecuteAsync(null);
    wizard.Grammar = wizard.Chat = wizard.Teams = true;
    wizard.AssistantIndex = 0;
    await wizard.NextCommand.ExecuteAsync(null);
    Check(wizard.ShowsAudio && draft.Microphone?.Id == "mic" && draft.Output?.Id == "out" &&
        draft.UseMicrophone && !draft.UseSystemAudio, "DefaultAudioSources");
    draft.UseMicrophone = false;
    Check(!wizard.CanContinue && !draft.ToggleTestCommand.CanExecute(null), "RejectNoSources");
    draft.UseSystemAudio = true;
    var measuring = draft.ToggleTestCommand.ExecuteAsync(null);
    Check(audio.Interval is { Disposed: false } && audio.Folder is null &&
        audio.Sources is [{ IsSystemAudio: true, Device.Id: "out" }] &&
        draft.Levels.IsTesting && !draft.CanChooseDevices && draft.Levels.Output == 0.6 &&
        draft.Levels.Microphone == 0, "TestLevelsWithoutFiles");
    await wizard.BackCommand.ExecuteAsync(null);
    await measuring;
    Check(wizard.ShowsExtras && !draft.Levels.IsTesting && draft.CanChooseDevices && draft.Levels.Output == 0 &&
        audio.Interval is { Disposed: true, Stopped: true }, "ReleaseInputsWhenGoingBack");
    await wizard.NextCommand.ExecuteAsync(null);
    await wizard.NextCommand.ExecuteAsync(null);
    Check(wizard.ShowsSummary && wizard.Total == "612 MB" && wizard.Summary.Count(row => row.Value == "Qwen 3.5 0.8B") == 1 &&
        wizard.Summary.Any(row => row.Label == "Chat en grammatica") && !teams.Enabled &&
        !models.GrammarEnabled && current.UseMicrophone, "OneDownloadForChatAndGrammar");
    handler.Hold = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var installing = wizard.NextCommand.ExecuteAsync(null);
    await handler.Hold.Task.WaitAsync(TimeSpan.FromSeconds(5));
    try
    {
        files.Remove([speech]);
        throw new Exception("Removed while installing");
    }
    catch (IOException) { Check(files.InstalledBytes([speech]) == 3, "RejectRemovalDuringDownload"); }
    await wizard.ExitCommand.ExecuteAsync(null);
    await installing;
    Check(!wizard.Busy && !wizard.Downloading && wizard.Status?.StartsWith("Geannuleerd") == true &&
        !teams.Enabled && !models.GrammarEnabled && applied is null &&
        !Directory.EnumerateDirectories(files.Folder, "*.download").Any(), "CancelInstallLeavesSettingsUnchanged");
    handler.Hold = null;
    await wizard.BackCommand.ExecuteAsync(null);
    await wizard.BackCommand.ExecuteAsync(null);
    wizard.Chat = false;
    await wizard.NextCommand.ExecuteAsync(null);
    await wizard.NextCommand.ExecuteAsync(null);
    Check(wizard.Total == "612 MB" && wizard.Summary.Any(row => row.Label == "Grammatica"), "GrammarWithoutChat");
    await wizard.ExitCommand.ExecuteAsync(null);
    Check(applied == false && !teams.Enabled && current.UseMicrophone && !current.UseSystemAudio &&
        models.Speech.SelectedModel == SpeechModelCatalog.Small, "SkipDiscardsWizardDraft");
    wizard.Open(firstRun: false);
    Check(wizard.SpeechIndex == 2 && wizard.LanguageIndex == 1 && !wizard.Grammar && !wizard.Teams &&
        wizard.Devices.UseMicrophone && !wizard.Devices.UseSystemAudio, "ReopenUsesCurrentChoices");
    var forwardEnabled = false;
    wizard.PropertyChanged += (_, e) =>
    {
        if (e.PropertyName == nameof(wizard.CanContinue))
            forwardEnabled = wizard.CanContinue;
    };
    wizard.Open(firstRun: false);
    Check(forwardEnabled, "RefreshNextButtonOnFirstSettingsVisit");
    await wizard.NextCommand.ExecuteAsync(null);
    await wizard.NextCommand.ExecuteAsync(null);
    draft.UseSystemAudio = true;
    draft.Microphone = draft.Microphones[1];
    current.ApplyDevices(draft);
    var restored = new RecordingSetupViewModel(audio, audio, preferences);
    await restored.RefreshDevicesCommand.ExecuteAsync(null);
    Check(restored.Sources() is [{ Device.Id: "usb" }, { Device.Id: "out", IsSystemAudio: true }], "RestoreSelectedAudioDevices");
    var call = new RecordingSetupViewModel(audio, audio, preferences);
    call.SetCallSources([new(new("mic", "Gespreksmicrofoon"), false), new(new("call", "Oortjes"), true)]);
    await call.RefreshDevicesCommand.ExecuteAsync(null);
    Check(call.Sources() is [{ Device: { Id: "mic", Name: "Microfoon" } }, { Device.Id: "call", IsSystemAudio: true }] &&
        call.ToggleTestCommand.CanExecute(null), "ResumeWithCallDevicesInsteadOfManualDefaults");
    call.UseSystemAudio = false;
    call.Microphone = call.Microphones[1];
    await call.RefreshDevicesCommand.ExecuteAsync(null);
    Check(call.Sources() is [{ Device.Id: "usb", IsSystemAudio: false }] &&
        restored.Sources() is [{ Device.Id: "usb" }, { Device.Id: "out" }] &&
        preferences.Get("audio.useSystemAudio", false) && preferences.Get("audio.output", "") == "out" &&
        preferences.Get("audio.microphone", "") == "usb", "KeepCallChangesSeparateFromManualSetup");
    call.SetCallSources([new(new("missing", "Losgekoppeld"), false), new(new("out", "Oortjes"), true)]);
    await call.RefreshDevicesCommand.ExecuteAsync(null);
    Check(call.Microphone is null && call.UseMicrophone && call.UseSystemAudio && call.Output?.Id == "out" &&
        call.HasDeviceStatus && !call.ToggleTestCommand.CanExecute(null), "MissingCallMicrophoneRequiresExplicitSelection");
    call.SetCallSources([new(new("usb", "USB"), false), new(new("missing", "Losgekoppeld"), true)]);
    await call.RefreshDevicesCommand.ExecuteAsync(null);
    Check(call.Output is null && call.Microphone?.Id == "usb" && call.UseSystemAudio &&
        !call.ToggleTestCommand.CanExecute(null), "NoFallbackToUnrelatedSystemOutput");
    await call.UseCallDevicesCommand.ExecuteAsync(null);
    Check(call.DeviceStatus?.Contains("handmatig") == true && call.Microphone?.Id == "usb" &&
        call.Output is null, "CommunicationLookupFailurePreservesSelection");
    call.Output = call.Outputs[0];
    Check(!call.HasDeviceStatus && call.ToggleTestCommand.CanExecute(null), "ManualSelectionClearsDeviceFailure");
    WindowsAudioDevices.Pair = [new(new("mic", "Microfoon"), false), new(new("missing", "Losgekoppeld"), true)];
    await call.UseCallDevicesCommand.ExecuteAsync(null);
    Check(call.DeviceStatus?.Contains("Vernieuw") == true && call.Sources() is [{ Device.Id: "usb" }, { Device.Id: "out" }],
        "RejectIncompleteCommunicationPair");
    await call.RefreshDevicesCommand.ExecuteAsync(null);
    Check(!call.HasDeviceStatus && call.Sources() is [{ Device.Id: "usb" }, { Device.Id: "out" }],
        "RefreshClearsDeviceFailureAndPreservesChoices");
    WindowsAudioDevices.Pair = [new(new("mic", "Microfoon"), false), new(new("call", "Oortjes"), true)];
    call.UseSystemAudio = false;
    await call.UseCallDevicesCommand.ExecuteAsync(null);
    Check(call.Sources() is [{ Device.Id: "mic", IsSystemAudio: false }, { Device.Id: "call", IsSystemAudio: true }] &&
        !call.HasDeviceStatus, "OnlineCallActivatesBothCommunicationEndpoints");
    var both = call.ToggleTestCommand.ExecuteAsync(null);
    await call.Levels.StopAsync();
    await both;
    Check(call.Levels.Status?.StartsWith("Geen signaal: systeemgeluid.") == true && audio.Interval.Disposed,
        "IdentifyOnlySilentSource");
    WindowsAudioDevices.Pair = null;
    await call.UseCallDevicesCommand.ExecuteAsync(null);
    Check(call.DeviceStatus?.Contains("handmatig") == true && !call.Levels.HasStatus &&
        call.Sources() is [{ Device.Id: "mic" }, { Device.Id: "call" }], "DeviceLookupReplacesStaleLevelResult");
    var retest = call.ToggleTestCommand.ExecuteAsync(null);
    Check(!call.HasDeviceStatus && call.Levels.IsTesting && !call.CanChooseDevices &&
        audio.Sources is [{ Device.Id: "mic" }, { Device.Id: "call" }], "RetestClearsDeviceErrorWithoutSwitchingSources");
    await call.StopDeviceWorkAsync();
    await retest;
    Check(audio.Interval is { Stopped: true, Disposed: true } && !call.Levels.IsTesting && call.CanChooseDevices,
        "StopTestBeforeLeavingCallSetup");
    audio.RemoveUsb = true;
    await restored.RefreshDevicesCommand.ExecuteAsync(null);
    Check(restored.Microphone is null && restored.HasDeviceStatus &&
        !restored.ToggleTestCommand.CanExecute(null), "NoSilentMicrophoneSwitch");
    audio.Fail = true;
    await draft.ToggleTestCommand.ExecuteAsync(null);
    Check(draft.Levels.Status?.Contains("Apparaat ontbreekt") == true && !draft.Levels.IsTesting &&
        audio.Interval.Disposed, "DeviceFailureIsRecoverable");
    audio.Lookup = new(TaskCreationOptions.RunContinuationsAsynchronously);
    var pending = draft.RefreshDevicesCommand.ExecuteAsync(null);
    var leaving = wizard.BackCommand.ExecuteAsync(null);
    Check(!leaving.IsCompleted && wizard.Busy && !wizard.CanEdit && !wizard.CanContinue &&
        !draft.CanChooseDevices && !draft.ToggleTestCommand.CanExecute(null), "WaitForDiscoveryBeforeNavigating");
    audio.Lookup.SetResult(new(new([], null), new([], null)));
    await Task.WhenAll(pending, leaving);
    Check(wizard.ShowsExtras && wizard.CanEdit && draft.CanChooseDevices && draft.Sources().Length == 0 &&
        draft.DeviceStatus?.Contains("Sluit een apparaat aan") == true, "NoConnectedAudioDevices");

    var selected = models.Speech.SelectedModel;
    models.Speech.SelectForLanguage(selected, 0, prepared: true);
    await File.WriteAllBytesAsync(Path.Combine(files.Folder, selected.Files[0].Name), [1]);
    await models.Speech.RemoveAsync(speech);
    Check(models.Speech.SelectedModel == selected && models.Speech.IsReady && !models.Speech.NeedsDownload &&
        files.InstalledBytes([selected]) == 1, "RemovingOtherModelKeepsSelectionReady");
    await models.Speech.RemoveAsync(selected);
    Check(!models.Speech.IsReady && models.Speech.DownloadCommand.CanExecute(null) &&
        files.InstalledBytes([selected]) is null, "RemovingActiveModelAllowsNewDownload");
    models.Speech.SelectForLanguage(SpeechModelCatalog.Medium, 1, prepared: true);
    models.Speech.SelectForLanguage(SpeechModelCatalog.Voxtral, 0, prepared: true);
    var reopened = new SpeechModelViewModel(files, new LocalTranscription(files), preferences);
    Check(reopened.SelectedModel == SpeechModelCatalog.Voxtral && reopened.Language == "auto", "RememberVoxtralSelection");
    reopened.LanguageIndex = 0;
    Check(reopened.SelectedModel == SpeechModelCatalog.Medium && reopened.Language == "nl", "VoxtralKeepsPreviousWhisper");
    models.Speech.SelectForLanguage(SpeechModelCatalog.ParakeetUltra, 2, prepared: true);
    reopened = new SpeechModelViewModel(files, new LocalTranscription(files), preferences);
    Check(reopened.SelectedModel == SpeechModelCatalog.ParakeetUltra && reopened.Language == "auto", "RememberUltraSelection");
    reopened.LanguageIndex = 1;
    Check(reopened.SelectedModel == SpeechModelCatalog.Medium && reopened.Language == "en", "UltraKeepsPreviousWhisper");

    // Exercise the shared recording picker directly, outside the Windows wizard.
    var pickerSettings = new IPreferences();
    SpeechModelViewModel OpenPicker() => new(files, new LocalTranscription(files), pickerSettings);
    var picker = OpenPicker();
    Check(picker.SelectedModel == SpeechModelCatalog.Small && picker.Language == "nl", "DefaultRecordingModel");
    foreach (var option in SpeechModelCatalog.Options)
    {
        picker.SelectedIndex = SpeechModelCatalog.IndexOf(option);
        Check(picker.SelectedModel == option && picker.NeedsDownload && picker.DownloadCommand.CanExecute(null),
            $"DownloadSelectedModel-{option.Id}");
        picker.LanguageIndex = 2;
        picker = OpenPicker();
        Check(picker.SelectedModel == option && picker.Language == "auto", $"KeepAutomaticModel-{option.Id}");
    }
    picker.LanguageIndex = 1;
    Check(picker.SelectedModel == SpeechModelCatalog.Large && picker.Language == "en", "RestoreLastWhisper");
    picker.SelectionLocked = true;
    picker.LanguageIndex = 2;
    picker.SelectedIndex = SpeechModelCatalog.IndexOf(SpeechModelCatalog.ParakeetUltra);
    Check(picker.SelectedModel == SpeechModelCatalog.Large && picker.Language == "en", "LockRecordingModel");
}
finally { Directory.Delete(root, recursive: true); }

internal static class FileSystem
{
    public static string AppDataDirectory { get; } = Directory.CreateTempSubdirectory("transcrai-setup-").FullName;
}

internal sealed class TestDownloads : HttpMessageHandler
{
    public Dictionary<string, byte[]> Files { get; } = [];
    public List<string> Requests { get; } = [];
    public TaskCompletionSource? Hold { get; set; }
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
    {
        var name = request.RequestUri!.Segments[^1];
        Requests.Add(name);
        if (Hold is not null)
        {
            Hold.SetResult();
            await Task.Delay(Timeout.Infinite, token);
        }
        return new HttpResponseMessage { Content = new ByteArrayContent(Files[name]) };
    }
}

internal sealed class TestAudio : IAudioDevices, IAudioCapture
{
    public bool RemoveUsb, Fail;
    public TaskCompletionSource<RecordingDevices>? Lookup;
    public string? Folder;
    public RecordingSource[] Sources = [];
    public TestInterval Interval = null!;
    public Task<RecordingDevices> ListAsync() => Lookup?.Task ?? Task.FromResult(new RecordingDevices(
        new AudioDeviceList(RemoveUsb ? [new("mic", "Microfoon")] : [new("mic", "Microfoon"), new("usb", "USB")], "mic"),
        new AudioDeviceList([new("out", "Headset"), new("call", "Oortjes")], "out")));
    public Task<ICaptureInterval> StartAsync(RecordingSource[] sources, string? folder, int number, long sessionStart)
    {
        Sources = sources;
        Folder = folder;
        return Task.FromResult<ICaptureInterval>(Interval = new(Fail));
    }
    public void EndSession() { }
}

internal sealed class TestInterval(bool fail) : ICaptureInterval
{
    private readonly TaskCompletionSource<CaptureResult> _completion = new();
    public bool Stopped, Disposed;
    public Task<bool> Started => Task.FromResult(!fail);
    public Task<CaptureResult> Completion => _completion.Task;
    public TimeSpan Offset => TimeSpan.Zero;
    public TimeSpan Elapsed => TimeSpan.FromSeconds(1);
    public double GetLevel(int index) => index == 0 ? 0.6 : 0;
    public Task<CaptureResult> StopAsync()
    {
        Stopped = true;
        _completion.SetResult(new(Offset, Elapsed, [], fail ? "Apparaat ontbreekt." : null));
        return Completion;
    }
    public void Dispose()
    {
        if (!Completion.IsCompleted)
            throw new Exception("Disposed before both clients closed");
        Disposed = true;
    }
}

public sealed class IPreferences
{
    private readonly Dictionary<string, object?> _values = [];
    public T Get<T>(string key, T fallback) => _values.TryGetValue(key, out var item) ? (T)item! : fallback;
    public void Set<T>(string key, T value) => _values[key] = value;
}

public static class WindowsAudioDevices
{
    public static RecordingSource[]? Pair;
    public static Task<RecordingSource[]> CallSourcesAsync() =>
        Pair is null ? throw new InvalidOperationException() : Task.FromResult(Pair);
}

internal static class SpeakerDiarization
{
    public static IReadOnlyList<SpeechModelOption> Models => [];
}

public sealed class LocalTranscription(LocalSpeechModel files)
{
    public Task RemoveAsync(SpeechModelOption model)
    {
        files.Remove([model]);
        return Task.CompletedTask;
    }

    public Task<bool> PrepareAsync(SpeechModelOption model, IProgress<string>? progress = null,
        CancellationToken cancellationToken = default) => files.CheckAsync(model, cancellationToken);
}

public sealed class TeamsRecordingViewModel
{
    public bool Enabled { get; set; }
}

public sealed class ModelsViewModel(SpeechModelViewModel speech)
{
    public SpeechModelViewModel Speech { get; } = speech;
    public bool ChatEnabled { get; set; } = true;
    public bool GrammarEnabled { get; set; }
    public bool HasProfile => true;
    public (int MemoryGb, int Threads)? Profile => (16, 8);
    public int LanguageChoice { get; set; }
    public string[] LanguageChoices => ["Automatisch", "Nederlands", "Engels"];
    public int AssistantIndex => 2;
    public string? ExternalPath(SpeechModelOption assistant) => null;
    public void SelectAssistant(int index, bool useExternalFile) => throw new NotSupportedException();
}
