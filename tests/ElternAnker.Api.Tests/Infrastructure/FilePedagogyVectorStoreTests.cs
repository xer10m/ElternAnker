using System.Text.Json;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.VectorStore;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Infrastructure;

public sealed class FilePedagogyVectorStoreTests : IDisposable
{
    private static readonly JsonSerializerOptions _jsonOptions = new() { WriteIndented = true };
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
    public async Task AddOrUpdateAsync_PersistsChunkToJsonFileAndCanBeRetrieved()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk chunk = new(
            Id: "chunk-zahnpflege-01",
            Topic: "Zähneputzen ohne Tränen",
            AgeRange: "2-5",
            CoreConcept: "Spielerische Kooperation statt Zwang beim Zähneputzen",
            ReframingPerspective: "Widerstand beim Zähneputzen ist ein Signal für Überforderung oder Kontrollverlust.",
            ActionableIdeas: ["Ein Zahnputzlied singen", "Zuerst darf das Kind den Teddy die Zähne putzen"],
            ReflectionQuestion: "Was würde dem Kind helfen, sich dabei sicherer zu fühlen?");

        // Act
        await store.AddOrUpdateAsync(chunk);

        // Assert
        string expectedFilePath = Path.Combine(_testDirectory, "chunk-zahnpflege-01.json");
        File.Exists(expectedFilePath).ShouldBeTrue();

        IReadOnlyList<PedagogyChunk> allChunks = await store.GetAllAsync();
        PedagogyChunk? loadedChunk = allChunks.FirstOrDefault(c => c.Id == "chunk-zahnpflege-01");
        loadedChunk.ShouldNotBeNull();
        loadedChunk.Topic.ShouldBe("Zähneputzen ohne Tränen");
        loadedChunk.ActionableIdeas.Count.ShouldBe(2);
    }

    [Fact]
    public async Task GetAllAsync_WhenInitializedWithExistingFiles_LoadsAllChunks()
    {
        // Arrange - Pre-seed files on disk
        PedagogyChunk existingChunk = new(
            Id: "chunk-pre-existing",
            Topic: "Geschwisterstreit",
            AgeRange: "3-8",
            CoreConcept: "Allparteilichkeit",
            ReframingPerspective: "Streit ist ein soziales Übungsfeld.",
            ActionableIdeas: ["Gefühle beider Kinder benennen"],
            ReflectionQuestion: "Welche Bedürfnisse stehen hinter dem Streit?");

        string filePath = Path.Combine(_testDirectory, $"{existingChunk.Id}.json");
        await File.WriteAllTextAsync(filePath, JsonSerializer.Serialize(existingChunk, _jsonOptions));

        // Act
        FilePedagogyVectorStore store = new(_testDirectory);
        IReadOnlyList<PedagogyChunk> allChunks = await store.GetAllAsync();

        // Assert
        allChunks.ShouldContain(c => c.Id == "chunk-pre-existing");
    }

    [Fact]
    public async Task SearchAsync_ReturnsMostRelevantChunkBasedOnQueryAndAge()
    {
        // Arrange
        FilePedagogyVectorStore store = new(_testDirectory);
        PedagogyChunk chunkZaehne = new(
            Id: "chunk-zaehne",
            Topic: "Zähneputzen am Abend",
            AgeRange: "2-5",
            CoreConcept: "Autonomie beim Putzen",
            ReframingPerspective: "Perspektive Zähneputzen",
            ActionableIdeas: ["Idee Zähneputzen"],
            ReflectionQuestion: "Frage Zähneputzen");

        PedagogyChunk chunkSchlafen = new(
            Id: "chunk-schlafen",
            Topic: "Einschlafprobleme & Bettzeit",
            AgeRange: "1-6",
            CoreConcept: "Nähebedürfnis",
            ReframingPerspective: "Perspektive Einschlafen",
            ActionableIdeas: ["Idee Einschlafen"],
            ReflectionQuestion: "Frage Einschlafen");

        await store.AddOrUpdateAsync(chunkZaehne);
        await store.AddOrUpdateAsync(chunkSchlafen);

        // Act
        IReadOnlyList<PedagogyChunk> results = await store.SearchAsync(
            query: "Mein Sohn weint und schreit jeden Abend beim Zähneputzen",
            ageYears: 3,
            limit: 1);

        // Assert
        results.Count.ShouldBe(1);
        results[0].Id.ShouldBe("chunk-zaehne");
    }
}
