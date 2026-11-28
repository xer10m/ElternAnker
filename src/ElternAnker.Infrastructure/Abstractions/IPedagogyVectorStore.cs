using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Abstractions;

public interface IPedagogyVectorStore
{
    public Task<IReadOnlyList<PedagogyChunk>> SearchAsync(
        string query,
        int ageYears,
        int limit = 3,
        CancellationToken cancellationToken = default);

    public Task AddOrUpdateAsync(
        PedagogyChunk chunk,
        CancellationToken cancellationToken = default);

    public Task AddOrUpdateBatchAsync(
        IEnumerable<PedagogyChunk> chunks,
        CancellationToken cancellationToken = default);

    public Task<IReadOnlyList<PedagogyChunk>> GetAllAsync(
        CancellationToken cancellationToken = default);
}

