using System.Globalization;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ElternAnker.Api.Features.Sessions.StartSession;

public static class StartSessionEndpoint
{
    public static RouteGroupBuilder MapStartSessionEndpoint(this RouteGroupBuilder group)
    {
        group.MapPost(SessionsRoutes.Start, async Task<Results<Ok<StartSessionResponse>, ProblemHttpResult>> (
            StartSessionRequest? request,
            ICommandHandler<StartSessionCommand, StartSessionResult> handler,
            CancellationToken ct) =>
        {
            StartSessionCommand command = new(request?.ChildId, request?.ChildAgeYears);
            StartSessionResult result = await handler.HandleAsync(command, ct);

            return result.IsSuccess && result.Response is not null
                ? TypedResults.Ok(result.Response)
                : TypedResults.Problem(
                    detail: result.ErrorMessage,
                    statusCode: StatusCodes.Status400BadRequest);
        })
        .WithName("StartSession")
        .WithSummary("Starts a new reflection session for a child profile")
        .ProducesProblem(StatusCodes.Status400BadRequest);

        return group;
    }
}

public sealed record StartSessionRequest(Guid? ChildId = null, int? ChildAgeYears = null);

public sealed record StartSessionCommand(Guid? ChildId = null, int? ChildAgeYears = null);

public sealed record StartSessionResponse(
    Guid SessionId,
    Guid ChildId,
    int ChildAgeYears,
    SessionState State,
    string WelcomeMessage);

public sealed record StartSessionResult(
    bool IsSuccess,
    StartSessionResponse? Response,
    string? ErrorMessage = null)
{
    public static StartSessionResult Success(StartSessionResponse response) => new(true, response);
    public static StartSessionResult Failure(string message) => new(false, null, message);
}

public sealed class StartSessionHandler(ISessionStore sessionStore)
    : ICommandHandler<StartSessionCommand, StartSessionResult>
{
    private readonly ISessionStore _sessionStore = sessionStore;
    private static readonly Guid _defaultDemoChildId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public async Task<StartSessionResult> HandleAsync(
        StartSessionCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.ChildAgeYears is < PedagogyChunk.MinAllowedAgeYears or > PedagogyChunk.MaxAllowedAgeYears)
        {
            return StartSessionResult.Failure(string.Create(
                CultureInfo.InvariantCulture,
                $"{nameof(StartSessionRequest.ChildAgeYears)} must be between {PedagogyChunk.MinAllowedAgeYears} and {PedagogyChunk.MaxAllowedAgeYears}."));
        }

        Guid childId = command.ChildId ?? _defaultDemoChildId;
        int childAgeYears = command.ChildAgeYears ?? ReflectionSession.DefaultChildAgeYears;
        Guid sessionId = Guid.NewGuid();

        const string welcomeMessage = "Willkommen bei deiner Abendlicht-Reflexion. Wie war dein heutiger Tag mit deinem Kind?";

        ReflectionSession session = new(
            SessionId: sessionId,
            ChildId: childId,
            CurrentState: SessionState.CollectingContext,
            ConversationHistory:
            [
                new ChatMessage(ChatRoles.Assistant, welcomeMessage, DateTimeOffset.UtcNow)
            ],
            ChildAgeYears: childAgeYears);

        await _sessionStore.SaveSessionAsync(session, cancellationToken);

        return StartSessionResult.Success(new StartSessionResponse(
            SessionId: sessionId,
            ChildId: childId,
            ChildAgeYears: childAgeYears,
            State: SessionState.CollectingContext,
            WelcomeMessage: welcomeMessage));
    }
}
