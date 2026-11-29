using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Ai;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Rag;
using Microsoft.Extensions.AI;
using Shouldly;
using Xunit;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using DomainChatMessage = ElternAnker.Infrastructure.Domain.ChatMessage;

namespace ElternAnker.Api.Tests.Infrastructure;

public sealed class AiRagEngineTests
{
    [Fact]
    public async Task GenerateImpulseAsync_SendsOnlyCoachingFieldsAndReturnsResponse()
    {
        // Arrange
        const string expectedResponse = "Dein Kind sucht über Humor Nähe. Würdige zuerst seine Herzlichkeit. Welches Bedürfnis könnte dahinterstecken?";
        using FakeChatClient fakeChat = new(expectedResponse);
        AiRagEngine engine = new(fakeChat);

        PedagogyChunk chunk = TestChunks.Create(
            id: "geheimer-retrieval-slug",
            topic: "EXKLUSIVER-RETRIEVAL-TITEL",
            minAgeYears: 6,
            maxAgeYears: 10,
            tags: ["exklusives-retrieval-tag"],
            situationTriggers: ["EXKLUSIVER-RETRIEVAL-TRIGGER-SATZ"],
            coreConcept: "COACHING-KONZEPT: Humor dient als Bindungsbrücke.",
            reframingPerspective: "COACHING-PERSPEKTIVE: Dein Kind möchte dazugehören.",
            actionableIdeas: ["COACHING-IMPULS: Würdige den Witz zuerst."],
            reflectionQuestion: "COACHING-FRAGE: Welches Bedürfnis steckt dahinter?");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory:
            [
                new DomainChatMessage(ChatRoles.User, "Mein 8-jähriges Kind kaspert im Unterricht herum.", DateTimeOffset.UtcNow)
            ],
            ChildAgeYears: 8);

        // Act
        string impulse = await engine.GenerateImpulseAsync(session, [chunk]);

        // Assert
        impulse.ShouldBe(expectedResponse);
        fakeChat.LastMessages.ShouldNotBeEmpty();

        string combinedPrompt = string.Join("\n", fakeChat.LastMessages.Select(m => m.Text));
        combinedPrompt.ShouldContain("COACHING-KONZEPT");
        combinedPrompt.ShouldContain("COACHING-PERSPEKTIVE");
        combinedPrompt.ShouldContain("COACHING-IMPULS");
        combinedPrompt.ShouldContain("COACHING-FRAGE");
        combinedPrompt.ShouldContain("8");
        combinedPrompt.ShouldContain("kaspert im Unterricht");

        // Retrieval metadata must NOT leak into the coaching prompt
        combinedPrompt.ShouldNotContain("geheimer-retrieval-slug");
        combinedPrompt.ShouldNotContain("EXKLUSIVER-RETRIEVAL-TITEL");
        combinedPrompt.ShouldNotContain("exklusives-retrieval-tag");
        combinedPrompt.ShouldNotContain("EXKLUSIVER-RETRIEVAL-TRIGGER-SATZ");
    }

    [Fact]
    public async Task GenerateImpulseAsync_WhenModelReturnsTwoQuestions_EnforcesSingleQuestionGuardrail()
    {
        // Arrange
        const string twoQuestionResponse =
            "Du begleitest dein Kind mit viel Herz. Welches Bedürfnis könnte hinter dem Verhalten stecken? Und was möchtest du morgen ausprobieren?";
        using FakeChatClient fakeChat = new(twoQuestionResponse);
        AiRagEngine engine = new(fakeChat);

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Abends war es schwer.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 4);

        // Act
        string impulse = await engine.GenerateImpulseAsync(session, [TestChunks.ToothbrushingDistractor()]);

        // Assert
        impulse.Count(c => c == '?').ShouldBe(1);
        impulse.ShouldContain("Welches Bedürfnis könnte hinter dem Verhalten stecken?");
        impulse.ShouldNotContain("Und was möchtest du morgen ausprobieren?");
    }

    [Fact]
    public void SingleQuestionGuardrail_WithRhetoricalOpeningAndClosingQuestion_PreservesCoachingBody()
    {
        // Arrange
        const string input = "Kennst du das Gefühl? Dein Kind sucht Nähe und Sicherheit. Was bräuchte dein Kind heute Abend?";

        // Act
        string sanitized = SingleQuestionGuardrail.Enforce(input);

        // Assert
        sanitized.Count(c => c == '?').ShouldBe(1);
        sanitized.ShouldContain("Dein Kind sucht Nähe und Sicherheit.");
        sanitized.ShouldEndWith("Was bräuchte dein Kind heute Abend?");
    }

    [Fact]
    public void AiOptions_DefaultIsNotConfiguredAndValidatesCleanly()
    {
        AiOptions defaults = new();
        defaults.IsConfigured.ShouldBeFalse();
        AiOptions.IsValid(defaults).ShouldBeTrue();

        AiOptions invalidEndpoint = new() { Endpoint = "not-a-valid-uri" };
        AiOptions.IsValid(invalidEndpoint).ShouldBeFalse();
    }

    internal sealed class FakeChatClient(string responseText) : IChatClient
    {
        private readonly string _responseText = responseText;

        public IReadOnlyList<AiChatMessage> LastMessages { get; private set; } = [];

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            LastMessages = messages.ToList();
            return Task.FromResult(new ChatResponse(new AiChatMessage(ChatRole.Assistant, _responseText)));
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) => null;

        public void Dispose()
        {
        }
    }
}
