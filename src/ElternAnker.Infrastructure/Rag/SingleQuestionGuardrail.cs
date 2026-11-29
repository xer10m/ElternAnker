namespace ElternAnker.Infrastructure.Rag;

/// <summary>
/// Enforces the single-question guardrail so parents are never overwhelmed by multiple questions in one turn.
/// </summary>
public static class SingleQuestionGuardrail
{
    private static readonly char[] _statementDelimiters = ['.', '!', '\n'];

    public static bool ContainsQuestion(string? text) =>
        !string.IsNullOrWhiteSpace(text) && text.Contains('?', StringComparison.Ordinal);

    public static string Enforce(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string trimmed = text.Trim();
        int firstQuestionMark = trimmed.IndexOf('?', StringComparison.Ordinal);
        if (firstQuestionMark < 0)
        {
            return trimmed;
        }

        int lastQuestionMark = trimmed.LastIndexOf('?');
        if (lastQuestionMark == firstQuestionMark)
        {
            return trimmed;
        }

        // If declarative coaching prose follows an opening rhetorical question, neutralize earlier '?'
        // so the coaching body and final reflection question remain intact.
        ReadOnlySpan<char> between = trimmed.AsSpan(firstQuestionMark + 1, lastQuestionMark - firstQuestionMark - 1);
        if (between.IndexOfAny(_statementDelimiters) >= 0)
        {
            string prefix = trimmed[..lastQuestionMark].Replace('?', '.');
            return $"{prefix}{trimmed[lastQuestionMark..]}".Trim();
        }

        // Otherwise, stacked trailing questions: keep up to and including the first question.
        return trimmed[..(firstQuestionMark + 1)].Trim();
    }
}
