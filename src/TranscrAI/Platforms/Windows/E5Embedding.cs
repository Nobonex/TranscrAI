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

internal sealed record E5Model(int IndexVersion, int Dimensions, SpeechModelOption Option)
{
    // Version zero is the original, unversioned knowledge.db. Never reuse
    // a version for a different encoder, tokenizer or preprocessing contract.
    internal static readonly E5Model Base = new(0, 768, new("multilingual-e5-base", "Multilingual E5 Base",
        "Meertalig", "intfloat · MIT", "multilingual-e5-base",
        "https://huggingface.co/intfloat/multilingual-e5-base/resolve/d128750597153bb5987e10b1c3493a34e5a4502a/onnx/",
        new SpeechModelFile("model.onnx", 1_110_059_084, "84A4D426F7E87A6BF5BF195F0BAE2C4A7D15F675B23CA96F42FAB8326D7A77AA"),
        new SpeechModelFile("tokenizer.json", 17_082_660, "62C24CDC13D4C9952D63718D6C9FA4C287974249E16B7ADE6D5A85E7BBB75626")));

    internal static readonly E5Model Small = new(1, 384, new("multilingual-e5-small", "Multilingual E5 Small",
        "Meertalig", "intfloat · MIT", "multilingual-e5-small",
        "https://huggingface.co/intfloat/multilingual-e5-small/resolve/ccc66d3bcd826f577e26b9a4072cc5fe3a7ad6a3/onnx/",
        new SpeechModelFile("model.onnx", 470_268_510, "CA456C06B3A9505DDFD9131408916DD79290368331E7D76BB621F1CBA6BC8665"),
        new SpeechModelFile("tokenizer.json", 17_082_730, "0B44A9D7B51C3C62626640CDA0E2C2F70FDACDC25BBBD68038369D14EBDF4C39")));

    internal static E5Model Recommend(int memoryGb, int threads) =>
        memoryGb >= 16 && threads >= 8 ? Base : Small;
}

// One unpadded sequence per call. The same prefixes and pooling
// apply to Dutch, English and mixed-language material.
internal sealed class E5Embedding : IEmbedding
{
    private readonly int _dimensions;
    private readonly Tokenizer _tokenizer;
    private readonly InferenceSession _session;

    internal E5Embedding(E5Model profile, string folder, CancellationToken token)
    {
        // Keep both files read-locked through native initialization. A stdio
        // process must not trust a previous download or make network requests.
        _dimensions = profile.Dimensions;
        using var model = Verify(profile.Option.Files[0]);
        using var tokenizer = Verify(profile.Option.Files[1]);
        using var options = new SessionOptions { InterOpNumThreads = 1, IntraOpNumThreads = Math.Min(4, Environment.ProcessorCount) };
        _tokenizer = Tokenizer.FromFile(tokenizer.Name);
        try
        {
            _session = new InferenceSession(model.Name, options);
            if (!_session.OutputMetadata.TryGetValue("last_hidden_state", out var output) ||
                output.ElementType != typeof(float) || output.Dimensions.Length != 3 ||
                output.Dimensions[2] != _dimensions ||
                !_session.InputMetadata.ContainsKey("input_ids") || !_session.InputMetadata.ContainsKey("attention_mask") ||
                _session.InputMetadata.Values.Any(input => input.ElementType != typeof(long) || input.Dimensions.Length != 2) ||
                _session.InputMetadata.Count != (_session.InputMetadata.ContainsKey("token_type_ids") ? 3 : 2))
            {
                _session.Dispose();
                throw new InvalidDataException();
            }
        }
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
        // The BERT export (Small) expects a segment ID for each token.
        using var segments = _session.InputMetadata.ContainsKey("token_type_ids")
            ? OrtValue.CreateTensorValueFromMemory<long>(new long[ids.Length], shape) : null;
        using var outputs = _session.Run(run,
            segments is null ? new[] { "input_ids", "attention_mask" } : ["input_ids", "attention_mask", "token_type_ids"],
            segments is null ? new[] { input, mask } : [input, mask, segments], new[] { "last_hidden_state" });
        var values = outputs[0].GetTensorDataAsSpan<float>();
        if (values.Length != ids.Length * _dimensions)
            throw new InvalidDataException();
        // L2 normalization cancels the division by the number of unmasked tokens.
        var vector = new float[_dimensions];
        for (var i = 0; i < values.Length; i += _dimensions)
            TensorPrimitives.Add(vector, values.Slice(i, _dimensions), vector);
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

// Share one verified CPU session per process across
// nearby requests, then release it even if the client stays open.
internal sealed class E5Cache(Func<E5Model, string> folder) : IDisposable
{
    private readonly object _gate = new();
    private Entry? _current;
    private bool _disposed;

    private sealed class Entry(E5Model profile, E5Embedding model)
    {
        internal E5Model Profile => profile;
        internal E5Embedding Model => model;
        internal int Leases;
        internal Timer? Timer;
    }

    internal IEmbedding Rent(E5Model profile, CancellationToken token)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            token.ThrowIfCancellationRequested();
            if (_current?.Profile != profile)
            {
                Clear();
                _current = new(profile, new E5Embedding(profile, folder(profile), token));
            }
            _current.Timer?.Dispose();
            _current.Timer = null;
            _current.Leases++;
            return new Lease(this, _current);
        }
    }

    // Let in-flight searches finish with the encoder belonging to their index.
    internal void Clear()
    {
        lock (_gate)
        {
            if (_current is not { } entry) return;
            _current = null;
            entry.Timer?.Dispose();
            if (entry.Leases == 0) entry.Model.Dispose();
        }
    }

    private sealed class Lease(E5Cache pool, Entry entry) : IEmbedding
    {
        public float[] Encode(string text, bool query)
        {
            lock (entry.Model) return entry.Model.Encode(text, query);
        }

        public int CountTokens(string text)
        {
            lock (entry.Model) return entry.Model.CountTokens(text);
        }

        public void Dispose()
        {
            lock (pool._gate)
            {
                if (--entry.Leases == 0)
                {
                    if (pool._current != entry) entry.Model.Dispose();
                    else entry.Timer = new Timer(_ => pool.Expire(entry), null, TimeSpan.FromMinutes(2), Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    private void Expire(Entry entry)
    {
        lock (_gate)
        {
            if (_current == entry && entry.Leases == 0) Clear();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            Clear();
        }
    }
}
