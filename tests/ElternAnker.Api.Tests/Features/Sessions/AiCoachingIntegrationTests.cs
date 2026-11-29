using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Api.Tests.Infrastructure;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Shouldly;
using Xunit;
using ApiChatResponse = ElternAnker.Api.Features.Sessions.Chat.ChatResponse;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class AiCoachingIntegrationTests : IClassFixture<ElternAnkerApiFactory>
{
    private readonly ElternAnkerApiFactory _baseFactory;

    public AiCoachingIntegrationTests(ElternAnkerApiFactory baseFactory) =>
        _baseFactory = baseFactory;

    [Fact]
    public async Task ChatFlow_WithFakeEmbeddingsAndFakeChatClient_UsesHybridSearchAndSingleQuestionGuardrail()
    {
        // Arrange - swap in deterministic offline AI fakes via WithWebHostBuilder
        using HybridEmbeddingVectorStoreTests.FakeEmbeddingGenerator fakeEmbeddings = new(text =>
        {
            if (text.Contains("Klassenclown", StringComparison.OrdinalIgnoreCase) ||
                text.Contains("Kaspertheater", StringComparison.OrdinalIgnoreCase))
            {
                return [1f, 0f, 0f];
            }

            if (text.Contains("Zähneputzen", StringComparison.OrdinalIgnoreCase))
            {
                return [0f, 1f, 0f];
            }

            return [0f, 0f, 1f];
        });

        using AiRagEngineTests.FakeChatClient fakeChat = new(
            "Dein Kind sucht mit seinem Humor echte Verbindung. Würdige zuerst seine Fröhlichkeit. Welches Bedürfnis nach Zugehörigkeit spürst du dahinter? Und willst du morgen mit der Lehrkraft reden?");

        using var factory = _baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                services.RemoveAll<IChatClient>();

                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbeddings);
                services.AddSingleton<IChatClient>(fakeChat);
            }));

        using HttpClient client = factory.CreateClient();

        PedagogyChunk target = TestChunks.Create(
            id: "ai-flow-klassenclown",
            topic: "Klassenclown als Stärke",
            minAgeYears: 6,
            maxAgeYears: 10,
            tags: ["humor", "klassenclown"],
            situationTriggers: ["Im Unterricht bringt mein Kind alle zum Lachen."],
            coreConcept: "AI-TARGET-CORE-CONCEPT");

        HttpResponseMessage upload = await client.PostAsJsonAsync(
            "/api/chunks/batch",
            new[] { TestChunks.ToothbrushingDistractor("ai-dist-1"), TestChunks.HomeworkDistractor("ai-dist-2"), target });
        upload.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Act - Turn 1 has ZERO lexical overlap ("Kaspertheater"), Turn 3 is a short confirmation
        HttpResponseMessage startResp = await client.PostAsJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(ChildAgeYears: 8));
        startResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        StartSessionResponse? start = await startResp.Content.ReadFromJsonAsync<StartSessionResponse>();
        start.ShouldNotBeNull();

        await client.PostAsJsonAsync($"/api/sessions/{start.SessionId}/chat", new ChatRequest("Heute gab es wieder nur Kaspertheater."));
        await client.PostAsJsonAsync($"/api/sessions/{start.SessionId}/chat", new ChatRequest("Das zehrt an meinen Nerven."));
        HttpResponseMessage turn3Resp = await client.PostAsJsonAsync($"/api/sessions/{start.SessionId}/chat", new ChatRequest("Ja, genau."));
        turn3Resp.StatusCode.ShouldBe(HttpStatusCode.OK);

        ApiChatResponse? turn3 = await turn3Resp.Content.ReadFromJsonAsync<ApiChatResponse>();
        turn3.ShouldNotBeNull();

        // Assert
        turn3.State.ShouldBe(SessionState.AwaitingFeedback);
        turn3.AssistantMessage.ShouldContain("Dein Kind sucht mit seinem Humor echte Verbindung.");
        turn3.AssistantMessage.Count(c => c == '?').ShouldBe(1);
        turn3.AssistantMessage.ShouldNotContain("Und willst du morgen mit der Lehrkraft reden?");

        string promptSent = string.Join("\n", fakeChat.LastMessages.Select(m => m.Text));
        promptSent.ShouldContain("AI-TARGET-CORE-CONCEPT");
        promptSent.ShouldNotContain("DISTRAKTOR");
    }
}
