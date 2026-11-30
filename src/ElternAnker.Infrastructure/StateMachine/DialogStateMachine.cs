using System.Globalization;
using ElternAnker.Infrastructure.Abstractions;
using ElternAnker.Infrastructure.Domain;
using ElternAnker.Infrastructure.Rag;

namespace ElternAnker.Infrastructure.StateMachine;

public sealed class DialogStateMachine(
    IPedagogyVectorStore vectorStore,
    IRagEngine ragEngine) : IDialogStateMachine
{
    private const int DefaultSearchLimit = 2;

    private const string FallbackImpulseQuestion =
        "Wie klingt dieser Gedanke für deinen Alltag?";

    private const string FallbackImpulseFull =
        $"Hinter herausforderndem Verhalten steht oft ein ungestilltes Bedürfnis nach Nähe oder Autonomie. {FallbackImpulseQuestion}";

    private readonly IPedagogyVectorStore _vectorStore = vectorStore;
    private readonly IRagEngine _ragEngine = ragEngine;

    public async Task<DialogTurnResult> ProcessTurnAsync(
        ReflectionSession session,
        string userMessage,
        CancellationToken cancellationToken = default)
    {
        // 1. Record incoming user turn
        session.ConversationHistory.Add(new ChatMessage(ChatRoles.User, userMessage, DateTimeOffset.UtcNow));

        string assistantMessage;
        SessionState nextState;
        string? selectedImpulse = session.SelectedImpulse;
        IReadOnlyList<string> retrievedChunkIds = session.RetrievedChunkIds;

        // 2. Handle 4-turn state transitions with single-question / zero-question guardrails
        switch (session.CurrentState)
        {
            case SessionState.CollectingContext:
                string rawClarifying = await _ragEngine.GenerateClarifyingQuestionAsync(session, cancellationToken);
                assistantMessage = EnsureSingleQuestion(
                    rawClarifying,
                    StubRagEngine.DefaultClarifyingQuestion,
                    StubRagEngine.DefaultClarifyingFocusQuestion,
                    separator: " ");
                nextState = SessionState.HypothesisFallback;
                break;

            case SessionState.HypothesisFallback:
                string hypothesisQuery = BuildUserContextQuery(session.ConversationHistory);
                IReadOnlyList<PedagogyChunk> hypothesisChunks = await _vectorStore.SearchAsync(
                    hypothesisQuery,
                    session.ChildAgeYears,
                    limit: DefaultSearchLimit,
                    cancellationToken);
                string rawHypothesis = await _ragEngine.GenerateHypothesisAsync(session, hypothesisChunks, cancellationToken);
                assistantMessage = EnsureSingleQuestion(
                    rawHypothesis,
                    StubRagEngine.DefaultHypothesis,
                    StubRagEngine.DefaultHypothesisConfirmationQuestion,
                    separator: " ");
                nextState = SessionState.DeliveringImpulse;
                break;

            case SessionState.DeliveringImpulse:
                string impulseQuery = BuildUserContextQuery(session.ConversationHistory);
                IReadOnlyList<PedagogyChunk> impulseChunks = await _vectorStore.SearchAsync(
                    impulseQuery,
                    session.ChildAgeYears,
                    limit: DefaultSearchLimit,
                    cancellationToken);
                retrievedChunkIds = impulseChunks.Select(c => c.Id).ToList();
                string rawImpulse = await _ragEngine.GenerateImpulseAsync(session, impulseChunks.ToList(), cancellationToken);
                assistantMessage = EnsureSingleQuestion(
                    rawImpulse,
                    FallbackImpulseFull,
                    FallbackImpulseQuestion,
                    separator: "\n\n");
                selectedImpulse = assistantMessage;
                nextState = SessionState.Reflecting;
                break;

            case SessionState.Reflecting:
                string rawClosing = await _ragEngine.GenerateClosingAsync(session, cancellationToken);
                string strippedClosing = SingleQuestionGuardrail.StripQuestions(rawClosing);
                assistantMessage = string.IsNullOrWhiteSpace(strippedClosing)
                    ? StubRagEngine.DefaultClosing
                    : strippedClosing;
                nextState = SessionState.AwaitingFeedback;
                break;

            case SessionState.AwaitingFeedback:
                assistantMessage = StubRagEngine.DefaultClosing;
                nextState = SessionState.AwaitingFeedback;
                break;

            default:
                assistantMessage = "Wie kann ich dich heute Abend bei deiner Reflexion unterstützen?";
                nextState = SessionState.CollectingContext;
                break;
        }

        // 3. Record assistant message
        session.ConversationHistory.Add(new ChatMessage(ChatRoles.Assistant, assistantMessage, DateTimeOffset.UtcNow));

        ReflectionSession updatedSession = session with
        {
            CurrentState = nextState,
            SelectedImpulse = selectedImpulse,
            RetrievedChunkIds = retrievedChunkIds
        };

        return new DialogTurnResult(updatedSession, assistantMessage);
    }

    private static string EnsureSingleQuestion(
        string rawMessage,
        string fallbackWhenEmpty,
        string fallbackQuestion,
        string separator)
    {
        string enforced = SingleQuestionGuardrail.Enforce(rawMessage);
        if (string.IsNullOrWhiteSpace(enforced))
        {
            return fallbackWhenEmpty;
        }

        return SingleQuestionGuardrail.ContainsQuestion(enforced)
            ? enforced
            : string.Create(CultureInfo.InvariantCulture, $"{enforced}{separator}{fallbackQuestion}");
    }

    private static string BuildUserContextQuery(IReadOnlyList<ChatMessage> history) =>
        string.Join(
            ' ',
            history
                .Where(m => string.Equals(m.Role, ChatRoles.User, StringComparison.Ordinal))
                .Select(m => m.Content));
}
