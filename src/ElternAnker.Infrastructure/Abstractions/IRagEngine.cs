using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Abstractions;

public interface IRagEngine
{
    public Task<string> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default);

    public Task<string> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default);

    public Task<string> GenerateImpulseAsync(
        ReflectionSession session,
        List<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default);

    public Task<string> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default);
}
