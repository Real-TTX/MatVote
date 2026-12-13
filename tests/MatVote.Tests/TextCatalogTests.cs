using System.Text.RegularExpressions;
using MatVote.Localization;

namespace MatVote.Tests;

/// <summary>The catalog of the interface texts: complete in English and German, one place per key, and every key the code asks for is there.</summary>
public sealed partial class TextCatalogTests
{
    [Fact]
    public void Every_key_has_english_and_german()
    {
        var missing = TextCatalog.Files()
            .Where(f => Languages.Codes.Any(code => !f.Texts.TryGetValue(code, out var text) || string.IsNullOrWhiteSpace(text)))
            .Select(f => $"{f.File}: {f.Key}")
            .ToList();
        Assert.Empty(missing);
    }

    [Fact]
    public void Every_key_lives_in_one_file()
    {
        var twice = TextCatalog.Files().GroupBy(f => f.Key).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.Empty(twice);
    }

    [Fact]
    public void Placeholders_are_the_same_in_both_languages()
    {
        var wrong = TextCatalog.Files()
            .Where(f => Placeholders(f.Texts["en"]) != Placeholders(f.Texts["de"]))
            .Select(f => f.Key)
            .ToList();
        Assert.Empty(wrong);
    }

    [Fact]
    public void Every_key_of_the_code_is_in_the_catalog()
    {
        var source = Path.Combine(FindRoot(), "src", "MatVote");
        var files = Directory.EnumerateFiles(source, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains("matui", StringComparison.Ordinal));
        var used = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            var text = File.ReadAllText(file);
            foreach (Match m in KeyRegex().Matches(text))
            {
                used.Add(m.Groups["key"].Value);
            }
        }

        var missing = used.Where(k => !k.EndsWith('.') && !TextCatalog.Entries.ContainsKey(k)).ToList();
        Assert.Empty(missing);
    }

    [Theory]
    [InlineData("Errors.NotFound.Title")]
    [InlineData("Kind.Ranking")]
    [InlineData("Kind.Draw.Hint")]
    [InlineData("Polls.Results.AfterClose")]
    [InlineData("Polls.Names.Required")]
    [InlineData("About.Channel.Nightly")]
    [InlineData("Polls.View.Open.Title")]
    [InlineData("Polls.View.Draft.Sub")]
    [InlineData("Polls.View.Closed.Title")]
    [InlineData("Polls.Filter.Draft")]
    [InlineData("Polls.Settings.Results.OwnerOnly")]
    [InlineData("Polls.Settings.Names.Secret")]
    [InlineData("Polls.Names.Secret.Hint")]
    [InlineData("Polls.QuestionsCountOne")]
    [InlineData("Questions.OptionsCountOne")]
    [InlineData("Questions.HasAnswers.CountOne")]
    public void Keys_built_at_run_time_exist(string key) => Assert.True(TextCatalog.Entries.ContainsKey(key), key);

    // the catalog began as a copy of a task app: none of its words (projects, tasks, labels, webhooks, the quick add) belongs to MatVote
    [Fact]
    public void No_text_speaks_of_another_app()
    {
        var foreign = TextCatalog.Files()
            .Where(f => f.Texts.Values.Any(t => ForeignRegex().IsMatch(t)))
            .Select(f => f.Key)
            .ToList();
        Assert.Empty(foreign);
    }

    [Fact]
    public void The_language_changes_the_text()
    {
        Assert.Equal("New poll", Languages.In("en", () => Text.T("Polls.New")));
        Assert.Equal("Neue Abstimmung", Languages.In("de", () => Text.T("Polls.New")));
        Assert.Equal("Mindestens 10 Zeichen.", Languages.In("de", () => Text.T("Account.Password.Hint", 10)));
    }

    private static string Placeholders(string text)
        => string.Join(',', PlaceholderRegex().Matches(text).Select(m => m.Value).Distinct().Order(StringComparer.Ordinal));

    // L["Key"], L["Key", ...], Text.T("Key"), t('Js.Key'), and the keys written as plain strings in a ternary (L[x ? "A.B" : "C.D"]): every quoted Area.Thing of the catalog's areas
    [GeneratedRegex("""["'](?<key>(Common|Shell|Menu|Settings|Password|Admin|Account|Share|About|Users|System|Connections|Lists|Landing|Errors|Js|Polls|Questions|Vote|Results|Kind|Draw|Invite|Present|Ballots|Csv|Data)\.[A-Za-z0-9.]+)["']""")]
    private static partial Regex KeyRegex();

    [GeneratedRegex(@"\b(projects?|projekte?n?|tasks?|sub-tasks?|aufgaben?|unteraufgaben?|labels?|webhooks?|quick add|schnelleingabe)\b", RegexOptions.IgnoreCase)]
    private static partial Regex ForeignRegex();

    [GeneratedRegex(@"\{\d+\}")]
    private static partial Regex PlaceholderRegex();

    private static string FindRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "MatVote.slnx")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? throw new InvalidOperationException("MatVote.slnx not found.");
    }
}
