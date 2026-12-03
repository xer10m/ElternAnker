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
    public async Task GenerateClarifyingQuestionAsync_EnforcesSingleQuestionAndAppendsFallbackWhenMissing()
    {
        // Arrange
        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.CollectingContext,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Morgens gab es Geschrei wegen der Schuhe.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 4);

        // Case 1: Model asks two questions -> second is stripped and context was passed in prompt
        using FakeChatClient twoQuestionsChat = new("Das klingt nach einem anstrengenden Morgen. Welcher Moment war am schwersten? Und was hat dein Kind danach gesagt?");
        string stripped = await new AiRagEngine(twoQuestionsChat).GenerateClarifyingQuestionAsync(session);

        stripped.Count(c => c == '?').ShouldBe(1);
        stripped.ShouldContain("Welcher Moment war am schwersten?");
        stripped.ShouldNotContain("Und was hat dein Kind danach gesagt?");
        string.Join("\n", twoQuestionsChat.LastMessages.Select(m => m.Text)).ShouldContain("Geschrei wegen der Schuhe");

        // Case 2: Model omits question -> safe fallback clarifying question is appended
        using FakeChatClient noQuestionChat = new("Das klingt wirklich kräftezehrend nach so einem langen Tag.");
        string withFallback = await new AiRagEngine(noQuestionChat).GenerateClarifyingQuestionAsync(session);

        SingleQuestionGuardrail.ContainsQuestion(withFallback).ShouldBeTrue();
        withFallback.Count(c => c == '?').ShouldBe(1);
    }

    [Fact]
    public async Task GenerateHypothesisAsync_SendsOnlyCoachingFieldsAndEnforcesSingleConfirmationQuestion()
    {
        // Arrange
        const string modelOutput = "Hinter dem Widerstand könnte das Bedürfnis nach Selbstbestimmung stehen. Klingt das für dich stimmig? Oder siehst du etwas anderes?";
        using FakeChatClient fakeChat = new(modelOutput);
        AiRagEngine engine = new(fakeChat);

        PedagogyChunk target = TestChunks.Create(
            id: "geheimer-hypothesen-slug",
            topic: "EXKLUSIVER-HYPOTHESEN-TITEL",
            tags: ["exklusives-hypothesen-tag"],
            situationTriggers: ["EXKLUSIVER-HYPOTHESEN-TRIGGER"],
            coreConcept: "HYPOTHESE-KONZEPT: Autonomiebedürfnis bei Übergängen.",
            reframingPerspective: "HYPOTHESE-PERSPEKTIVE: Dein Kind kämpft für Selbstwirksamkeit.");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.HypothesisFallback,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Beim Anziehen blockiert mein Kind komplett.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        string hypothesis = await engine.GenerateHypothesisAsync(session, [target]);

        // Assert
        hypothesis.Count(c => c == '?').ShouldBe(1);
        hypothesis.ShouldContain("Klingt das für dich stimmig?");
        hypothesis.ShouldNotContain("Oder siehst du etwas anderes?");

        string combinedPrompt = string.Join("\n", fakeChat.LastMessages.Select(m => m.Text));
        combinedPrompt.ShouldContain("HYPOTHESE-KONZEPT");
        combinedPrompt.ShouldContain("HYPOTHESE-PERSPEKTIVE");
        combinedPrompt.ShouldNotContain("geheimer-hypothesen-slug");
        combinedPrompt.ShouldNotContain("EXKLUSIVER-HYPOTHESEN-TITEL");
        combinedPrompt.ShouldNotContain("exklusives-hypothesen-tag");
        combinedPrompt.ShouldNotContain("EXKLUSIVER-HYPOTHESEN-TRIGGER");
    }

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
    public async Task GenerateClosingAsync_StripsAnyUnquotedQuestionForCleanEndOfDay()
    {
        // Arrange
        using FakeChatClient fakeChat = new("Schön, dass du das so klar siehst. Du schenkst deinem Kind echten Halt. Wie fühlst du dich jetzt?");
        AiRagEngine engine = new(fakeChat);

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.Reflecting,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Ich möchte morgen ruhiger bleiben.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 4);

        // Act
        string closing = await engine.GenerateClosingAsync(session);

        // Assert
        SingleQuestionGuardrail.ContainsQuestion(closing).ShouldBeFalse();
        closing.ShouldContain("Du schenkst deinem Kind echten Halt.");
        closing.ShouldNotContain("Wie fühlst du dich jetzt?");
    }

    [Fact]
    public void SingleQuestionGuardrail_Enforce_LimitsParentQuestionsWhilePreservingBodyAndQuotes()
    {
        // Rhetorical opening question + coaching body + closing reflection question
        const string rhetoricalOpening = "Kennst du das Gefühl? Dein Kind sucht Nähe und Sicherheit. Was bräuchte dein Kind heute Abend?";
        string sanitizedRhetorical = SingleQuestionGuardrail.Enforce(rhetoricalOpening);
        sanitizedRhetorical.Count(c => c == '?').ShouldBe(1);
        sanitizedRhetorical.ShouldContain("Dein Kind sucht Nähe und Sicherheit.");
        sanitizedRhetorical.ShouldEndWith("Was bräuchte dein Kind heute Abend?");

        // Flowing LLM prose with German typographic quotes and closing reflection question
        const string germanQuotes =
            "Dein Kind übt Selbstwirksamkeit. Sag ihm ruhig: „Möchtest du zuerst die Socken oder die Hose anziehen?“ Wo könnte dein Kind morgen früh selbst entscheiden?";
        SingleQuestionGuardrail.Enforce(germanQuotes).ShouldBe(germanQuotes);

        // Single-quoted example sentence as produced by StubRagEngine + sample-chunks.json
        const string singleQuotes =
            "Reflexionsimpuls:\n- Perspektivwechsel: Dein Kind übt Autonomie.\n- Konkreter Impuls: Biete zwei Optionen an: 'Möchtest du zuerst die Socken oder die Hose anziehen?'\n- Frage zur Reflexion: Wo könnte dein Kind morgen selbst entscheiden?";
        SingleQuestionGuardrail.Enforce(singleQuotes).ShouldBe(singleQuotes);

        // Quoted example question + TWO unquoted parent questions (second parent question stripped, quote preserved)
        const string quotedPlusTwoParentQuestions =
            "Sag deinem Kind: 'Magst du kurz auf meinen Schoß?' Was hat dich heute am meisten gestresst? Und was willst du morgen ändern?";
        string sanitizedStacked = SingleQuestionGuardrail.Enforce(quotedPlusTwoParentQuestions);
        sanitizedStacked.ShouldContain("'Magst du kurz auf meinen Schoß?'");
        sanitizedStacked.ShouldEndWith("Was hat dich heute am meisten gestresst?");
        sanitizedStacked.ShouldNotContain("Und was willst du morgen ändern?");

        // Apostrophe contraction ('geht's') must not be misread as an unclosed quote
        SingleQuestionGuardrail.Enforce("Wie geht's dir gerade damit? Und was nimmst du dir für morgen vor?")
            .ShouldBe("Wie geht's dir gerade damit?");

        // ContainsQuestion ignores purely quoted child example sentences
        SingleQuestionGuardrail.ContainsQuestion("Sag ihm ruhig: 'Wollen wir die Schuhe holen?'").ShouldBeFalse();
        SingleQuestionGuardrail.ContainsQuestion(germanQuotes).ShouldBeTrue();
    }

    [Fact]
    public void SingleQuestionGuardrail_StripQuestions_RemovesUnquotedQuestionsAndPreservesQuotes()
    {
        // Trailing question after statement -> stripped cleanly
        string trailing = SingleQuestionGuardrail.StripQuestions(
            "Du begleitest dein Kind mit viel Liebe. Möchtest du morgen etwas ändern?");
        trailing.ShouldBe("Du begleitest dein Kind mit viel Liebe.");
        SingleQuestionGuardrail.ContainsQuestion(trailing).ShouldBeFalse();

        // Quoted example sentence inside closing stays intact while trailing parent question is removed
        string withQuote = SingleQuestionGuardrail.StripQuestions(
            "Nimm morgen dein Motto 'Magst du kurz kuscheln?' gerne mit. Klingt das gut?");
        withQuote.ShouldBe("Nimm morgen dein Motto 'Magst du kurz kuscheln?' gerne mit.");
        SingleQuestionGuardrail.ContainsQuestion(withQuote).ShouldBeFalse();

        // Standalone question without prior statement -> neutralized instead of becoming empty
        string standalone = SingleQuestionGuardrail.StripQuestions("Gönnst du dir heute Abend Ruhe?");
        standalone.ShouldBe("Gönnst du dir heute Abend Ruhe.");
        SingleQuestionGuardrail.ContainsQuestion(standalone).ShouldBeFalse();

        // Rhetorical middle question + closing body + trailing question -> preserves body, strips trailing question
        string rhetoricalAndTrailing = SingleQuestionGuardrail.StripQuestions(
            "Toll gemacht. Kennst du das Gefühl? Du begleitest dein Kind mit viel Wärme. Wie fühlst du dich jetzt?");
        rhetoricalAndTrailing.ShouldBe("Toll gemacht. Kennst du das Gefühl. Du begleitest dein Kind mit viel Wärme.");
        SingleQuestionGuardrail.ContainsQuestion(rhetoricalAndTrailing).ShouldBeFalse();
    }

    [Fact]
    public async Task GenerateAllTurns_WhenChatClientThrows_FallsBackToStubSafely()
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
        string turn1 = await engine.GenerateClarifyingQuestionAsync(session);
        string turn2 = await engine.GenerateHypothesisAsync(session, [chunk]);
        string turn3 = await engine.GenerateImpulseAsync(session, [chunk]);
        string turn4 = await engine.GenerateClosingAsync(session);

        // Assert
        SingleQuestionGuardrail.ContainsQuestion(turn1).ShouldBeTrue();
        turn2.ShouldContain("FALLBACK-PERSPEKTIVE");
        SingleQuestionGuardrail.ContainsQuestion(turn2).ShouldBeTrue();
        turn3.ShouldContain("FALLBACK-PERSPEKTIVE");
        turn3.ShouldContain("FALLBACK-IDEE");
        turn3.ShouldContain("FALLBACK-FRAGE");
        turn4.ShouldNotBeNullOrWhiteSpace();
        SingleQuestionGuardrail.ContainsQuestion(turn4).ShouldBeFalse();
    }

    [Fact]
    public void AiOptions_SupportsCloudApiKeyAndLocalEndpointWithoutApiKey()
    {
        // Default uses latest Gemini 4 chat + embedding models and stays in Offline Fallback without ApiKey
        AiOptions defaults = new();
        defaults.ChatModel.ShouldBe("gemini-4-hydrogen");
        defaults.EmbeddingModel.ShouldBe("gemini-embedding-2");
        defaults.IsConfigured.ShouldBeFalse();
        defaults.ResolveApiKey().ShouldBeNull();
        AiOptions.IsValid(defaults).ShouldBeTrue();

        // Cloud Gemini endpoint preconfigured in appsettings.json without ApiKey -> stays in Offline Fallback
        AiOptions geminiWithoutKey = new()
        {
            Endpoint = "https://generativelanguage.googleapis.com/v1beta/openai/",
            ApiKey = ""
        };
        geminiWithoutKey.IsConfigured.ShouldBeFalse();
        geminiWithoutKey.ResolveApiKey().ShouldBeNull();
        AiOptions.IsValid(geminiWithoutKey).ShouldBeTrue();

        // Cloud Gemini endpoint WITH ApiKey -> Configured
        AiOptions geminiWithKey = new()
        {
            Endpoint = "https://generativelanguage.googleapis.com/v1beta/openai/",
            ApiKey = "AIza-test-key"
        };
        geminiWithKey.IsConfigured.ShouldBeTrue();
        geminiWithKey.ResolveApiKey().ShouldBe("AIza-test-key");
        AiOptions.IsValid(geminiWithKey).ShouldBeTrue();

        // Cloud API key without custom endpoint -> Configured
        AiOptions cloud = new() { ApiKey = "sk-test-key" };
        cloud.IsConfigured.ShouldBeTrue();
        cloud.ResolveApiKey().ShouldBe("sk-test-key");
        AiOptions.IsValid(cloud).ShouldBeTrue();

        // Local Ollama loopback endpoint without API key -> Configured with local placeholder credential
        AiOptions localOllama = new() { Endpoint = "http://localhost:11434/v1", ApiKey = "" };
        localOllama.IsConfigured.ShouldBeTrue();
        localOllama.ResolveApiKey().ShouldBe(AiOptions.LocalEndpointPlaceholderApiKey);
        AiOptions.IsValid(localOllama).ShouldBeTrue();

        // Local endpoint with missing model -> Invalid
        AiOptions localMissingModel = new() { Endpoint = "http://localhost:11434/v1", ChatModel = "" };
        AiOptions.IsValid(localMissingModel).ShouldBeFalse();

        // Invalid URI -> Invalid and not configured
        AiOptions invalidEndpoint = new() { Endpoint = "not-a-valid-uri" };
        invalidEndpoint.IsConfigured.ShouldBeFalse();
        AiOptions.IsValid(invalidEndpoint).ShouldBeFalse();
    }

    internal sealed class FakeChatClient : IChatClient
    {
        private readonly Func<IReadOnlyList<AiChatMessage>, string> _responseFactory;
        private readonly List<IReadOnlyList<AiChatMessage>> _callHistory = [];

        public FakeChatClient(string responseText)
            : this(_ => responseText)
        {
        }

        public FakeChatClient(Func<IReadOnlyList<AiChatMessage>, string> responseFactory) =>
            _responseFactory = responseFactory;

        public IReadOnlyList<AiChatMessage> LastMessages =>
            _callHistory.Count > 0 ? _callHistory[^1] : [];

        public IReadOnlyList<IReadOnlyList<AiChatMessage>> CallHistory => _callHistory;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default)
        {
            List<AiChatMessage> list = messages.ToList();
            _callHistory.Add(list);
            string text = _responseFactory(list);
            return Task.FromResult(new ChatResponse(new AiChatMessage(ChatRole.Assistant, text)));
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
