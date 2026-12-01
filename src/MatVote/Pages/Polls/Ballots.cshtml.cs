using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The tab Ballots: the ballots of a poll (the name, if one was given, and when), searched by name, newest or oldest first; one can be taken out of the results
/// (a test vote, a double one). What a ballot answered is not shown here: the results count it, the CSV export lists it.
/// </summary>
public sealed class BallotsModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 50;

    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public PollHeader Head { get; private set; } = null!;

    public BallotPage Listing { get; private set; } = new([], 0, 0);

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public int FirstNumber { get; private set; }

    public bool Oldest { get; private set; }

    public string Zone => Me.TimeZone;

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        var search = ListQuery.Text(Request, "q");
        Oldest = ListQuery.Text(Request, "sort") == "oldest";
        var page = ListQuery.Page(Request);
        Listing = (await PollService.BallotsAsync(db, UserId, Id, search, Oldest, page, PageSize, HttpContext.RequestAborted))!;
        FirstNumber = (page - 1) * PageSize + 1;
        Toolbar = new ToolbarModel
        {
            Id = "ballots",
            Action = "/Polls/Ballots",
            Label = Text.T("Ballots.Title"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Ballots.Search"),
            SortOptions = [new("newest", Text.T("Ballots.Sort.Newest")), new("oldest", Text.T("Ballots.Sort.Oldest"))],
            Sort = Oldest ? "oldest" : "newest",
            DefaultSort = "newest",
            Total = Listing.Total,
            Matching = Listing.Matching,
            Noun = Text.T("Ballots.Many"),
            NounOne = Text.T("Ballots.One"),
            Keep = new Dictionary<string, string?> { ["id"] = Id.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        };
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = Listing.Matching, Url = Toolbar.UrlWithPage };
        return Page();
    }

    public async Task<IActionResult> OnPostDeleteAsync(long ballot)
    {
        if (!await PollService.DeleteBallotAsync(db, UserId, Id, ballot, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("Ballots.Deleted"));
        return LocalRedirect($"/Polls/Ballots?id={Id}");
    }
}
