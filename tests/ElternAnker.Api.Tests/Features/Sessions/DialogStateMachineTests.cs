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
    public async Task ProcessTurnAsync_CyclesThroughStatesProperly()
    {
        // 1. Initial State: CollectingContext
        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.CollectingContext,
            ConversationHistory: []);

        // Turn 1: CollectingContext -> HypothesisFallback
        DialogTurnResult turn1 = await _sut.ProcessTurnAsync(session, "Mein Kind weinte beim Anziehen.");
        turn1.Session.CurrentState.ShouldBe(SessionState.HypothesisFallback);
        turn1.AssistantMessage.ShouldContain("?");

        // Turn 2: HypothesisFallback -> DeliveringImpulse
        DialogTurnResult turn2 = await _sut.ProcessTurnAsync(turn1.Session, "Ja, das stimmt, es war sehr laut heute.");
        turn2.Session.CurrentState.ShouldBe(SessionState.DeliveringImpulse);
        turn2.AssistantMessage.ShouldContain("?");

        // Turn 3: DeliveringImpulse -> AwaitingFeedback
        DialogTurnResult turn3 = await _sut.ProcessTurnAsync(turn2.Session, "Gerne.");
        turn3.Session.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        turn3.Session.SelectedImpulse.ShouldNotBeNullOrWhiteSpace();
        turn3.AssistantMessage.ShouldContain("?");

        // Turn 4: AwaitingFeedback stays in AwaitingFeedback
        DialogTurnResult turn4 = await _sut.ProcessTurnAsync(turn3.Session, "Danke, das probiere ich aus.");
        turn4.Session.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
    }

    [Fact]
    public async Task ProcessTurnAsync_DeliveringImpulse_AlwaysProducesAtMostOneQuestion()
    {
        // Arrange
        await _vectorStore.AddOrUpdateAsync(TestChunks.ToothbrushingDistractor());
        await _vectorStore.AddOrUpdateAsync(TestChunks.HomeworkDistractor());

        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.DeliveringImpulse,
            ConversationHistory: [new ChatMessage(ChatRoles.User, "Streit beim Zähneputzen", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        DialogTurnResult result = await _sut.ProcessTurnAsync(session, "Ja, genau.");

        // Assert - StubRagEngine + DialogStateMachine must NOT stack two questions
        result.AssistantMessage.Count(c => c == '?').ShouldBe(1);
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
        result.AssistantMessage.ShouldNotStartWith("\n");
        result.AssistantMessage.Count(c => c == '?').ShouldBe(1);
    }
}
