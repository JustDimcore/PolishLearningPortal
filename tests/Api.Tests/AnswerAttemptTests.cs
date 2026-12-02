using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

public sealed class AnswerAttemptTests
{
    [Theory]
    [InlineData("Mleka nie mam")]           // another word order
    [InlineData("Nie mam mleko.")]          // a wrong ending is still the same word
    [InlineData("Ja nie mam mleka")]        // an added pronoun
    [InlineData("nie mam mleka")]           // no capital, no dot
    [InlineData("Nie mam mleka")]           // diacritics are compared loosely
    [InlineData("Nie mam kawy")]            // a wrong word, but clearly an attempt
    public void Attempts_go_on_to_review(string answer) =>
        Assert.True(AnswerAttempt.IsAttempt(answer, ["Nie mam mleka."]));

    [Theory]
    [InlineData("У меня нет молока")]       // Cyrillic
    [InlineData("asdf qwer zxcv")]          // unrelated words
    [InlineData("nie")]                     // far too short
    [InlineData("Nie mam mleka i chleba i sera i wody i soku")]   // far too long
    [InlineData("12345")]
    [InlineData("...")]
    public void Garbage_is_not_an_attempt(string answer) =>
        Assert.False(AnswerAttempt.IsAttempt(answer, ["Nie mam mleka."]));

    [Fact]
    public void Any_reference_may_match() =>
        Assert.True(AnswerAttempt.IsAttempt("Ja wychodzę z domu", ["Wychodzę z domu.", "Ja wychodzę z domu."]));

    // idę = idę and dom ~ domu (an ending), but w ≠ do: short words must be equal.
    [Fact]
    public void Short_words_must_be_equal() =>
        Assert.Equal(2.0 / 3, AnswerAttempt.Similarity("Idę w dom", "Idę do domu"), 2);

    [Theory]
    [InlineData("sklepem", "sklepu", true)]
    [InlineData("kot", "kota", true)]
    [InlineData("wodę", "wody", true)]       // another case of a short word
    [InlineData("wodzie", "wody", true)]
    [InlineData("kawy", "wody", false)]
    [InlineData("asdf", "sklepu", false)]
    public void Single_words_are_compared_by_their_beginning(string answer, string accepted, bool expected) =>
        Assert.Equal(expected, AnswerAttempt.IsAttempt(answer, [accepted]));
}
