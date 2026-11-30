using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.Feedback;
using ElternAnker.Api.Features.Sessions.GetStatus;
using ElternAnker.Api.Features.Sessions.StartSession;

namespace ElternAnker.Api.Features.Sessions;

public static class SessionsRoutes
{
    public const string Base = "/api/sessions";
    public const string Status = "/status";
    public const string Start = "/start";
    public const string Chat = "/{id:guid}/chat";
    public const string Feedback = "/{id:guid}/feedback";
    public const string Tag = "Sessions";
}

public static class SessionsEndpoints
{
    public static IEndpointRouteBuilder MapSessionsEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup(SessionsRoutes.Base)
            .WithTags(SessionsRoutes.Tag);

        group.MapGetStatusEndpoint();
        group.MapStartSessionEndpoint();
        group.MapChatEndpoint();
        group.MapFeedbackEndpoint();

        return app;
    }
}
