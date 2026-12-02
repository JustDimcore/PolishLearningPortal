using System.Text;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Lessons;
using YamlDotNet.Core;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace PolishApp.Api.Features.Exercises;

/// <summary>
/// The exercise bank (content/exercises/&lt;lesson&gt;.yaml), loaded and validated once at startup.
/// Answers stay on the server: the client gets <see cref="Exercise"/> views and sends answers to <see cref="Check"/>.
/// </summary>
internal sealed class ExerciseBank
{
    public const int SessionSize = 10;
    public const string Gap = "___";
    private const string Directory = "exercises";

    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    private readonly Dictionary<string, Definition> _byId;
    private readonly IReadOnlyList<ExerciseSet> _sets;
    private readonly LessonCatalog _lessons;

    private ExerciseBank(Dictionary<string, Definition> byId, IReadOnlyList<ExerciseSet> sets, LessonCatalog lessons)
    {
        _byId = byId;
        _sets = sets;
        _lessons = lessons;
    }

    public ExerciseSetsResponse Sets => new(_sets);

    public bool HasLesson(string lesson) => _sets.Any(s => s.Lesson == lesson);

    /// <summary>Up to <see cref="SessionSize"/> exercises of a lesson in random order.</summary>
    public SessionResponse LessonSession(string lesson) =>
        new(lesson, [.. Shuffle(_byId.Values.Where(d => d.View.Lesson == lesson)).Take(SessionSize).Select(d => d.View)]);

    /// <summary>The given exercises in random order (e.g. to repeat mistakes); null when an id is unknown.</summary>
    public SessionResponse? CustomSession(IEnumerable<string> ids)
    {
        var definitions = new List<Definition>();
        foreach (var id in ids.Distinct(StringComparer.Ordinal))
        {
            if (!_byId.TryGetValue(id, out var definition))
            {
                return null;
            }

            definitions.Add(definition);
        }

        return new SessionResponse(null, [.. Shuffle(definitions).Select(d => d.View)]);
    }

    public bool TryGet(string id, out int gaps)
    {
        gaps = _byId.TryGetValue(id, out var definition) ? definition.Accepted.Count : 0;
        return gaps > 0;
    }

    /// <summary>A fingerprint of the exercise (task, answers, explanation): a review written for another one is outdated.</summary>
    public string Version(string id) => _byId[id].Version;

    /// <summary>The accepted answers of each gap, in order.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Accepted(string id) => _byId[id].Accepted;

    /// <summary>The reference translations of a translation exercise; empty for other types.</summary>
    public IReadOnlyList<string> References(string id) =>
        _byId[id] is { View: TranslationExercise } definition ? definition.Accepted[0] : [];

    /// <summary>
    /// Checks answers deterministically. Case, extra spaces, commas and a final dot are ignored; diacritics are not.
    /// Order: an accepted answer; a known mistake from the bank (its explanation becomes the details, after the
    /// general one); the right word with wrong diacritics ("almost", naming the letters); otherwise wrong.
    /// </summary>
    /// <param name="settled">
    /// False only when the verdict is a plain "wrong" for an open-ended exercise: the answer is unknown to the bank
    /// and may still be a correct translation, so Claude should judge it.
    /// </param>
    public CheckResponse Check(string id, IReadOnlyList<string> answers, out bool settled)
    {
        var definition = _byId[id];
        settled = true;
        if (answers.Count == 0)
        {
            return new CheckResponse(
                Verdict.Skipped,
                [.. definition.Accepted.Select(a => new AnswerCheck("", a[0], Verdict.Skipped, []))],
                definition.Explanation,
                null,
                false);
        }

        // A known mistake is only defined for single-answer exercises.
        if (answers.Count == 1 && definition.Mistakes.FirstOrDefault(m => m.Key == PolishText.AnswerKey(answers[0])) is { } known)
        {
            return new CheckResponse(
                known.Verdict,
                [new AnswerCheck(answers[0], known.Corrected, known.Verdict, [])],
                definition.Explanation,
                known.Explanation,
                false);
        }

        var checks = definition.Accepted.Select((accepted, i) => CheckOne(answers[i], accepted)).ToList();
        var verdict = checks.All(c => c.Verdict == Verdict.Correct) ? Verdict.Correct
            : checks.Any(c => c.Verdict == Verdict.Wrong) ? Verdict.Wrong
            : Verdict.Almost;
        settled = verdict != Verdict.Wrong || definition.View is not TranslationExercise;
        return new CheckResponse(verdict, checks, definition.Explanation, null, false);
    }

    /// <summary>
    /// Describes the exercise and the learner's answer for a prompt to Claude. Labels are English; the content
    /// (Polish sentence, Russian instruction) is passed as is.
    /// </summary>
    public string Describe(string id, IReadOnlyList<string> answers)
    {
        var definition = _byId[id];
        var text = new StringBuilder();
        string Plain(GapText gap) =>
            MarkdownContentParser.ToPlainText(gap.Before) + (gap.HasGap ? Gap : "") + MarkdownContentParser.ToPlainText(gap.After);

        // Lesson context lets Claude stay within what the learner has covered.
        if (_lessons.Find(definition.View.Lesson) is { } lesson)
        {
            var covered = _lessons.Outline.Groups
                .SelectMany(g => g.Lessons)
                .Where(l => l.Number <= lesson.Number)
                .Select(l => $"{l.Title} ({l.Subtitle})");
            text.AppendLine($"Lesson: {lesson.Title} ({lesson.Subtitle})");
            text.AppendLine($"Lessons covered so far: {string.Join("; ", covered)}");
        }

        text.AppendLine($"Exercise type: {definition.View.GetType().Name.Replace("Exercise", "", StringComparison.Ordinal)}");
        text.AppendLine($"Instruction: {definition.View.Instruction}");
        switch (definition.View)
        {
            case FillGapExercise e:
                text.AppendLine($"Sentence: {Plain(e.Sentence)}");
                text.AppendLine($"Base form: {e.Base}");
                break;
            case MultipleChoiceExercise e:
                text.AppendLine($"Prompt: {Plain(e.Prompt)}");
                text.AppendLine($"Options: {string.Join(", ", e.Options)}");
                break;
            case DeclensionTableExercise e:
                text.AppendLine($"Word: {e.Word}");
                text.AppendLine($"Rows to fill: {string.Join("; ", e.Rows.Where(r => r.Given is null).Select(r => r.Label))}");
                break;
            case TranslationExercise e:
                text.AppendLine($"Russian sentence: {e.Source}");
                break;
        }

        if (definition.View.Translation is { } translation)
        {
            text.AppendLine($"Translation: {translation}");
        }

        text.AppendLine($"Correct answer(s): {string.Join(" | ", definition.Accepted.Select(a => string.Join(" / ", a)))}");
        text.AppendLine(answers.Count == 0
            ? "Learner's answer: (none — the learner chose \"I don't know\")"
            : $"Learner's answer: {string.Join(" | ", answers)}");
        text.Append($"Teacher's note: {MarkdownContentParser.ToPlainText(definition.Explanation)}");
        return text.ToString();
    }

    private static AnswerCheck CheckOne(string given, IReadOnlyList<string> accepted)
    {
        var canonical = PolishText.AnswerKey(given);
        if (accepted.FirstOrDefault(a => PolishText.AnswerKey(a) == canonical) is { } match)
        {
            return new AnswerCheck(given, match, Verdict.Correct, []);
        }

        var loose = PolishText.WithoutDiacritics(canonical);
        var near = accepted.FirstOrDefault(a => PolishText.WithoutDiacritics(PolishText.AnswerKey(a)) == loose);
        return near is null
            ? new AnswerCheck(given, accepted[0], Verdict.Wrong, [])
            : new AnswerCheck(given, near, Verdict.Almost, LetterSlips(canonical, PolishText.AnswerKey(near)));
    }

    /// <summary>
    /// The letters typed without (or with the wrong) diacritic: "kobiete" for "kobietę" gives ę → e.
    /// Both keys have the same length here, since stripping diacritics maps letter to letter.
    /// </summary>
    internal static IReadOnlyList<LetterSlip> LetterSlips(string given, string expected) =>
        [.. given.Zip(expected)
            .Where(pair => pair.First != pair.Second)
            .Select(pair => new LetterSlip(pair.Second.ToString(), pair.First.ToString()))
            .Distinct()];

    private static List<T> Shuffle<T>(IEnumerable<T> items)
    {
        var list = items.ToList();
        Random.Shared.Shuffle(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(list));
        return list;
    }

    /// <exception cref="ContentValidationException">A file is invalid or refers to an unknown lesson.</exception>
    public static ExerciseBank Load(string contentRoot, LessonCatalog lessons)
    {
        var errors = new List<ContentError>();
        var byId = new Dictionary<string, Definition>(StringComparer.Ordinal);
        var path = Path.Combine(contentRoot, Directory);

        if (System.IO.Directory.Exists(path))
        {
            foreach (var filePath in System.IO.Directory.EnumerateFiles(path, "*.yaml").Order(StringComparer.Ordinal))
            {
                var file = $"{Directory}/{Path.GetFileName(filePath)}";
                foreach (var definition in ReadFile(file, File.ReadAllText(filePath, Encoding.UTF8), lessons, errors))
                {
                    if (!byId.TryAdd(definition.View.Id, definition))
                    {
                        errors.Add(new ContentError(file, 0, $"Duplicate exercise id '{definition.View.Id}'"));
                    }
                }
            }
        }

        if (errors.Count > 0)
        {
            throw new ContentValidationException(errors);
        }

        var sets = byId.Values
            .GroupBy(d => d.View.Lesson)
            .Select(g => (Lesson: lessons.Find(g.Key)!, Count: g.Count()))
            .OrderBy(x => x.Lesson.Number)
            .Select(x => new ExerciseSet(x.Lesson.Slug, x.Lesson.Number, x.Lesson.Title, x.Count))
            .ToList();

        return new ExerciseBank(byId, sets, lessons);
    }

    /// <summary>Parses one bank file; problems go to <paramref name="errors"/> and the offending exercise is skipped.</summary>
    internal static IEnumerable<Definition> ReadFile(string file, string yaml, LessonCatalog lessons, List<ContentError> errors)
    {
        BankFile? bank;
        try
        {
            bank = Yaml.Deserialize<BankFile>(yaml);
        }
        catch (YamlException ex)
        {
            errors.Add(new ContentError(file, (int)ex.Start.Line, ex.InnerException?.Message ?? ex.Message));
            return [];
        }

        var expectedLesson = Path.GetFileNameWithoutExtension(file);
        if (bank?.Lesson != expectedLesson)
        {
            errors.Add(new ContentError(file, 0, $"'lesson' must match the file name \"{expectedLesson}\""));
            return [];
        }

        if (lessons.Find(bank.Lesson) is null)
        {
            errors.Add(new ContentError(file, 0, $"Lesson '{bank.Lesson}' does not exist"));
            return [];
        }

        var result = new List<Definition>();
        foreach (var entry in bank.Exercises)
        {
            var errorsBefore = errors.Count;
            var definition = ReadExercise(file, bank.Lesson, entry, errors);
            if (definition is not null)
            {
                definition = definition with { Mistakes = ReadMistakes(file, entry, definition, errors) };
            }

            if (definition is not null && errors.Count == errorsBefore)
            {
                result.Add(definition);
            }
        }

        return result;
    }

    /// <summary>
    /// Typical wrong answers written with the exercise, so the most common slips are explained at once
    /// without asking Claude. Only for single-answer exercises.
    /// </summary>
    private static List<KnownMistake> ReadMistakes(string file, ExerciseEntry e, Definition definition, List<ContentError> errors)
    {
        if (e.Mistakes is not { Count: > 0 })
        {
            return [];
        }

        void Error(string message) => errors.Add(new ContentError(file, 0, $"exercise '{e.Id}': {message}"));
        if (definition.Accepted.Count != 1)
        {
            Error("'mistakes' are only supported for exercises with a single answer");
            return [];
        }

        var accepted = definition.Accepted[0];
        var result = new List<KnownMistake>();
        foreach (var m in e.Mistakes)
        {
            if (string.IsNullOrWhiteSpace(m.Answer) || string.IsNullOrWhiteSpace(m.Explanation))
            {
                Error("every mistake needs 'answer' and 'explanation'");
                continue;
            }

            var key = PolishText.AnswerKey(m.Answer);
            if (accepted.Any(a => PolishText.AnswerKey(a) == key))
            {
                Error($"mistake '{m.Answer}' is one of the accepted answers");
                continue;
            }

            if (result.Any(r => r.Key == key))
            {
                Error($"mistake '{m.Answer}' is listed twice");
                continue;
            }

            if (definition.View is MultipleChoiceExercise choice && !choice.Options.Contains(m.Answer))
            {
                Error($"mistake '{m.Answer}' is not one of the options");
                continue;
            }

            var verdict = m.Verdict switch
            {
                null or "wrong" => Verdict.Wrong,
                "almost" => Verdict.Almost,
                _ => (Verdict?)null,
            };
            if (verdict is null)
            {
                Error($"mistake '{m.Answer}': 'verdict' must be wrong or almost");
                continue;
            }

            result.Add(new KnownMistake(
                key,
                verdict.Value,
                string.IsNullOrWhiteSpace(m.Corrected) ? accepted[0] : m.Corrected,
                MarkdownContentParser.ParseInline(file, 0, m.Explanation, errors)));
        }

        return result;
    }

    private static Definition? ReadExercise(string file, string lesson, ExerciseEntry e, List<ContentError> errors)
    {
        var where = $"exercise '{e.Id ?? "?"}'";
        void Error(string message) => errors.Add(new ContentError(file, 0, $"{where}: {message}"));

        if (string.IsNullOrWhiteSpace(e.Id))
        {
            Error("'id' is required");
            return null;
        }

        if (string.IsNullOrWhiteSpace(e.Instruction))
        {
            Error("'instruction' is required");
        }

        if (string.IsNullOrWhiteSpace(e.Explanation))
        {
            Error("'explanation' is required");
        }

        var explanation = string.IsNullOrWhiteSpace(e.Explanation) ? [] : MarkdownContentParser.ParseInline(file, 0, e.Explanation, errors);
        var instruction = e.Instruction ?? "";

        switch (e.Type)
        {
            case "fill-gap":
            {
                var sentence = ParseGapText(e.Sentence, requireGap: true, Error, file, errors);
                if (string.IsNullOrWhiteSpace(e.Base))
                {
                    Error("'base' is required");
                }

                if (e.Answers is not { Count: > 0 } || e.Answers.Any(string.IsNullOrWhiteSpace))
                {
                    Error("'answers' needs at least one non-empty answer");
                    return null;
                }

                return sentence is null
                    ? null
                    : new Definition(
                        new FillGapExercise(e.Id, lesson, instruction, e.Translation, sentence, e.Base ?? ""),
                        [e.Answers],
                        explanation);
            }

            case "multiple-choice":
            {
                var prompt = ParseGapText(e.Prompt, requireGap: false, Error, file, errors);
                if (e.Options is not { Count: >= 2 } || e.Options.Distinct(StringComparer.Ordinal).Count() != e.Options.Count)
                {
                    Error("'options' needs at least two distinct options");
                    return null;
                }

                if (e.Answer is null || !e.Options.Contains(e.Answer))
                {
                    Error("'answer' must be one of the options");
                    return null;
                }

                return prompt is null
                    ? null
                    : new Definition(
                        new MultipleChoiceExercise(e.Id, lesson, instruction, e.Translation, prompt, e.Options),
                        [[e.Answer]],
                        explanation);
            }

            case "declension-table":
            {
                if (string.IsNullOrWhiteSpace(e.Word))
                {
                    Error("'word' is required");
                }

                if (e.Rows is not { Count: > 0 } || e.Rows.Any(r => string.IsNullOrWhiteSpace(r.Label) || string.IsNullOrWhiteSpace(r.Answer)))
                {
                    Error("'rows' need a label and an answer each");
                    return null;
                }

                var open = e.Rows.Where(r => !r.Given).ToList();
                if (open.Count == 0)
                {
                    Error("at least one row must be left to fill in");
                    return null;
                }

                return new Definition(
                    new DeclensionTableExercise(
                        e.Id,
                        lesson,
                        instruction,
                        e.Translation,
                        e.Word ?? "",
                        [.. e.Rows.Select(r => new DeclensionRow(r.Label!, r.Given ? r.Answer : null))]),
                    [.. open.Select(r => (IReadOnlyList<string>)[r.Answer!])],
                    explanation);
            }

            case "translation":
            {
                if (string.IsNullOrWhiteSpace(e.Source))
                {
                    Error("'source' (the Russian sentence) is required");
                }

                if (e.Answers is not { Count: > 0 } || e.Answers.Any(string.IsNullOrWhiteSpace))
                {
                    Error("'answers' needs at least one reference translation");
                    return null;
                }

                return new Definition(
                    new TranslationExercise(e.Id, lesson, instruction, null, e.Source ?? ""),
                    [e.Answers],
                    explanation);
            }

            default:
                Error($"unknown type '{e.Type}'; expected fill-gap, multiple-choice, declension-table or translation");
                return null;
        }
    }

    private static GapText? ParseGapText(string? text, bool requireGap, Action<string> error, string file, List<ContentError> errors)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            error(requireGap ? "'sentence' is required" : "'prompt' is required");
            return null;
        }

        var parts = text.Split(Gap);
        if (parts.Length > 2 || (requireGap && parts.Length != 2))
        {
            error($"the text needs {(requireGap ? "exactly one" : "at most one")} gap ({Gap})");
            return null;
        }

        IReadOnlyList<InlineSpan> Inline(string part) =>
            string.IsNullOrWhiteSpace(part) ? [] : MarkdownContentParser.ParseInline(file, 0, part, errors);

        // Markdown trims the edges of a part; keep the spaces around the gap explicit.
        var before = Inline(parts[0]).ToList();
        if (parts.Length == 2 && parts[0].EndsWith(' ') && before.Count > 0)
        {
            before[^1] = before[^1] with { Text = before[^1].Text + " " };
        }

        var after = parts.Length == 2 ? Inline(parts[1]).ToList() : [];
        if (parts.Length == 2 && parts[1].StartsWith(' ') && after.Count > 0)
        {
            after[0] = after[0] with { Text = " " + after[0].Text };
        }

        return new GapText(before, parts.Length == 2, after);
    }

    /// <summary>An exercise with its accepted answers: one list of accepted forms per gap.</summary>
    internal sealed record Definition(Exercise View, IReadOnlyList<IReadOnlyList<string>> Accepted, IReadOnlyList<InlineSpan> Explanation)
    {
        public IReadOnlyList<KnownMistake> Mistakes { get; init; } = [];

        /// <summary>
        /// A hash of what a review depends on: the task, the accepted answers and the general explanation.
        /// Typical mistakes are left out, so adding one does not outdate the reviews of other answers.
        /// </summary>
        public string Version { get; } = Fingerprint(View, Accepted, Explanation);

        private static string Fingerprint(Exercise view, IReadOnlyList<IReadOnlyList<string>> accepted, IReadOnlyList<InlineSpan> explanation)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(new { view, accepted, explanation });
            return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..12];
        }
    }

    /// <summary>A typical wrong answer: matched by <see cref="PolishText.AnswerKey"/>, explained by the bank.</summary>
    internal sealed record KnownMistake(string Key, Verdict Verdict, string Corrected, IReadOnlyList<InlineSpan> Explanation);

    private sealed class BankFile
    {
        public string? Lesson { get; set; }
        public List<ExerciseEntry> Exercises { get; set; } = [];
    }

    private sealed class ExerciseEntry
    {
        public string? Id { get; set; }
        public string? Type { get; set; }
        public string? Instruction { get; set; }
        public string? Translation { get; set; }
        public string? Explanation { get; set; }
        public string? Sentence { get; set; }
        public string? Base { get; set; }
        public List<string>? Answers { get; set; }
        public string? Prompt { get; set; }
        public List<string>? Options { get; set; }
        public string? Answer { get; set; }
        public string? Word { get; set; }
        public List<RowEntry>? Rows { get; set; }
        public string? Source { get; set; }
        public List<MistakeEntry>? Mistakes { get; set; }
    }

    private sealed class MistakeEntry
    {
        public string? Answer { get; set; }
        public string? Verdict { get; set; }
        public string? Corrected { get; set; }
        public string? Explanation { get; set; }
    }

    private sealed class RowEntry
    {
        public string? Label { get; set; }
        public string? Answer { get; set; }
        public bool Given { get; set; }
    }
}
