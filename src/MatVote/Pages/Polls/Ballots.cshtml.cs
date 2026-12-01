using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The tab Ballots. Normally the ballots of a poll (the name, if one was given, and when), searched by name, newest or oldest first; one can be taken out of the results
/// (a test vote, a double one). What a ballot answered is not shown here: the results count it, the CSV export lists it.
/// In a secret ballot it is the voter roll instead: who voted, A–Z, without times and without any ballot (nothing links a name to answers).
/// </summary>
public sealed class BallotsModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 50;

    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public PollHeader Head { get; private set; } = null!;

    public BallotPage Listing { get; private set; } = new([], 0, 0);

    /// <summary>The voter roll (a secret ballot only).</summary>
    public RollPage? Roll { get; private set; }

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
        var page = ListQuery.Page(Request);
        FirstNumber = (page - 1) * PageSize + 1;
        var keep = new Dictionary<string, string?> { ["id"] = Id.ToString(System.Globalization.CultureInfo.InvariantCulture) };

        if (head.IsSecret)
        {
            var descending = ListQuery.Text(Request, "sort") == "za";
            Roll = (await PollService.RollAsync(db, UserId, Id, search, descending, page, PageSize, HttpContext.RequestAborted))!;
            Toolbar = new ToolbarModel
            {
                Id = "roll",
                Action = "/Polls/Ballots",
                Label = Text.T("Ballots.Roll.Title"),
                Search = search,
                SearchField = true,
                SearchPlaceholder = Text.T("Ballots.Search"),
                SortOptions = [new("az", Text.T("Ballots.Sort.Az")), new("za", Text.T("Ballots.Sort.Za"))],
                Sort = descending ? "za" : "az",
                DefaultSort = "az",
                Total = Roll.Total,
                Matching = Roll.Matching,
                Noun = Text.T("Ballots.Roll.Many"),
                NounOne = Text.T("Ballots.Roll.One"),
                Keep = keep,
            };
            Pager = new PagerModel { Page = page, PageSize = PageSize, Total = Roll.Matching, Url = Toolbar.UrlWithPage };
            return Page();
        }

        Oldest = ListQuery.Text(Request, "sort") == "oldest";
        Listing = (await PollService.BallotsAsync(db, UserId, Id, search, Oldest, page, PageSize, HttpContext.RequestAborted))!;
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
            Keep = keep,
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
