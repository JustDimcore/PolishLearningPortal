using System.Text.Json.Serialization;
using PolishApp.Api.Features.Content;

namespace PolishApp.Api.Features.Exercises;

/// <summary>
/// Text with an optional gap: <see cref="Before"/>, the gap (when <see cref="HasGap"/>), then <see cref="After"/>.
/// </summary>
public sealed record GapText(IReadOnlyList<InlineSpan> Before, bool HasGap, IReadOnlyList<InlineSpan> After);

/// <summary>An exercise as the client sees it: without answers. Discriminated by <c>type</c>.</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(FillGapExercise), "fill-gap")]
[JsonDerivedType(typeof(MultipleChoiceExercise), "multiple-choice")]
[JsonDerivedType(typeof(DeclensionTableExercise), "declension-table")]
[JsonDerivedType(typeof(TranslationExercise), "translation")]
public abstract record Exercise(string Id, string Lesson, string Instruction, string? Translation);

/// <summary>Type the form of <see cref="Base"/> that fits the gap.</summary>
public sealed record FillGapExercise(string Id, string Lesson, string Instruction, string? Translation, GapText Sentence, string Base)
    : Exercise(Id, Lesson, Instruction, Translation);

/// <summary>Pick one of <see cref="Options"/>; the prompt may contain a gap the option fills.</summary>
public sealed record MultipleChoiceExercise(
    string Id,
    string Lesson,
    string Instruction,
    string? Translation,
    GapText Prompt,
    IReadOnlyList<string> Options) : Exercise(Id, Lesson, Instruction, Translation);

/// <param name="Given">The form shown as a hint; null for rows the learner fills in.</param>
public sealed record DeclensionRow(string Label, string? Given);

/// <summary>Fill in the forms of <see cref="Word"/>; answers are sent in the order of the rows to fill.</summary>
public sealed record DeclensionTableExercise(
    string Id,
    string Lesson,
    string Instruction,
    string? Translation,
    string Word,
    IReadOnlyList<DeclensionRow> Rows) : Exercise(Id, Lesson, Instruction, Translation);

/// <summary>
/// Translate <see cref="Source"/> (Russian) into Polish. An answer matching a reference is accepted at once;
/// anything else that looks like an attempt is judged by Claude (at once on a local run, later on the site),
/// so equally correct translations are accepted too.
/// </summary>
public sealed record TranslationExercise(string Id, string Lesson, string Instruction, string? Translation, string Source)
    : Exercise(Id, Lesson, Instruction, Translation);

/// <summary>Exercises of one lesson available for practice.</summary>
public sealed record ExerciseSet(string Lesson, int Number, string Title, int Count);

public sealed record ExerciseSetsResponse(IReadOnlyList<ExerciseSet> Sets);

/// <param name="Lesson">The lesson of the session, or null for a session built from chosen exercises.</param>
public sealed record SessionResponse(string? Lesson, IReadOnlyList<Exercise> Exercises);

/// <param name="Answers">One answer per gap: a single item for fill-gap and multiple choice, one per open row for a table. Empty means "I don't know".</param>
public sealed record CheckRequest(IReadOnlyList<string> Answers);

[JsonConverter(typeof(JsonStringEnumConverter<Verdict>))]
public enum Verdict
{
    [JsonStringEnumMemberName("correct")] Correct,

    /// <summary>Right word, wrong diacritics (kobiete for kobietę). Counted as a mistake.</summary>
    [JsonStringEnumMemberName("almost")] Almost,

    [JsonStringEnumMemberName("wrong")] Wrong,

    /// <summary>The learner chose "I don't know".</summary>
    [JsonStringEnumMemberName("skipped")] Skipped,

    /// <summary>A translation unlike the references that only Claude can judge, and Claude does not run here yet.</summary>
    [JsonStringEnumMemberName("pending")] Pending,
}

/// <summary>A letter typed without its diacritic, or with another one: ę expected, e given.</summary>
public sealed record LetterSlip(string Expected, string Given);

/// <param name="Expected">The accepted form to show as the correction.</param>
/// <param name="Letters">For an "almost" caused by diacritics: which letters were mixed up.</param>
public sealed record AnswerCheck(string Given, string Expected, Verdict Verdict, IReadOnlyList<LetterSlip> Letters);

/// <param name="Verdict">Overall verdict: correct only when every answer is correct.</param>
/// <param name="Explanation">The general explanation of the exercise, written with it.</param>
/// <param name="Details">
/// What is wrong with this particular answer, when known: a typical mistake from the bank or a review by Claude.
/// </param>
/// <param name="CanExplain">
/// "Explain more" may be offered: the answer is wrong, has no details yet and this server runs Claude.
/// </param>
public sealed record CheckResponse(
    Verdict Verdict,
    IReadOnlyList<AnswerCheck> Answers,
    IReadOnlyList<InlineSpan> Explanation,
    IReadOnlyList<InlineSpan>? Details,
    bool CanExplain);
