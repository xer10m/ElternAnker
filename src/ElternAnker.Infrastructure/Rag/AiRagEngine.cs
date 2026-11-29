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
    private const string SystemPrompt = """
        Du bist ein warmer, bindungsorientierter Eltern-Coach („Abendlicht“).
        Regeln für deine Antwort:
        - Sprich den Elternteil liebevoll, wertfrei und auf Augenhöhe per „Du“ an.
        - Nenne NIEMALS Quellen, Podcasts, Studien oder Host-Namen (wörtliche Beispielsätze für das Gespräch mit dem Kind sind erwünscht).
        - Bleibe inhaltlich eng an den bereitgestellten pädagogischen Coaching-Impulsen geerdet.
        - Antworte kompakt (ca. 4–6 Sätze): gib einen entlastenden Perspektivwechsel, einen konkreten alltagstauglichen Mikro-Impuls und schließe mit GENAU EINER sanften, offenen Reflexionsfrage ab.
        - Stelle an den Elternteil in der gesamten Antwort MAXIMAL EINE Frage.
        """;

    private static readonly StubRagEngine _fallbackEngine = new();

    private readonly IChatClient _chatClient = chatClient;
    private readonly ILogger<AiRagEngine> _logger = logger ?? NullLogger<AiRagEngine>.Instance;

    public async Task<string> GenerateImpulseAsync(
        ReflectionSession session,
        List<PedagogyChunk> contextChunks,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(contextChunks);

        string userPrompt = BuildUserPrompt(session, contextChunks);

        List<AiChatMessage> messages =
        [
            new(ChatRole.System, SystemPrompt),
            new(ChatRole.User, userPrompt)
        ];

        try
        {
            ChatResponse response = await _chatClient.GetResponseAsync(messages, cancellationToken: cancellationToken);
            return SingleQuestionGuardrail.Enforce(response.Text);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            LogChatCompletionFallback(ex);
            string fallback = await _fallbackEngine.GenerateImpulseAsync(session, contextChunks, cancellationToken);
            return SingleQuestionGuardrail.Enforce(fallback);
        }
    }

    private static string BuildUserPrompt(ReflectionSession session, List<PedagogyChunk> contextChunks)
    {
        StringBuilder sb = new();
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

    [LoggerMessage(Level = LogLevel.Warning, Message = "AI chat completion failed; falling back to grounded stub impulse.")]
    private partial void LogChatCompletionFallback(Exception exception);
}
