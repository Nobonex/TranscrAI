#!/usr/bin/env dotnet
#:property PublishAot=false
#:property AllowUnsafeBlocks=true
#:property DefineConstants=WINDOWS
#:package NAudio.Core@2.4.0
#:package org.k2fsa.sherpa.onnx@2.0.4
#:package Microsoft.ML.OnnxRuntime.Managed@1.24.4
#:package Whisper.net@1.9.1
#:package Whisper.net.Runtime@1.9.1
#:include ../src/TranscrAI/Services/SpeechModelCatalog.cs
#:include ../src/TranscrAI/Services/LocalSpeechModel.cs
#:include ../src/TranscrAI/Services/LocalSpeechEngine.cs
#:include ../src/TranscrAI/Services/LocalTranscription.cs
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs
#:include ../src/TranscrAI/Services/SpeechDetector.cs
#:include ../src/TranscrAI/Services/SpeechCursor.cs
#:include ../src/TranscrAI/Services/ParakeetPassages.cs
#:include ../src/TranscrAI/Services/ParakeetRecognizer.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/PersonalDictionary.cs
#:include ../src/TranscrAI/Services/LocalJson.cs
#:include ../src/TranscrAI/Services/DutchTranscript.cs
#:include ../src/TranscrAI/Services/ConversationReview.cs
#:include ../src/TranscrAI/Services/RecordingEcho.cs
#:include ../src/TranscrAI/Services/AudioCapture.cs
#:include ../src/TranscrAI/Services/TranscriptAnalysis.cs
#:include ../src/TranscrAI/Services/TranscriptSpeakers.cs
#:include ../src/TranscrAI/Services/SpeakerDiarizer.cs
#:include ../src/TranscrAI/Services/SpeakerDiarization.cs
#:include ../src/TranscrAI/Services/SpeakerEmbedding.cs
#:include ../src/TranscrAI/Services/SpeakerContinuity.cs
#:include ../src/TranscrAI/Platforms/Windows/VoxtralEngine.cs

using System.Diagnostics;
using NAudio.Wave;
using TranscrAI.Services;

var passed = 0;
void Check(bool ok, string id)
{
    if (!ok)
        throw new Exception(id);
    Console.WriteLine($"OK: {id}");
    passed++;
}
static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
static TranscriptSegment Segment(double begin, double end, string text) =>
    new(At(begin), "Microfoon", text) { End = At(end) };
static SpeakerTurn Turn(double begin, double end, int speaker) => new(At(begin), At(end), speaker);
static float[] Reply(string folder, string line)
{
    if (!OperatingSystem.IsWindows())
        throw new PlatformNotSupportedException("The optional reply samples use the English Windows SAPI voice Zira.");
    var file = Path.Combine(folder, "reply.wav");
    dynamic voice = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpVoice", true)!)!;
    dynamic output = Activator.CreateInstance(Type.GetTypeFromProgID("SAPI.SpFileStream", true)!)!;
    var voices = voice.GetVoices("Name=Microsoft Zira Desktop");
    if (voices.Count == 0)
        throw new InvalidOperationException("Install the English Windows SAPI voice Zira for --replies.");
    voice.Voice = voices.Item(0);
    output.Open(file, 3, false);
    try
    {
        voice.AudioOutputStream = output;
        voice.Speak(line);
    }
    finally { output.Close(); }
    return SpeechAudio.ReadClip(file, At(0), At(6));
}
static int Errors(string reference, string transcript)
{
    static string[] Words(string value) => System.Text.RegularExpressions.Regex.Matches(
        value.ToLowerInvariant(), @"[\p{L}\p{M}\p{N}]+").Select(m => m.Value).ToArray();
    var actual = Words(transcript);
    var row = Enumerable.Range(0, actual.Length + 1).ToArray();
    foreach (var word in Words(reference))
    {
        var diagonal = row[0]++;
        for (var j = 1; j < row.Length; j++)
        {
            var old = row[j];
            row[j] = Math.Min(diagonal + (word == actual[j - 1] ? 0 : 1), 1 + Math.Min(old, row[j - 1]));
            diagonal = old;
        }
    }
    return row[^1];
}
var terms = new Vocabulary([new("pull request", "poel request")]);
var conversation = new ConversationReview(terms, (start, end) => Task.FromResult(
    (start + end) / 2 < At(2) ? "Kun je de poel request mergen?" :
    (start + end) / 2 < At(3) ? "Not yet." : "We wachten."));
var turns = new[] { Turn(0, 2, 1), Turn(2.1, 2.9, 2), Turn(3.2, 4.5, 1) };
var original = Segment(0, 4.6, "Kun je de poel request mergen? Not yet. We wachten.");
var corrected = original.Correct(terms.Apply(original.Text));
var split = await conversation.ReviewAsync("Microfoon", [corrected], turns, default);
Check(split is [{ Text: "Kun je de pull request mergen?", Speaker: 1, OriginalText: "Kun je de poel request mergen?" },
    { Text: "Not yet.", Speaker: 2, Recovered: false }, { Text: "We wachten.", Speaker: 1 }] &&
    split[1].Offset == At(2.1) && split[1].End == At(2.9), "SeparateBilingualTurns");
var omitted = Segment(0, 4.6, "Kun je de poel request mergen? We wachten.");
split = await conversation.ReviewAsync("Microfoon", [omitted.Correct(terms.Apply(omitted.Text))], turns, default);
Check(split is [{ Speaker: 1 }, { Speaker: 2, Recovered: true, Text: "Not yet." }, { Speaker: 1 }],
    "RecoverSwallowedReply");
var gap = await conversation.ReviewAsync("Microfoon", [split[0], split[2]], turns, default);
Check(gap.SequenceEqual(split), "RecoverVadGap");
var disagreement = new ConversationReview(Vocabulary.Empty, (start, end) => Task.FromResult(start < At(2) ? "Nee" : "Ja"));
Check((await disagreement.ReviewAsync("Microfoon", [], [turns[1]], default)).Length == 0, "RejectDisputedReply");
Check(!ConversationReview.Same("C++", "C#") && !ConversationReview.Same("€ 3,50", "€ 3.50") &&
    ConversationReview.Same("Not yet.", "NOT YET!"), "PreserveTechnicalSymbolsAndAmounts");
var overlap = new ConversationReview(terms, (_, _) => throw new Exception("Mixed audio entered the isolated reply pass."));
Check((await overlap.ReviewAsync("Mic", [], [Turn(0, 5, 1), Turn(1, 2, 2), Turn(3, 4, 3)], default)).Length == 0,
    "RejectNestedOverlaps");
var mixed = await conversation.ReviewAsync("Microfoon", [corrected], [Turn(0, 3, 1), Turn(2, 4, 2)], default);
Check(mixed.SequenceEqual([corrected]), "NoSplitThroughSimultaneousVoices");
var conflicting = Segment(0, 4.6, "De bestelling kost twintig euro.");
Check((await conversation.ReviewAsync("Microfoon", [conflicting], turns, default)).SequenceEqual([conflicting]),
    "NeverDropUnalignedWords");
var language = Segment(0, 2, "We will wait for you.") with { CheckLanguage = true };
var english = new ConversationReview(Vocabulary.Empty, (_, _) => Task.FromResult("We will wait for you!"));
Check((await english.ReviewAsync("Microfoon", [language], [turns[0]], default)) is
    [{ Text: "We will wait for you.", CheckLanguage: false }], "AcceptSpokenEnglish");
var switching = Segment(0, 2, "Ik denk, can you check?");
Check((await english.ReviewAsync("Microfoon", [switching], [turns[0]], default)) is
    [{ Text: "Ik denk, can you check?", ReplacementSuggestion: "We will wait for you!" }], "ReviewLanguageSwitch");
var immutable = new[] { corrected };
try
{
    await conversation.ReviewAsync("Microfoon", immutable, turns, new CancellationToken(true));
    throw new Exception("Ignored cancellation.");
}
catch (OperationCanceledException) { Check(immutable[0] == corrected, "CancelPreservesDraft"); }

var noise = new Random(20);
var pcm = Enumerable.Range(0, 32_000).Select(i => (float)(.02 * Math.Sin(.16 * i) * (1 + Math.Sin(i * .001)))).ToArray();
var other = Enumerable.Range(0, pcm.Length).Select(i => noise.NextSingle() - .5f).ToArray();
var echo = new float[pcm.Length];
for (var i = 1600; i < echo.Length; i++)
    echo[i] = pcm[i - 1600] * .18f;
Check(RecordingEcho.Matches(echo, pcm) && !RecordingEcho.Matches(other, pcm) &&
    !RecordingEcho.Matches(new float[32_000], new float[32_000]), "CheckAcousticEcho");
var filtered = pcm.ToArray();
SpeechAudio.PrepareReview(filtered);
Check(filtered.Max() > .2 && filtered.Max() <= .36 && filtered.All(float.IsFinite), "QuietReviewGain");
var low = Enumerable.Repeat(.2f, 1600).ToArray();
SpeechAudio.PrepareReview(low);
Check(Math.Abs(low[^1]) < .001, "RejectDcOffset");
var shift = new[] { Turn(0, 3, 1), Turn(3, 5, 2) };
var signal = Enumerable.Repeat(.2f, 80_000).ToArray();
signal.AsSpan(32_000, 6_400).Clear();
SpeakerDiarization.AlignChanges(shift, signal);
Check(shift[0].End == At(2.2) && shift[1].Start == At(2.2), "AlignLateSpeakerChangeAtPause");
signal.AsSpan(48_000, 6_400).Clear();
shift = [Turn(0, 3, 1), Turn(3, 5, 2)];
SpeakerDiarization.AlignChanges(shift, signal);
Check(shift[0].End == At(3) && shift[1].Start == At(3), "NoArbitraryChoiceBetweenPauses");
var temp = Directory.CreateTempSubdirectory("conversation-");
try
{
    TranscriptTrack Track(string name, float[] samples)
    {
        var path = Path.Combine(temp.FullName, name + ".wav");
        using var writer = new WaveFileWriter(path, WaveFormat.CreateIeeeFloatWaveFormat(16_000, 1));
        writer.WriteSamples(samples, 0, samples.Length);
        return new TranscriptTrack(path, name, TimeSpan.Zero, true);
    }
    var mic = Track("Microfoon", echo);
    var system = Track(RecordingSource.OutputLabel, pcm);
    var micText = Segment(.1, 2, "De release gaat door.");
    var remote = micText with { Source = system.Source, Offset = At(0) };
    Check(RecordingEcho.Remove([remote, micText], [mic, system], default).SequenceEqual([remote]) &&
        RecordingEcho.Remove([remote, micText with { Text = "De release gaat niet door." }], [mic, system], default).Length == 2,
        "KeepDistinctSimultaneousReplies");
    if (args.Length != 0)
    {
        if (args.Length < 3)
            throw new Exception("Expected data directory, FLEURS nl_nl dev, sherpa test_wavs, optional --install and --compare <Windows build>.");
        FileSystem.AppDataDirectory = Path.GetFullPath(args[0]);
        using var http = new HttpClient();
        var models = new LocalSpeechModel(http);
        if (args.Contains("--install"))
            foreach (var option in SpeakerDiarization.Models)
                await models.InstallAsync(option, new Progress<string>(), default);
        var options = new List<SpeechModelOption> { SpeechModelCatalog.ParakeetUltra };
        if (Array.IndexOf(args, "--compare") is >= 0 and var build)
        {
            AppContext.SetData("APP_CONTEXT_BASE_DIRECTORY", Path.GetFullPath(args[build + 1]) + Path.DirectorySeparatorChar);
            options.AddRange([SpeechModelCatalog.Parakeet, SpeechModelCatalog.Large, SpeechModelCatalog.Voxtral]);
        }
        var samples = new List<float>();
        foreach (var path in new[] { Path.Combine(args[1], "15285589950436800967.wav"),
            Path.Combine(args[2], "en.wav"), Path.Combine(args[2], "de.wav") })
        {
            samples.AddRange(SpeechAudio.ReadClip(path, TimeSpan.Zero, At(16)));
            samples.AddRange(new float[4800]);
        }
        var track = Track("Gesprek", samples.ToArray());
        if (args.Contains("--timings"))
        {
            foreach (var turn in SpeakerDiarization.AnalyzeTrack(track.File, models, default, new SpeakerContinuity()))
                Console.WriteLine($"Speaker {turn.Speaker}: {turn.Start.TotalSeconds:F2}-{turn.End.TotalSeconds:F2}");
            using var parakeet = ParakeetRecognizer.Load(models.ModelFolder(SpeechModelCatalog.ParakeetUltra), 4);
            using var stream = parakeet.CreateStream();
            stream.AcceptWaveform(16_000, samples.ToArray());
            parakeet.Decode(stream);
            var raw = stream.Result;
            Console.WriteLine(string.Join(" ", raw.Tokens.Zip(raw.Timestamps, (word, time) => $"{time:F2}:{word}")));
        }
        using var engine = new LocalTranscription(models);
        var analysis = new TranscriptAnalysis(models, engine);
        foreach (var option in options)
        {
            if (!await engine.PrepareAsync(option))
                throw new Exception($"Missing {option.Name}.");
            var before = new List<TranscriptSegment>();
            var watch = Stopwatch.StartNew();
            await engine.ReadAvailableAsync(option, "auto", [track], [], before.Add, conversation: true);
            var live = watch.Elapsed.TotalSeconds;
            watch.Restart();
            var after = await analysis.LabelAsync(before.ToArray(), [track], option, "auto", default);
            Console.WriteLine($"{option.Name} live {live:F2}s, review {watch.Elapsed.TotalSeconds:F2}s");
            foreach (var segment in before)
                Console.WriteLine($"  live {segment.Offset.TotalSeconds:F2}-{segment.End?.TotalSeconds:F2}: {segment.Text}");
            foreach (var segment in after)
                Console.WriteLine($"  {segment.Label}: {segment.Text} {segment.ReplacementSuggestion}");
            Check(after.Length > 0 && after.All(s => s.Source == track.Source && s.End > s.Offset) &&
                after.SequenceEqual(after.OrderBy(s => s.Offset)), "NativeTimeline" + option.Id);
            const string nl = "Wetenschappers zeggen dat door de botsing een enorme explosie is ontstaan.";
            const string en = "Ask not what your country can do for you. Ask what you can do for your country.";
            const string de = "Alles hat ein Ende, nur die Wurst hat zwei.";
            var reference = $"{nl} {en} {de}";
            static string Join(IEnumerable<TranscriptSegment> segments) => string.Join(" ", segments.Select(s => s.Text));
            var errors = Errors(reference, Join(after));
            var bySpeaker = new[] { nl, en, de }.Select((line, i) => Errors(line, Join(after.Where(s => s.Speaker == i + 1)))).Sum();
            Console.WriteLine($"Word edits ({reference.Split(' ').Length} words): {Errors(reference, Join(before))} live, {errors} final, {bySpeaker} by voice.");
            if (option == SpeechModelCatalog.ParakeetUltra)
            {
                Check(errors == 0 && bySpeaker == 0 && !after.Any(s => s.MultipleSpeakers || s.Overlap),
                    "NativeKeepLanguagesAndThreeSpeakers");
                var missed = await analysis.LabelAsync([], [track with { Offset = At(30) }], option, "auto", default);
                Check(missed.Length > 0 && missed.All(s => s.Recovered && s.Offset >= At(30)) &&
                    missed.Any(s => ConversationReview.Same(s.Text, nl)), "NativeRecoverMissingSpeechAfterPause");
                if (args.Contains("--replies"))
                {
                    var answer = Reply(temp.FullName, "Not yet.");
                    var meeting = new List<float>(samples.Take(76_800));
                    meeting.AddRange(answer.Select(v => .08f * v));
                    meeting.AddRange(Reply(temp.FullName, "Please check the pull request before merging."));
                    meeting.AddRange(samples.Skip(81_600).Take(61_520));
                    meeting.AddRange(Reply(temp.FullName, "No."));
                    var meetingTrack = Track("Korte reacties", meeting.ToArray());
                    const string expected = $"{nl} Not yet. Please check the pull request before merging. {en} No.";
                    foreach (var mode in new[] { false, true })
                    {
                        var draft = new List<TranscriptSegment>();
                        await engine.ReadAvailableAsync(option, "auto", [meetingTrack], [], draft.Add, conversation: mode);
                        var result = mode ? await analysis.LabelAsync(draft.ToArray(), [meetingTrack], option, "auto", default)
                            : draft.ToArray();
                        Console.WriteLine($"Meeting mode {mode}: {Errors(expected, Join(result))} word edits in {expected.Split(' ').Length} words.");
                        foreach (var line in result)
                            Console.WriteLine($"{line.Label}: {line.Text} {line.OverlapSuggestion} {line.ReplacementSuggestion}");
                        if (mode)
                            Check(result.Any(s => ConversationReview.Same(s.Text, "Not yet")) &&
                                result.Any(s => ConversationReview.Same(s.Text, "No")), "QuietAndShortAnswers");
                    }
                    var personal = new PersonalDictionary(Path.Combine(temp.FullName, "terms.json"));
                    var projectId = Guid.NewGuid();
                    await personal.ForProject(projectId).UpdateAsync(null, new("pull request", "poll request"));
                    var vocabulary = await personal.ForRecordingAsync(projectId);
                    var scoped = new List<TranscriptSegment>();
                    await engine.ReadAvailableAsync(option, "auto", [meetingTrack], [], scoped.Add,
                        conversation: true, words: vocabulary);
                    var correctedMeeting = await analysis.LabelAsync(scoped.ToArray(), [meetingTrack], option,
                        "auto", default, vocabulary);
                    Check(Errors(expected, Join(correctedMeeting)) == 0 &&
                        correctedMeeting.Any(s => s.Text.Contains("pull request") && s.OriginalText?.Contains("poll request") == true),
                        "ProjectTermAndQuietReplyPreserveOriginal");
                    var separate = Track("Microfoon", answer) with { Offset = At(1.5) };
                    var playing = track with { Source = RecordingSource.OutputLabel };
                    var channels = new List<TranscriptSegment>();
                    await engine.ReadAvailableAsync(option, "auto", [separate, playing], [], channels.Add, conversation: true);
                    var both = await analysis.LabelAsync(TranscriptSpeakers.Order(channels), [separate, playing], option, "auto", default);
                    Check(both.Any(s => s.Source == separate.Source && s.Overlap && ConversationReview.Same(s.Text, "Not yet")) &&
                        both.Any(s => s.Source == playing.Source && s.Overlap && ConversationReview.Same(s.Text, nl)),
                        "OverlappingMicrophoneAndSystem");
                    var mixedAudio = samples.ToArray();
                    for (var i = 0; i < answer.Length; i++)
                        mixedAudio[i + 24_000] = Math.Clamp(mixedAudio[i + 24_000] + answer[i], -1, 1);
                    var channel = Track("Gemengd", mixedAudio);
                    var simultaneous = new List<TranscriptSegment>();
                    await engine.ReadAvailableAsync(option, "auto", [channel], [], simultaneous.Add, conversation: true);
                    var one = await analysis.LabelAsync(simultaneous.ToArray(), [channel], option, "auto", default);
                    foreach (var line in one.Where(s => s.Offset < At(4)))
                        Console.WriteLine($"{line.Label}: {line.Text} | suggestion: {line.OverlapSuggestion}");
                    Check(one.Any(s => s is { MultipleSpeakers: true, Overlap: true, Speaker: null, OverlapSuggestion: { } suggestion } &&
                        ConversationReview.Same(suggestion, "Not yet") && !s.Text.Contains(suggestion, StringComparison.OrdinalIgnoreCase)),
                        "UnconfirmedMixedReplyStaysSeparate");
                }
            }
        }
    }
}
finally { temp.Delete(true); }
Console.WriteLine($"Passed: {passed}, Failed: 0, Skipped: 0");

internal static class FileSystem
{
    public static string AppDataDirectory { get; set; } = "";
    public static Task<Stream> OpenAppPackageFileAsync(string name) =>
        Task.FromResult<Stream>(File.OpenRead(Path.Combine("src/TranscrAI/Resources/Raw", name)));
}
