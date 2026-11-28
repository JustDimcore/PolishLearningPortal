using System.Text;
using System.Text.RegularExpressions;
using PolishApp.Api.Features.Content;
using YamlDotNet.Serialization;
using YamlDotNet.Serialization.NamingConventions;

namespace PolishApp.Api.Features.Claude;

/// <summary>
/// Prompt templates from content/prompts/*.md: front matter lists the placeholders, then "## System" and "## User"
/// sections. Prompts are content (Russian, reviewed like lessons), so they live outside the code.
/// </summary>
internal sealed partial class PromptLibrary
{
    public const string MistakeAnalysis = "mistake-analysis";
    public const string ExplainMore = "explain-more";
    public const string TranslationCheck = "translation-check";

    private static readonly string[] Required = [MistakeAnalysis, ExplainMore, TranslationCheck];

    private static readonly IDeserializer Yaml = new DeserializerBuilder()
        .WithNamingConvention(CamelCaseNamingConvention.Instance)
        .Build();

    private readonly Dictionary<string, Template> _templates;

    private PromptLibrary(Dictionary<string, Template> templates) => _templates = templates;

    /// <summary>Fills the template's placeholders; every declared placeholder must be given.</summary>
    public ClaudePrompt Render(string name, IReadOnlyDictionary<string, string> values)
    {
        var template = _templates[name];
        var missing = template.Placeholders.Where(p => !values.ContainsKey(p)).ToList();
        if (missing.Count > 0)
        {
            throw new ArgumentException($"Prompt '{name}' needs: {string.Join(", ", missing)}", nameof(values));
        }

        string Fill(string text) => PlaceholderPattern().Replace(text, m => values[m.Groups[1].Value]);
        return new ClaudePrompt(Fill(template.System), Fill(template.User));
    }

    /// <summary>A short fingerprint of a template, so cached answers expire when the prompt changes.</summary>
    public string Version(string name) => _templates[name].Version;

    /// <exception cref="ContentValidationException">A required prompt is missing or malformed.</exception>
    public static PromptLibrary Load(string contentRoot)
    {
        var errors = new List<ContentError>();
        var templates = new Dictionary<string, Template>(StringComparer.Ordinal);

        foreach (var name in Required)
        {
            var file = $"prompts/{name}.md";
            var path = Path.Combine(contentRoot, "prompts", name + ".md");
            if (!File.Exists(path))
            {
                errors.Add(new ContentError(file, 0, "File not found"));
                continue;
            }

            if (Parse(file, File.ReadAllText(path, Encoding.UTF8), errors) is { } template)
            {
                templates[name] = template;
            }
        }

        return errors.Count == 0 ? new PromptLibrary(templates) : throw new ContentValidationException(errors);
    }

    internal static Template? Parse(string file, string text, List<ContentError> errors)
    {
        var match = FileLayout().Match(text.Replace("\r\n", "\n", StringComparison.Ordinal));
        if (!match.Success)
        {
            errors.Add(new ContentError(file, 0, "Expected front matter, then '## System' and '## User' sections"));
            return null;
        }

        var meta = Yaml.Deserialize<FrontMatter>(match.Groups["meta"].Value) ?? new FrontMatter();
        var system = match.Groups["system"].Value.Trim();
        var user = match.Groups["user"].Value.Trim();

        var used = PlaceholderPattern().Matches(system + user).Select(m => m.Groups[1].Value).ToHashSet(StringComparer.Ordinal);
        var declared = meta.Placeholders.ToHashSet(StringComparer.Ordinal);
        foreach (var name in used.Except(declared))
        {
            errors.Add(new ContentError(file, 0, $"Placeholder {{{{{name}}}}} is not declared in front matter"));
        }

        foreach (var name in declared.Except(used))
        {
            errors.Add(new ContentError(file, 0, $"Declared placeholder '{name}' is not used"));
        }

        var version = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(system + "\n" + user)))[..12];
        return new Template(system, user, meta.Placeholders, version);
    }

    [GeneratedRegex(@"^---\n(?<meta>.*?)\n---\s*## System\s*\n(?<system>.*?)\n## User\s*\n(?<user>.*)$", RegexOptions.Singleline)]
    private static partial Regex FileLayout();

    [GeneratedRegex(@"\{\{(\w+)\}\}")]
    private static partial Regex PlaceholderPattern();

    internal sealed record Template(string System, string User, IReadOnlyList<string> Placeholders, string Version);

    private sealed class FrontMatter
    {
        public List<string> Placeholders { get; set; } = [];
    }
}
