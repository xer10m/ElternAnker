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

        string systemPrompt = fakeChat.LastMessages.First(m => m.Role == ChatRole.System).Text;
        systemPrompt.ShouldContain("Podcasts");
        systemPrompt.ShouldNotContain("Zitate oder");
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
    public void SingleQuestionGuardrail_WithQuotedChildQuestionAndClosingReflectionQuestion_PreservesBoth()
    {
        // Arrange - flowing LLM prose with German typographic quotes and no '.' between quote and final question
        const string germanQuotes =
            "Dein Kind übt Selbstwirksamkeit. Sag ihm ruhig: „Möchtest du zuerst die Socken oder die Hose anziehen?“ Wo könnte dein Kind morgen früh selbst entscheiden?";

        // Single-quoted example sentence as produced by StubRagEngine + sample-chunks.json
        const string singleQuotes =
            "Reflexionsimpuls:\n- Perspektivwechsel: Dein Kind übt Autonomie.\n- Konkreter Impuls: Biete zwei Optionen an: 'Möchtest du zuerst die Socken oder die Hose anziehen?'\n- Frage zur Reflexion: Wo könnte dein Kind morgen selbst entscheiden?";

        // Quoted example question + TWO unquoted parent questions (second parent question must be stripped, quote preserved)
        const string quotedPlusTwoParentQuestions =
            "Sag deinem Kind: 'Magst du kurz auf meinen Schoß?' Was hat dich heute am meisten gestresst? Und was willst du morgen ändern?";

        // Apostrophe contraction ('geht's') must not be misread as an unclosed quote
        const string contractionWithTwoQuestions =
            "Wie geht's dir gerade damit? Und was nimmst du dir für morgen vor?";

        // Act
        string sanitizedGerman = SingleQuestionGuardrail.Enforce(germanQuotes);
        string sanitizedSingle = SingleQuestionGuardrail.Enforce(singleQuotes);
        string sanitizedStacked = SingleQuestionGuardrail.Enforce(quotedPlusTwoParentQuestions);
        string sanitizedContraction = SingleQuestionGuardrail.Enforce(contractionWithTwoQuestions);

        // Assert
        sanitizedGerman.ShouldBe(germanQuotes);
        sanitizedSingle.ShouldBe(singleQuotes);

        sanitizedStacked.ShouldContain("'Magst du kurz auf meinen Schoß?'");
        sanitizedStacked.ShouldEndWith("Was hat dich heute am meisten gestresst?");
        sanitizedStacked.ShouldNotContain("Und was willst du morgen ändern?");

        sanitizedContraction.ShouldBe("Wie geht's dir gerade damit?");

        // ContainsQuestion ignores purely quoted child example sentences so DialogStateMachine still appends a parent question
        SingleQuestionGuardrail.ContainsQuestion("Sag ihm ruhig: 'Wollen wir die Schuhe holen?'").ShouldBeFalse();
        SingleQuestionGuardrail.ContainsQuestion(germanQuotes).ShouldBeTrue();
    }

    [Fact]
    public async Task GenerateImpulseAsync_WhenChatClientThrows_FallsBackToGroundedStubImpulse()
    {
        // Arrange
        using ThrowingChatClient throwingClient = new();
        AiRagEngine engine = new(throwingClient);

        PedagogyChunk chunk = TestChunks.Create(
            id: "fallback-chunk",
            topic: "Autonomie beim Anziehen",
            reframingPerspective: "FALLBACK-PERSPEKTIVE: Dein Kind übt Selbstständigkeit.",
            actionableIdeas: ["FALLBACK-IDEE: Zwei Pullover zur Auswahl geben."],
            reflectionQuestion: "FALLBACK-FRAGE: Wo darf dein Kind morgen wählen?");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Anziehen war schwer.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        string impulse = await engine.GenerateImpulseAsync(session, [chunk]);

        // Assert
        impulse.ShouldContain("FALLBACK-PERSPEKTIVE");
        impulse.ShouldContain("FALLBACK-IDEE");
        impulse.ShouldContain("FALLBACK-FRAGE");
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

    private sealed class ThrowingChatClient : IChatClient
    {
        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromException<ChatResponse>(new HttpRequestException("Simulated 429 rate limit"));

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
