using System.Text.RegularExpressions;
using MatVote.Data;
using MatVote.Services.Polls;

namespace MatVote.Tests;

/// <summary>Every icon the code names is in one of the two sprites (the toolkit's and the app's own): a missing name draws nothing and is a bug.</summary>
public sealed partial class IconTests
{
    private static readonly string Web = Path.Combine(PlatformTests.Root(), "src", "MatVote");

    private static HashSet<string> Sprite()
    {
        var text = File.ReadAllText(Path.Combine(Web, "wwwroot", "matui", "matui-icons.svg")) + File.ReadAllText(Path.Combine(Web, "wwwroot", "img", "app-icons.svg"));
        return SymbolRegex().Matches(text).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.Ordinal);
    }

    [Fact]
    public void Every_icon_of_the_pages_and_the_code_is_in_a_sprite()
    {
        var sprite = Sprite();
        var used = Directory.EnumerateFiles(Web, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".cshtml", StringComparison.Ordinal))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(f => IconRegex().Matches(File.ReadAllText(f)).Select(m => (File: Path.GetFileName(f), Name: m.Groups["name"].Value)))
            .ToList();
        Assert.NotEmpty(used);
        Assert.Empty(used.Where(u => !sprite.Contains(u.Name)).Select(u => $"{u.File}: {u.Name}"));
    }

    [Fact]
    public void Every_kind_of_question_has_an_icon_of_the_sprite()
    {
        var sprite = Sprite();
        Assert.All(Enum.GetValues<QuestionKind>(), k => Assert.Contains(QuestionService.Icon(k), sprite));
        Assert.All(Enum.GetValues<PollStatus>(), s => Assert.Contains(MatVote.Services.Ui.Status(s).Icon, sprite));
    }

    [GeneratedRegex("id=\"mat-i-(?<name>[a-z0-9-]+)\"")]
    private static partial Regex SymbolRegex();

    // Ui.Icon("name" ...)
    [GeneratedRegex("Ui\\.Icon\\(\"(?<name>[a-z0-9-]+)\"")]
    private static partial Regex IconRegex();
}
