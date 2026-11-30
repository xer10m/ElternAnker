using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics.Tensors;
using System.Text.Json;
using System.Text.Json.Serialization;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ElternAnker.Infrastructure.VectorStore;

public sealed partial class FilePedagogyVectorStore : IPedagogyVectorStore, IDisposable
{
    private const int ContentHashSuffixLength = 8;
    private const double TopicMatchWeight = 6.0;
    private const double TagMatchWeight = 6.0;
    private const double SituationTriggerMatchWeight = 5.0;
    private const double CoreConceptMatchWeight = 3.0;
    private const double ReframingMatchWeight = 2.0;
    private const double ActionableIdeaMatchWeight = 1.0;
    private const double AgeMatchBonus = 4.0;
    private const double SemanticScoreWeight = 20.0;
    private const float SemanticSimilarityThreshold = 0.15f;

    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly char[] _termSeparators = [' ', ',', '.', '!', '?', ';', ':', '-', '(', ')', '"', '\'', '\r', '\n', '\t'];

    private static readonly HashSet<string> _stopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "abend", "abends", "aber", "alle", "als", "auch", "auf", "aus", "bei", "beim", "bin", "bis", "damit",
        "dann", "das", "dass", "dein", "deine", "dem", "den", "der", "des", "dich",
        "die", "dir", "doch", "dort", "durch", "ein", "eine", "einem", "einen", "einer",
        "für", "gab", "ganz", "genau", "gibt", "hab", "habe", "haben", "hat", "heute",
        "hier", "ich", "ihm", "ihn", "ihr", "immer", "ist", "jeden", "jetzt", "kann", "kein", "keine",
        "kind", "kinder", "kindes", "mal", "man", "mein", "meine", "meinen", "mich", "mir", "mit", "nach", "nicht",
        "noch", "nun", "nur", "oder", "schon", "sehr", "sein", "seine", "sich", "sie",
        "sind", "total", "über", "und", "uns", "unter", "viel", "vom", "von", "vor",
        "war", "was", "weil", "wenn", "wer", "wie", "wieder", "will", "wir", "wird",
        "zum", "zur"
    };

    private readonly string _storageDirectory;
    private readonly string _storageDirectoryWithSeparator;
    private readonly ILogger<FilePedagogyVectorStore> _logger;
    private readonly IEmbeddingGenerator<string, Embedding<float>>? _embeddingGenerator;
    private readonly ConcurrentDictionary<string, StoredChunkEntry> _entries = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    [ActivatorUtilitiesConstructor]
    public FilePedagogyVectorStore(
        IOptions<VectorStoreOptions> options,
        IHostEnvironment environment,
        ILogger<FilePedagogyVectorStore> logger,
        IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator = null)
        : this(ResolveStorageDirectory(options, environment), logger, embeddingGenerator)
    {
    }

    public FilePedagogyVectorStore(
        string storageDirectory,
        ILogger<FilePedagogyVectorStore>? logger = null,
        IEmbeddingGenerator<string, Embedding<float>>? embeddingGenerator = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageDirectory);

        _storageDirectory = Path.GetFullPath(storageDirectory);
        _storageDirectoryWithSeparator = _storageDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _storageDirectory
            : _storageDirectory + Path.DirectorySeparatorChar;
        _logger = logger ?? NullLogger<FilePedagogyVectorStore>.Instance;
        _embeddingGenerator = embeddingGenerator;

        Directory.CreateDirectory(_storageDirectory);
        LoadExistingChunks();
    }

    public Task<IReadOnlyList<PedagogyChunk>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PedagogyChunk> all = _entries.Values.Select(e => e.Chunk).ToList();
        return Task.FromResult(all);
    }

    public async Task<PedagogyChunk> AddOrUpdateAsync(PedagogyChunk chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        IReadOnlyList<string> validationErrors = PedagogyChunkValidator.Validate(chunk);
        if (validationErrors.Count > 0)
        {
            throw new ArgumentException(string.Join(" ", validationErrors), nameof(chunk));
        }

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            (PedagogyChunk resolvedChunk, float[]? existingEmbedding, bool isUnchanged) = ResolveCollision(chunk);
            if (isUnchanged && (existingEmbedding is not null || _embeddingGenerator is null))
            {
                return resolvedChunk;
            }

            float[]? embedding = existingEmbedding;

            if (embedding is null && _embeddingGenerator is not null)
            {
                embedding = await GenerateEmbeddingAsync(resolvedChunk.BuildSearchText(), cancellationToken);
            }

            StoredChunkEntry entry = new(resolvedChunk, embedding);
            await PersistEntryAsync(entry, cancellationToken);
            _entries[resolvedChunk.Id] = entry;
            return resolvedChunk;
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<IReadOnlyList<PedagogyChunk>> AddOrUpdateBatchAsync(
        IEnumerable<PedagogyChunk> chunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);

        List<PedagogyChunk> stored = [];
        foreach (PedagogyChunk chunk in chunks)
        {
            stored.Add(await AddOrUpdateAsync(chunk, cancellationToken));
        }

        return stored;
    }

    public async Task<IReadOnlyList<PedagogyChunk>> SearchAsync(
        string query,
        int ageYears,
        int limit = 3,
        CancellationToken cancellationToken = default)
    {
        int effectiveLimit = Math.Max(1, limit);
        if (_entries.IsEmpty || string.IsNullOrWhiteSpace(query))
        {
            return [];
        }

        string[] queryTerms = ExtractQueryTerms(query);
        float[]? queryEmbedding = _embeddingGenerator is not null
            ? await GenerateEmbeddingAsync(query, cancellationToken)
            : null;

        if (queryTerms.Length == 0 && queryEmbedding is null)
        {
            return [];
        }

        List<(PedagogyChunk Chunk, double Score)> scored = [];

        foreach (StoredChunkEntry entry in _entries.Values)
        {
            double lexicalScore = CalculateLexicalScore(entry.Chunk, queryTerms);
            double semanticScore = 0.0;

            if (queryEmbedding is not null)
            {
                float[]? chunkEmbedding = entry.Embedding;
                if (chunkEmbedding is null && _embeddingGenerator is not null)
                {
                    chunkEmbedding = await GenerateEmbeddingAsync(entry.Chunk.BuildSearchText(), cancellationToken);
                    if (chunkEmbedding is not null)
                    {
                        await PersistBackfilledEmbeddingAsync(entry.Chunk, chunkEmbedding, cancellationToken);
                    }
                }

                if (chunkEmbedding is not null &&
                    chunkEmbedding.Length > 0 &&
                    chunkEmbedding.Length == queryEmbedding.Length)
                {
                    float similarity = TensorPrimitives.CosineSimilarity(queryEmbedding, chunkEmbedding);
                    if (!float.IsNaN(similarity) && similarity >= SemanticSimilarityThreshold)
                    {
                        semanticScore = similarity * SemanticScoreWeight;
                    }
                }
            }

            if (lexicalScore <= 0.0 && semanticScore <= 0.0)
            {
                continue;
            }

            double totalScore = lexicalScore + semanticScore;
            if (ageYears >= PedagogyChunk.MinAllowedAgeYears && entry.Chunk.CoversAge(ageYears))
            {
                totalScore += AgeMatchBonus;
            }

            scored.Add((entry.Chunk, totalScore));
        }

        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Chunk.Id, StringComparer.OrdinalIgnoreCase)
            .Select(s => s.Chunk)
            .Take(effectiveLimit)
            .ToList();
    }

    public void Dispose() => _writeLock.Dispose();

    private (PedagogyChunk Chunk, float[]? ExistingEmbedding, bool IsUnchanged) ResolveCollision(PedagogyChunk incoming)
    {
        if (!_entries.TryGetValue(incoming.Id, out StoredChunkEntry? existing))
        {
            return (incoming, null, false);
        }

        string incomingHash = incoming.ComputeContentHash();
        if (string.Equals(existing.Chunk.ComputeContentHash(), incomingHash, StringComparison.Ordinal))
        {
            return (existing.Chunk, existing.Embedding, true);
        }

        string suffixedId = string.Create(
            CultureInfo.InvariantCulture,
            $"{incoming.Id}-{incomingHash[..ContentHashSuffixLength]}");

        if (_entries.TryGetValue(suffixedId, out StoredChunkEntry? existingSuffixed) &&
            string.Equals(existingSuffixed.Chunk.ComputeContentHash(), incomingHash, StringComparison.Ordinal))
        {
            return (existingSuffixed.Chunk, existingSuffixed.Embedding, true);
        }

        LogChunkIdCollision(incoming.Id, suffixedId);
        return (incoming with { Id = suffixedId }, null, false);
    }

    private async Task<float[]?> GenerateEmbeddingAsync(string text, CancellationToken cancellationToken)
    {
        if (_embeddingGenerator is null || string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        try
        {
            GeneratedEmbeddings<Embedding<float>> result = await _embeddingGenerator.GenerateAsync(
                [text],
                cancellationToken: cancellationToken);

            return result.Count > 0 ? result[0].Vector.ToArray() : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogEmbeddingFallback(ex);
            return null;
        }
    }

    private async Task PersistBackfilledEmbeddingAsync(
        PedagogyChunk chunk,
        float[] embedding,
        CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            if (_entries.TryGetValue(chunk.Id, out StoredChunkEntry? current) &&
                current.Embedding is null &&
                string.Equals(current.Chunk.ComputeContentHash(), chunk.ComputeContentHash(), StringComparison.Ordinal))
            {
                StoredChunkEntry updated = current with { Embedding = embedding };
                await PersistEntryAsync(updated, cancellationToken);
                _entries[chunk.Id] = updated;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task PersistEntryAsync(StoredChunkEntry entry, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_storageDirectory);

        string filePath = Path.GetFullPath($"{entry.Chunk.Id}.json", _storageDirectory);
        if (!filePath.StartsWith(_storageDirectoryWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Chunk ID resolves outside the configured storage directory.", nameof(entry));
        }

        PersistedPedagogyChunk persisted = PersistedPedagogyChunk.From(entry.Chunk, entry.Embedding);
        string json = JsonSerializer.Serialize(persisted, _jsonOptions);
        string tempFilePath = Path.Combine(
            _storageDirectory,
            string.Create(CultureInfo.InvariantCulture, $".{Guid.NewGuid():N}.tmp"));

        try
        {
            await File.WriteAllTextAsync(tempFilePath, json, cancellationToken);
            File.Move(tempFilePath, filePath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempFilePath))
            {
                File.Delete(tempFilePath);
            }

            throw;
        }
    }

    private void LoadExistingChunks()
    {
        string[] files = Directory.GetFiles(_storageDirectory, "*.json");
        foreach (string file in files)
        {
            try
            {
                string json = File.ReadAllText(file);
                PersistedPedagogyChunk? persisted = JsonSerializer.Deserialize<PersistedPedagogyChunk>(json, _jsonOptions);
                PedagogyChunk? chunk = persisted?.ToDomain();
                if (chunk is not null && PedagogyChunkValidator.Validate(chunk).Count == 0)
                {
                    _entries[chunk.Id] = new StoredChunkEntry(chunk, persisted!.Embedding);
                }
                else
                {
                    LogInvalidChunkFile(file);
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException)
            {
                LogMalformedChunkFile(file, ex);
            }
        }
    }

    private static string ResolveStorageDirectory(IOptions<VectorStoreOptions> options, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);

        string configuredPath = options.Value.StoragePath;
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            configuredPath = VectorStoreOptions.DefaultStoragePath;
        }

        return Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(environment.ContentRootPath, configuredPath);
    }

    private static string[] ExtractQueryTerms(string? query) =>
        (query ?? string.Empty)
            .Split(_termSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 2 && !_stopWords.Contains(t))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static double CalculateLexicalScore(PedagogyChunk chunk, string[] queryTerms)
    {
        double score = 0.0;
        string tagsText = chunk.Tags is { Count: > 0 } ? string.Join(' ', chunk.Tags) : string.Empty;
        string triggersText = chunk.SituationTriggers is { Count: > 0 } ? string.Join(' ', chunk.SituationTriggers) : string.Empty;
        string actionableText = chunk.ActionableIdeas is { Count: > 0 } ? string.Join(' ', chunk.ActionableIdeas) : string.Empty;

        foreach (string term in queryTerms)
        {
            if (chunk.Topic.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += TopicMatchWeight;
            }

            if (tagsText.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += TagMatchWeight;
            }

            if (triggersText.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += SituationTriggerMatchWeight;
            }

            if (chunk.CoreConcept.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += CoreConceptMatchWeight;
            }

            if (chunk.ReframingPerspective.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += ReframingMatchWeight;
            }

            if (actionableText.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += ActionableIdeaMatchWeight;
            }
        }

        return score;
    }

    private sealed record StoredChunkEntry(PedagogyChunk Chunk, float[]? Embedding);

    private sealed record PersistedPedagogyChunk(
        string Id,
        ChunkDomain Domain,
        string Topic,
        int MinAgeYears,
        int MaxAgeYears,
        IReadOnlyList<string> Tags,
        IReadOnlyList<string> SituationTriggers,
        string CoreConcept,
        string ReframingPerspective,
        IReadOnlyList<string> ActionableIdeas,
        string ReflectionQuestion,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        float[]? Embedding = null)
    {
        public static PersistedPedagogyChunk From(PedagogyChunk chunk, float[]? embedding) =>
            new(
                chunk.Id,
                chunk.Domain,
                chunk.Topic,
                chunk.MinAgeYears,
                chunk.MaxAgeYears,
                chunk.Tags,
                chunk.SituationTriggers,
                chunk.CoreConcept,
                chunk.ReframingPerspective,
                chunk.ActionableIdeas,
                chunk.ReflectionQuestion,
                embedding);

        public PedagogyChunk ToDomain() =>
            new(
                Id,
                Domain,
                Topic,
                MinAgeYears,
                MaxAgeYears,
                Tags,
                SituationTriggers,
                CoreConcept,
                ReframingPerspective,
                ActionableIdeas,
                ReflectionQuestion);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping malformed pedagogy chunk file '{FilePath}'.")]
    private partial void LogMalformedChunkFile(string filePath, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping pedagogy chunk file '{FilePath}' because it does not match the v2 schema.")]
    private partial void LogInvalidChunkFile(string filePath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Chunk ID collision for '{OriginalId}' with different content; persisted under '{ResolvedId}'.")]
    private partial void LogChunkIdCollision(string originalId, string resolvedId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Embedding generation failed; falling back to lexical scoring.")]
    private partial void LogEmbeddingFallback(Exception exception);
}
