using System.Net;
using System.Net.Http.Json;
using ElternAnker.Infrastructure.Domain;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Chunks;

public sealed class UploadChunksEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Post_SingleChunk_ReturnsOkAndIsListedByGetAll()
    {
        // Arrange
        PedagogyChunk chunk = new(
            Id: "chunk-api-test-01",
            Topic: "Schlafroutine am Abend",
            AgeRange: "1-4",
            CoreConcept: "Feste Rituale geben Sicherheit",
            ReframingPerspective: "Kinder brauchen Verlässlichkeit zum Loslassen.",
            ActionableIdeas: ["Feste Reihenfolge: Waschen, Vorlesen, Kuscheln"],
            ReflectionQuestion: "Welcher Schritt im Ablauf gibt deinem Kind am meisten Ruhe?");

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync("/api/chunks", chunk);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.OK);

        HttpResponseMessage getAllResponse = await _client.GetAsync("/api/chunks");
        getAllResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        List<PedagogyChunk>? allChunks = await getAllResponse.Content.ReadFromJsonAsync<List<PedagogyChunk>>();
        allChunks.ShouldNotBeNull();
        allChunks.ShouldContain(c => c.Id == chunk.Id && c.Topic == chunk.Topic);
    }

    [Fact]
    public async Task Post_BatchChunks_WithMissingId_ReturnsBadRequest()
    {
        // Arrange
        List<PedagogyChunk> invalidBatch =
        [
            new(
                Id: "",
                Topic: "Ungültiger Chunk",
                AgeRange: "2-5",
                CoreConcept: "Test",
                ReframingPerspective: "Test",
                ActionableIdeas: ["Idee"],
                ReflectionQuestion: "Frage?")
        ];

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync("/api/chunks/batch", invalidBatch);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
    }
}
