using System.Globalization;
using System.Text.RegularExpressions;

namespace ElternAnker.Infrastructure.Domain;

public static partial class PedagogyChunkValidator
{
    public static IReadOnlyList<string> Validate(PedagogyChunk? chunk)
    {
        if (chunk is null)
        {
            return ["Chunk must not be null."];
        }

        List<string> errors = [];

        if (string.IsNullOrWhiteSpace(chunk.Id) || !SlugRegex().IsMatch(chunk.Id))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.Id)}' must be a non-empty lowercase ASCII kebab-case slug (e.g. 'autonomiephase-anziehen').");
        }

        if (!Enum.IsDefined(chunk.Domain))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.Domain)}' must be a defined {nameof(ChunkDomain)} value.");
        }

        if (string.IsNullOrWhiteSpace(chunk.Topic))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.Topic)}' must not be empty.");
        }

        if (chunk.MinAgeYears < PedagogyChunk.MinAllowedAgeYears ||
            chunk.MaxAgeYears > PedagogyChunk.MaxAllowedAgeYears ||
            chunk.MinAgeYears > chunk.MaxAgeYears)
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"Age bounds must satisfy {PedagogyChunk.MinAllowedAgeYears} <= {nameof(PedagogyChunk.MinAgeYears)} <= {nameof(PedagogyChunk.MaxAgeYears)} <= {PedagogyChunk.MaxAllowedAgeYears}."));
        }

        ValidateNonEmptyList(errors, chunk.Tags, nameof(PedagogyChunk.Tags));
        ValidateNonEmptyList(errors, chunk.SituationTriggers, nameof(PedagogyChunk.SituationTriggers));

        if (string.IsNullOrWhiteSpace(chunk.CoreConcept))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.CoreConcept)}' must not be empty.");
        }

        if (string.IsNullOrWhiteSpace(chunk.ReframingPerspective))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.ReframingPerspective)}' must not be empty.");
        }

        ValidateNonEmptyList(errors, chunk.ActionableIdeas, nameof(PedagogyChunk.ActionableIdeas));

        if (string.IsNullOrWhiteSpace(chunk.ReflectionQuestion))
        {
            errors.Add($"Field '{nameof(PedagogyChunk.ReflectionQuestion)}' must not be empty.");
        }

        return errors;
    }

    private static void ValidateNonEmptyList(List<string> errors, IReadOnlyList<string>? items, string fieldName)
    {
        if (items is null || items.Count == 0)
        {
            errors.Add($"Field '{fieldName}' must contain at least one entry.");
            return;
        }

        if (items.Any(string.IsNullOrWhiteSpace))
        {
            errors.Add($"Field '{fieldName}' must not contain empty entries.");
        }
    }

    [GeneratedRegex("^[a-z0-9]+(?:-[a-z0-9]+)*$", RegexOptions.None, matchTimeoutMilliseconds: 100)]
    private static partial Regex SlugRegex();
}
