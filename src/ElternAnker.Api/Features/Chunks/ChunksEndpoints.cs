using ElternAnker.Api.Features.Chunks.GetChunks;
using ElternAnker.Api.Features.Chunks.UploadChunks;

namespace ElternAnker.Api.Features.Chunks;

public static class ChunksRoutes
{
    public const string Base = "/api/chunks";
    public const string Root = "/";
    public const string Batch = "/batch";
    public const string Tag = "Chunks";
}

public static class ChunksEndpoints
{
    public static IEndpointRouteBuilder MapChunksEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup(ChunksRoutes.Base)
            .WithTags(ChunksRoutes.Tag);

        group.MapUploadChunksEndpoint();
        group.MapGetChunksEndpoint();

        return app;
    }
}
