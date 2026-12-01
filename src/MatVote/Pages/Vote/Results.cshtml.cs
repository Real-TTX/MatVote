using MatVote.Data;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatVote.Pages.Vote;

/// <summary>
/// The results of a poll through its link (<c>/v/&lt;token&gt;/results</c>), as far as the poll lets the voters see them (<see cref="PollAccess.ResultsVisible"/>:
/// always, after voting, after the close, never). Updated live like the owner's page; the names in a draw among the voters stay with the owner.
/// </summary>
public sealed class ResultsModel(AppDbContext db) : PageModel
{
    [FromRoute] public Guid Token { get; set; }

    public ResultsView? View { get; private set; }

    public string Title { get; private set; } = string.Empty;

    /// <summary>The header image of the poll, or null.</summary>
    public string? HeaderImageUrl { get; private set; }

    public string? Description { get; private set; }

    public PollStatus Status { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        var results = await VisibleAsync();
        if (results is null)
        {
            return NotFound();
        }

        Title = results.Value.Poll.Title;
        HeaderImageUrl = PollImageService.Url(results.Value.Poll);
        Description = results.Value.Poll.Description;
        Status = results.Value.Status;
        View = results.Value.Results is { } r ? new ResultsView(r, Owner: false, "Europe/Berlin", $"/v/{Token:D}/results?handler=Fragment") : null;
        return Page();
    }

    public async Task<IActionResult> OnGetFragmentAsync(long? rev)
    {
        var results = await VisibleAsync();
        if (results?.Results is not { } r)
        {
            return NotFound();
        }

        return rev == r.Revision ? new NoContentResult() : Partial("_Results", new ResultsView(r, Owner: false, "Europe/Berlin", $"/v/{Token:D}/results?handler=Fragment"));
    }

    /// <summary>The poll and, when this visitor may see them, its results; <c>null</c> when there is no such poll.</summary>
    private async Task<(Poll Poll, PollStatus Status, PollResults? Results)?> VisibleAsync()
    {
        if (await PollAccess.FindByTokenAsync(db, Token, HttpContext.RequestAborted) is not { } poll)
        {
            return null;
        }

        var status = PollAccess.StatusOf(poll, DateTime.UtcNow);
        var voted = Guid.TryParse(Request.Cookies[IndexModel.VoterCookie], out var voter)
                    && await BallotService.LoadAsync(db, Token, voter, HttpContext.RequestAborted) is { HasVoted: true };
        if (!PollAccess.ResultsVisible(poll, status, voted, isOwner: false))
        {
            return (poll, status, null);
        }

        return (poll, status, await ResultService.ForLinkAsync(db, Token, HttpContext.RequestAborted));
    }
}
