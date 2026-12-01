using MatVote.Data;
using MatVote.Localization;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The tab Results: the results of every question, updated live (the partial is asked for again with the revision it shows; 204 while nothing changed), the draws and
/// the tie-breaks, the export as CSV and the reset of all ballots.
/// </summary>
public sealed class ResultsModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public PollHeader Head { get; private set; } = null!;

    public ResultsView View { get; private set; } = null!;

    public async Task<IActionResult> OnGetAsync(long? drawn)
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head
            || await ResultService.ForOwnerAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } results)
        {
            return NotFound();
        }

        Head = head;
        View = new ResultsView(results, Owner: true, Me.TimeZone, $"/Polls/Results?id={Id}&handler=Fragment", drawn);
        return Page();
    }

    /// <summary>The live update: the partial of the results, or 204 while the revision is the one the page shows.</summary>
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
        return Partial("_Results", new ResultsView(results!, Owner: true, Me.TimeZone, $"/Polls/Results?id={Id}&handler=Fragment"));
    }

    public async Task<IActionResult> OnPostDrawAsync(long question, bool tie)
    {
        var drawn = await DrawService.DrawAsync(db, UserId, Id, question, tie, HttpContext.RequestAborted);
        if (drawn.NotAllowed)
        {
            return NotFound();
        }

        if (!drawn.Ok)
        {
            FlashError(drawn.Error!);
            return LocalRedirect($"/Polls/Results?id={Id}#q{question}");
        }

        return LocalRedirect($"/Polls/Results?id={Id}&drawn={drawn.Value!.Id}#q{question}");
    }

    public async Task<IActionResult> OnGetCsvAsync()
    {
        var csv = await ResultService.CsvAsync(db, UserId, Id, HttpContext.RequestAborted);
        return csv is null ? NotFound() : File(csv, "text/csv; charset=utf-8", $"matvote-{Id}.csv");
    }

    public async Task<IActionResult> OnPostResetAsync()
    {
        if (!await PollService.ResetAsync(db, UserId, Id, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("Results.ResetDone"));
        return LocalRedirect($"/Polls/Results?id={Id}");
    }
}
