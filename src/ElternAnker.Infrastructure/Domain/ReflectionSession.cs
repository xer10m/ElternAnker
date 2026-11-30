namespace ElternAnker.Infrastructure.Domain;

public sealed record ReflectionSession(
    Guid SessionId,
    Guid ChildId,
    SessionState CurrentState,
    List<ChatMessage> ConversationHistory,
    string? SelectedImpulse = null,
    int ChildAgeYears = ReflectionSession.DefaultChildAgeYears)
{
    public const int DefaultChildAgeYears = 4;

    public IReadOnlyList<string> RetrievedChunkIds { get; init; } = [];

    public SessionFeedback? Feedback { get; init; }
}
