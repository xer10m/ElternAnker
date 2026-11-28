using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ElternAnker.Api.Features.Chunks.GetChunks;

public static class GetChunksEndpoint
{
    public static RouteGroupBuilder MapGetChunksEndpoint(this RouteGroupBuilder group)
    {
        group.MapGet(ChunksRoutes.Root, async Task<Ok<IReadOnlyList<PedagogyChunk>>> (
            IQueryHandler<GetChunksQuery, IReadOnlyList<PedagogyChunk>> handler,
            CancellationToken ct) =>
        {
            IReadOnlyList<PedagogyChunk> chunks = await handler.HandleAsync(new GetChunksQuery(), ct);
            return TypedResults.Ok(chunks);
        })
        .WithName("GetAllChunks")
        .WithSummary("Retrieves all persisted pedagogy chunks");

        return group;
    }
}

public sealed record GetChunksQuery;

public sealed class GetChunksHandler(IPedagogyVectorStore vectorStore)
    : IQueryHandler<GetChunksQuery, IReadOnlyList<PedagogyChunk>>
{
    private readonly IPedagogyVectorStore _vectorStore = vectorStore;

    public Task<IReadOnlyList<PedagogyChunk>> HandleAsync(
        GetChunksQuery query,
        CancellationToken cancellationToken = default) =>
        _vectorStore.GetAllAsync(cancellationToken);
}
