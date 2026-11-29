using System.Text.Json;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.VectorStore;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure;

public sealed class FilePedagogyVectorStoreTests : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };
    private readonly string _testDirectory;

    public FilePedagogyVectorStoreTests()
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
    public async Task AddOrUpdateAsync_PersistsChunkToJsonFileAndCanBeReloaded()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk chunk = TestChunks.Create(
            "zahnpflege-ohne-traenen",
            "Zähneputzen ohne Tränen",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["zähneputzen", "kooperation"],
            actionableIdeas: ["Ein Zahnputzlied singen", "Zuerst putzt das Kind dem Teddy die Zähne"]);

        // Act
        PedagogyChunk stored = await store.AddOrUpdateAsync(chunk);

        // Assert
        stored.Id.ShouldBe(chunk.Id);
        File.Exists(Path.Combine(_testDirectory, "zahnpflege-ohne-traenen.json")).ShouldBeTrue();

        FilePedagogyVectorStore reloadedStore = new(_testDirectory);
        PedagogyChunk? loaded = (await reloadedStore.GetAllAsync()).SingleOrDefault(c => c.Id == chunk.Id);
        loaded.ShouldNotBeNull();
        loaded.Domain.ShouldBe(ChunkDomain.Child);
        loaded.MinAgeYears.ShouldBe(2);
        loaded.MaxAgeYears.ShouldBe(5);
        loaded.Tags.ShouldBe(["zähneputzen", "kooperation"]);
        loaded.ActionableIdeas.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GetAllAsync_WhenInitializedWithExistingFiles_LoadsValidChunksAndSkipsLegacyOnes()
    {
        // Arrange - one valid v2 chunk and one legacy v1 chunk (AgeRange string, no tags/triggers)
        PedagogyChunk existingChunk = TestChunks.Create("geschwisterstreit-teilen", "Geschwisterstreit");
        await File.WriteAllTextAsync(
            Path.Combine(_testDirectory, $"{existingChunk.Id}.json"),
            JsonSerializer.Serialize(existingChunk, _jsonOptions));

        const string legacyJson = """
            {
              "Id": "chunk-legacy-01",
              "Topic": "Alter Chunk",
              "AgeRange": "1-6",
              "CoreConcept": "Alt",
              "ReframingPerspective": "Alt",
              "ActionableIdeas": [ "Alt" ],
              "ReflectionQuestion": "Alt?"
            }
            """;
        await File.WriteAllTextAsync(Path.Combine(_testDirectory, "chunk-legacy-01.json"), legacyJson);

        // Act
        FilePedagogyVectorStore store = new(_testDirectory);
        IReadOnlyList<PedagogyChunk> allChunks = await store.GetAllAsync();

        // Assert
        allChunks.ShouldContain(c => c.Id == existingChunk.Id);
        allChunks.ShouldNotContain(c => c.Id == "chunk-legacy-01");
    }

    [Fact]
    public async Task AddOrUpdateAsync_WithSameIdAndIdenticalContent_IsIdempotent()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk chunk = TestChunks.Create("autonomie-anziehen", "Autonomie beim Anziehen");

        // Act
        PedagogyChunk first = await store.AddOrUpdateAsync(chunk);
        PedagogyChunk second = await store.AddOrUpdateAsync(chunk with { Tags = [.. chunk.Tags] });

        // Assert
        first.Id.ShouldBe(chunk.Id);
        second.Id.ShouldBe(chunk.Id);
        (await store.GetAllAsync()).Count.ShouldBe(1);
        Directory.GetFiles(_testDirectory, "*.json").Length.ShouldBe(1);
    }

    [Fact]
    public async Task AddOrUpdateAsync_WithSameIdButDifferentContent_KeepsBothViaDeterministicHashSuffix()
    {
        // Arrange - same slug extracted from two different podcast episodes
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk episodeA = TestChunks.Create("wutanfall-begleiten", "Wutanfälle begleiten", coreConcept: "Folge A: Ko-Regulation.");
        PedagogyChunk episodeB = TestChunks.Create("wutanfall-begleiten", "Wutanfälle begleiten", coreConcept: "Folge B: Sicherer Hafen.");
        string expectedSuffixedId = $"{episodeB.Id}-{episodeB.ComputeContentHash()[..8]}";

        // Act
        await store.AddOrUpdateAsync(episodeA);
        PedagogyChunk storedB = await store.AddOrUpdateAsync(episodeB);
        PedagogyChunk storedBAgain = await store.AddOrUpdateAsync(episodeB);

        // Assert
        storedB.Id.ShouldBe(expectedSuffixedId);
        storedB.CoreConcept.ShouldBe(episodeB.CoreConcept);
        storedBAgain.Id.ShouldBe(expectedSuffixedId);

        IReadOnlyList<PedagogyChunk> all = await store.GetAllAsync();
        all.Count.ShouldBe(2);
        all.Single(c => c.Id == episodeA.Id).CoreConcept.ShouldBe(episodeA.CoreConcept);

        FilePedagogyVectorStore reloaded = new(_testDirectory);
        (await reloaded.GetAllAsync()).Select(c => c.Id).ShouldBe([episodeA.Id, expectedSuffixedId], ignoreOrder: true);
    }

    [Fact]
    public async Task AddOrUpdateAsync_WithInvalidId_Throws()
    {
        FilePedagogyVectorStore store = new(_testDirectory);

        await Should.ThrowAsync<ArgumentException>(() =>
            store.AddOrUpdateAsync(TestChunks.Create("../ausbruch", "Pfad-Traversal")));
    }

    [Fact]
    public async Task SearchAsync_RanksByLexicalMatchAgainstDistractors()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk target = TestChunks.Create(
            "einschlafen-naehe",
            "Einschlafbegleitung und Abendunruhe",
            minAgeYears: 1,
            maxAgeYears: 6,
            tags: ["einschlafen", "schlafritual"],
            situationTriggers: ["Mein Kind ruft abends zehnmal nach mir und will nicht einschlafen."]);
        await store.AddOrUpdateAsync(target);
        await store.AddOrUpdateAsync(TestChunks.ToothbrushingDistractor());
        await store.AddOrUpdateAsync(TestChunks.HomeworkDistractor());

        // Act
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync(
            query: "Abends ruft mein Kind ständig nach mir und will einfach nicht einschlafen",
            ageYears: 3,
            limit: 1);

        // Assert
        results.Count.ShouldBe(1);
        results[0].Id.ShouldBe(target.Id);
    }

    [Fact]
    public async Task SearchAsync_WeightsRetrievalFieldsHigherThanCoachingFields()
    {
        // Arrange - "aufräumen" appears in the trigger of the target, but only in an actionable idea of the distractor
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk target = TestChunks.Create(
            "aufraeumen-kooperation",
            "Kooperation im Alltag",
            situationTriggers: ["Beim Aufräumen gibt es jeden Abend Streit."]);
        PedagogyChunk distractor = TestChunks.Create(
            "geschwister-teilen",
            "Geschwister und Teilen",
            actionableIdeas: ["Macht nach dem Streit das Aufräumen gemeinsam zum Spiel."]);
        await store.AddOrUpdateAsync(distractor);
        await store.AddOrUpdateAsync(target);
        await store.AddOrUpdateAsync(TestChunks.HomeworkDistractor());

        // Act
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync("Aufräumen", ageYears: 4, limit: 3);

        // Assert
        results[0].Id.ShouldBe(target.Id);
        results.ShouldContain(c => c.Id == distractor.Id);
        results.ShouldNotContain(c => c.Id == TestChunks.HomeworkDistractor().Id);
    }

    [Fact]
    public async Task SearchAsync_PrefersChunkWhoseNumericAgeRangeCoversTheChild()
    {
        // Arrange - identical wording, different age bands
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk toddler = TestChunks.Create(
            "wut-aufraeumen-kleinkind", "Wut beim Aufräumen", minAgeYears: 2, maxAgeYears: 5,
            tags: ["aufräumen", "wut"], situationTriggers: ["Beim Aufräumen tobt mein Kind vor Wut."]);
        PedagogyChunk schoolChild = TestChunks.Create(
            "wut-aufraeumen-schulkind", "Wut beim Aufräumen", minAgeYears: 7, maxAgeYears: 11,
            tags: ["aufräumen", "wut"], situationTriggers: ["Beim Aufräumen tobt mein Kind vor Wut."]);
        await store.AddOrUpdateAsync(schoolChild);
        await store.AddOrUpdateAsync(toddler);
        await store.AddOrUpdateAsync(TestChunks.ToothbrushingDistractor());

        // Act
        IReadOnlyList<PedagogyChunk> forToddler = await store.SearchAsync("Wut beim Aufräumen", ageYears: 3, limit: 1);
        IReadOnlyList<PedagogyChunk> forSchoolChild = await store.SearchAsync("Wut beim Aufräumen", ageYears: 9, limit: 1);

        // Assert
        forToddler.Single().Id.ShouldBe(toddler.Id);
        forSchoolChild.Single().Id.ShouldBe(schoolChild.Id);
    }

    [Fact]
    public async Task SearchAsync_WithoutAnyRelevantMatch_ReturnsEmptyInsteadOfRandomChunks()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        await store.AddOrUpdateAsync(TestChunks.ToothbrushingDistractor());
        await store.AddOrUpdateAsync(TestChunks.HomeworkDistractor());

        // Act
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync("Ja, das stimmt genau", ageYears: 4);

        // Assert
        results.ShouldBeEmpty();
    }
}
