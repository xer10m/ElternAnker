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

    public Task<RagGenerationResult> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OfflineResult(DefaultClarifyingQuestion));

    public Task<RagGenerationResult> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        PedagogyChunk? primaryChunk = contextChunks.Count > 0 ? contextChunks[0] : null;
        if (primaryChunk is null)
        {
            return Task.FromResult(OfflineResult(DefaultHypothesis));
        }

        string groundedPerspective = !string.IsNullOrWhiteSpace(primaryChunk.ReframingPerspective)
            ? primaryChunk.ReframingPerspective
            : primaryChunk.CoreConcept;

        string cleanPerspective = SingleQuestionGuardrail.StripQuestions(groundedPerspective);
        if (string.IsNullOrWhiteSpace(cleanPerspective))
        {
            return Task.FromResult(OfflineResult(DefaultHypothesis));
        }

        string hypothesis = string.Create(
            CultureInfo.InvariantCulture,
            $"{cleanPerspective} {DefaultHypothesisConfirmationQuestion}");

        return Task.FromResult(OfflineResult(hypothesis));
    }

    public Task<RagGenerationResult> GenerateImpulseAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        PedagogyChunk? primaryChunk = contextChunks.Count > 0 ? contextChunks[0] : null;
        StringBuilder sb = new();

        if (primaryChunk is not null)
        {
            sb.AppendLine(primaryChunk.ReframingPerspective);

            if (primaryChunk.ActionableIdeas.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine(CultureInfo.InvariantCulture, $"Ein kleiner Impuls für euren Alltag: {primaryChunk.ActionableIdeas[0]}");
            }

            sb.AppendLine();
            sb.Append(primaryChunk.ReflectionQuestion);
        }
        else
        {
            sb.AppendLine("Hinter herausforderndem Verhalten steht oft ein ungestilltes Grundbedürfnis nach Nähe oder Autonomie.");
            sb.AppendLine();
            sb.AppendLine("Ein kleiner Impuls für euren Alltag: Atme dreimal tief durch, bevor du in die Situation gehst.");
            sb.AppendLine();
            sb.Append("Was brauchte dein Kind im Kern in diesem Moment?");
        }

        return Task.FromResult(OfflineResult(sb.ToString().Trim()));
    }

    public Task<RagGenerationResult> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default) =>
        Task.FromResult(OfflineResult(DefaultClosing));

    private static RagGenerationResult OfflineResult(string message) =>
        new(message, UsedOfflineFallback: true, ModelUsed: null);
}
