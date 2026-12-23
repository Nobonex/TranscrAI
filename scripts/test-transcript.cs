#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/TranscriptSpeakers.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/DutchTranscript.cs
#:include ../src/TranscrAI/Services/ParakeetPassages.cs
#:include ../src/TranscrAI/ViewModels/LiveTranscript.cs

using System.Collections.Specialized;
using System.Text.Json;
using TranscrAI.Services;
using TranscrAI.ViewModels;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

const string english = "I think we should talk about the next release.";
Check(DutchTranscript.LooksEnglish(english), "English sentence");
Check(!DutchTranscript.LooksEnglish("De meeting met de klant is op dinsdag, dat is de deadline."), "Loanwords");
Check(!DutchTranscript.LooksEnglish("The Last of Us"), "Short name");
Check(DutchTranscript.PreferRetry(english, "Ik denk dat we de volgende versie moeten bespreken."), "Dutch retry");
Check(!DutchTranscript.PreferRetry(english, "Ik denk het."), "Truncated retry");
Check(!DutchTranscript.PreferRetry(english, english), "Still English");

static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);
var parts = new List<(TimeSpan Start, TimeSpan End, string Text)>();
void Publish(TimeSpan start, TimeSpan end, string text) => parts.Add((start, end, text));
const string response = "Hoe laat? Om 10.30 uur.";
string[] tokens = [" Hoe", " laat", "?", " Om", " 10", ".", "30", " uur", "."];
float[] times = [.25f, 1, 2, 4, 5, 6, 7, 8, 9];
ParakeetPassages.Publish(response, tokens, times, At(10), Publish);
Check(parts.SequenceEqual([(At(.25), At(4), "Hoe laat?"), (At(4), At(10), "Om 10.30 uur.")]),
    "Keep Parakeet sentence timestamps and decimal points after one decode");
var dialogue = parts.Select(p => new TranscriptSegment(p.Start, "Mic", p.Text) { End = p.End }).ToArray();
TranscriptSpeakers.Annotate(dialogue, "Mic", [new(At(.25), At(4), 1), new(At(4), At(10), 2)]);
Check(dialogue is [{ Speaker: 1, MultipleSpeakers: false }, { Speaker: 2, MultipleSpeakers: false }],
    "Assign separate speakers after a timed Parakeet sentence break");
parts.Clear();
ParakeetPassages.Publish("Wie? Wij.", [" Wie", "?", " Wij", "."], [.25f, 1, 4, 5], At(7), Publish);
Check(parts.SequenceEqual([(At(.25), At(7), "Wie? Wij.")]), "Keep a short Parakeet passage intact");
parts.Clear();
ParakeetPassages.Publish("Wie? Wij.", [" Wie", "?", " Wij", "."], [.25f, 1, 4, 5], At(7), Publish, conversation: true);
Check(parts.SequenceEqual([(At(.25), At(4), "Wie?"), (At(4), At(7), "Wij.")]), "TimedShortMeetingReply");
parts.Clear();
ParakeetPassages.Publish(response, [" Other", ".", " text"], [1, 3, 5], At(10), Publish);
ParakeetPassages.Publish(response, tokens, null, At(10), Publish);
times[3] = float.NaN;
ParakeetPassages.Publish(response, tokens, times, At(10), Publish);
Check(parts.SequenceEqual([(At(1), At(10), response), (At(0), At(10), response), (At(.25), At(10), response)]),
    "Keep the original transcript when token alignment or timing is unavailable");

static TranscriptSegment Segment(double begin, double end, string source) =>
    new(At(begin), source, "Ja") { End = At(end) };
var sorted = TranscriptSpeakers.Order([Segment(2, 4, "System"), Segment(0, 3, "Mic"), Segment(3.9, 6, "Mic")]);
Check(sorted.Length == 3 && sorted[0].Source == "Mic" && sorted[0].Overlap && sorted[1].Overlap &&
    !sorted[2].Overlap, "Both tracks preserved and timing jitter ignored");
TranscriptSpeakers.Annotate(sorted, "Mic", [new(At(0), At(3), 1), new(At(4), At(6), 2)]);
Check(sorted[0] is { Speaker: 1, Overlap: true } && sorted[1].Speaker is null && sorted[2].Speaker == 2,
    "Local speaker IDs and track isolation");
var mixed = new[] { Segment(1, 6, "Mic"), Segment(7, 9, "Mic"), Segment(10, 14, "Mic") };
var starts = TranscriptSpeakers.Annotate(mixed, "Mic",
    [new(At(1), At(4), 1), new(At(3), At(5), 2), new(At(7), At(7.4), 1), new(At(10), At(12), 1), new(At(12), At(14), 2)]);
Check(mixed[0] is { MultipleSpeakers: true, Overlap: true, Speaker: null }, "Simultaneous speakers");
Check(starts.Count == 1 && starts[0] == At(3), "Only retry at the distinct second onset");
Check(TranscriptSpeakers.AddsWords("Meeting met de klant", "Zullen we om twee uur afspreken?"), "New question");
Check(!TranscriptSpeakers.AddsWords("Meeting met de klant", "Meeting met de klant."), "Ignore duplicate");
Check(TranscriptSpeakers.AddsWords("We gaan morgen live.", "Not yet.", shortReply: true) &&
    TranscriptSpeakers.AddsWords("We gaan morgen live.", "Nee!", shortReply: true) &&
    !TranscriptSpeakers.AddsWords("We gaan morgen live.", "Morgen live", shortReply: true) &&
    !TranscriptSpeakers.AddsWords("We gaan morgen live.", "…", shortReply: true) &&
    !TranscriptSpeakers.AddsWords("We gaan morgen live.", "Nee!"), "ShortBilingualInterruption");
Check(mixed[1].Speaker is null, "Insufficient evidence");
Check(mixed[2] is { MultipleSpeakers: true, Overlap: false, Speaker: null }, "Change of speaker");
var legacy = JsonSerializer.Deserialize<TranscriptSegment>("""{"Offset":"00:00:01","Source":"Mic","Text":"Hoi"}""");
Check(legacy is { Speaker: null, End: null, DisplaySource: "Mic" }, "Existing recordings");
Check(JsonSerializer.Deserialize<TranscriptSegment>(JsonSerializer.Serialize(mixed[0])) == mixed[0], "Round trip");

var live = new LiveTranscript();
var changes = new List<(NotifyCollectionChangedAction Action, int Index)>();
live.CollectionChanged += (_, e) => changes.Add((e.Action, e.NewStartingIndex));
live.AddRange([]);
live.ApplyFinal([]);
Check(changes.Count == 0 && live.Count == 0, "EmptyLiveTranscript");
var microphone = Segment(10, 12, "Microfoon");
var later = Segment(15, 17, "Microfoon") with { Text = "Tot morgen." };
var earlier = Segment(1, 3, "Systeemgeluid");
var simultaneous = Segment(10, 11, "Systeemgeluid") with { Text = "Goed." };
live.AddRange([microphone, later]);
live.AddRange([earlier, simultaneous]);
Check(live.SequenceEqual([earlier, microphone, simultaneous, later]) &&
    changes.SequenceEqual([(NotifyCollectionChangedAction.Add, 0), (NotifyCollectionChangedAction.Add, 1),
        (NotifyCollectionChangedAction.Add, 0), (NotifyCollectionChangedAction.Add, 2)]), "StableLiveTrackOrder");
changes.Clear();
var final = TranscriptSpeakers.Order(live);
final[1] = final[1].Correct("Ja.") with { Speaker = 2 };
live.ApplyFinal(final);
Check(changes.SequenceEqual([(NotifyCollectionChangedAction.Replace, 1), (NotifyCollectionChangedAction.Replace, 2)]) &&
    live[1] is { Label: "00:00:10 / Microfoon · Spreker 2 · overlap", Text: "Ja.", OriginalText: "Ja" } &&
    live[2].Label == "00:00:10 / Systeemgeluid · overlap" && ReferenceEquals(live[3], later), "UpdateOnlyChangedPassages");
Check(!JsonSerializer.Serialize(live[1]).Contains("\"Label\""), "LiveLabelIsPresentationOnly");
changes.Clear();
live.ApplyFinal(final.Select(segment => segment with { }).ToArray());
Check(changes.Count == 0 && ReferenceEquals(live[1], final[1]) && ReferenceEquals(live[3], later),
    "KeepEqualPassagesInPlace");
var reply = new TranscriptSegment(At(11), "Microfoon", "Not yet.") { End = At(11.5), Recovered = true };
live.ApplyFinal([earlier, final[1], final[2], reply, later]);
Check(live.Count == 5 && live[3] == reply && ReferenceEquals(live[4], later), "InsertRecoveredReply");
live.ApplyFinal([earlier, final[2], reply]);
Check(live.SequenceEqual([earlier, final[2], reply]), "RemoveEchoAndTrailingSegment");
var alternative = earlier with { ReplacementSuggestion = "Are you ready?" };
Check(JsonSerializer.Deserialize<TranscriptSegment>(JsonSerializer.Serialize(alternative)) == alternative &&
    alternative.Text == earlier.Text && alternative.Label.Contains("alternatief"), "PreserveUnconfirmedAlternative");
live.Clear();
live.AddRange([earlier]);
Check(live is [{ Label: "00:00:01 / Systeemgeluid", Overlap: false }], "NewRecordingClearsLiveText");
Console.WriteLine("Taalcontrole, live transcript, sprekerlabels en overlap geslaagd.");
