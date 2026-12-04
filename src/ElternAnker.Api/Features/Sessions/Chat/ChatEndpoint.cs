using System.Globalization;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ElternAnker.Api.Features.Sessions.Chat;

public static class ChatEndpoint
{
    public static RouteGroupBuilder MapChatEndpoint(this RouteGroupBuilder group)
    {
        group.MapPost(SessionsRoutes.Chat, async Task<Results<Ok<ChatResponse>, ProblemHttpResult>> (
            Guid id,
            ChatRequest request,
            ICommandHandler<ChatCommand, ChatResult> handler,
            CancellationToken ct) =>
        {
            ChatCommand command = new(id, request.Message);
            ChatResult result = await handler.HandleAsync(command, ct);

            return result.IsSuccess && result.Response is not null
                ? TypedResults.Ok(result.Response)
                : TypedResults.Problem(
                    detail: result.ErrorMessage,
                    statusCode: StatusCodes.Status404NotFound);
        })
        .WithName("ChatSession")
        .WithSummary("Processes a conversational turn in a reflection session")
        .ProducesProblem(StatusCodes.Status404NotFound);

        return group;
    }
}

public sealed record ChatRequest(string Message);

public sealed record ChatCommand(Guid SessionId, string Message);

public sealed record ChatResponse(
    Guid SessionId,
    SessionState State,
    string AssistantMessage,
    DateTimeOffset Timestamp,
    bool UsedOfflineFallback = false,
    string? ModelUsed = null);

public sealed record ChatResult(bool IsSuccess, ChatResponse? Response, string? ErrorMessage = null)
{
    public static ChatResult Success(ChatResponse response) => new(true, response);
    public static ChatResult NotFound(string message) => new(false, null, message);
}

public sealed class ChatHandler(
    ISessionStore sessionStore,
    IDialogStateMachine stateMachine) : ICommandHandler<ChatCommand, ChatResult>
{
    private readonly ISessionStore _sessionStore = sessionStore;
    private readonly IDialogStateMachine _stateMachine = stateMachine;

    public async Task<ChatResult> HandleAsync(
        ChatCommand command,
        CancellationToken cancellationToken = default)
    {
        ReflectionSession? session = await _sessionStore.GetSessionAsync(command.SessionId, cancellationToken);
        if (session is null)
        {
            return ChatResult.NotFound(string.Create(CultureInfo.InvariantCulture, $"Session with ID '{command.SessionId}' was not found."));
        }

        DialogTurnResult turnResult = await _stateMachine.ProcessTurnAsync(session, command.Message, cancellationToken);
        await _sessionStore.SaveSessionAsync(turnResult.Session, cancellationToken);

        ChatResponse response = new(
            SessionId: turnResult.Session.SessionId,
            State: turnResult.Session.CurrentState,
            AssistantMessage: turnResult.AssistantMessage,
            Timestamp: DateTimeOffset.UtcNow,
            UsedOfflineFallback: turnResult.UsedOfflineFallback,
            ModelUsed: turnResult.ModelUsed);

        return ChatResult.Success(response);
    }
}
