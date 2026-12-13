using System.Globalization;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatVote.Pages.Vote;

/// <summary>
/// The page of the link (<c>/v/&lt;token&gt;</c>): the ballot of a poll for anybody who has the link, without an account. The browser gets a random voter token in a
/// cookie that belongs to this poll only (its path is the link); it is the only thing that tells a ballot apart, so a browser votes once and can change its vote.
/// Everything the form posts goes to the business layer as it is (<see cref="BallotService"/>), which checks it against the questions.
/// After voting the page is a "thank you" card (not the ballot again); <c>?change=true</c> opens the ballot once more where the poll allows a change.
/// </summary>
public sealed class IndexModel(AppDbContext db) : PageModel
{
    /// <summary>The cookie of the voter token (one per poll: its path is the link of the poll).</summary>
    public const string VoterCookie = "mv.voter";

    [FromRoute] public Guid Token { get; set; }

    public VoteView View { get; private set; } = null!;

    /// <summary>The ballot was just taken (the page after the post): the thank-you card lands.</summary>
    public bool JustVoted { get; private set; }

    /// <summary>The voter changes a ballot they sent before (<c>?change=true</c>, or a changed ballot that came back with errors).</summary>
    public bool Change { get; private set; }

    /// <summary>Why no ballot could be taken (closed, not started, voted already).</summary>
    public string? Problem { get; private set; }

    /// <summary>The ballot as a form: the poll takes a vote, there is something to answer, and the voter has not voted yet (or changes the vote, or the ballot came back with errors).</summary>
    public bool ShowForm => View.CanVote && View.HasInput && Problem is null && (!View.HasVoted || Change || !ModelState.IsValid);

    /// <summary>"Change my answers" is offered: the poll allows a change and is open (a secret ballot too: the name stays on the roll, the answers are replaced).</summary>
    public bool CanChange => View.CanVote && View.HasVoted;

    public async Task<IActionResult> OnGetAsync(bool voted, bool change)
    {
        // an address with a stray value (?voted=x) is no error of a ballot: the form is shown for errors of a posted ballot only
        ModelState.Clear();
        var voter = VoterToken();
        if (await BallotService.LoadAsync(db, Token, voter, HttpContext.RequestAborted) is not { } view)
        {
            return NotFound();
        }

        View = view;
        JustVoted = voted && view.HasVoted;
        Change = change && CanChange;
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var voter = VoterToken();
        var fields = Request.Form
            .Where(f => f.Key.StartsWith('q'))
            .ToDictionary(f => f.Key, f => f.Value.Select(v => v ?? string.Empty).ToArray(), StringComparer.Ordinal);
        var outcome = await BallotService.SubmitAsync(db, Token, voter, new BallotSubmission(Request.Form["VoterName"].ToString(), fields), HttpContext.RequestAborted);
        if (outcome.NotFound)
        {
            return NotFound();
        }

        if (outcome.Saved)
        {
            SetVoterCookie(outcome.VoterToken);
            return LocalRedirect($"/v/{Token:D}?voted=true");
        }

        View = (await BallotService.LoadAsync(db, Token, voter, HttpContext.RequestAborted))!;
        Problem = outcome.Problem;
        Change = View.HasVoted;
        if (outcome.Errors.Count > 0)
        {
            // the form again with what was posted, and each message at its question
            var posted = new Dictionary<string, string[]>(fields, StringComparer.Ordinal) { ["VoterName"] = [Request.Form["VoterName"].ToString()] };
            View = View with { Values = posted };
            foreach (var error in outcome.Errors)
            {
                ModelState.AddModelError(error.Field, error.Message);
            }
        }

        return Page();
    }

    /// <summary>The list of errors at the top of the ballot: "Question 3 – Please answer this question.", each a link to its question (the name: "Your name").</summary>
    public IReadOnlyList<(string Href, string Text)> Errors()
    {
        var list = new List<(string, string)>();
        if (ModelState["VoterName"]?.Errors.FirstOrDefault() is { } name)
        {
            list.Add(("#VoterName", $"{Text.T("Vote.Name")} – {name.ErrorMessage}"));
        }

        var number = 0;
        foreach (var q in View.Questions)
        {
            number++;
            var field = BallotService.Field(q.Question.Id);
            if (ModelState[field]?.Errors.FirstOrDefault() is { } e)
            {
                list.Add(("#" + field, Text.T("Vote.Summary.Item", number, e.ErrorMessage)));
            }
        }

        return list;
    }

    /// <summary>What a question asks for, in short (the line above its title): "One answer", "Up to 2", "Spread 10 points" …</summary>
    public static string Hint(Question q) => q.Kind switch
    {
        QuestionKind.YesNo => Text.T("Vote.Hint.YesNo"),
        QuestionKind.SingleChoice => Text.T("Vote.Hint.Single"),
        QuestionKind.MultipleChoice => q.MaxChoices is { } max ? Text.T("Vote.Hint.Multiple", max) : Text.T("Vote.Hint.MultipleAny"),
        QuestionKind.Points => Text.T("Vote.Hint.Points", q.PointsBudget),
        QuestionKind.Rating => Text.T("Vote.Hint.Rating", q.RatingMax),
        QuestionKind.Ranking => Text.T("Vote.Hint.Ranking"),
        QuestionKind.Text => Text.T("Vote.Hint.Text"),
        QuestionKind.Draw => Text.T("Vote.Hint.Draw", q.DrawCount),
        _ => string.Empty,
    };

    /// <summary>A question that counts for the progress of the ballot (a draw does not: joining it is a choice, not an answer).</summary>
    public static bool Counts(Question q) => q.Kind != QuestionKind.Draw;

    /// <summary>Is this question answered with these values (the form fields by name)? A ranking always is (its order is an answer).</summary>
    public static bool Answered(Question q, IReadOnlyDictionary<string, string[]> values)
    {
        var field = BallotService.Field(q.Id);
        string[] Of(string f) => values.TryGetValue(f, out var v) ? v : [];
        return q.Kind switch
        {
            QuestionKind.YesNo or QuestionKind.SingleChoice or QuestionKind.MultipleChoice => Of(field).Any(v => !string.IsNullOrWhiteSpace(v)),
            QuestionKind.Text => Of(field).Any(v => !string.IsNullOrWhiteSpace(v)),
            QuestionKind.Points or QuestionKind.Rating => q.Options.Any(o => Of(BallotService.Field(q.Id, o.Id)).Any(v => int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0)),
            QuestionKind.Ranking => true,
            _ => false,
        };
    }

    /// <summary>The progress of a ballot: how many of the questions that count are answered.</summary>
    public static (int Answered, int Total) Progress(VoteView view)
    {
        var counted = view.Questions.Select(q => q.Question).Where(Counts).ToList();
        return (counted.Count(q => Answered(q, view.Values)), counted.Count);
    }

    /// <summary>The voter token of this browser for this poll; a new one is made (and kept in the cookie) on the first visit.</summary>
    private Guid VoterToken()
    {
        if (Guid.TryParse(Request.Cookies[VoterCookie], out var token))
        {
            return token;
        }

        token = Guid.NewGuid();
        SetVoterCookie(token);
        return token;
    }

    private void SetVoterCookie(Guid token)
        => Response.Cookies.Append(VoterCookie, token.ToString("D"), new CookieOptions
        {
            Path = $"/v/{Token:D}",
            HttpOnly = true,
            IsEssential = true,
            Secure = Request.IsHttps,
            SameSite = SameSiteMode.Lax,
            Expires = DateTimeOffset.UtcNow.AddDays(400),
        });
}
