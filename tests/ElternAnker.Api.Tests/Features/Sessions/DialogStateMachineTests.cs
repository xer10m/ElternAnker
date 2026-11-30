using ElternAnker.Api.Tests.Infrastructure;
using ElternAnker.Api.Tests.TestData;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Rag;
using ElternAnker.Infrastructure.StateMachine;
using ElternAnker.Infrastructure.VectorStore;
using Shouldly;
using Xunit;

namespace ElternAnker.Api.Tests.Features.Sessions;

public sealed class DialogStateMachineTests : IDisposable
{
    private readonly string _storageDirectory =
        Path.Combine(Path.GetTempPath(), "ElternAnkerTests", Guid.NewGuid().ToString("N"));

    private readonly FilePedagogyVectorStore _vectorStore;
    private readonly DialogStateMachine _sut;

    public DialogStateMachineTests()
    {
        _vectorStore = new(_storageDirectory);
        _sut = new(_vectorStore, new StubRagEngine());
    }

    public void Dispose()
    {
        _vectorStore.Dispose();
        if (Directory.Exists(_storageDirectory))
        {
            Directory.Delete(_storageDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task ProcessTurnAsync_FourTurnArc_GroundsTurn2PersistsTargetChunkIdsInTurn3AndClosesTurn4WithoutQuestion()
    {
        // Arrange - target chunk + two distractors
        PedagogyChunk target = TestChunks.Create(
            id: "anziehen-autonomie-arc",
            topic: "Autonomie beim Anziehen",
            minAgeYears: 2,
            maxAgeYears: 5,
            tags: ["anziehen", "autonomiephase", "jacke"],
            situationTriggers: ["Mein Kind wirft beim Anziehen die Jacke weg und weint."],
            coreConcept: "ZIEL-KONZEPT: Übergänge unter Zeitdruck lösen Kontrollverlust aus.",
            reframingPerspective: "ZIEL-HYPOTHESE: Dein Kind übt gerade Selbstwirksamkeit statt dich auszubremsen.",
            actionableIdeas: ["Biete zwei Optionen an: 'Möchtest du zuerst die Socken oder die Jacke anziehen?'"],
            reflectionQuestion: "Wo darf dein Kind morgen selbst wählen?");

        PedagogyChunk distractor1 = TestChunks.ToothbrushingDistractor();
        PedagogyChunk distractor2 = TestChunks.HomeworkDistractor();

        await _vectorStore.AddOrUpdateAsync(distractor1);
        await _vectorStore.AddOrUpdateAsync(distractor2);
        await _vectorStore.AddOrUpdateAsync(target);

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.CollectingContext,
            ConversationHistory: [],
            ChildAgeYears: 3);

        // Turn 1: CollectingContext -> HypothesisFallback
        DialogTurnResult turn1 = await _sut.ProcessTurnAsync(session, "Morgens beim Anziehen wirft mein Kind die Jacke weg.");
        turn1.Session.CurrentState.ShouldBe(SessionState.HypothesisFallback);
        SingleQuestionGuardrail.ContainsQuestion(turn1.AssistantMessage).ShouldBeTrue();

        // Turn 2: HypothesisFallback -> DeliveringImpulse (grounded in target chunk, not distractors)
        DialogTurnResult turn2 = await _sut.ProcessTurnAsync(turn1.Session, "Am meisten stresst mich der Zeitdruck.");
        turn2.Session.CurrentState.ShouldBe(SessionState.DeliveringImpulse);
        turn2.AssistantMessage.ShouldContain("ZIEL-HYPOTHESE");
        turn2.AssistantMessage.ShouldNotContain("DISTRAKTOR");
        turn2.AssistantMessage.Count(c => c == '?').ShouldBe(1);

        // Turn 3: DeliveringImpulse -> Reflecting (stores target ID only, preserves quoted child question + 1 parent question)
        DialogTurnResult turn3 = await _sut.ProcessTurnAsync(turn2.Session, "Ja, das fühlt sich stimmig an.");
        turn3.Session.CurrentState.ShouldBe(SessionState.Reflecting);
        turn3.Session.SelectedImpulse.ShouldNotBeNullOrWhiteSpace();
        turn3.Session.RetrievedChunkIds.ShouldContain(target.Id);
        turn3.Session.RetrievedChunkIds.ShouldNotContain(distractor1.Id);
        turn3.Session.RetrievedChunkIds.ShouldNotContain(distractor2.Id);
        SingleQuestionGuardrail.ContainsQuestion(turn3.AssistantMessage).ShouldBeTrue();

        // Turn 4: Reflecting -> AwaitingFeedback (zero questions)
        DialogTurnResult turn4 = await _sut.ProcessTurnAsync(turn3.Session, "Es könnte sich morgens selbst die Socken aussuchen.");
        turn4.Session.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        SingleQuestionGuardrail.ContainsQuestion(turn4.AssistantMessage).ShouldBeFalse();

        // Turn 5: AwaitingFeedback stays in AwaitingFeedback without new questions
        DialogTurnResult turn5 = await _sut.ProcessTurnAsync(turn4.Session, "Danke dir.");
        turn5.Session.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        SingleQuestionGuardrail.ContainsQuestion(turn5.AssistantMessage).ShouldBeFalse();
    }

    [Fact]
    public async Task ProcessTurnAsync_WhenRagEngineReturnsEmpty_ReturnsCleanFallbackWithoutLeadingNewlines()
    {
        // Arrange
        using AiRagEngineTests.FakeChatClient emptyChat = new(string.Empty);
        DialogStateMachine stateMachine = new(_vectorStore, new AiRagEngine(emptyChat));
        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new ChatMessage(ChatRoles.User, "Schwieriger Abend.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 5);

        // Act
        DialogTurnResult result = await stateMachine.ProcessTurnAsync(session, "Ja.");

        // Assert
        result.Session.CurrentState.ShouldBe(SessionState.Reflecting);
        result.AssistantMessage.ShouldNotStartWith("\n");
        result.AssistantMessage.Count(c => c == '?').ShouldBe(1);
    }
}
