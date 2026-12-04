using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Abstractions;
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
        RagGenerationResult stripped = await new AiRagEngine(twoQuestionsChat, primaryModelName: "gemini-4-hydrogen").GenerateClarifyingQuestionAsync(session);

        stripped.UsedOfflineFallback.ShouldBeFalse();
        stripped.ModelUsed.ShouldBe("gemini-4-hydrogen");
        stripped.Message.Count(c => c == '?').ShouldBe(1);
        stripped.Message.ShouldContain("Welcher Moment war am schwersten?");
        stripped.Message.ShouldNotContain("Und was hat dein Kind danach gesagt?");
        string.Join("\n", twoQuestionsChat.LastMessages.Select(m => m.Text)).ShouldContain("Geschrei wegen der Schuhe");

        // Case 2: Model omits question -> safe fallback clarifying question is appended
        using FakeChatClient noQuestionChat = new("Das klingt wirklich kräftezehrend nach so einem langen Tag.");
        RagGenerationResult withFallback = await new AiRagEngine(noQuestionChat).GenerateClarifyingQuestionAsync(session);

        withFallback.UsedOfflineFallback.ShouldBeFalse();
        SingleQuestionGuardrail.ContainsQuestion(withFallback.Message).ShouldBeTrue();
        withFallback.Message.Count(c => c == '?').ShouldBe(1);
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
        RagGenerationResult hypothesis = await engine.GenerateHypothesisAsync(session, [target]);

        // Assert
        hypothesis.UsedOfflineFallback.ShouldBeFalse();
        hypothesis.Message.Count(c => c == '?').ShouldBe(1);
        hypothesis.Message.ShouldContain("Klingt das für dich stimmig?");
        hypothesis.Message.ShouldNotContain("Oder siehst du etwas anderes?");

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
        RagGenerationResult impulse = await engine.GenerateImpulseAsync(session, [chunk]);

        // Assert
        impulse.UsedOfflineFallback.ShouldBeFalse();
        impulse.Message.ShouldBe(expectedResponse);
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
        systemPrompt.ShouldContain("nein");
        systemPrompt.ShouldContain("Hypothese");
    }

    [Fact]
    public async Task StubRagEngine_GenerateImpulseAsync_UsesWarmProseWithoutTechnicalListPrefixes()
    {
        // Arrange
        StubRagEngine stub = new();
        PedagogyChunk chunk = TestChunks.Create(
            id: "warm-stub-chunk",
            topic: "Autonomie beim Anziehen",
            reframingPerspective: "Dein Kind übt gerade Selbstwirksamkeit statt dich auszubremsen.",
            actionableIdeas: ["Biete zwei Optionen an: 'Möchtest du zuerst die Socken oder die Jacke anziehen?'"],
            reflectionQuestion: "Wo darf dein Kind morgen selbst wählen?");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Beim Anziehen gibt es Streit.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        RagGenerationResult result = await stub.GenerateImpulseAsync(session, [chunk]);

        // Assert
        result.UsedOfflineFallback.ShouldBeTrue();
        result.ModelUsed.ShouldBeNull();
        result.Message.ShouldContain(chunk.ReframingPerspective);
        result.Message.ShouldContain(chunk.ActionableIdeas[0]);
        result.Message.ShouldContain(chunk.ReflectionQuestion);
        result.Message.ShouldNotContain("Reflexionsimpuls:");
        result.Message.ShouldNotContain("- Perspektivwechsel:");
        result.Message.ShouldNotContain("- Konkreter Impuls:");
        result.Message.ShouldNotContain("- Frage zur Reflexion:");
        SingleQuestionGuardrail.ContainsQuestion(result.Message).ShouldBeTrue();
        SingleQuestionGuardrail.Enforce(result.Message).ShouldBe(result.Message);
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
        RagGenerationResult closing = await engine.GenerateClosingAsync(session);

        // Assert
        closing.UsedOfflineFallback.ShouldBeFalse();
        SingleQuestionGuardrail.ContainsQuestion(closing.Message).ShouldBeFalse();
        closing.Message.ShouldContain("Du schenkst deinem Kind echten Halt.");
        closing.Message.ShouldNotContain("Wie fühlst du dich jetzt?");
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GenerateAllTurns_WhenAllConfiguredChatClientsThrow_FallsBackToStubAndMarksOfflineFallback(bool withFallbackClient)
    {
        // Arrange
        using ThrowingChatClient primaryClient = new("Simulated HTTP 503 Service Unavailable");
        using ThrowingChatClient? fallbackClient = withFallbackClient
            ? new("Simulated HTTP 429 Too Many Requests")
            : null;

        using IChatClient pipeline = fallbackClient is not null
            ? primaryClient
                .AsBuilder()
                .UseFallback(
                    fallbackClient,
                    primaryModelName: "gemini-4-hydrogen",
                    fallbackModelName: "gemini-2.5-flash")
                .Build()
            : primaryClient;

        AiRagEngine engine = new(pipeline, primaryModelName: "gemini-4-hydrogen");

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
        RagGenerationResult turn1 = await engine.GenerateClarifyingQuestionAsync(session);
        RagGenerationResult turn2 = await engine.GenerateHypothesisAsync(session, [chunk]);
        RagGenerationResult turn3 = await engine.GenerateImpulseAsync(session, [chunk]);
        RagGenerationResult turn4 = await engine.GenerateClosingAsync(session);

        // Assert
        turn1.UsedOfflineFallback.ShouldBeTrue();
        turn1.ModelUsed.ShouldBeNull();
        SingleQuestionGuardrail.ContainsQuestion(turn1.Message).ShouldBeTrue();

        turn2.UsedOfflineFallback.ShouldBeTrue();
        turn2.ModelUsed.ShouldBeNull();
        turn2.Message.ShouldContain("FALLBACK-PERSPEKTIVE");
        SingleQuestionGuardrail.ContainsQuestion(turn2.Message).ShouldBeTrue();

        turn3.UsedOfflineFallback.ShouldBeTrue();
        turn3.ModelUsed.ShouldBeNull();
        turn3.Message.ShouldContain("FALLBACK-PERSPEKTIVE");
        turn3.Message.ShouldContain("FALLBACK-IDEE");
        turn3.Message.ShouldContain("FALLBACK-FRAGE");

        turn4.UsedOfflineFallback.ShouldBeTrue();
        turn4.ModelUsed.ShouldBeNull();
        turn4.Message.ShouldNotBeNullOrWhiteSpace();
        SingleQuestionGuardrail.ContainsQuestion(turn4.Message).ShouldBeFalse();
    }

    [Fact]
    public async Task GenerateAllTurns_WhenPrimaryChatClientReturns503_UsesFallbackChatClientWithGuardrails()
    {
        // Arrange
        using ThrowingChatClient primaryClient = new("Simulated HTTP 503 Service Unavailable");
        using FakeChatClient fallbackClient = new(messages =>
        {
            string systemPrompt = messages.First(m => m.Role == ChatRole.System).Text;
            if (systemPrompt.Contains("ersten Gesprächsschritt", StringComparison.Ordinal))
            {
                return "Fallback-Klärung: Was war am schwersten? Und was noch?";
            }

            if (systemPrompt.Contains("zweiten Gesprächsschritt", StringComparison.Ordinal))
            {
                return "Fallback-Hypothese: Dein Kind sucht Halt. Klingt das stimmig? Oder anders?";
            }

            if (systemPrompt.Contains("abschließenden Gesprächsschritt", StringComparison.Ordinal))
            {
                return "Fallback-Abschluss: Du begleitest dein Kind wunderbar. Wie fühlst du dich jetzt?";
            }

            return "Fallback-Impuls: Dein Kind braucht Verbindung. Atme ruhig durch. Welche Frage hilft dir? Und was noch?";
        });

        using IChatClient pipeline = primaryClient
            .AsBuilder()
            .UseFallback(
                fallbackClient,
                primaryModelName: "gemini-4-hydrogen",
                fallbackModelName: "gemini-2.5-flash")
            .Build();

        AiRagEngine engine = new(pipeline, primaryModelName: "gemini-4-hydrogen");

        PedagogyChunk chunk = TestChunks.Create(
            id: "fallback-llm-chunk",
            topic: "Autonomie beim Anziehen",
            reframingPerspective: "PERSPEKTIVE: Selbstwirksamkeit.",
            actionableIdeas: ["IDEE: Zwei Optionen anbieten."],
            reflectionQuestion: "FRAGE: Wo darf dein Kind wählen?");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Morgens gibt es Streit beim Anziehen.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        RagGenerationResult turn1 = await engine.GenerateClarifyingQuestionAsync(session);
        RagGenerationResult turn2 = await engine.GenerateHypothesisAsync(session, [chunk]);
        RagGenerationResult turn3 = await engine.GenerateImpulseAsync(session, [chunk]);
        RagGenerationResult turn4 = await engine.GenerateClosingAsync(session);

        // Assert
        turn1.UsedOfflineFallback.ShouldBeFalse();
        turn1.ModelUsed.ShouldBe("gemini-2.5-flash");
        turn1.Message.ShouldContain("Fallback-Klärung:");
        turn1.Message.Count(c => c == '?').ShouldBe(1);
        turn1.Message.ShouldNotContain("Und was noch?");

        turn2.UsedOfflineFallback.ShouldBeFalse();
        turn2.ModelUsed.ShouldBe("gemini-2.5-flash");
        turn2.Message.ShouldContain("Fallback-Hypothese:");
        turn2.Message.Count(c => c == '?').ShouldBe(1);
        turn2.Message.ShouldNotContain("Oder anders?");

        turn3.UsedOfflineFallback.ShouldBeFalse();
        turn3.ModelUsed.ShouldBe("gemini-2.5-flash");
        turn3.Message.ShouldContain("Fallback-Impuls:");
        turn3.Message.Count(c => c == '?').ShouldBe(1);
        turn3.Message.ShouldNotContain("Und was noch?");

        turn4.UsedOfflineFallback.ShouldBeFalse();
        turn4.ModelUsed.ShouldBe("gemini-2.5-flash");
        turn4.Message.ShouldContain("Fallback-Abschluss:");
        SingleQuestionGuardrail.ContainsQuestion(turn4.Message).ShouldBeFalse();
    }

    [Fact]
    public void AiOptions_HasDistinctFallbackChatModel_ValidatesEmptySameAndDistinctModels()
    {
        AiOptions defaults = new();
        defaults.FallbackChatModel.ShouldBe(AiOptions.DefaultFallbackChatModel);
        defaults.FallbackChatModel.ShouldBe("gemini-2.5-flash");
        defaults.HasDistinctFallbackChatModel.ShouldBeTrue();
        defaults.MaxRetries.ShouldBe(AiOptions.DefaultMaxRetries);
        defaults.NetworkTimeoutSeconds.ShouldBe(AiOptions.DefaultNetworkTimeoutSeconds);
        defaults.ResolveChatModel().ShouldBe("gemini-4-hydrogen");
        defaults.ResolveFallbackChatModel().ShouldBe("gemini-2.5-flash");

        AiOptions emptyFallback = new() { FallbackChatModel = "" };
        emptyFallback.HasDistinctFallbackChatModel.ShouldBeFalse();
        emptyFallback.ResolveFallbackChatModel().ShouldBeNull();

        AiOptions whitespaceFallback = new() { FallbackChatModel = "   " };
        whitespaceFallback.HasDistinctFallbackChatModel.ShouldBeFalse();
        whitespaceFallback.ResolveFallbackChatModel().ShouldBeNull();

        AiOptions nullFallback = new() { FallbackChatModel = null };
        nullFallback.HasDistinctFallbackChatModel.ShouldBeFalse();

        AiOptions sameCaseInsensitive = new()
        {
            ChatModel = " gemini-4-hydrogen ",
            FallbackChatModel = " GEMINI-4-HYDROGEN "
        };
        sameCaseInsensitive.HasDistinctFallbackChatModel.ShouldBeFalse();
        sameCaseInsensitive.ResolveChatModel().ShouldBe("gemini-4-hydrogen");
        sameCaseInsensitive.ResolveFallbackChatModel().ShouldBeNull();

        AiOptions distinctFallback = new()
        {
            ChatModel = " gemini-4-hydrogen ",
            FallbackChatModel = " gemini-2.5-flash "
        };
        distinctFallback.HasDistinctFallbackChatModel.ShouldBeTrue();
        distinctFallback.ResolveChatModel().ShouldBe("gemini-4-hydrogen");
        distinctFallback.ResolveFallbackChatModel().ShouldBe("gemini-2.5-flash");

        // Resilience options validation
        AiOptions.IsValid(new AiOptions { MaxRetries = -1 }).ShouldBeFalse();
        AiOptions.IsValid(new AiOptions { NetworkTimeoutSeconds = 0 }).ShouldBeFalse();
        AiOptions.IsValid(new AiOptions { MaxRetries = 0, NetworkTimeoutSeconds = 10 }).ShouldBeTrue();
    }

    [Fact]
    public async Task GenerateImpulseAsync_PrefersResponseModelIdAndChatClientMetadataOverNullConstructorModel()
    {
        // Case 1: Provider returns ChatResponse.ModelId -> surfaced as ModelUsed
        using FakeChatClient responseModelChat = new(
            _ => "Dein Kind sucht Nähe. Welches Bedürfnis spürst du?",
            responseModelId: "gemini-4-hydrogen-001",
            defaultModelId: "gemini-4-hydrogen");

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Abends gab es Streit.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 4);

        RagGenerationResult fromResponse = await new AiRagEngine(responseModelChat).GenerateImpulseAsync(session, []);
        fromResponse.UsedOfflineFallback.ShouldBeFalse();
        fromResponse.ModelUsed.ShouldBe("gemini-4-hydrogen-001");

        // Case 2: ChatResponse.ModelId is null -> falls back to ChatClientMetadata.DefaultModelId
        using FakeChatClient metadataModelChat = new(
            _ => "Dein Kind sucht Nähe. Welches Bedürfnis spürst du?",
            responseModelId: null,
            defaultModelId: "gemini-metadata-model");

        RagGenerationResult fromMetadata = await new AiRagEngine(metadataModelChat).GenerateImpulseAsync(session, []);
        fromMetadata.UsedOfflineFallback.ShouldBeFalse();
        fromMetadata.ModelUsed.ShouldBe("gemini-metadata-model");
    }

    [Fact]
    public async Task FallbackChatClient_WhenPrimaryReturnsEmpty_FallsBackAndPopulatesModelId()
    {
        // Arrange: Primary returns empty whitespace -> FallbackChatClient switches to fallback client
        using FakeChatClient emptyPrimary = new("   ", defaultModelId: "gemini-4-hydrogen");
        using FakeChatClient healthyFallback = new(
            "Fallback-Antwort: Dein Kind sucht Halt. Klingt das stimmig?",
            responseModelId: "gemini-2.5-flash-001",
            defaultModelId: "gemini-2.5-flash");

        using IChatClient pipeline = emptyPrimary
            .AsBuilder()
            .UseFallback(healthyFallback)
            .Build();

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.HypothesisFallback,
            ConversationHistory: [new DomainChatMessage(ChatRoles.User, "Morgens gab es Tränen.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 4);

        // Act
        RagGenerationResult result = await new AiRagEngine(pipeline).GenerateHypothesisAsync(session, []);

        // Assert
        result.UsedOfflineFallback.ShouldBeFalse();
        result.ModelUsed.ShouldBe("gemini-2.5-flash-001");
        result.Message.ShouldContain("Fallback-Antwort:");
        emptyPrimary.CallHistory.Count.ShouldBe(1);
        healthyFallback.CallHistory.Count.ShouldBe(1);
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
        private readonly string? _responseModelId;
        private readonly ChatClientMetadata? _metadata;

        public FakeChatClient(
            string responseText,
            string? responseModelId = null,
            string? defaultModelId = null)
            : this(_ => responseText, responseModelId, defaultModelId)
        {
        }

        public FakeChatClient(
            Func<IReadOnlyList<AiChatMessage>, string> responseFactory,
            string? responseModelId = null,
            string? defaultModelId = null)
        {
            _responseFactory = responseFactory;
            _responseModelId = responseModelId;
            _metadata = defaultModelId is not null
                ? new ChatClientMetadata(defaultModelId: defaultModelId)
                : null;
        }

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
            ChatResponse response = new(new AiChatMessage(ChatRole.Assistant, text))
            {
                ModelId = _responseModelId
            };
            return Task.FromResult(response);
        }

        public IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public object? GetService(Type serviceType, object? serviceKey = null) =>
            serviceType == typeof(ChatClientMetadata) ? _metadata : null;

        public void Dispose()
        {
        }
    }

    internal sealed class ThrowingChatClient(string errorMessage = "Simulated 429 rate limit") : IChatClient
    {
        private readonly string _errorMessage = errorMessage;

        public Task<ChatResponse> GetResponseAsync(
            IEnumerable<AiChatMessage> messages,
            ChatOptions? options = null,
            CancellationToken cancellationToken = default) =>
            Task.FromException<ChatResponse>(new HttpRequestException(_errorMessage));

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
