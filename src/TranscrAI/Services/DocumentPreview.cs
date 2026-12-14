namespace TranscrAI.Services;

// Only one page may be open on an Android PdfRenderer. Keep both platforms'
// backing resources alive until the last in-flight page has finished.
public sealed class DocumentPreview(uint pageCount, Func<uint, CancellationToken, Task<byte[]>> render,
    Action close) : IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _lifetime = new();

    public int PageCount { get; } = checked((int)pageCount);

    public async Task<byte[]> RenderAsync(int index, CancellationToken token)
    {
        if ((uint)index >= pageCount)
            throw new ArgumentOutOfRangeException(nameof(index));
        using var request = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, token);
        await _gate.WaitAsync(request.Token).ConfigureAwait(false);
        try
        {
            request.Token.ThrowIfCancellationRequested();
            var bytes = await render((uint)index, request.Token).ConfigureAwait(false);
            request.Token.ThrowIfCancellationRequested();
            return bytes;
        }
        finally { _gate.Release(); }
    }

    public async ValueTask DisposeAsync()
    {
        if (_lifetime.IsCancellationRequested)
            return;
        _lifetime.Cancel();
        await _gate.WaitAsync().ConfigureAwait(false);
        try { close(); }
        finally { _gate.Release(); }
    }
}
