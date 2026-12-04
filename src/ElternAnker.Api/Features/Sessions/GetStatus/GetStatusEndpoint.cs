using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Ai;
using ElternAnker.Infrastructure.Rag;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace ElternAnker.Api.Features.Sessions.GetStatus;

public static class GetStatusEndpoint
{
    public static RouteGroupBuilder MapGetStatusEndpoint(this RouteGroupBuilder group)
    {
        group.MapGet(SessionsRoutes.Status, async Task<Ok<CoachingStatusResponse>> (
            IQueryHandler<GetStatusQuery, CoachingStatusResponse> handler,
            CancellationToken ct) =>
        {
            CoachingStatusResponse response = await handler.HandleAsync(new GetStatusQuery(), ct);
            return TypedResults.Ok(response);
        })
        .WithName("GetCoachingStatus")
        .WithSummary("Returns whether AI coaching or local fallback mode is currently active");

        return group;
    }
}

public sealed record GetStatusQuery;

public sealed record CoachingStatusResponse(
    bool IsAiActive,
    string ActiveModeLabel,
    string? ChatModel);

public sealed class GetStatusHandler(
    IRagEngine ragEngine,
    IOptions<AiOptions> aiOptions) : IQueryHandler<GetStatusQuery, CoachingStatusResponse>
{
    public const string AiModeLabel = "KI aktiv";
    public const string FallbackModeLabel = "Offline-Fallback";

    private readonly IRagEngine _ragEngine = ragEngine;
    private readonly IOptions<AiOptions> _aiOptions = aiOptions;

    public Task<CoachingStatusResponse> HandleAsync(
        GetStatusQuery query,
        CancellationToken cancellationToken = default)
    {
        bool isAiActive = _ragEngine is AiRagEngine;

        CoachingStatusResponse response = isAiActive
            ? new(true, AiModeLabel, _aiOptions.Value.ResolveChatModel())
            : new(false, FallbackModeLabel, null);

        return Task.FromResult(response);
    }
}
