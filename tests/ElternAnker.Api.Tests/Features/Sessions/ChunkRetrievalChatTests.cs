using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Infrastructure.Domain;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class ChunkRetrievalChatTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task ChatFlow_DeliversImpulseFromNewlyUploadedChunk()
    {
        // 1. Upload a custom pedagogy chunk
        PedagogyChunk customChunk = new(
            Id: "chunk-zahnmonster-custom",
            Topic: "Zähneputzen mit Zahnmonstern",
            AgeRange: "2-6",
            CoreConcept: "Spielerische Kooperation",
            ReframingPerspective: "Zähneputzen als fantasievolles Abenteuer statt Machtkampf.",
            ActionableIdeas: ["Kleine Zahnmonster mit der Zahnbürste wegjagen"],
            ReflectionQuestion: "Welches Spiel könnte heute Abend beim Putzen für Lachen sorgen?");

        HttpResponseMessage uploadResponse = await _client.PostAsJsonAsync("/api/chunks", customChunk);
        uploadResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 2. Start session
        HttpResponseMessage startResponse = await _client.PostAsJsonAsync("/api/sessions/start", new StartSessionRequest());
        startResponse.StatusCode.ShouldBe(HttpStatusCode.OK);
        StartSessionResponse? startBody = await startResponse.Content.ReadFromJsonAsync<StartSessionResponse>();
        startBody.ShouldNotBeNull();

        // 3. Turn 1: User brings up problem (CollectingContext -> HypothesisFallback)
        ChatRequest turn1Request = new("Mein Sohn weint und schreit jeden Abend beim Zähneputzen.");
        HttpResponseMessage turn1Response = await _client.PostAsJsonAsync($"/api/sessions/{startBody.SessionId}/chat", turn1Request);
        turn1Response.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 4. Turn 2: User responds (HypothesisFallback -> DeliveringImpulse)
        ChatRequest turn2Request = new("Ja genau, das Zähneputzen ist jeden Abend ein riesiges Drama.");
        HttpResponseMessage turn2Response = await _client.PostAsJsonAsync($"/api/sessions/{startBody.SessionId}/chat", turn2Request);
        turn2Response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ChatResponse? turn2Body = await turn2Response.Content.ReadFromJsonAsync<ChatResponse>();
        turn2Body.ShouldNotBeNull();
        turn2Body.State.ShouldBe(SessionState.DeliveringImpulse);

        // 5. Turn 3: User requests impulse (DeliveringImpulse -> AwaitingFeedback)
        ChatRequest turn3Request = new("Ich brauche einen guten Rat.");
        HttpResponseMessage turn3Response = await _client.PostAsJsonAsync($"/api/sessions/{startBody.SessionId}/chat", turn3Request);
        turn3Response.StatusCode.ShouldBe(HttpStatusCode.OK);

        ChatResponse? turn3Body = await turn3Response.Content.ReadFromJsonAsync<ChatResponse>();
        turn3Body.ShouldNotBeNull();
        turn3Body.State.ShouldBe(SessionState.AwaitingFeedback);

        // 6. Assert: The impulse in AssistantMessage must be retrieved from our uploaded chunk!
        turn3Body.AssistantMessage.ShouldContain("Zähneputzen als fantasievolles Abenteuer statt Machtkampf");
        turn3Body.AssistantMessage.ShouldContain("Kleine Zahnmonster mit der Zahnbürste wegjagen");
    }
}
