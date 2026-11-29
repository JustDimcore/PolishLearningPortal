using System.Text.Json.Nodes;
using PolishApp.Api.Features.Claude;
using PolishApp.Api.Features.Content;
using PolishApp.Api.Features.Exercises;

namespace PolishApp.Api.Tests;

public sealed class ClaudeTests
{
    [Fact]
    public void Schema_of_an_answer_record_is_strict()
    {
        var schema = JsonNode.Parse(ClaudeCliClient.SchemaFor<TranslationJudgement>())!;

        Assert.False(schema["additionalProperties"]!.GetValue<bool>());
        Assert.Equal(["verdict", "corrected", "explanation"], schema["required"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
        Assert.Equal(["correct", "almost", "wrong"], schema["properties"]!["verdict"]!["enum"]!.AsArray().Select(n => n!.GetValue<string>()).ToArray());
    }

    private const string Template = """
        ---
        placeholders: [exercise]
        ---

        ## System

        You are a teacher.

        ## User

        Check this: {{exercise}}
        """;

    [Fact]
    public void Prompt_template_is_split_and_filled()
    {
        var errors = new List<ContentError>();
        var template = PromptLibrary.Parse("prompts/x.md", Template, errors);

        Assert.Empty(errors);
        Assert.Equal("You are a teacher.", template!.System);
        Assert.Equal("Check this: {{exercise}}", template.User);
        Assert.Equal(12, template.Version.Length);
    }

    [Fact]
    public void Prompt_template_rejects_undeclared_placeholders()
    {
        var errors = new List<ContentError>();

        PromptLibrary.Parse("prompts/x.md", Template.Replace("{{exercise}}", "{{exercise}} {{answer}}", StringComparison.Ordinal), errors);

        Assert.Contains(errors, e => e.Message.Contains("{{answer}} is not declared", StringComparison.Ordinal));
    }

    [Fact]
    public void Shipped_prompts_load()
    {
        var library = PromptLibrary.Load(Path.Combine(AppContext.BaseDirectory, "content"));

        var prompt = library.Render(PromptLibrary.ExplainMore, new Dictionary<string, string> { ["exercise"] = "EXERCISE" });

        Assert.EndsWith("EXERCISE", prompt.User, StringComparison.Ordinal);
        Assert.NotEmpty(prompt.System);
    }

    [Fact]
    public async Task Cache_asks_once_per_key()
    {
        var cache = new InMemoryClaudeCache();
        var calls = 0;
        Task<TranslationJudgement> Create(CancellationToken _)
        {
            calls++;
            return Task.FromResult(new TranslationJudgement(JudgedVerdict.Correct, "s", "e"));
        }

        await cache.GetOrCreateAsync("kind", "k", Create, TestContext.Current.CancellationToken);
        var second = await cache.GetOrCreateAsync("kind", "k", Create, TestContext.Current.CancellationToken);

        Assert.Equal(1, calls);
        Assert.Equal(new TranslationJudgement(JudgedVerdict.Correct, "s", "e"), second);
    }
}
