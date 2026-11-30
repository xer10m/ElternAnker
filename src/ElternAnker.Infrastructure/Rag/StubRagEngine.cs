using System.Globalization;
using System.Text;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;

namespace ElternAnker.Infrastructure.Rag;

public sealed class StubRagEngine : IRagEngine
{
    internal const string DefaultClarifyingFocusQuestion =
        "Welcher Moment davon belastet dich im Rückblick am meisten?";

    internal const string DefaultHypothesisConfirmationQuestion =
        "Klingt das für dich stimmig?";

    internal const string DefaultClarifyingQuestion =
        $"Ich höre, wie herausfordernd diese Situation war. {DefaultClarifyingFocusQuestion}";

    internal const string DefaultHypothesis =
        $"Oft suchen Kinder nach einem anstrengenden Tag auf diese Weise wieder Halt und Bindung. {DefaultHypothesisConfirmationQuestion}";

    internal const string DefaultClosing =
        "Danke, dass du dir heute Abend diesen Moment für dich und dein Kind genommen hast. Dein bewusster Blick macht im Alltag den größten Unterschied – du begleitest dein Kind mit viel Wärme und Fürsorge.";

    public Task<string> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultClarifyingQuestion);

    public Task<string> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        PedagogyChunk? primaryChunk = contextChunks.Count > 0 ? contextChunks[0] : null;
        if (primaryChunk is null)
        {
            return Task.FromResult(DefaultHypothesis);
        }

        string groundedPerspective = !string.IsNullOrWhiteSpace(primaryChunk.ReframingPerspective)
            ? primaryChunk.ReframingPerspective
            : primaryChunk.CoreConcept;

        string cleanPerspective = SingleQuestionGuardrail.StripQuestions(groundedPerspective);
        if (string.IsNullOrWhiteSpace(cleanPerspective))
        {
            return Task.FromResult(DefaultHypothesis);
        }

        string hypothesis = string.Create(
            CultureInfo.InvariantCulture,
            $"{cleanPerspective} {DefaultHypothesisConfirmationQuestion}");

        return Task.FromResult(hypothesis);
    }

    public Task<string> GenerateImpulseAsync(
        ReflectionSession session,
        List<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        PedagogyChunk? primaryChunk = contextChunks.Count > 0 ? contextChunks[0] : null;
        StringBuilder sb = new();

        sb.AppendLine("Reflexionsimpuls:");
        if (primaryChunk is not null)
        {
            sb.AppendLine(CultureInfo.InvariantCulture, $"- Perspektivwechsel: {primaryChunk.ReframingPerspective}");
            if (primaryChunk.ActionableIdeas.Count > 0)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- Konkreter Impuls: {primaryChunk.ActionableIdeas[0]}");
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"- Frage zur Reflexion: {primaryChunk.ReflectionQuestion}");
        }
        else
        {
            sb.AppendLine("- Perspektivwechsel: Hinter herausforderndem Verhalten steht oft ein ungestilltes Grundbedürfnis nach Nähe oder Autonomie.");
            sb.AppendLine("- Konkreter Impuls: Atme dreimal tief durch, bevor du in die Situation gehst.");
            sb.AppendLine("- Frage zur Reflexion: Was brauchte dein Kind im Kern in diesem Moment?");
        }

        return Task.FromResult(sb.ToString().Trim());
    }

    public Task<string> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(DefaultClosing);
}
