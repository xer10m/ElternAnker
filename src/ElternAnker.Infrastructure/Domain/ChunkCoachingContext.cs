namespace ElternAnker.Infrastructure.Domain;

/// <summary>
/// Redundancy-free coaching payload of a <see cref="PedagogyChunk"/> without retrieval metadata
/// (id, domain, age bounds, tags, situation triggers).
/// </summary>
public sealed record ChunkCoachingContext(
    string CoreConcept,
    string ReframingPerspective,
    IReadOnlyList<string> ActionableIdeas,
    string ReflectionQuestion);
