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
    ILogger<AiRagEngine>? logger = null) : IRagEngine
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
    private readonly ILogger<AiRagEngine> _logger = logger ?? NullLogger<AiRagEngine>.Instance;

    public async Task<string> GenerateClarifyingQuestionAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        string userPrompt = BuildConversationPrompt(session);

        try
        {
            string raw = await CompleteAsync(ClarifyingSystemPrompt, userPrompt, cancellationToken);
            string enforced = SingleQuestionGuardrail.Enforce(raw);
            if (string.IsNullOrWhiteSpace(enforced))
            {
                return string.Empty;
            }

            return SingleQuestionGuardrail.ContainsQuestion(enforced)
                ? enforced
                : string.Create(CultureInfo.InvariantCulture, $"{enforced} {StubRagEngine.DefaultClarifyingFocusQuestion}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(nameof(GenerateClarifyingQuestionAsync), ex);
            string fallback = await _fallbackEngine.GenerateClarifyingQuestionAsync(session, cancellationToken);
            return SingleQuestionGuardrail.Enforce(fallback);
        }
    }

    public async Task<string> GenerateHypothesisAsync(
        ReflectionSession session,
        IReadOnlyList<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contextChunks);

        string userPrompt = BuildHypothesisPrompt(session, contextChunks);

        try
        {
            string raw = await CompleteAsync(HypothesisSystemPrompt, userPrompt, cancellationToken);
            string enforced = SingleQuestionGuardrail.Enforce(raw);
            if (string.IsNullOrWhiteSpace(enforced))
            {
                return string.Empty;
            }

            return SingleQuestionGuardrail.ContainsQuestion(enforced)
                ? enforced
                : string.Create(CultureInfo.InvariantCulture, $"{enforced} {StubRagEngine.DefaultHypothesisConfirmationQuestion}");
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(nameof(GenerateHypothesisAsync), ex);
            string fallback = await _fallbackEngine.GenerateHypothesisAsync(session, contextChunks, cancellationToken);
            return SingleQuestionGuardrail.Enforce(fallback);
        }
    }

    public async Task<string> GenerateImpulseAsync(
        ReflectionSession session,
        List<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contextChunks);

        string userPrompt = BuildImpulsePrompt(session, contextChunks);

        try
        {
            string raw = await CompleteAsync(ImpulseSystemPrompt, userPrompt, cancellationToken);
            return SingleQuestionGuardrail.Enforce(raw);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(nameof(GenerateImpulseAsync), ex);
            string fallback = await _fallbackEngine.GenerateImpulseAsync(session, contextChunks, cancellationToken);
            return SingleQuestionGuardrail.Enforce(fallback);
        }
    }

    public async Task<string> GenerateClosingAsync(
        ReflectionSession session,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);

        string userPrompt = BuildConversationPrompt(session);

        try
        {
            string raw = await CompleteAsync(ClosingSystemPrompt, userPrompt, cancellationToken);
            return SingleQuestionGuardrail.StripQuestions(raw);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(nameof(GenerateClosingAsync), ex);
            string fallback = await _fallbackEngine.GenerateClosingAsync(session, cancellationToken);
            return SingleQuestionGuardrail.StripQuestions(fallback);
        }
    }

    private async Task<string> CompleteAsync(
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
        return response.Text;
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

    private static string BuildImpulsePrompt(ReflectionSession session, List<PedagogyChunk> contextChunks)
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
