using System.Globalization;
using System.Text;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using AiChatMessage = Microsoft.Extensions.AI.ChatMessage;
using DomainChatMessage = ElternAnker.Infrastructure.Domain.ChatMessage;

namespace ElternAnker.Infrastructure.Rag;

public sealed partial class AiRagEngine(
    IChatClient chatClient,
    ILogger<AiRagEngine>? logger = null,
    string? primaryModelName = null) : IRagEngine
{
    private const string ClarifyingSystemPrompt = """
        Du bist ein warmer, bindungsorientierter Eltern-Coach („Abendlicht“).
        Aufgabe in diesem ersten Gesprächsschritt:
        - Spiegele die konkrete Schilderung des Elternteils in 1–2 warmen, wertfreien Sätzen per „Du“ empathisch wider (starte direkt ohne Brief-Anrede wie „Liebe/r“).
        - Nenne NIEMALS Quellen, Podcasts, Studien oder Host-Namen.
        - Stelle am Ende GENAU EINE klärende Fokusfrage, um das Kerngefühl oder den schwierigsten Moment zu verstehen.
        - Stelle in der gesamten Antwort MAXIMAL EINE Frage.
        """;

    private const string HypothesisSystemPrompt = """
        Du bist ein warmer, bindungsorientierter Eltern-Coach („Abendlicht“).
        Aufgabe in diesem zweiten Gesprächsschritt:
        - Sprich den Elternteil liebevoll, wertfrei und auf Augenhöhe per „Du“ an (starte direkt ohne Brief-Anrede wie „Liebe/r“).
        - Nenne NIEMALS Quellen, Podcasts, Studien oder Host-Namen.
        - Formuliere in 2–3 kompakten Sätzen eine zum konkreten Thema passende Bedarfs-Hypothese, eng geerdet an Kernkonzept und Perspektivwechsel der bereitgestellten Impulse.
        - Schließe mit GENAU EINER kurzen Stimmigkeits-Frage ab (z. B. ob sich das für eure Situation stimmig anfühlt).
        - Stelle in der gesamten Antwort MAXIMAL EINE Frage.
        """;

    private const string ImpulseSystemPrompt = """
        Du bist ein warmer, bindungsorientierter Eltern-Coach („Abendlicht“).
        Regeln für deine Antwort:
        - Sprich den Elternteil liebevoll, wertfrei und auf Augenhöhe per „Du“ an (starte direkt ohne Brief-Anrede wie „Liebe/r“).
        - Nenne NIEMALS Quellen, Podcasts, Studien oder Host-Namen (wörtliche Beispielsätze für das Gespräch mit dem Kind sind erwünscht).
        - Wenn der Elternteil die vorherige Hypothese abgelehnt oder eingeschränkt hat (z. B. „nein“ oder „nicht ganz“), greife das ausdrücklich, warm und wertschätzend auf, statt darüber hinwegzugehen, und knüpfe neu an seine eigene Schilderung an.
        - Bleibe inhaltlich eng an den bereitgestellten pädagogischen Coaching-Impulsen geerdet.
        - Antworte kompakt (ca. 4–6 Sätze): gib einen entlastenden Perspektivwechsel, einen konkreten alltagstauglichen Mikro-Impuls und schließe mit GENAU EINER sanften, offenen Reflexionsfrage ab.
        - Stelle an den Elternteil in der gesamten Antwort MAXIMAL EINE Frage.
        """;

    private const string ClosingSystemPrompt = """
        Du bist ein warmer, bindungsorientierter Eltern-Coach („Abendlicht“).
        Aufgabe in diesem abschließenden Gesprächsschritt:
        - Reagiere auf die Antwort des Elternteils zur Reflexionsfrage mit einer kurzen, warmen, stärkenden Würdigung für den Tagesabschluss (2–3 Sätze, per „Du“, ohne Brief-Anrede wie „Liebe/r“).
        - Nenne NIEMALS Quellen, Podcasts, Studien oder Host-Namen.
        - WICHTIG: Stelle KEINE neue Frage mehr (kein Fragezeichen an den Elternteil), damit das Gespräch ruhig und rund abschließt.
        """;

    private static readonly StubRagEngine _fallbackEngine = new();

    private readonly IChatClient _chatClient = chatClient;
    private readonly string? _primaryModelName = primaryModelName;
    private readonly ILogger<AiRagEngine> _logger = logger ?? NullLogger<AiRagEngine>.Instance;

    public Task<RagGenerationResult> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        return ExecuteWithFallbackAsync(
            nameof(GenerateClarifyingQuestionAsync),
            ClarifyingSystemPrompt,
            BuildConversationPrompt(session),
            raw => EnforceWithFallbackQuestion(raw, StubRagEngine.DefaultClarifyingFocusQuestion),
            SingleQuestionGuardrail.Enforce,
            ct => _fallbackEngine.GenerateClarifyingQuestionAsync(session, ct),
            cancellationToken);
    }

    public Task<RagGenerationResult> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contextChunks);

        return ExecuteWithFallbackAsync(
            nameof(GenerateHypothesisAsync),
            HypothesisSystemPrompt,
            BuildHypothesisPrompt(session, contextChunks),
            raw => EnforceWithFallbackQuestion(raw, StubRagEngine.DefaultHypothesisConfirmationQuestion),
            SingleQuestionGuardrail.Enforce,
            ct => _fallbackEngine.GenerateHypothesisAsync(session, contextChunks, ct),
            cancellationToken);
    }

    public Task<RagGenerationResult> GenerateImpulseAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contextChunks);

        return ExecuteWithFallbackAsync(
            nameof(GenerateImpulseAsync),
            ImpulseSystemPrompt,
            BuildImpulsePrompt(session, contextChunks),
            SingleQuestionGuardrail.Enforce,
            SingleQuestionGuardrail.Enforce,
            ct => _fallbackEngine.GenerateImpulseAsync(session, contextChunks, ct),
            cancellationToken);
    }

    public Task<RagGenerationResult> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        return ExecuteWithFallbackAsync(
            nameof(GenerateClosingAsync),
            ClosingSystemPrompt,
            BuildConversationPrompt(session),
            SingleQuestionGuardrail.StripQuestions,
            SingleQuestionGuardrail.StripQuestions,
            ct => _fallbackEngine.GenerateClosingAsync(session, ct),
            cancellationToken);
    }

    private async Task<RagGenerationResult> ExecuteWithFallbackAsync(
        string turnStage,
        string systemPrompt,
        string userPrompt,
        Func<string, string> formatPrimary,
        Func<string, string> formatFallback,
        Func<CancellationToken, Task<RagGenerationResult>> fallbackFactory,
        CancellationToken cancellationToken)
    {
        try
        {
            (string raw, string? modelUsed) = await CompleteAsync(systemPrompt, userPrompt, cancellationToken);
            return new RagGenerationResult(formatPrimary(raw), UsedOfflineFallback: false, ModelUsed: modelUsed);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(turnStage, ex);
            RagGenerationResult fallback = await fallbackFactory(cancellationToken);
            return fallback with { Message = formatFallback(fallback.Message) };
        }
    }

    private static string EnforceWithFallbackQuestion(string raw, string fallbackQuestion)
    {
        string enforced = SingleQuestionGuardrail.Enforce(raw);
        if (string.IsNullOrWhiteSpace(enforced))
        {
            return string.Empty;
        }

        return SingleQuestionGuardrail.ContainsQuestion(enforced)
            ? enforced
            : string.Create(CultureInfo.InvariantCulture, $"{enforced} {fallbackQuestion}");
    }

    private async Task<(string RawText, string? ModelUsed)> CompleteAsync(
        string systemPrompt,
        string userPrompt,
        CancellationToken cancellationToken)
    {
        List<AiChatMessage> messages =
        [
            new(ChatRole.System, systemPrompt),
            new(ChatRole.User, userPrompt)
        ];

        ChatResponse response = await _chatClient.GetResponseAsync(messages, cancellationToken: cancellationToken);
        string? modelUsed = response.ModelId
            ?? _primaryModelName
            ?? _chatClient.GetService<ChatClientMetadata>()?.DefaultModelId;
        return (response.Text, modelUsed);
    }

    private static string BuildConversationPrompt(ReflectionSession session)
    {
        StringBuilder sb = new();
        AppendConversationContext(sb, session);
        return sb.ToString().Trim();
    }

    private static string BuildHypothesisPrompt(ReflectionSession session, IReadOnlyList<PedagogyChunk> contextChunks)
    {
        StringBuilder sb = new();
        AppendConversationContext(sb, session);
        sb.AppendLine();
        sb.AppendLine("Pädagogische Leitgedanken für die Bedarfs-Hypothese:");

        if (contextChunks.Count == 0)
        {
            sb.AppendLine("- Kein spezifischer Baustein gefunden. Nutze allgemeine bindungsorientierte Einordnung nach Nähe, Autonomie oder Erschöpfung.");
        }
        else
        {
            for (int i = 0; i < contextChunks.Count; i++)
            {
                ChunkCoachingContext coaching = contextChunks[i].ToCoachingContext();
                sb.AppendLine(CultureInfo.InvariantCulture, $"Leitgedanke {i + 1}:");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Kernkonzept: {coaching.CoreConcept}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Perspektivwechsel: {coaching.ReframingPerspective}");
            }
        }

        return sb.ToString().Trim();
    }

    private static string BuildImpulsePrompt(ReflectionSession session, IReadOnlyList<PedagogyChunk> contextChunks)
    {
        StringBuilder sb = new();
        AppendConversationContext(sb, session);
        sb.AppendLine();
        sb.AppendLine("Pädagogische Coaching-Impulse:");

        if (contextChunks.Count == 0)
        {
            sb.AppendLine("- Kein spezifischer Baustein gefunden. Nutze allgemeine bindungsorientierte Entlastung und Ko-Regulation.");
        }
        else
        {
            for (int i = 0; i < contextChunks.Count; i++)
            {
                ChunkCoachingContext coaching = contextChunks[i].ToCoachingContext();
                sb.AppendLine(CultureInfo.InvariantCulture, $"Impuls {i + 1}:");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Kernkonzept: {coaching.CoreConcept}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Perspektivwechsel: {coaching.ReframingPerspective}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Handlungsideen: {string.Join(" | ", coaching.ActionableIdeas)}");
                sb.AppendLine(CultureInfo.InvariantCulture, $"  Reflexionsfrage: {coaching.ReflectionQuestion}");
            }
        }

        return sb.ToString().Trim();
    }

    private static void AppendConversationContext(StringBuilder sb, ReflectionSession session)
    {
        sb.AppendLine(CultureInfo.InvariantCulture, $"Alter des Kindes: {session.ChildAgeYears} Jahre");
        sb.AppendLine();
        sb.AppendLine("Bisheriger Gesprächsverlauf:");

        foreach (DomainChatMessage msg in session.ConversationHistory)
        {
            if (string.Equals(msg.Role, ChatRoles.System, StringComparison.Ordinal))
            {
                continue;
            }

            string speaker = string.Equals(msg.Role, ChatRoles.User, StringComparison.Ordinal) ? "Elternteil" : "Coach";
            sb.AppendLine(CultureInfo.InvariantCulture, $"- {speaker}: {msg.Content}");
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI chat completion failed during '{TurnStage}'; falling back to grounded stub response.")]
    private partial void LogChatCompletionFallback(string turnStage, Exception exception);
}
