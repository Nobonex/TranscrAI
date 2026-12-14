#!/usr/bin/env dotnet
#:property PublishAot=false
#:include ../src/TranscrAI/Services/DocumentPreview.cs

using TranscrAI.Services;

static void Check(bool success, string scenario)
{
    if (!success)
        throw new InvalidOperationException(scenario);
}

static async Task Expect<T>(Task work) where T : Exception
{
    try { await work; }
    catch (T) { return; }
    throw new InvalidOperationException($"Expected {typeof(T).Name}");
}

static Task<byte[]> Render(uint page, CancellationToken token) =>
    Task.FromResult(new[] { checked((byte)page) });

await using (var empty = new DocumentPreview(0, Render, () => { }))
    await Expect<ArgumentOutOfRangeException>(empty.RenderAsync(0, default));

await using (var single = new DocumentPreview(1, Render, () => { }))
{
    Check(single.PageCount == 1 && (await single.RenderAsync(0, default))[0] == 0, "One page");
    await Expect<ArgumentOutOfRangeException>(single.RenderAsync(1, default));
    await Expect<ArgumentOutOfRangeException>(single.RenderAsync(-1, default));
}

await using (var pages = new DocumentPreview(5, Render, () => { }))
{
    Check(pages.PageCount == 5, "All pages available");
    foreach (var page in new[] { 0, 1, 4, 3, 0 })
        Check((await pages.RenderAsync(page, default))[0] == page, $"Go to page {page}");
}

var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var calls = 0;
var closed = 0;
var preview = new DocumentPreview(3, async (page, _) =>
{
    Interlocked.Increment(ref calls);
    // Android rendering already in progress cannot be interrupted.
    await release.Task;
    return new[] { (byte)page };
}, () => closed++);
var active = preview.RenderAsync(1, default);
using var scrolling = new CancellationTokenSource();
var skipped = preview.RenderAsync(2, scrolling.Token);
scrolling.Cancel();
await Expect<OperationCanceledException>(skipped);
var queued = preview.RenderAsync(0, default);
var closing = preview.DisposeAsync();
Check(!closing.IsCompleted && closed == 0 && calls == 1, "Only one page is open");
release.SetResult();
await closing;
await Expect<OperationCanceledException>(active);
await Expect<OperationCanceledException>(queued);
await Expect<OperationCanceledException>(preview.RenderAsync(1, default));
await preview.DisposeAsync();
Check(closed == 1 && calls == 1, "Close renderer once, without stale pages");
Console.WriteLine("Alle controles van het afdrukvoorbeeld zijn geslaagd.");
