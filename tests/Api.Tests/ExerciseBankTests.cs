using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Exercises;
using PolishApp.Api.Features.Lessons;

namespace PolishApp.Api.Tests;

public sealed class ExerciseBankTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("polish-exercises-");

    public void Dispose() => _root.Delete(recursive: true);

    private void Write(string relativePath, string text)
    {
        var path = Path.Combine(_root.FullName, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    private ExerciseBank Load(string bank)
    {
        Write("lessons/a.md", "---\nslug: a\ntitle: A\nsubtitle: s\nsummary: s\nminutes: 5\n---\n\n## S\n\nText.");
        Write("course.yaml", "groups:\n  - { id: g, title: G, lessons: [a] }");
        Write("exercises/a.yaml", bank);
        return ExerciseBank.Load(_root.FullName, LessonCatalog.Load(_root.FullName));
    }

    private const string Bank = """
        lesson: a
        exercises:
          - id: gap
            type: fill-gap
            instruction: Fill
            sentence: Idę do ___ teraz.
            base: sklep
            answers: [sklepu]
            explanation: "After *do*: genitive."
          - id: choice
            type: multiple-choice
            instruction: Pick
            prompt: "*kawa*"
            options: [one, two]
            answer: two
            explanation: Because.
          - id: table
            type: declension-table
            instruction: Fill the table
            word: kobieta
            rows:
              - { label: M sg, answer: kobieta, given: true }
              - { label: D sg, answer: kobiety }
              - { label: M pl, answer: kobiety }
            explanation: Same form.
        """;

    [Fact]
    public void Session_hides_answers_and_splits_the_sentence_at_the_gap()
    {
        var session = Load(Bank).LessonSession("a");

        Assert.Equal(3, session.Exercises.Count);
        var gap = Assert.IsType<FillGapExercise>(session.Exercises.Single(e => e.Id == "gap"));
        Assert.Equal("Idę do ", MarkdownContentParser.ToPlainText(gap.Sentence.Before));
        Assert.Equal(" teraz.", MarkdownContentParser.ToPlainText(gap.Sentence.After));
        Assert.True(gap.Sentence.HasGap);

        var table = Assert.IsType<DeclensionTableExercise>(session.Exercises.Single(e => e.Id == "table"));
        Assert.Equal(["kobieta", null, null], table.Rows.Select(r => r.Given).ToArray());

        var choice = Assert.IsType<MultipleChoiceExercise>(session.Exercises.Single(e => e.Id == "choice"));
        Assert.False(choice.Prompt.HasGap);
    }

    [Theory]
    [InlineData("sklepu", Verdict.Correct)]
    [InlineData("  Sklepu ", Verdict.Correct)]
    [InlineData("sklepa", Verdict.Wrong)]
    public void Checks_a_gap_ignoring_case_and_spaces(string answer, Verdict expected)
    {
        var result = Load(Bank).Check("gap", [answer], out _);

        Assert.Equal(expected, result.Verdict);
        Assert.Equal("sklepu", Assert.Single(result.Answers).Expected);
        Assert.NotEmpty(result.Explanation);
    }

    [Fact]
    public void Missing_diacritics_are_almost_right_but_not_correct()
    {
        var bank = Load(Bank.Replace("answers: [sklepu]", "answers: [kobietę]", StringComparison.Ordinal));

        Assert.Equal(Verdict.Almost, bank.Check("gap", ["kobiete"], out _).Verdict);
    }

    [Fact]
    public void Diacritic_slips_name_the_mixed_up_letters()
    {
        var bank = Load(Bank.Replace("answers: [sklepu]", "answers: [mężczyźnie]", StringComparison.Ordinal));

        var check = Assert.Single(bank.Check("gap", ["mezczyznie"], out var settled).Answers);

        Assert.True(settled);
        Assert.Equal(Verdict.Almost, check.Verdict);
        Assert.Equal([new LetterSlip("ę", "e"), new LetterSlip("ż", "z"), new LetterSlip("ź", "z")], check.Letters.ToArray());
    }

    private const string WithMistakes = """
        lesson: a
        exercises:
          - id: gap
            type: fill-gap
            instruction: Fill
            sentence: Idę do ___.
            base: sklep
            answers: [sklepu]
            explanation: General note.
            mistakes:
              - answer: sklepa
                explanation: "*sklep* takes -u."
              - answer: sklep
                explanation: After *do* the genitive.
          - id: tr
            type: translation
            instruction: Translate
            source: Source.
            answers: [Nie mam mleka.]
            explanation: General.
            mistakes:
              - answer: Nie mam mleko.
                verdict: almost
                corrected: Nie mam mleka.
                explanation: Genitive after *nie mam*.
        """;

    [Fact]
    public void Known_mistakes_add_their_details_to_the_general_explanation_without_claude()
    {
        var bank = Load(WithMistakes);

        var gap = bank.Check("gap", ["Sklepa."], out var gapSettled);
        Assert.Equal((Verdict.Wrong, "sklepu", true), (gap.Verdict, Assert.Single(gap.Answers).Expected, gapSettled));
        Assert.Equal("General note.", Assert.Single(gap.Explanation).Text);
        Assert.Contains(gap.Details!, s => s.Text == "sklep" && s.Marks.Contains(InlineMark.Italic));
        Assert.False(gap.CanExplain);

        var translation = bank.Check("tr", ["nie mam mleko"], out var trSettled);
        Assert.Equal((Verdict.Almost, true), (translation.Verdict, trSettled));

        var unknown = bank.Check("tr", ["Mleka nie mam"], out var unknownSettled);
        Assert.False(unknownSettled);
        Assert.Null(unknown.Details);
    }

    [Fact]
    public void Exercise_version_changes_with_the_exercise_but_not_with_its_typical_mistakes()
    {
        var version = Load(WithMistakes).Version("gap");

        Assert.Equal(version, Load(WithMistakes.Replace("*sklep* takes -u.", "Other text.", StringComparison.Ordinal)).Version("gap"));
        Assert.NotEqual(version, Load(WithMistakes.Replace("General note.", "New note.", StringComparison.Ordinal)).Version("gap"));
    }

    [Theory]
    [InlineData("- answer: sklepa", "- answer: Sklepu", "is one of the accepted answers")]
    [InlineData("verdict: almost", "verdict: maybe", "'verdict' must be wrong or almost")]
    public void Rejects_invalid_mistakes(string from, string to, string expectedError)
    {
        var ex = Assert.Throws<ContentValidationException>(() => Load(WithMistakes.Replace(from, to, StringComparison.Ordinal)));

        Assert.Contains(expectedError, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Table_is_correct_only_when_every_open_row_is()
    {
        var bank = Load(Bank);

        Assert.Equal(Verdict.Correct, bank.Check("table", ["kobiety", "kobiety"], out _).Verdict);

        var partial = bank.Check("table", ["kobiety", "kobieta"], out _);
        Assert.Equal(Verdict.Wrong, partial.Verdict);
        Assert.Equal([Verdict.Correct, Verdict.Wrong], partial.Answers.Select(a => a.Verdict).ToArray());
    }

    [Fact]
    public void No_answers_means_skipped_and_reveals_the_answer()
    {
        var result = Load(Bank).Check("choice", [], out _);

        Assert.Equal(Verdict.Skipped, result.Verdict);
        Assert.Equal("two", Assert.Single(result.Answers).Expected);
    }

    [Fact]
    public void Custom_session_returns_null_for_unknown_ids()
    {
        var bank = Load(Bank);

        Assert.Equal(2, bank.CustomSession(["gap", "table", "gap"])!.Exercises.Count);
        Assert.Null(bank.CustomSession(["gap", "nope"]));
    }

    [Theory]
    [InlineData("sentence: Idę do ___ teraz.", "sentence: No gap here.", "exactly one gap")]
    [InlineData("answer: two", "answer: three", "must be one of the options")]
    [InlineData("type: multiple-choice", "type: essay", "unknown type 'essay'")]
    [InlineData("- { label: M pl, answer: kobiety }", "- { label: M pl, answer: kobiety, given: true }\n      - { label: D sg2, answer: x, given: true }", "")]
    public void Rejects_invalid_exercises(string from, string to, string expectedError)
    {
        var bank = Bank.Replace(from, to, StringComparison.Ordinal);

        if (expectedError.Length == 0)
        {
            Load(bank); // Still valid: one open row remains.
            return;
        }

        var ex = Assert.Throws<ContentValidationException>(() => Load(bank));
        Assert.Contains(expectedError, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Rejects_a_bank_for_an_unknown_lesson()
    {
        Write("exercises/b.yaml", "lesson: b\nexercises: []");

        var ex = Assert.Throws<ContentValidationException>(() => Load(Bank));

        Assert.Contains("Lesson 'b' does not exist", ex.Message, StringComparison.Ordinal);
    }
}
