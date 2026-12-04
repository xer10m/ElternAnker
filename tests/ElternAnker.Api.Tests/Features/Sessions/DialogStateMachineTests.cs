using ElternAnker.Api.Tests.Infrastructure;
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
    public async Task ProcessTurnAsync_WhenAlreadyAwaitingFeedback_StaysInAwaitingFeedbackWithoutQuestion()
    {
        // Arrange
        ReflectionSession session = new(
            SessionId: Guid.NewGuid(),
            ChildId: Guid.NewGuid(),
            CurrentState: SessionState.AwaitingFeedback,
            ConversationHistory: [new ChatMessage(ChatRoles.Assistant, "Danke für diesen Moment.", DateTimeOffset.UtcNow)],
            ChildAgeYears: 3);

        // Act
        DialogTurnResult result = await _sut.ProcessTurnAsync(session, "Danke dir.");

        // Assert
        result.Session.CurrentState.ShouldBe(SessionState.AwaitingFeedback);
        result.AssistantMessage.ShouldNotBeNullOrWhiteSpace();
        SingleQuestionGuardrail.ContainsQuestion(result.AssistantMessage).ShouldBeFalse();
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
        result.UsedOfflineFallback.ShouldBeTrue();
        result.ModelUsed.ShouldBeNull();
        result.AssistantMessage.ShouldNotStartWith("\n");
        result.AssistantMessage.Count(c => c == '?').ShouldBe(1);
    }
}
