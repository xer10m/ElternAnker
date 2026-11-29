using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Abstractions;

public interface IPedagogyVectorStore
{
    public Task<IReadOnlyList<PedagogyChunk>> SearchAsync(
        string query,
        int ageYears,
        int limit = 3,
        CancellationToken cancellationToken = default);

    public Task<PedagogyChunk> AddOrUpdateAsync(
        PedagogyChunk chunk,
        CancellationToken cancellationToken = default);

    public Task<IReadOnlyList<PedagogyChunk>> AddOrUpdateBatchAsync(
        IEnumerable<PedagogyChunk> chunks,
        CancellationToken cancellationToken = default);

    public Task<IReadOnlyList<PedagogyChunk>> GetAllAsync(
        CancellationToken cancellationToken = default);
}
