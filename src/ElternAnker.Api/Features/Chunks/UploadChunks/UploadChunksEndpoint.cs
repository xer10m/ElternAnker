using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.AspNetCore.Http.HttpResults;

namespace ElternAnker.Api.Features.Chunks.UploadChunks;

public static class UploadChunksEndpoint
{
    public static RouteGroupBuilder MapUploadChunksEndpoint(this RouteGroupBuilder group)
    {
        group.MapPost(ChunksRoutes.Root, async Task<Results<Ok<PedagogyChunk>, ProblemHttpResult>> (
            PedagogyChunk chunk,
            ICommandHandler<UploadChunksCommand, UploadChunksResult> handler,
            CancellationToken ct) =>
        {
            UploadChunksResult result = await handler.HandleAsync(new UploadChunksCommand([chunk]), ct);

            return result.IsSuccess && result.UploadedChunks.Count > 0
                ? TypedResults.Ok(result.UploadedChunks[0])
                : TypedResults.Problem(
                    detail: result.ErrorMessage,
                    statusCode: StatusCodes.Status400BadRequest);
        })
        .WithName("UploadSingleChunk")
        .WithSummary("Uploads and persists a single pedagogy chunk on disk");

        group.MapPost(ChunksRoutes.Batch, async Task<Results<Ok<IReadOnlyList<PedagogyChunk>>, ProblemHttpResult>> (
            List<PedagogyChunk> chunks,
            ICommandHandler<UploadChunksCommand, UploadChunksResult> handler,
            CancellationToken ct) =>
        {
            UploadChunksResult result = await handler.HandleAsync(new UploadChunksCommand(chunks), ct);

            return result.IsSuccess
                ? TypedResults.Ok(result.UploadedChunks)
                : TypedResults.Problem(
                    detail: result.ErrorMessage,
                    statusCode: StatusCodes.Status400BadRequest);
        })
        .WithName("UploadBatchChunks")
        .WithSummary("Uploads and persists a batch of pedagogy chunks on disk");

        return group;
    }
}

public sealed record UploadChunksCommand(IReadOnlyList<PedagogyChunk> Chunks);

public sealed record UploadChunksResult(
    bool IsSuccess,
    IReadOnlyList<PedagogyChunk> UploadedChunks,
    string? ErrorMessage = null)
{
    public static UploadChunksResult Success(IReadOnlyList<PedagogyChunk> chunks) => new(true, chunks);
    public static UploadChunksResult Failure(string message) => new(false, [], message);
}

public sealed class UploadChunksHandler(IPedagogyVectorStore vectorStore)
    : ICommandHandler<UploadChunksCommand, UploadChunksResult>
{
    private readonly IPedagogyVectorStore _vectorStore = vectorStore;

    public async Task<UploadChunksResult> HandleAsync(
        UploadChunksCommand command,
        CancellationToken cancellationToken = default)
    {
        if (command.Chunks is null || command.Chunks.Count == 0)
        {
            return UploadChunksResult.Failure("Chunks list must not be empty.");
        }

        if (command.Chunks.Any(c => c is null || string.IsNullOrWhiteSpace(c.Id)))
        {
            return UploadChunksResult.Failure("Every chunk must have a non-empty ID.");
        }

        await _vectorStore.AddOrUpdateBatchAsync(command.Chunks, cancellationToken);
        return UploadChunksResult.Success(command.Chunks);
    }
}
