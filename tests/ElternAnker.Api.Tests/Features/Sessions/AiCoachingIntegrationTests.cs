using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions;
using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.GetStatus;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Api.Tests.Infrastructure;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Rag;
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
    public async Task ChatFlow_WithFakeEmbeddingsAndFakeChatClient_CompletesFourTurnArcWithGroundedHypothesisAndQuestionFreeClosing()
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

        int callCount = 0;
        using AiRagEngineTests.FakeChatClient fakeChat = new(_ =>
        {
            callCount++;
            return callCount switch
            {
                1 => "Das klingt nach einem sehr fordernden Schultag. Was genau hat dich am meisten gestresst? Und wie lange geht das schon so?",
                2 => "Hinter dem Kaspertheater steckt oft ein starker Wunsch nach Zugehörigkeit. Klingt das für euch stimmig?",
                3 => "Dein Kind sucht mit seinem Humor echte Verbindung. Würdige zuerst seine Fröhlichkeit. Welches Bedürfnis nach Zugehörigkeit spürst du dahinter? Und willst du morgen mit der Lehrkraft reden?",
                _ => "Das ist ein wunderbarer, liebevoller Blick auf dein Kind für heute Abend. Du begleitest es mit viel Herz. Möchtest du morgen direkt etwas ausprobieren?"
            };
        });

        using var factory = _baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IEmbeddingGenerator<string, Embedding<float>>>();
                services.RemoveAll<IChatClient>();

                services.AddSingleton<IEmbeddingGenerator<string, Embedding<float>>>(fakeEmbeddings);
                services.AddSingleton<IChatClient>(fakeChat);
            }));

        using HttpClient client = factory.CreateClient();

        // Verify /api/sessions/status reports AI active with injected IChatClient
        CoachingStatusResponse? status = await client.GetFromJsonAsync<CoachingStatusResponse>($"{SessionsRoutes.Base}{SessionsRoutes.Status}");
        status.ShouldNotBeNull();
        status.IsAiActive.ShouldBeTrue();
        status.ActiveModeLabel.ShouldBe(GetStatusHandler.AiModeLabel);
        status.ChatModel.ShouldNotBeNullOrWhiteSpace();

        PedagogyChunk target = TestChunks.Create(
            id: "ai-flow-klassenclown",
            topic: "Klassenclown als Stärke",
            minAgeYears: 6,
            maxAgeYears: 10,
            tags: ["humor", "klassenclown"],
            situationTriggers: ["Im Unterricht bringt mein Kind alle zum Lachen."],
            coreConcept: "AI-TARGET-CORE-CONCEPT",
            reframingPerspective: "AI-TARGET-REFRAMING");

        PedagogyChunk distractor1 = TestChunks.ToothbrushingDistractor("ai-dist-1");
        PedagogyChunk distractor2 = TestChunks.HomeworkDistractor("ai-dist-2");

        HttpResponseMessage upload = await client.PostAsJsonAsync(
            "/api/chunks/batch",
            new[] { distractor1, distractor2, target });
        upload.StatusCode.ShouldBe(HttpStatusCode.OK);

        // Act - Start session (age 8)
        HttpResponseMessage startResp = await client.PostAsJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(ChildAgeYears: 8));
        startResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        StartSessionResponse? start = await startResp.Content.ReadFromJsonAsync<StartSessionResponse>();
        start.ShouldNotBeNull();

        // Turn 1: CollectingContext -> HypothesisFallback (zero lexical overlap: "Kaspertheater")
        ApiChatResponse turn1 = await SendChatAsync(client, start.SessionId, "Heute gab es wieder nur Kaspertheater.");
        turn1.State.ShouldBe(SessionState.HypothesisFallback);
        turn1.UsedOfflineFallback.ShouldBeFalse();
        turn1.ModelUsed.ShouldNotBeNullOrWhiteSpace();
        turn1.AssistantMessage.Count(c => c == '?').ShouldBe(1);
        turn1.AssistantMessage.ShouldNotContain("Und wie lange geht das schon so?");

        // Turn 2: HypothesisFallback -> DeliveringImpulse (hybrid search ALREADY grounds the hypothesis!)
        ApiChatResponse turn2 = await SendChatAsync(client, start.SessionId, "Das zehrt an meinen Nerven.");
        turn2.State.ShouldBe(SessionState.DeliveringImpulse);
        turn2.UsedOfflineFallback.ShouldBeFalse();
        turn2.ModelUsed.ShouldNotBeNullOrWhiteSpace();
        turn2.AssistantMessage.Count(c => c == '?').ShouldBe(1);

        string turn2Prompt = string.Join("\n", fakeChat.CallHistory[1].Select(m => m.Text));
        turn2Prompt.ShouldContain("AI-TARGET-CORE-CONCEPT");
        turn2Prompt.ShouldContain("AI-TARGET-REFRAMING");
        turn2Prompt.ShouldNotContain("DISTRAKTOR");

        // Turn 3: DeliveringImpulse -> Reflecting (stores RetrievedChunkIds and enforces 1 question)
        ApiChatResponse turn3 = await SendChatAsync(client, start.SessionId, "Ja, genau.");
        turn3.State.ShouldBe(SessionState.Reflecting);
        turn3.UsedOfflineFallback.ShouldBeFalse();
        turn3.ModelUsed.ShouldNotBeNullOrWhiteSpace();
        turn3.AssistantMessage.ShouldContain("Dein Kind sucht mit seinem Humor echte Verbindung.");
        turn3.AssistantMessage.Count(c => c == '?').ShouldBe(1);
        turn3.AssistantMessage.ShouldNotContain("Und willst du morgen mit der Lehrkraft reden?");

        string turn3Prompt = string.Join("\n", fakeChat.CallHistory[2].Select(m => m.Text));
        turn3Prompt.ShouldContain("AI-TARGET-CORE-CONCEPT");
        turn3Prompt.ShouldNotContain("DISTRAKTOR");

        ISessionStore sessionStore = factory.Services.GetRequiredService<ISessionStore>();
        ReflectionSession? persistedAfterTurn3 = await sessionStore.GetSessionAsync(start.SessionId);
        persistedAfterTurn3.ShouldNotBeNull();
        persistedAfterTurn3.RetrievedChunkIds.ShouldContain(target.Id);
        persistedAfterTurn3.RetrievedChunkIds.ShouldNotContain(distractor1.Id);
        persistedAfterTurn3.RetrievedChunkIds.ShouldNotContain(distractor2.Id);

        // Turn 4: Reflecting -> AwaitingFeedback (strips accidental trailing question from LLM!)
        ApiChatResponse turn4 = await SendChatAsync(client, start.SessionId, "Es möchte wohl einfach dazugehören und Freude teilen.");
        turn4.State.ShouldBe(SessionState.AwaitingFeedback);
        turn4.UsedOfflineFallback.ShouldBeFalse();
        turn4.ModelUsed.ShouldNotBeNullOrWhiteSpace();
        turn4.AssistantMessage.ShouldContain("Du begleitest es mit viel Herz.");
        turn4.AssistantMessage.ShouldNotContain("Möchtest du morgen direkt etwas ausprobieren?");
        SingleQuestionGuardrail.ContainsQuestion(turn4.AssistantMessage).ShouldBeFalse();
    }

    [Fact]
    public async Task ChatFlow_WhenChatClientFailsWith503_ReturnsOkWithUsedOfflineFallbackTrue()
    {
        // Arrange
        using AiRagEngineTests.ThrowingChatClient throwingChat = new("Simulated HTTP 503 Service Unavailable");

        using var factory = _baseFactory.WithWebHostBuilder(builder =>
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IChatClient>();
                services.AddSingleton<IChatClient>(throwingChat);
            }));

        using HttpClient client = factory.CreateClient();

        PedagogyChunk target = TestChunks.Create(
            id: "ai-outage-anziehen",
            topic: "Anziehen ohne Machtkampf",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["anziehen", "jacke", "autonomiephase"],
            situationTriggers: ["Morgens beim Anziehen wirft mein Kind die Jacke weg."],
            coreConcept: "OUTAGE-TARGET-CONCEPT",
            reframingPerspective: "OUTAGE-TARGET-PERSPEKTIVE: Dein Kind möchte selbstwirksam sein.",
            actionableIdeas: ["OUTAGE-TARGET-IMPULS: Biete zwei Jacken zur Auswahl an."],
            reflectionQuestion: "OUTAGE-TARGET-FRAGE: Wo darf dein Kind morgen wählen?");

        PedagogyChunk distractor1 = TestChunks.ToothbrushingDistractor("outage-dist-1");
        PedagogyChunk distractor2 = TestChunks.HomeworkDistractor("outage-dist-2");

        HttpResponseMessage upload = await client.PostAsJsonAsync(
            "/api/chunks/batch",
            new[] { distractor1, distractor2, target });
        upload.StatusCode.ShouldBe(HttpStatusCode.OK);

        HttpResponseMessage startResp = await client.PostAsJsonAsync(
            "/api/sessions/start",
            new StartSessionRequest(ChildAgeYears: 3));
        startResp.StatusCode.ShouldBe(HttpStatusCode.OK);
        StartSessionResponse? start = await startResp.Content.ReadFromJsonAsync<StartSessionResponse>();
        start.ShouldNotBeNull();

        // Act & Assert: All 4 turns return 200 OK (never 500) and transparently flag UsedOfflineFallback = true
        ApiChatResponse turn1 = await SendChatAsync(client, start.SessionId, "Morgens beim Anziehen wirft mein Kind die Jacke weg.");
        turn1.State.ShouldBe(SessionState.HypothesisFallback);
        turn1.UsedOfflineFallback.ShouldBeTrue();
        turn1.ModelUsed.ShouldBeNull();

        ApiChatResponse turn2 = await SendChatAsync(client, start.SessionId, "Der Zeitdruck macht mich wahnsinnig.");
        turn2.State.ShouldBe(SessionState.DeliveringImpulse);
        turn2.UsedOfflineFallback.ShouldBeTrue();
        turn2.ModelUsed.ShouldBeNull();
        turn2.AssistantMessage.ShouldContain("OUTAGE-TARGET-PERSPEKTIVE");
        turn2.AssistantMessage.ShouldNotContain("DISTRAKTOR");

        ApiChatResponse turn3 = await SendChatAsync(client, start.SessionId, "Nein, eigentlich war es nicht nur der Zeitdruck.");
        turn3.State.ShouldBe(SessionState.Reflecting);
        turn3.UsedOfflineFallback.ShouldBeTrue();
        turn3.ModelUsed.ShouldBeNull();
        turn3.AssistantMessage.ShouldContain("OUTAGE-TARGET-PERSPEKTIVE");
        turn3.AssistantMessage.ShouldContain("OUTAGE-TARGET-IMPULS");
        turn3.AssistantMessage.ShouldContain("OUTAGE-TARGET-FRAGE");
        turn3.AssistantMessage.ShouldNotContain("- Perspektivwechsel:");
        turn3.AssistantMessage.ShouldNotContain("DISTRAKTOR");

        ApiChatResponse turn4 = await SendChatAsync(client, start.SessionId, "Ich nehme mir morgen fünf Minuten mehr Puffer.");
        turn4.State.ShouldBe(SessionState.AwaitingFeedback);
        turn4.UsedOfflineFallback.ShouldBeTrue();
        turn4.ModelUsed.ShouldBeNull();
        SingleQuestionGuardrail.ContainsQuestion(turn4.AssistantMessage).ShouldBeFalse();
    }

    private static async Task<ApiChatResponse> SendChatAsync(HttpClient client, Guid sessionId, string message)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/sessions/{sessionId}/chat",
            new ChatRequest(message));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ApiChatResponse? body = await response.Content.ReadFromJsonAsync<ApiChatResponse>();
        body.ShouldNotBeNull();
        return body;
    }
}
