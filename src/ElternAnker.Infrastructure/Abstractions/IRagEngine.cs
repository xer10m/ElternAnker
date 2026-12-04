using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Abstractions;

public sealed record RagGenerationResult(
    string Message,
    bool UsedOfflineFallback,
    string? ModelUsed = null);

public interface IRagEngine
{
    public Task<RagGenerationResult> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default);

    public Task<RagGenerationResult> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default);

    public Task<RagGenerationResult> GenerateImpulseAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default);

    public Task<RagGenerationResult> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default);
}
