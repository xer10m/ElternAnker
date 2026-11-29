using System.Text.Json;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.VectorStore;
using Microsoft.Extensions.AI;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure;

public sealed class HybridEmbeddingVectorStoreTests : IDisposable
{
    private readonly string _testDirectory;

    public HybridEmbeddingVectorStoreTests()
    {
        _testDirectory = Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_testDirectory);
    }

    public void Dispose()
    {
        if (Directory.Exists(_testDirectory))
        {
            Directory.Delete(_testDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task SearchAsync_WithoutLexicalOverlap_FindsTargetChunkViaEmbeddingsAgainstDistractors()
    {
        // Arrange - semantic vector maps "humor/quatsch/kaspern" to axis 0, toothbrushing to axis 1, homework to axis 2
        using FakeEmbeddingGenerator fakeEmbeddings = new(text =>
        {
            if (text.Contains("Klassenclown", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Quatsch", StringComparison.OrdinalIgnoreCase))
            {
                return [1f, 0f, 0f];
            }

            if (text.Contains("Zähneputzen", StringComparison.OrdinalIgnoreCase))
            {
                return [0f, 1f, 0f];
            }

            if (text.Contains("Hausaufgaben", StringComparison.OrdinalIgnoreCase))
            {
                return [0f, 0f, 1f];
            }

            return [0f, 0f, 0f];
        });

        using FilePedagogyVectorStore store = new(_testDirectory, embeddingGenerator: fakeEmbeddings);

        PedagogyChunk target = TestChunks.Create(
            id: "klassenclown-humor",
            topic: "Klassenclown als Bindungsangebot",
            minAgeYears: 6,
            maxAgeYears: 10,
            tags: ["humor", "klassenclown"],
            situationTriggers: ["Mein Kind bringt im Unterricht alle zum Lachen."],
            coreConcept: "Witz stiftet Zugehörigkeit.");

        await store.AddOrUpdateAsync(TestChunks.ToothbrushingDistractor());
        await store.AddOrUpdateAsync(TestChunks.HomeworkDistractor());
        await store.AddOrUpdateAsync(target);

        // Act - query has ZERO lexical overlap with target's words, only semantic vector alignment
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync(
            query: "Ständig Quatsch im Raum",
            ageYears: 8,
            limit: 1);

        // Assert
        results.Count.ShouldBe(1);
        results[0].Id.ShouldBe(target.Id);
    }

    [Fact]
    public async Task AddOrUpdateAsync_WithEmbeddingGenerator_PersistsEmbeddingAndReloadsWithoutRegenerating()
    {
        // Arrange
        int generationCalls = 0;
        using FakeEmbeddingGenerator fakeEmbeddings = new(_ =>
        {
            generationCalls++;
            return [0.6f, 0.8f, 0f];
        });

        PedagogyChunk chunk = TestChunks.Create("vektor-persistenz", "Vektor Persistenz");

        using (FilePedagogyVectorStore writer = new(_testDirectory, embeddingGenerator: fakeEmbeddings))
        {
            await writer.AddOrUpdateAsync(chunk);
        }

        generationCalls.ShouldBe(1);

        // Persisted JSON includes optional embedding array
        string json = await File.ReadAllTextAsync(Path.Combine(_testDirectory, $"{chunk.Id}.json"));
        using JsonDocument doc = JsonDocument.Parse(json);
        doc.RootElement.TryGetProperty("embedding", out JsonElement embProp).ShouldBeTrue();
        embProp.GetArrayLength().ShouldBe(3);

        // Reloading with an embedding generator reuses persisted embedding without regenerating for the chunk
        using FilePedagogyVectorStore readerWithAi = new(_testDirectory, embeddingGenerator: fakeEmbeddings);
        (await readerWithAi.GetAllAsync()).Single().Id.ShouldBe(chunk.Id);
        generationCalls.ShouldBe(1);

        // Reloading without an embedding generator (graceful degradation) still works cleanly
        using FilePedagogyVectorStore readerFallback = new(_testDirectory);
        (await readerFallback.GetAllAsync()).Single().Id.ShouldBe(chunk.Id);
    }

    [Fact]
    public async Task SearchAsync_WhenChunkWasUploadedWithoutEmbeddings_BackfillsAndPersistsEmbeddingToDisk()
    {
        // Arrange - upload chunks while no embedding generator is configured
        PedagogyChunk target = TestChunks.Create(
            id: "backfill-klassenclown",
            topic: "Klassenclown begleiten",
            minAgeYears: 6,
            maxAgeYears: 10,
            tags: ["humor", "schule"],
            situationTriggers: ["Mein Kind macht im Unterricht ständig Faxen."]);
        PedagogyChunk distractor = TestChunks.ToothbrushingDistractor("backfill-distraktor");

        using (FilePedagogyVectorStore storeWithoutAi = new(_testDirectory))
        {
            await storeWithoutAi.AddOrUpdateAsync(distractor);
            await storeWithoutAi.AddOrUpdateAsync(target);
        }

        int embedCalls = 0;
        using FakeEmbeddingGenerator fakeEmbeddings = new(text =>
        {
            embedCalls++;
            return text.Contains("Klassenclown", StringComparison.OrdinalIgnoreCase) ||
                   text.Contains("Kasper", StringComparison.OrdinalIgnoreCase)
                ? [1f, 0f, 0f]
                : [0f, 1f, 0f];
        });

        // Act 1 - first search with AI computes query + 2 missing chunk embeddings and persists them
        using (FilePedagogyVectorStore storeWithAi = new(_testDirectory, embeddingGenerator: fakeEmbeddings))
        {
            IReadOnlyList<PedagogyChunk> hits = await storeWithAi.SearchAsync("Kasper in der Klasse", ageYears: 8, limit: 1);
            hits.Single().Id.ShouldBe(target.Id);
        }

        embedCalls.ShouldBe(3); // 1 query + 2 backfilled chunks

        string persistedJson = await File.ReadAllTextAsync(Path.Combine(_testDirectory, $"{target.Id}.json"));
        using JsonDocument doc = JsonDocument.Parse(persistedJson);
        doc.RootElement.TryGetProperty("embedding", out JsonElement embProp).ShouldBeTrue();
        embProp.GetArrayLength().ShouldBe(3);

        // Act 2 - restarting the store reuses persisted embeddings (only 1 call for the new query)
        using (FilePedagogyVectorStore restartedStore = new(_testDirectory, embeddingGenerator: fakeEmbeddings))
        {
            IReadOnlyList<PedagogyChunk> hits = await restartedStore.SearchAsync("Kasper in der Klasse", ageYears: 8, limit: 1);
            hits.Single().Id.ShouldBe(target.Id);
        }

        embedCalls.ShouldBe(4);
    }

    [Fact]
    public async Task AddOrUpdateAndSearch_WhenEmbeddingGeneratorThrows_FallsBackToLexicalSearch()
    {
        // Arrange - provider throws transient network/rate-limit error
        using FakeEmbeddingGenerator failingEmbeddings = new(_ =>
            throw new HttpRequestException("Simulated embedding endpoint outage"));

        using FilePedagogyVectorStore store = new(_testDirectory, embeddingGenerator: failingEmbeddings);

        PedagogyChunk target = TestChunks.Create(
            id: "ausfall-zahnputzen",
            topic: "Zähneputzen spielerisch begleiten",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["zähneputzen", "zahnbürste"],
            situationTriggers: ["Jeden Abend gibt es Tränen beim Zähneputzen."]);

        await store.AddOrUpdateAsync(TestChunks.HomeworkDistractor("ausfall-distraktor-1"));
        await store.AddOrUpdateAsync(target);

        // Act
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync(
            "Tränen beim Zähneputzen am Abend",
            ageYears: 3,
            limit: 1);

        // Assert - falls back cleanly to lexical + age scoring instead of throwing 500
        results.Single().Id.ShouldBe(target.Id);
    }

    internal sealed class FakeEmbeddingGenerator(Func<string, float[]> vectorFactory)
        : IEmbeddingGenerator<string, Embedding<float>>
    {
        private readonly Func<string, float[]> _vectorFactory = vectorFactory;

        public EmbeddingGeneratorMetadata Metadata { get; } = new("fake-embeddings");

        public Task<GeneratedEmbeddings<Embedding<float>>> GenerateAsync(
            IEnumerable<string> values,
            EmbeddingGenerationOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            List<Embedding<float>> list = values
                .Select(v => new Embedding<float>(_vectorFactory(v)))
                .ToList();

            return Task.FromResult(new GeneratedEmbeddings<Embedding<float>>(list));
        }

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
