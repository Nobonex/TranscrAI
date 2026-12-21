using System.Numerics.Tensors;
using System.Security.Cryptography;
using Microsoft.ML.OnnxRuntime;
using Tokenizers.HuggingFace.Tokenizer;

namespace TranscrAI.Services;

internal interface IEmbedding : IDisposable
{
    int CountTokens(string text);
    float[] Encode(string text, bool query);
}

// One unpadded sequence per call. The same tokenizer, prefixes and pooling
// apply to Dutch, English and mixed-language material.
internal sealed class E5Embedding : IEmbedding
{
    internal const int Dimensions = 768;
    internal static readonly SpeechModelOption Model = new("multilingual-e5-base", "Multilingual E5 Base",
        "Meertalig", "intfloat · MIT", "multilingual-e5-base",
        "https://huggingface.co/intfloat/multilingual-e5-base/resolve/d128750597153bb5987e10b1c3493a34e5a4502a/onnx/",
        new SpeechModelFile("model.onnx", 1_110_059_084, "84A4D426F7E87A6BF5BF195F0BAE2C4A7D15F675B23CA96F42FAB8326D7A77AA"),
        new SpeechModelFile("tokenizer.json", 17_082_660, "62C24CDC13D4C9952D63718D6C9FA4C287974249E16B7ADE6D5A85E7BBB75626"));

    private readonly Tokenizer _tokenizer;
    private readonly InferenceSession _session;

    internal E5Embedding(string folder, CancellationToken token)
    {
        // Keep both files read-locked through native initialization. A stdio
        // process must not trust a previous download or make network requests.
        using var model = Verify(Model.Files[0]);
        using var tokenizer = Verify(Model.Files[1]);
        using var options = new SessionOptions { InterOpNumThreads = 1, IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount) };
        _tokenizer = Tokenizer.FromFile(tokenizer.Name);
        try { _session = new InferenceSession(model.Name, options); }
        catch { _tokenizer.Dispose(); throw; }

        FileStream Verify(SpeechModelFile file)
        {
            var stream = File.OpenRead(Path.Combine(folder, file.Name));
            try
            {
                if (stream.Length != file.Bytes)
                    throw new InvalidDataException();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[128 * 1024];
                int count;
                while ((count = stream.Read(buffer)) > 0)
                {
                    token.ThrowIfCancellationRequested();
                    hash.AppendData(buffer.AsSpan(0, count));
                }
                if (Convert.ToHexString(hash.GetHashAndReset()) != file.Sha256)
                    throw new InvalidDataException();
                return stream;
            }
            catch { stream.Dispose(); throw; }
        }
    }

    public int CountTokens(string text) => _tokenizer.Encode(text, false).First().Ids.Count();

    public float[] Encode(string text, bool query)
    {
        var ids = _tokenizer.Encode((query ? "query: " : "passage: ") + text, true)
            .First().Ids.Select(id => (long)id).ToArray();
        if (ids.Length > 512)
            ids = [.. ids.AsSpan(0, 511), ids[^1]];
        long[] shape = [1, ids.Length];
        using var input = OrtValue.CreateTensorValueFromMemory<long>(ids, shape);
        using var mask = OrtValue.CreateTensorValueFromMemory<long>(Enumerable.Repeat(1L, ids.Length).ToArray(), shape);
        using var run = new RunOptions();
        using var outputs = _session.Run(run, new[] { "input_ids", "attention_mask" }, new[] { input, mask }, new[] { "last_hidden_state" });
        var values = outputs[0].GetTensorDataAsSpan<float>();
        if (values.Length != ids.Length * Dimensions)
            throw new InvalidDataException();
        // L2 normalization cancels the division by the number of unmasked tokens.
        var vector = new float[Dimensions];
        for (var i = 0; i < values.Length; i += Dimensions)
            TensorPrimitives.Add(vector, values.Slice(i, Dimensions), vector);
        var norm = TensorPrimitives.Norm(vector);
        if (!float.IsFinite(norm) || norm <= 0)
            throw new InvalidDataException();
        TensorPrimitives.Divide(vector, norm, vector);
        return vector;
    }

    public void Dispose()
    {
        _session.Dispose();
        _tokenizer.Dispose();
    }
}

// A stdio server can live for hours. Share one verified CPU session across
// nearby requests, then release its memory even if the client stays open.
internal sealed class E5Cache(string folder) : IDisposable
{
    private readonly object _gate = new();
    private E5Embedding? _model;
    private Timer? _timer;
    private int _leases;
    private bool _disposed;

    internal IEmbedding Rent(CancellationToken token)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            token.ThrowIfCancellationRequested();
            _model ??= new E5Embedding(folder, token);
            _timer?.Dispose();
            _timer = null;
            _leases++;
            return new Lease(this, _model);
        }
    }

    private sealed class Lease(E5Cache pool, IEmbedding model) : IEmbedding
    {
        public float[] Encode(string text, bool query)
        {
            lock (model) return model.Encode(text, query);
        }

        public int CountTokens(string text)
        {
            lock (model) return model.CountTokens(text);
        }

        public void Dispose()
        {
            lock (pool._gate)
            {
                if (--pool._leases == 0)
                {
                    if (pool._disposed) pool.Release();
                    else pool._timer = new Timer(_ => pool.Release(), null, TimeSpan.FromMinutes(2), Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    private void Release()
    {
        lock (_gate)
        {
            if (_leases != 0) return;
            _timer?.Dispose();
            _timer = null;
            _model?.Dispose();
            _model = null;
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Release();
        }
    }
}
