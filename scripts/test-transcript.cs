#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/TranscriptSpeakers.cs
#:include ../src/TranscrAI/Services/TranscriptSegment.cs
#:include ../src/TranscrAI/Services/DutchTranscript.cs

using System.Text.Json;
using TranscrAI.Services;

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
Check(mixed[1].Speaker is null, "Insufficient evidence");
Check(mixed[2] is { MultipleSpeakers: true, Overlap: false, Speaker: null }, "Change of speaker");
var legacy = JsonSerializer.Deserialize<TranscriptSegment>("""{"Offset":"00:00:01","Source":"Mic","Text":"Hoi"}""");
Check(legacy is { Speaker: null, End: null, DisplaySource: "Mic" }, "Existing recordings");
Check(JsonSerializer.Deserialize<TranscriptSegment>(JsonSerializer.Serialize(mixed[0])) == mixed[0], "Round trip");
Console.WriteLine("Taalcontrole, sprekerlabels en overlap geslaagd.");
