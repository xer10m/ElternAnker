namespace ElternAnker.Infrastructure.Rag;

/// <summary>
/// Enforces the single-question guardrail so parents are never overwhelmed by multiple questions in one turn,
/// while preserving quoted direct-speech example phrases addressed to the child (e.g. 'Magst du ...?').
/// </summary>
public static class SingleQuestionGuardrail
{
    private static readonly char[] _statementDelimiters = ['.', '!', '\n'];

    public static bool ContainsQuestion(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        ReadOnlySpan<char> span = text.AsSpan().Trim();
        bool[] quotedMask = BuildQuotedMask(span);
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] == '?' && !quotedMask[i])
            {
                return true;
            }
        }

        return false;
    }

    public static string Enforce(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string trimmed = text.Trim();
        ReadOnlySpan<char> span = trimmed.AsSpan();
        bool[] quotedMask = BuildQuotedMask(span);

        List<int> unquotedQuestions = [];
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] == '?' && !quotedMask[i])
            {
                unquotedQuestions.Add(i);
            }
        }

        if (unquotedQuestions.Count <= 1)
        {
            return trimmed;
        }

        int firstQuestionMark = unquotedQuestions[0];
        int lastQuestionMark = unquotedQuestions[^1];

        // If declarative coaching prose follows an opening rhetorical question, neutralize earlier unquoted '?'
        // while keeping quoted child-directed questions and the final reflection question intact.
        if (ContainsUnquotedDelimiter(span, quotedMask, firstQuestionMark + 1, lastQuestionMark))
        {
            char[] buffer = trimmed.ToCharArray();
            for (int i = 0; i < unquotedQuestions.Count - 1; i++)
            {
                buffer[unquotedQuestions[i]] = '.';
            }

            return new string(buffer).Trim();
        }

        // Otherwise, stacked trailing parent questions: keep up to and including the first unquoted question.
        return trimmed[..(firstQuestionMark + 1)].Trim();
    }

    /// <summary>
    /// Removes or neutralizes all unquoted questions so closing turns conclude warmly without opening a new thread,
    /// while preserving quoted example phrases.
    /// </summary>
    public static string StripQuestions(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string trimmed = text.Trim();
        ReadOnlySpan<char> span = trimmed.AsSpan();
        bool[] quotedMask = BuildQuotedMask(span);

        List<int> unquotedQuestions = [];
        for (int i = 0; i < span.Length; i++)
        {
            if (span[i] == '?' && !quotedMask[i])
            {
                unquotedQuestions.Add(i);
            }
        }

        if (unquotedQuestions.Count == 0)
        {
            return trimmed;
        }

        int lastQuestionMark = unquotedQuestions[^1];
        bool onlyTrailingQuestions = span[(lastQuestionMark + 1)..].IsWhiteSpace();
        int keepLength = trimmed.Length;

        if (onlyTrailingQuestions)
        {
            int lastStatementDelimiter = FindLastUnquotedDelimiter(span, quotedMask, lastQuestionMark);
            if (lastStatementDelimiter > 0 && !span[..(lastStatementDelimiter + 1)].IsWhiteSpace())
            {
                keepLength = lastStatementDelimiter + 1;
            }
        }

        char[] buffer = trimmed[..keepLength].ToCharArray();
        foreach (int index in unquotedQuestions)
        {
            if (index < keepLength)
            {
                buffer[index] = '.';
            }
        }

        return new string(buffer).Trim();
    }

    private static int FindLastUnquotedDelimiter(
        ReadOnlySpan<char> text,
        bool[] quotedMask,
        int endExclusive)
    {
        for (int i = endExclusive - 1; i >= 0; i--)
        {
            if (!quotedMask[i] && _statementDelimiters.Contains(text[i]))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool ContainsUnquotedDelimiter(
        ReadOnlySpan<char> text,
        bool[] quotedMask,
        int startInclusive,
        int endExclusive)
    {
        for (int i = startInclusive; i < endExclusive; i++)
        {
            if (!quotedMask[i] && _statementDelimiters.Contains(text[i]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool[] BuildQuotedMask(ReadOnlySpan<char> text)
    {
        bool[] mask = new bool[text.Length];
        int i = 0;

        while (i < text.Length)
        {
            char c = text[i];
            int closeIndex = c switch
            {
                '"' => FindClosingChar(text, i + 1, '"'),
                '„' => FindClosingAny(text, i + 1, '“', '”', '"'),
                '“' => FindClosingChar(text, i + 1, '”'),
                '»' => FindClosingChar(text, i + 1, '«'),
                '«' => FindClosingChar(text, i + 1, '»'),
                '‚' => FindClosingAny(text, i + 1, '‘', '’', '\''),
                '‘' => FindClosingChar(text, i + 1, '’'),
                '\'' when IsOpeningSingleQuote(text, i) => FindClosingSingleQuote(text, i + 1),
                _ => -1
            };

            if (closeIndex > i)
            {
                for (int k = i; k <= closeIndex; k++)
                {
                    mask[k] = true;
                }

                i = closeIndex + 1;
            }
            else
            {
                i++;
            }
        }

        return mask;
    }

    private static int FindClosingChar(ReadOnlySpan<char> text, int startIndex, char closing)
    {
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                return -1;
            }

            if (text[i] == closing)
            {
                return i;
            }
        }

        return -1;
    }

    private static int FindClosingAny(ReadOnlySpan<char> text, int startIndex, char c1, char c2, char c3)
    {
        for (int i = startIndex; i < text.Length; i++)
        {
            char ch = text[i];
            if (ch == '\n')
            {
                return -1;
            }

            if (ch == c1 || ch == c2 || ch == c3)
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsOpeningSingleQuote(ReadOnlySpan<char> text, int index) =>
        index == 0 || !char.IsLetterOrDigit(text[index - 1]);

    private static int FindClosingSingleQuote(ReadOnlySpan<char> text, int startIndex)
    {
        for (int i = startIndex; i < text.Length; i++)
        {
            if (text[i] == '\n')
            {
                return -1;
            }

            if (text[i] == '\'' && !IsInWordApostrophe(text, i))
            {
                return i;
            }
        }

        return -1;
    }

    private static bool IsInWordApostrophe(ReadOnlySpan<char> text, int index) =>
        index > 0 &&
        index + 1 < text.Length &&
        char.IsLetterOrDigit(text[index - 1]) &&
        char.IsLetterOrDigit(text[index + 1]);
}
