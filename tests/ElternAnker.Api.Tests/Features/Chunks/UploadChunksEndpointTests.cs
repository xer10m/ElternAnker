using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Chunks;

public sealed class UploadChunksEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private const string ChunksUrl = "/api/chunks";
    private const string BatchUrl = "/api/chunks/batch";
    private const string ProblemJsonMediaType = "application/problem+json";

    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Post_SingleChunk_PersistsWithV2JsonContractAndIsListedByGetAll()
    {
        // Arrange
        PedagogyChunk chunk = TestChunks.Create(
            "schlafroutine-abend",
            "Schlafroutine am Abend",
            minAgeYears: 1,
            maxAgeYears: 4,
            tags: ["schlafen", "ritual"]);

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(ChunksUrl, chunk);
        string rawJson = await response.Content.ReadAsStringAsync();

        // Assert - HTTP response uses v2 camelCase contract with string enum
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        rawJson.ShouldContain("\"domain\":\"Child\"");
        rawJson.ShouldContain("\"minAgeYears\":1");
        rawJson.ShouldContain("\"situationTriggers\":");
        rawJson.ShouldNotContain("ageRange");

        // Assert - persisted and listed by GET /api/chunks
        List<PedagogyChunk>? allChunks = await _client.GetFromJsonAsync<List<PedagogyChunk>>(ChunksUrl);
        allChunks.ShouldNotBeNull();
        PedagogyChunk listed = allChunks.Single(c => c.Id == chunk.Id);
        listed.MinAgeYears.ShouldBe(1);
        listed.MaxAgeYears.ShouldBe(4);
        listed.Tags.ShouldBe(["schlafen", "ritual"]);
    }

    [Fact]
    public async Task Post_SingleChunk_WithMissingListsAndInvalidAge_ReturnsProblemDetails()
    {
        // Arrange - raw JSON missing required lists and with inverted age bounds
        var payload = new
        {
            id = "listen-fehlen",
            domain = "Child",
            topic = "Fehlende Listen",
            minAgeYears = 6,
            maxAgeYears = 3,
            coreConcept = "Konzept",
            reframingPerspective = "Perspektive",
            reflectionQuestion = "Frage?"
        };

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(ChunksUrl, payload);

        // Assert
        ProblemDetails problem = await ShouldBeBadRequestProblemAsync(response);
        problem.Detail.ShouldNotBeNull();
        problem.Detail.ShouldContain("tags", Case.Insensitive);
        problem.Detail.ShouldContain("situationTriggers", Case.Insensitive);
        problem.Detail.ShouldContain("actionableIdeas", Case.Insensitive);
        problem.Detail.ShouldContain("MinAgeYears", Case.Insensitive);
    }

    [Fact]
    public async Task Post_BatchChunks_WithOneInvalidChunk_ReturnsProblemDetailsAndPersistsNothing()
    {
        // Arrange
        PedagogyChunk valid = TestChunks.Create("batch-gueltig", "Gültig");
        PedagogyChunk invalid = TestChunks.Create("batch-ungueltig", "Ungültig", tags: []);

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(BatchUrl, new[] { valid, invalid });

        // Assert
        await ShouldBeBadRequestProblemAsync(response);
        List<PedagogyChunk>? all = await _client.GetFromJsonAsync<List<PedagogyChunk>>(ChunksUrl);
        all.ShouldNotBeNull();
        all.ShouldNotContain(c => c.Id == valid.Id);
    }

    [Fact]
    public async Task Post_SameIdTwice_IdenticalContentIsIdempotentAndDifferentContentGetsSuffix()
    {
        // Arrange
        PedagogyChunk original = TestChunks.Create("kollision-slug", "Kollision", coreConcept: "Folge 1");
        PedagogyChunk conflicting = original with { CoreConcept = "Folge 2" };

        // Act
        PedagogyChunk? first = await PostAndReadAsync(original);
        PedagogyChunk? repeated = await PostAndReadAsync(original);
        PedagogyChunk? second = await PostAndReadAsync(conflicting);

        // Assert
        first.ShouldNotBeNull();
        repeated.ShouldNotBeNull();
        second.ShouldNotBeNull();
        first.Id.ShouldBe(original.Id);
        repeated.Id.ShouldBe(original.Id);
        second.Id.ShouldBe($"{original.Id}-{conflicting.ComputeContentHash()[..8]}");

        List<PedagogyChunk>? all = await _client.GetFromJsonAsync<List<PedagogyChunk>>(ChunksUrl);
        all.ShouldNotBeNull();
        all.Count(c => c.Id.StartsWith(original.Id, StringComparison.Ordinal)).ShouldBe(2);
        all.Single(c => c.Id == original.Id).CoreConcept.ShouldBe("Folge 1");
    }

    private async Task<PedagogyChunk?> PostAndReadAsync(PedagogyChunk chunk)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync(ChunksUrl, chunk);
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        return await response.Content.ReadFromJsonAsync<PedagogyChunk>();
    }

    private static async Task<ProblemDetails> ShouldBeBadRequestProblemAsync(HttpResponseMessage response)
    {
        response.StatusCode.ShouldBe(HttpStatusCode.BadRequest);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ProblemJsonMediaType);

        ProblemDetails? problem = await response.Content.ReadFromJsonAsync<ProblemDetails>();
        problem.ShouldNotBeNull();
        problem.Status.ShouldBe(StatusCodes.Status400BadRequest);
        return problem;
    }
}
