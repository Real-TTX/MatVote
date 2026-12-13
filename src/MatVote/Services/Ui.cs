using System.Globalization;
using System.Text.RegularExpressions;
using MatVote.Data;
using Microsoft.AspNetCore.Html;

namespace MatVote.Services;

/// <summary>Small helpers for the markup of the toolkit: icons, the logo, names, the state of a poll, numbers.</summary>
public static partial class Ui
{
    public const string AppId = "matvote";
    public const string AppName = "MatVote";

    /// <summary>The accent: a magenta (white text on it reaches 5.4:1; no other app of the family is near it).</summary>
    public const string Accent = "#c2189b";

    [GeneratedRegex("^[a-z0-9-]+$")]
    private static partial Regex NameRegex();

    [GeneratedRegex("^#[0-9a-fA-F]{6}$")]
    private static partial Regex ColourRegex();

    /// <summary>An icon from the page's inline sprite (the toolkit's and the app's own).</summary>
    public static IHtmlContent Icon(string name, string? extraClass = null, string? colour = null)
    {
        if (!NameRegex().IsMatch(name))
        {
            throw new ArgumentException($"'{name}' is not an icon name.", nameof(name));
        }

        var cls = string.IsNullOrEmpty(extraClass) ? "mat-icon" : $"mat-icon {extraClass}";
        var data = IsColour(colour) ? $" data-colour=\"{colour}\"" : string.Empty;
        return new HtmlString($"<svg class=\"{cls}\"{data} aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-{name}\"></use></svg>");
    }

    public static bool IsColour(string? value) => value is not null && ColourRegex().IsMatch(value);

    /// <summary>The logo of the menu and the sign-in: the mark of MatVote (a ballot with a check on the accent).</summary>
    public static IHtmlContent Logo(string size = "md")
        => new HtmlString($"<span class=\"mat-logo mat-logo--{size} mv-logo\" role=\"img\" aria-label=\"{AppName}\"><svg class=\"mat-icon\" aria-hidden=\"true\" focusable=\"false\"><use href=\"#mat-i-matvote\"></use></svg></span>");

    public static string Initials(string name)
    {
        var letters = string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Take(2).Select(p => char.ToUpperInvariant(p[0])));
        return letters.Length == 0 ? "?" : letters;
    }

    /// <summary>The pill of a state (dot + word, TABLE-03): its tone class, its text, and the icon of the state (for the menu only: a pill carries no icon).</summary>
    public static (string Class, string Text, string Icon) Status(PollStatus status) => status switch
    {
        PollStatus.Open => ("mat-pill mat-pill--ok", Localization.Text.T("Polls.Status.Open"), "play"),
        PollStatus.Closed => ("mat-pill", Localization.Text.T("Polls.Status.Closed"), "lock"),
        _ => ("mat-pill mat-pill--warn", Localization.Text.T("Polls.Status.Draft"), "edit"),
    };

    /// <summary>The pulse of the pill of an open poll (only in the state bar, never in the rows of a table): <c>" mat-pill--busy"</c> or nothing.</summary>
    public static string StatusBusy(PollStatus status) => status == PollStatus.Open ? " mat-pill--busy" : string.Empty;

    /// <summary>Where the title of a poll leads (list, menu, breadcrumbs): a draft to its questions, every other poll to its results.</summary>
    public static string PollHome(long id, PollStatus status)
        => status == PollStatus.Draft ? $"/Polls/Questions?id={id}" : $"/Polls/Results?id={id}";

    /// <summary>A count with its word: the key <c>X</c> for many ("{0} questions"), <c>XOne</c> for one ("1 question").</summary>
    public static string Count(int n, string key) => Localization.Text.T(n == 1 ? key + "One" : key, n.ToString(CultureInfo.CurrentCulture));

    /// <summary>A number as it is shown: no decimals when it is whole, one or two otherwise (with the decimal sign of the language).</summary>
    public static string Number(double value, int decimals = 1)
    {
        var rounded = Math.Round(value, decimals);
        var culture = Localization.Languages.IsGerman ? CultureInfo.GetCultureInfo("de-DE") : CultureInfo.GetCultureInfo("en-GB");
        return Math.Abs(rounded % 1) < 1e-9 ? rounded.ToString("0", culture) : rounded.ToString("0." + new string('#', decimals), culture);
    }

    /// <summary>A share in percent: "42 %" / "42%".</summary>
    public static string Percent(double value) => Localization.Languages.IsGerman ? $"{Number(value)} %" : $"{Number(value)}%";

    /// <summary>A number for an attribute (always invariant: <c>data-value="42.5"</c>).</summary>
    public static string Invariant(double value) => value.ToString("0.##", CultureInfo.InvariantCulture);
}
