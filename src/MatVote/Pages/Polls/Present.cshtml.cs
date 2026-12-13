using MatVote.Data;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The presentation of a poll for a projector or a big screen: the QR code and the link to vote, and the results beside them, live. Only the owner opens it; the
/// results are shown here whatever the poll lets the voters see (the owner chose to put them on the wall).
/// </summary>
public sealed class PresentModel(AppDbContext db, InstanceService instance) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public PollHeader Head { get; private set; } = null!;

    public ResultsView View { get; private set; } = null!;

    public string Link { get; private set; } = string.Empty;

    /// <summary>The link without its scheme (shorter on the wall: "vote.example.org/v/…").</summary>
    public string ShortLink => Link.Replace("https://", string.Empty, StringComparison.Ordinal).Replace("http://", string.Empty, StringComparison.Ordinal);

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head
            || await ResultService.ForOwnerAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } results)
        {
            return NotFound();
        }

        Head = head;
        Link = Links.Vote(await Links.BaseAsync(instance, Request), head.Token);
        View = new ResultsView(results, Owner: false, Me.TimeZone, $"/Polls/Present?id={Id}&handler=Fragment", Large: true);
        return Page();
    }

    public async Task<IActionResult> OnGetFragmentAsync(long? rev)
    {
        var revision = await ResultService.RevisionAsync(db, Id, HttpContext.RequestAborted);
        if (revision is null || await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is null)
        {
            return NotFound();
        }

        if (rev == revision)
        {
            return new NoContentResult();
        }

        var results = await ResultService.ForOwnerAsync(db, UserId, Id, HttpContext.RequestAborted);
        return Partial("_Results", new ResultsView(results!, Owner: false, Me.TimeZone, $"/Polls/Present?id={Id}&handler=Fragment", Large: true));
    }
}
