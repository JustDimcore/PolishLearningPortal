using PolishApp.Api.Features.Content;

namespace PolishApp.Api.Features.Exercises;

/// <summary>
/// A cheap filter in front of the review queue: does an answer look like an attempt at one of the accepted answers?
/// Garbage (another alphabet, a different length, unrelated words) is marked wrong at once and never queued.
/// Word order is free in Polish, so words are compared as a bag, and by their beginning, so a wrong ending
/// (<c>mleko</c> for <c>mleka</c>) still counts as the same word: that is a real mistake for review.
/// </summary>
internal static class AnswerAttempt
{
    /// <summary>Share of matching words (of the longer of the two sentences) needed to count as an attempt.</summary>
    public const double Threshold = 0.5;

    /// <summary>Leading letters compared (diacritics dropped): enough to ignore most endings.</summary>
    private const int StemLength = 4;

    public static bool IsAttempt(string answer, IReadOnlyList<string> references) =>
        references.Any(reference => Similarity(answer, reference) >= Threshold);

    /// <summary>
    /// 0..1: matched words divided by the word count of the longer sentence; 0 when the answer is not Latin letters
    /// or its length is far from the reference's.
    /// </summary>
    public static double Similarity(string answer, string reference)
    {
        var given = Words(answer);
        var expected = Words(reference);
        if (given.Count == 0 || expected.Count == 0 || !IsLatin(answer))
        {
            return 0;
        }

        if (given.Count * 2 < expected.Count || given.Count > expected.Count * 2 + 1)
        {
            return 0;
        }

        var unmatched = expected.Select(PolishText.WithoutDiacritics).ToList();
        var matched = 0;
        foreach (var word in given.Select(PolishText.WithoutDiacritics))
        {
            var index = unmatched.FindIndex(other => SameWord(word, other));
            if (index >= 0)
            {
                matched++;
                unmatched.RemoveAt(index);
            }
        }

        return (double)matched / Math.Max(given.Count, expected.Count);
    }

    private static List<string> Words(string text) =>
        [.. PolishText.AnswerKey(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => w.Trim('.', ',', '!', '?', ';', ':', '…', '"', '\'', '«', '»', '-'))
            .Where(w => w.Length > 0)];

    /// <summary>
    /// The same word, maybe with another ending: <c>kot</c> and <c>kota</c>, <c>wody</c> and <c>wodę</c>.
    /// Short words (<c>w</c>, <c>do</c>) must be equal.
    /// </summary>
    private static bool SameWord(string a, string b)
    {
        var shorter = Math.Min(a.Length, b.Length);
        if (shorter < 3)
        {
            return a == b;
        }

        // The last letter of the shorter word may be its ending (wody / wodę / wodzie): it is not compared.
        var length = Math.Min(StemLength, shorter - 1);
        return a.AsSpan(0, length).SequenceEqual(b.AsSpan(0, length));
    }

    /// <summary>Most letters are Latin (Polish letters included): Cyrillic or digits mean it is not a Polish sentence.</summary>
    private static bool IsLatin(string text)
    {
        var letters = text.Where(char.IsLetter).ToList();
        if (letters.Count == 0)
        {
            return false;
        }

        var latin = letters.Count(c => PolishText.WithoutDiacritics(c.ToString()) is [>= 'a' and <= 'z']);
        return latin >= letters.Count * 0.9;
    }
}
