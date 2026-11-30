using ElternAnker.Api.Features.Chunks.GetChunks;
using ElternAnker.Api.Features.Chunks.UploadChunks;
using ElternAnker.Api.Features.Ping;
using ElternAnker.Api.Features.Sessions.Chat;
using ElternAnker.Api.Features.Sessions.Feedback;
using ElternAnker.Api.Features.Sessions.GetStatus;
using ElternAnker.Api.Features.Sessions.StartSession;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Extensions;

namespace ElternAnker.Api.Infrastructure.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddElternAnkerServices(this IServiceCollection services)
    {
        // Infrastructure: AI, VectorStore, State Machine, Storage
        services.AddInfrastructureServices();

        // Feature Handlers (Api-layer only)
        services.AddScoped<IQueryHandler<PingQuery, PingResponse>, PingHandler>();
        services.AddScoped<IQueryHandler<GetStatusQuery, CoachingStatusResponse>, GetStatusHandler>();
        services.AddScoped<ICommandHandler<StartSessionCommand, StartSessionResult>, StartSessionHandler>();
        services.AddScoped<ICommandHandler<ChatCommand, ChatResult>, ChatHandler>();
        services.AddScoped<ICommandHandler<FeedbackCommand, FeedbackResult>, FeedbackHandler>();

        // Chunk Feature Handlers
        services.AddScoped<ICommandHandler<UploadChunksCommand, UploadChunksResult>, UploadChunksHandler>();
        services.AddScoped<IQueryHandler<GetChunksQuery, IReadOnlyList<PedagogyChunk>>, GetChunksHandler>();

        return services;
    }
}
