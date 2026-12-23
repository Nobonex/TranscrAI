#!/usr/bin/env dotnet
#:property PublishAot=false
#:package NAudio.Core@2.4.0
#:include ../src/TranscrAI/Services/SpeechWindow.cs
#:include ../src/TranscrAI/Services/SpeechCursor.cs
#:include ../src/TranscrAI/Services/SpeechAudio.cs

using NAudio.Wave;
using TranscrAI.Services;

const int frame = SpeechWindow.FrameSize;
const int rate = SpeechWindow.SampleRate;
static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
    Console.WriteLine($"OK: {scenario}");
}

var samples = new float[SpeechWindow.MaxSamples];
var scores = new float[samples.Length / frame];
SpeechWindow Select(int count, bool final = false) =>
    SpeechWindow.Select(samples.AsSpan(0, count * frame), scores.AsSpan(0, count), final);

var silence = Select(100);
Check(silence.End == 0 && silence.Consumed == 84 * frame, "Live silence keeps pre-roll");
scores[90] = .99f;
Check(Select(100, true) == new SpeechWindow(100 * frame, 0, 0), "Isolated click");
scores.AsSpan(10, 25).Fill(.65f);
Check(Select(100, true) == new SpeechWindow(47 * frame, 0, 0), "Skip uncertain sound without consuming the next onset");
Array.Clear(scores);
scores.AsSpan(20, 3).Fill(.97f);
Check(Select(100, true).End == 0 && SpeechWindow.Select(samples, scores, true, conversation: true).End == 35 * frame,
    "Keep a brief confident reply in a conversation");
scores[20] = scores[21] = .6f;
Check(SpeechWindow.Select(samples, scores, true, conversation: true).End == 0, "One confident frame alone is insufficient");
Array.Clear(scores);

// Soft speech bracketed by louder non-speech. A short confident onset can
// continue below the start threshold, including across a read boundary.
Array.Fill(samples, .05f);
samples.AsSpan(50 * frame, 25 * frame).Fill(.001f);
scores.AsSpan(50, 25).Fill(.4f);
scores.AsSpan(50, 4).Fill(.91f);
Check(Select(52).Consumed <= 38 * frame, "A new word remains buffered");
Check(Select(100) == new SpeechWindow(38 * frame, 0, 0), "Wait for the rest of the phrase");
Check(Select(100, true) == new SpeechWindow(100 * frame, 38 * frame, 87 * frame), "Soft phrase with padding");
Check(Select(150) == new SpeechWindow(87 * frame, 38 * frame, 87 * frame), "Finish after a sustained pause");

Array.Fill(scores, .9f);
scores.AsSpan(30, 34).Clear();
Check(Select(220) == default, "Hesitation of just over a second stays within one sentence");
Check(Select(380) == default, "Speech continues past the old seven-second limit");
scores.AsSpan(380, 24).Clear();
var split = Select(450);
Check(split == new SpeechWindow(388 * frame, 0, 388 * frame), "Finish a long sentence at a breath");
Check(Select(450, true) == split, "The same pause separates saved speech");

Array.Fill(samples, .001f);
Array.Fill(scores, .9f);
scores.AsSpan(150, 8).Clear();
Check(Select(240) == default, "Keep a short pause between equally soft phrases");
samples.AsSpan(158 * frame).Fill(.025f);
Check(Select(240) == new SpeechWindow(154 * frame, 0, 154 * frame), "Protect a soft phrase before a much louder reply");
Check(Select(180) == default, "Wait for evidence of a sustained level change");
samples.AsSpan(0, 150 * frame).Fill(.025f);
samples.AsSpan(150 * frame).Fill(.001f);
Check(Select(240) == default && SpeechWindow.Select(samples, scores, false, conversation: true) ==
    new SpeechWindow(154 * frame, 0, 154 * frame), "Separate a soft reply following a loud voice");

Array.Fill(scores, .9f);
Check(Select(240) == default, "Do not split on loudness alone");
Array.Fill(samples, .05f);
var quietFrame = scores.Length - 50;
samples.AsSpan(quietFrame * frame, 2 * frame).Clear();
Check(Select(scores.Length - 1) == default, "Keep context up to the limit");
var dip = Select(scores.Length);
var cut = (quietFrame + 1) * frame;
Check(dip == new SpeechWindow(cut, 0, cut), "Use a quiet dip in continuous speech");
scores.AsSpan(quietFrame - 35, 10).Clear();
Check(Select(scores.Length).End == (quietFrame - 30) * frame, "Prefer an actual pause to a quiet syllable");
var tail = samples.Length - rate - 1;
Check(SpeechWindow.Select(samples.AsSpan(0, tail), scores.AsSpan(0, (tail + frame - 1) / frame), true)
    == new SpeechWindow(tail, 0, tail), "Keep a partial final frame");

// Exercise the real growing WAV cursor with known speech boundaries. The native
// detector is exercised separately in test-speech-detection.cs.
foreach (var inputRate in new[] { 44_100, 48_000 })
{
    var format = new WaveFormat(inputRate, 16, 1);
    int bytes = format.AverageBytesPerSecond;
    var pcm = new byte[bytes * 17 + bytes / 4];
    pcm.AsSpan(3 * bytes, bytes * 10).Fill(17);
    pcm.AsSpan(16 * bytes).Fill(22);
    var detector = new SpeechDetector();
    var cursor = new SpeechCursor();
    var passages = new List<(TimeSpan Start, int Length)>();
    bool interrupt = false;
    Task Record(TimeSpan start, ReadOnlyMemory<float> speech)
    {
        if (interrupt)
            throw new OperationCanceledException();
        passages.Add((start, speech.Length));
        return Task.CompletedTask;
    }

    async Task Read(int size, bool complete, CancellationToken token = default)
    {
        using var buffer = new MemoryStream();
        using (var writer = new WaveFileWriter(buffer, format))
            writer.Write(pcm, 0, size);
        using var reader = new WaveFileReader(new MemoryStream(buffer.ToArray()));
        await cursor.ReadAsync(reader, complete, detector, Record, token);
    }

    try
    {
        await Read(pcm.Length, true, new CancellationToken(canceled: true));
        throw new Exception("Expected cancellation before reading");
    }
    catch (OperationCanceledException) { }
    Check(cursor.Position == 0 && detector.Frames == 0 && passages.Count == 0, $"Cancel before reading at {inputRate} Hz");
    await Read(7 * bytes + bytes / 2, false);
    Check(cursor.Position == 7 * bytes && passages.Count == 0, $"Incomplete live second at {inputRate} Hz");
    try
    {
        await Read(6 * bytes, true);
        throw new Exception("Truncated recording accepted");
    }
    catch (InvalidDataException) { }
    Check(cursor.Position == 7 * bytes && passages.Count == 0, $"Reject a truncated WAV at {inputRate} Hz");
    await Read(13 * bytes, false);
    Check(passages.Count == 0, $"Live sentence buffered at {inputRate} Hz");
    interrupt = true;
    try
    {
        await Read(15 * bytes, false);
        throw new Exception("Expected interrupted recognition");
    }
    catch (OperationCanceledException) { }
    interrupt = false;
    await Read(15 * bytes, false);
    // The test detector checks the first sample in each frame. Frames 94..406
    // start in the first phrase. Add 12 leading frames and half the 16-frame pause.
    Check(passages.SequenceEqual([(TimeSpan.FromSeconds(82 * .032), 333 * frame)]),
        $"Retry keeps offset and full phrase at {inputRate} Hz");
    await Read(pcm.Length, false);
    await Read(pcm.Length, true);
    await Read(pcm.Length, true);
    Check(passages.Count == 2 && cursor.Position == pcm.Length &&
        passages[1] == (TimeSpan.FromSeconds(488 * .032), 17 * rate + rate / 4 - 488 * frame),
        $"Stop flushes the tail once at {inputRate} Hz");
    Check(detector.Frames == (17 * rate + rate / 4 + frame - 1) / frame, $"Measure each frame once at {inputRate} Hz");
    var live = passages.ToArray();
    passages.Clear();
    cursor = new SpeechCursor();
    await Read(pcm.Length, true);
    Check(passages.SequenceEqual(live), $"Same live and saved boundaries at {inputRate} Hz");
}

// A long unbroken source has no silence that may legitimately be skipped.
// Check every original sample on both sides of successive forced boundaries.
var continuous = new short[53 * rate + 217];
for (var i = 0; i < continuous.Length; i++)
    continuous[i] = (short)(1 + i % 12000);
using var recording = new MemoryStream();
using (var writer = new WaveFileWriter(recording, new WaveFormat(rate, 16, 1)))
    writer.WriteSamples(continuous, 0, continuous.Length);
using var wav = new WaveFileReader(new MemoryStream(recording.ToArray()));
int received = 0;
await new SpeechCursor().ReadAsync(wav, true, new SpeechDetector(), (start, speech) =>
{
    if (speech.Length > 16 * rate || Math.Round(start.TotalSeconds * rate) != received)
        throw new Exception("Unbounded or non-contiguous passage");
    foreach (var sample in speech.Span)
        if (sample != continuous[received++] / 32768f)
            throw new Exception("Overlap or missing audio at a forced boundary");
    return Task.CompletedTask;
}, default);
Check(received == continuous.Length, "Continuous speech reaches the recognizer exactly once including the tail");

namespace TranscrAI.Services
{
    internal sealed class SpeechDetector
    {
        internal sealed class State;
        internal int Frames { get; private set; }
        internal void Measure(State state, ReadOnlySpan<float> samples, Span<float> probabilities)
        {
            Frames += probabilities.Length;
            for (var i = 0; i < probabilities.Length; i++)
                probabilities[i] = samples[i * SpeechWindow.FrameSize] == 0 ? 0 : 1;
        }
    }
}
