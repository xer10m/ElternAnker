using System.Buffers;
using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;

namespace ElternAnker.Infrastructure.VectorStore;

public sealed partial class FilePedagogyVectorStore : IPedagogyVectorStore
{
    private static readonly JsonSerializerOptions _jsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private static readonly char[] _termSeparators = [' ', ',', '.', '!', '?', ';', ':', '-', '(', ')', '"', '\''];
    private static readonly SearchValues<char> _invalidFileNameChars = SearchValues.Create(Path.GetInvalidFileNameChars());

    private readonly string _storageDirectory;
    private readonly string _storageDirectoryWithSeparator;
    private readonly ILogger<FilePedagogyVectorStore> _logger;
    private readonly ConcurrentDictionary<string, PedagogyChunk> _chunks = new(StringComparer.OrdinalIgnoreCase);

    [ActivatorUtilitiesConstructor]
    public FilePedagogyVectorStore(
        IOptions<VectorStoreOptions> options,
        IHostEnvironment environment,
        ILogger<FilePedagogyVectorStore> logger)
        : this(ResolveStorageDirectory(options, environment), logger)
    {
    }

    public FilePedagogyVectorStore(
        string storageDirectory,
        ILogger<FilePedagogyVectorStore>? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(storageDirectory);

        _storageDirectory = Path.GetFullPath(storageDirectory);
        _storageDirectoryWithSeparator = _storageDirectory.EndsWith(Path.DirectorySeparatorChar)
            ? _storageDirectory
            : _storageDirectory + Path.DirectorySeparatorChar;
        _logger = logger ?? NullLogger<FilePedagogyVectorStore>.Instance;

        Directory.CreateDirectory(_storageDirectory);
        LoadExistingChunks();
    }

    public Task<IReadOnlyList<PedagogyChunk>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        IReadOnlyList<PedagogyChunk> all = _chunks.Values.ToList();
        return Task.FromResult(all);
    }

    public async Task AddOrUpdateAsync(PedagogyChunk chunk, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunk);
        if (string.IsNullOrWhiteSpace(chunk.Id))
        {
            throw new ArgumentException("Chunk ID must not be empty.", nameof(chunk));
        }

        Directory.CreateDirectory(_storageDirectory);

        string safeFileName = SanitizeFileName(chunk.Id) + ".json";
        string filePath = Path.GetFullPath(safeFileName, _storageDirectory);
        if (!filePath.StartsWith(_storageDirectoryWithSeparator, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Chunk ID resolves outside the configured storage directory.", nameof(chunk));
        }

        string json = JsonSerializer.Serialize(chunk, _jsonOptions);
        string tempFilePath = Path.Combine(_storageDirectory, string.Create(CultureInfo.InvariantCulture, $".{Guid.NewGuid():N}.tmp"));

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

        _chunks[chunk.Id] = chunk;
    }

    public async Task AddOrUpdateBatchAsync(IEnumerable<PedagogyChunk> chunks, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(chunks);

        foreach (PedagogyChunk chunk in chunks)
        {
            await AddOrUpdateAsync(chunk, cancellationToken);
        }
    }

    public Task<IReadOnlyList<PedagogyChunk>> SearchAsync(
        string query,
        int ageYears,
        int limit = 3,
        CancellationToken cancellationToken = default)
    {
        int effectiveLimit = Math.Max(1, limit);
        if (_chunks.IsEmpty)
        {
            return Task.FromResult<IReadOnlyList<PedagogyChunk>>([]);
        }

        string[] queryTerms = (query ?? string.Empty)
            .Split(_termSeparators, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 2)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

        List<(PedagogyChunk Chunk, int Score)> scored = [];

        foreach (PedagogyChunk chunk in _chunks.Values)
        {
            int score = CalculateScore(chunk, queryTerms, ageYears);
            scored.Add((chunk, score));
        }

        List<PedagogyChunk> orderedResults = scored.Any(s => s.Score > 0)
            ? scored
                .OrderByDescending(s => s.Score)
                .Select(s => s.Chunk)
                .Take(effectiveLimit)
                .ToList()
            : _chunks.Values
                .Take(effectiveLimit)
                .ToList();

        return Task.FromResult<IReadOnlyList<PedagogyChunk>>(orderedResults);
    }

    private void LoadExistingChunks()
    {
        string[] files = Directory.GetFiles(_storageDirectory, "*.json");
        foreach (string file in files)
        {
            try
            {
                string json = File.ReadAllText(file);
                PedagogyChunk? chunk = JsonSerializer.Deserialize<PedagogyChunk>(json, _jsonOptions);
                if (chunk is not null && !string.IsNullOrWhiteSpace(chunk.Id))
                {
                    _chunks[chunk.Id] = chunk;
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

    private static int CalculateScore(PedagogyChunk chunk, string[] queryTerms, int ageYears)
    {
        int score = 0;
        string actionable = chunk.ActionableIdeas is { Count: > 0 }
            ? string.Join(' ', chunk.ActionableIdeas)
            : string.Empty;

        foreach (string term in queryTerms)
        {
            if (chunk.Topic.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 5;
            }

            if (chunk.CoreConcept.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 3;
            }

            if (chunk.ReframingPerspective.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 3;
            }

            if (actionable.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                score += 2;
            }
        }

        if (MatchesAge(chunk.AgeRange, ageYears))
        {
            score += 2;
        }

        return score;
    }

    private static bool MatchesAge(string ageRange, int ageYears)
    {
        if (string.IsNullOrWhiteSpace(ageRange) || ageYears <= 0)
        {
            return false;
        }

        Match match = AgeRangeRegex().Match(ageRange);
        if (match.Success &&
            int.TryParse(match.Groups[1].Value, CultureInfo.InvariantCulture, out int min) &&
            int.TryParse(match.Groups[2].Value, CultureInfo.InvariantCulture, out int max))
        {
            return ageYears >= min && ageYears <= max;
        }

        return false;
    }

    private static string SanitizeFileName(string name)
    {
        string clean = new(name.Select(c => _invalidFileNameChars.Contains(c) || c is '/' or '\\' ? '_' : c).ToArray());
        clean = clean.Trim().Trim('.');
        return string.IsNullOrEmpty(clean) ? "_" : clean;
    }

    [GeneratedRegex(@"^(\d+)\s*-\s*(\d+)$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex AgeRangeRegex();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Skipping malformed pedagogy chunk file '{FilePath}'.")]
    private partial void LogMalformedChunkFile(string filePath, Exception exception);
}
