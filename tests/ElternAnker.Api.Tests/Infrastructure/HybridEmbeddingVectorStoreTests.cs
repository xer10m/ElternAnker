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
