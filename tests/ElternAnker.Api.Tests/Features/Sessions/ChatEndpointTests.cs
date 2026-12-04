using System.Net;
using System.Net.Http.Json;
using ElternAnker.Api.Features.Sessions;
using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Rag;
using Microsoft.Extensions.DependencyInjection;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class ChatEndpointTests(ElternAnkerApiFactory factory)
    : IClassFixture<ElternAnkerApiFactory>
{
    private const string StartUrl = $"{SessionsRoutes.Base}{SessionsRoutes.Start}";
    private const string ProblemJsonMediaType = "application/problem+json";

    private readonly ElternAnkerApiFactory _factory = factory;
    private readonly HttpClient _client = factory.CreateClient();

    [Fact]
    public async Task Post_Chat_WithUnknownSession_ReturnsNotFound()
    {
        // Arrange
        Guid unknownSessionId = Guid.NewGuid();
        ChatRequest chatRequest = new("Hallo?");

        // Act
        HttpResponseMessage response = await _client.PostAsJsonAsync(
            $"{SessionsRoutes.Base}/{unknownSessionId}/chat",
            chatRequest);

        // Assert
        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
        response.Content.Headers.ContentType?.MediaType.ShouldBe(ProblemJsonMediaType);
    }

    [Fact]
    public async Task ChatFlow_WhenProblemOnlyMentionedInTurn1_GroundsTurn2AndTurn3AndClosesTurn4WithoutQuestion()
    {
        // 1. Upload target chunk + two distractors
        PedagogyChunk targetChunk = TestChunks.Create(
            id: "zahnmonster-kontext-test",
            topic: "Zähneputzen mit Zahnmonstern",
            minAgeYears: 2,
            maxAgeYears: 6,
            tags: ["zähneputzen", "zahnbürste", "kooperation"],
            situationTriggers: ["Mein Kind weint und schreit jeden Abend beim Zähneputzen."],
            coreConcept: "Spielerische Kooperation löst Druck bei körpernahen Routinen.",
            reframingPerspective: "Zähneputzen als fantasievolles Abenteuer statt Machtkampf.",
            actionableIdeas: ["Kleine Zahnmonster mit der Zahnbürste wegjagen"],
            reflectionQuestion: "Welches Spiel könnte heute Abend beim Putzen für Lachen sorgen?");

        PedagogyChunk distractorHomework = TestChunks.HomeworkDistractor("distraktor-hausaufgaben-turn1");
        PedagogyChunk distractorBedtime = TestChunks.Create(
            id: "distraktor-einschlafen-turn1",
            topic: "Einschlafbegleitung am Abend",
            minAgeYears: 1,
            maxAgeYears: 5,
            tags: ["einschlafen", "schlaf", "bett"],
            situationTriggers: ["Mein Kind will abends einfach nicht alleine einschlafen."],
            reframingPerspective: "DISTRAKTOR-SCHLAF: Nähebedürfnis vor dem Schlafen.");

        HttpResponseMessage uploadResponse = await _client.PostAsJsonAsync(
            "/api/chunks/batch",
            new[] { distractorHomework, distractorBedtime, targetChunk });
        uploadResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 2. Start session with child age 4
        StartSessionResponse startBody = await StartSessionAsync(childAgeYears: 4);

        // 3. Turn 1: Problem + trigger mentioned ONLY here
        ChatResponse turn1 = await SendChatAsync(startBody.SessionId, "Mein Kind weint und schreit jeden Abend beim Zähneputzen.");
        turn1.SessionId.ShouldBe(startBody.SessionId);
        turn1.State.ShouldBe(SessionState.HypothesisFallback);
        turn1.AssistantMessage.ShouldNotBeNullOrWhiteSpace();

        // 4. Turn 2: Generic emotional response -> grounded hypothesis already uses target chunk (not distractors)
        ChatResponse turn2 = await SendChatAsync(startBody.SessionId, "Am meisten belastet mich, dass ich danach so erschöpft bin.");
        turn2.State.ShouldBe(SessionState.DeliveringImpulse);
        turn2.AssistantMessage.ShouldContain("Zähneputzen als fantasievolles Abenteuer statt Machtkampf");
        turn2.AssistantMessage.ShouldNotContain("DISTRAKTOR");
        SingleQuestionGuardrail.ContainsQuestion(turn2.AssistantMessage).ShouldBeTrue();

        // 5. Turn 3: Short confirmation -> impulse delivered, transitions to Reflecting, persists RetrievedChunkIds
        ChatResponse turn3 = await SendChatAsync(startBody.SessionId, "Ja, das stimmt genau.");
        turn3.State.ShouldBe(SessionState.Reflecting);
        turn3.UsedOfflineFallback.ShouldBeTrue();
        turn3.ModelUsed.ShouldBeNull();
        turn3.AssistantMessage.ShouldContain("Zähneputzen als fantasievolles Abenteuer statt Machtkampf");
        turn3.AssistantMessage.ShouldContain("Kleine Zahnmonster mit der Zahnbürste wegjagen");
        turn3.AssistantMessage.ShouldNotContain("- Perspektivwechsel:");
        turn3.AssistantMessage.ShouldNotContain("DISTRAKTOR");
        SingleQuestionGuardrail.ContainsQuestion(turn3.AssistantMessage).ShouldBeTrue();

        ISessionStore sessionStore = _factory.Services.GetRequiredService<ISessionStore>();
        ReflectionSession? afterTurn3 = await sessionStore.GetSessionAsync(startBody.SessionId);
        afterTurn3.ShouldNotBeNull();
        afterTurn3.RetrievedChunkIds.ShouldContain(targetChunk.Id);
        afterTurn3.RetrievedChunkIds.ShouldNotContain(distractorHomework.Id);
        afterTurn3.RetrievedChunkIds.ShouldNotContain(distractorBedtime.Id);

        // 6. Turn 4: Parent answers reflection question -> warm closing without any question
        ChatResponse turn4 = await SendChatAsync(startBody.SessionId, "Wir könnten morgen gemeinsam Zahnmonster zählen.");
        turn4.State.ShouldBe(SessionState.AwaitingFeedback);
        SingleQuestionGuardrail.ContainsQuestion(turn4.AssistantMessage).ShouldBeFalse();
    }

    [Fact]
    public async Task ChatFlow_WithIdenticalWording_SelectsChunkMatchingSessionChildAge()
    {
        // 1. Upload two chunks with identical wording for different age bands + distractor
        PedagogyChunk toddlerChunk = TestChunks.Create(
            id: "aufraeumwut-kleinkind",
            topic: "Wutausbruch beim Aufräumen begleiten",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["aufräumen", "wutanfall", "überforderung"],
            situationTriggers: ["Immer wenn wir Spielsachen wegräumen sollen, gibt es riesiges Geschrei."],
            coreConcept: "Kleinkinder brauchen gemeinsame Begleitung beim Aufräumen.",
            reframingPerspective: "KLEINKIND-IMPULS: Dein Kleinkind ist von der Menge an Spielsachen schlicht überfordert.",
            actionableIdeas: ["Räumt gemeinsam nach Farben auf: 'Du suchst alle blauen Bausteine!'"],
            reflectionQuestion: "Welches kleine Spiel könnte das Aufräumen leichter machen?");

        PedagogyChunk schoolChildChunk = TestChunks.Create(
            id: "aufraeumwut-schulkind",
            topic: "Wutausbruch beim Aufräumen begleiten",
            minAgeYears: 7,
            maxAgeYears: 11,
            tags: ["aufräumen", "wutanfall", "überforderung"],
            situationTriggers: ["Immer wenn wir Spielsachen wegräumen sollen, gibt es riesiges Geschrei."],
            coreConcept: "Schulkinder reagieren auf gefühlte Bevormundung mit Widerstand.",
            reframingPerspective: "SCHULKIND-IMPULS: Dein Schulkind wünscht sich Mitbestimmung über Zeitpunkt und Ordnung.",
            actionableIdeas: ["Vereinbart gemeinsam ein fixes Aufräum-Zeitfenster vor dem Abendessen."],
            reflectionQuestion: "Wo kann dein Kind beim Aufräumen selbst Verantwortung übernehmen?");

        PedagogyChunk distractor = TestChunks.ToothbrushingDistractor("distraktor-zaehne-alterstest");

        HttpResponseMessage uploadResponse = await _client.PostAsJsonAsync(
            "/api/chunks/batch",
            new[] { distractor, schoolChildChunk, toddlerChunk });
        uploadResponse.StatusCode.ShouldBe(HttpStatusCode.OK);

        // 2. Run identical conversation for a 3-year-old
        StartSessionResponse toddlerSession = await StartSessionAsync(childAgeYears: 3);
        await SendChatAsync(toddlerSession.SessionId, "Immer wenn wir Spielsachen wegräumen sollen, gibt es riesiges Geschrei und Wutanfall.");
        await SendChatAsync(toddlerSession.SessionId, "Ich bin dann selbst völlig genervt.");
        ChatResponse toddlerImpulse = await SendChatAsync(toddlerSession.SessionId, "Ja, total.");

        // 3. Run identical conversation for a 9-year-old
        StartSessionResponse schoolSession = await StartSessionAsync(childAgeYears: 9);
        await SendChatAsync(schoolSession.SessionId, "Immer wenn wir Spielsachen wegräumen sollen, gibt es riesiges Geschrei und Wutanfall.");
        await SendChatAsync(schoolSession.SessionId, "Ich bin dann selbst völlig genervt.");
        ChatResponse schoolImpulse = await SendChatAsync(schoolSession.SessionId, "Ja, total.");

        // 4. Assert each session received the age-appropriate chunk and transitioned to Reflecting
        toddlerImpulse.State.ShouldBe(SessionState.Reflecting);
        toddlerImpulse.AssistantMessage.ShouldContain("KLEINKIND-IMPULS");
        toddlerImpulse.AssistantMessage.ShouldNotContain("SCHULKIND-IMPULS");
        toddlerImpulse.AssistantMessage.ShouldNotContain("DISTRAKTOR");

        schoolImpulse.State.ShouldBe(SessionState.Reflecting);
        schoolImpulse.AssistantMessage.ShouldContain("SCHULKIND-IMPULS");
        schoolImpulse.AssistantMessage.ShouldNotContain("KLEINKIND-IMPULS");
        schoolImpulse.AssistantMessage.ShouldNotContain("DISTRAKTOR");
    }

    private async Task<StartSessionResponse> StartSessionAsync(int childAgeYears)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync(
            StartUrl,
            new StartSessionRequest(ChildId: null, ChildAgeYears: childAgeYears));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        StartSessionResponse? body = await response.Content.ReadFromJsonAsync<StartSessionResponse>();
        body.ShouldNotBeNull();
        return body;
    }

    private async Task<ChatResponse> SendChatAsync(Guid sessionId, string message)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync(
            $"{SessionsRoutes.Base}/{sessionId}/chat",
            new ChatRequest(message));
        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        ChatResponse? body = await response.Content.ReadFromJsonAsync<ChatResponse>();
        body.ShouldNotBeNull();
        return body;
    }
}
