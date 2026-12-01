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
/// </summary>
public sealed class IndexModel(AppDbContext db) : PageModel
{
    /// <summary>The cookie of the voter token (one per poll: its path is the link of the poll).</summary>
    public const string VoterCookie = "mv.voter";

    [FromRoute] public Guid Token { get; set; }

    public VoteView View { get; private set; } = null!;

    /// <summary>The ballot was just taken (the page after the post).</summary>
    public bool JustVoted { get; private set; }

    /// <summary>Why no ballot could be taken (closed, not started, voted already).</summary>
    public string? Problem { get; private set; }

    public async Task<IActionResult> OnGetAsync(bool voted)
    {
        var voter = VoterToken();
        if (await BallotService.LoadAsync(db, Token, voter, HttpContext.RequestAborted) is not { } view)
        {
            return NotFound();
        }

        View = view;
        JustVoted = voted && view.HasVoted;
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
            TempData["Flash"] = Text.T("Vote.Thanks");
            return LocalRedirect($"/v/{Token:D}?voted=true");
        }

        View = (await BallotService.LoadAsync(db, Token, voter, HttpContext.RequestAborted))!;
        Problem = outcome.Problem;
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
