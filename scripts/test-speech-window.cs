#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/SpeechWindow.cs

using TranscrAI.Services;

const int rate = SpeechWindow.SampleRate;
static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

var silence = new float[2 * rate];
var window = SpeechWindow.Select(silence, false);
Check(window.End == 0 && window.Consumed == silence.Length - rate / 5, "Live silence keeps pre-roll");
silence[rate] = .8f;
Check(SpeechWindow.Select(silence, true) == new SpeechWindow(silence.Length, 0, 0), "Isolated click");

var soft = new float[3 * rate];
soft.AsSpan(rate / 2, rate).Fill(.001f);
window = SpeechWindow.Select(soft, false);
Check(window == new SpeechWindow(soft.Length, rate * 3 / 10, rate * 17 / 10), "Soft phrase with padding");

var late = new float[6 * rate];
late.AsSpan(5 * rate).Fill(.02f);
window = SpeechWindow.Select(late, false);
Check(window.Consumed == 5 * rate - rate / 5 && window.End == 0, "Wait for the rest of the phrase");
window = SpeechWindow.Select(late, true);
Check(window.Start == 5 * rate - rate / 5 && window.End == late.Length, "Preserve the final word and offset");

var speech = new float[7 * rate];
Array.Fill(speech, .04f);
Check(SpeechWindow.Select(speech.AsSpan(0, 6 * rate), false) == default, "Wait for a pause");
speech.AsSpan(5 * rate, rate / 5).Fill(.015f);
window = SpeechWindow.Select(speech, false);
Check(window.Consumed > 5 * rate && window.Consumed < 5 * rate + rate / 5, "Use a dip in continuous speech");

speech.AsSpan(4 * rate, rate / 2).Fill(.004f);
window = SpeechWindow.Select(speech, false);
Check(Math.Abs(window.Consumed - 4.25 * rate) <= rate / 50, "Prefer an earlier pause with background noise");
speech.AsSpan(4 * rate, rate / 2).Fill(.04f);
speech.AsSpan(6 * rate, rate / 5).Fill(.004f);
window = SpeechWindow.Select(speech, false);
Check(window.Consumed == 6 * rate + rate / 10, "Pause above the old peak threshold");

var final = new float[9 * rate - 1];
Array.Fill(final, .03f);
Check(SpeechWindow.Select(final, true) == new SpeechWindow(final.Length, 0, final.Length),
    "Keep the last phrase together, including a partial frame");

Console.WriteLine("Alle controles van de fragmentgrenzen zijn geslaagd.");
