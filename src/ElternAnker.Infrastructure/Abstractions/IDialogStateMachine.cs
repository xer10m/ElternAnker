using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Abstractions;

public sealed record DialogTurnResult(
    ReflectionSession Session,
    string AssistantMessage,
    bool UsedOfflineFallback = false,
    string? ModelUsed = null);

public interface IDialogStateMachine
{
    public Task<DialogTurnResult> ProcessTurnAsync(
        ReflectionSession session,
        string userMessage,
        CancellationToken cancellationToken = default);
}
