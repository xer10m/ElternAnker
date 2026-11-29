using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ElternAnker.Infrastructure.Domain;

public sealed record PedagogyChunk(
    string Id,
    ChunkDomain Domain,
    string Topic,
    int MinAgeYears,
    int MaxAgeYears,
    IReadOnlyList<string> Tags,
    IReadOnlyList<string> SituationTriggers,
    string CoreConcept,
    string ReframingPerspective,
    IReadOnlyList<string> ActionableIdeas,
    string ReflectionQuestion)
{
    public const int MinAllowedAgeYears = 0;
    public const int MaxAllowedAgeYears = 18;

    /// <summary>
    /// Combines the retrieval-oriented fields (<see cref="Topic"/>, <see cref="Tags"/>,
    /// <see cref="SituationTriggers"/>, <see cref="CoreConcept"/>) for lexical search and embeddings.
    /// </summary>
    public string BuildSearchText()
    {
        StringBuilder sb = new();
        sb.AppendLine(Topic);

        if (Tags is { Count: > 0 })
        {
            sb.AppendLine(string.Join(", ", Tags));
        }

        if (SituationTriggers is { Count: > 0 })
        {
            foreach (string trigger in SituationTriggers)
            {
                sb.AppendLine(trigger);
            }
        }

        sb.Append(CoreConcept);
        return sb.ToString().Trim();
    }

    /// <summary>
    /// Projects only the coaching payload fields used in LLM prompts, excluding retrieval metadata.
    /// </summary>
    public ChunkCoachingContext ToCoachingContext() =>
        new(
            CoreConcept,
            ReframingPerspective,
            ActionableIdeas,
            ReflectionQuestion);

    public bool CoversAge(int ageYears) =>
        ageYears >= MinAgeYears && ageYears <= MaxAgeYears;

    /// <summary>
    /// Computes a deterministic lowercase SHA-256 hex digest of all content fields (excluding <see cref="Id"/>)
    /// for idempotency checks and collision-safe ID suffixing.
    /// </summary>
    public string ComputeContentHash()
    {
        StringBuilder canonical = new();
        canonical.Append(Domain).Append('\n');
        canonical.Append(Topic.Trim()).Append('\n');
        canonical.Append(MinAgeYears.ToString(CultureInfo.InvariantCulture)).Append('\n');
        canonical.Append(MaxAgeYears.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendList(canonical, Tags);
        AppendList(canonical, SituationTriggers);
        canonical.Append(CoreConcept.Trim()).Append('\n');
        canonical.Append(ReframingPerspective.Trim()).Append('\n');
        AppendList(canonical, ActionableIdeas);
        canonical.Append(ReflectionQuestion.Trim());

        byte[] hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical.ToString()));
        return Convert.ToHexStringLower(hashBytes);
    }

    private static void AppendList(StringBuilder sb, IReadOnlyList<string>? items)
    {
        if (items is null)
        {
            sb.Append('\n');
            return;
        }

        sb.Append(items.Count.ToString(CultureInfo.InvariantCulture)).Append(':');
        foreach (string item in items)
        {
            sb.Append(item.Trim()).Append('\u001F');
        }

        sb.Append('\n');
    }
}
