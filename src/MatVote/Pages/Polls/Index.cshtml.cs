using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>The polls of the signed-in person. Search, filter (state) and sort are in the toolbar above; the actions of a row lead to its results, its link and its settings.</summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 25;
    private static readonly string[] Sorts = ["changed", "title", "created", "ballots"];

    public ToolbarModel Toolbar { get; private set; } = null!;

    public PagerModel Pager { get; private set; } = null!;

    public PollPage Listing { get; private set; } = new([], 0, 0);

    public string Zone => Me.TimeZone;

    public async Task OnGetAsync()
    {
        var search = ListQuery.Text(Request, "q");
        var status = ListQuery.Text(Request, "status") is "open" or "draft" or "closed" ? ListQuery.Text(Request, "status") : null;
        var sort = ListQuery.Text(Request, "sort") is { } s && Sorts.Contains(s) ? s : "changed";
        var desc = ListQuery.Descending(Request, byDefault: sort != "title");
        var page = ListQuery.Page(Request);

        Listing = await PollService.ListAsync(db, UserId, new PollQuery(search, status, sort, desc), page, PageSize, HttpContext.RequestAborted);
        Toolbar = new ToolbarModel
        {
            Id = "polls",
            Action = "/Polls",
            Label = Text.T("Polls.Title"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Polls.Search"),
            Filters =
            [
                new FilterField("status", Text.T("Common.Status"),
                    [new("open", Text.T("Polls.Status.Open")), new("draft", Text.T("Polls.Status.Draft")), new("closed", Text.T("Polls.Status.Closed"))], status),
            ],
            SortOptions =
            [
                new("changed", Text.T("Polls.Col.Changed")), new("title", Text.T("Polls.Col.Title")), new("created", Text.T("Polls.Created")), new("ballots", Text.T("Polls.Col.Ballots")),
            ],
            Sort = sort,
            Descending = desc,
            DefaultSort = "changed",
            DefaultDescending = true,
            Total = Listing.Total,
            Matching = Listing.Matching,
            Noun = Text.T("Polls.Many"),
            NounOne = Text.T("Polls.One"),
        };
        Pager = new PagerModel { Page = page, PageSize = PageSize, Total = Listing.Matching, Url = Toolbar.UrlWithPage };
    }

    public async Task<IActionResult> OnPostDuplicateAsync(long id)
    {
        var copy = await PollService.DuplicateAsync(db, UserId, id, Text.T("Polls.CopyWord"), HttpContext.RequestAborted);
        if (!copy.Ok)
        {
            return NotFound();
        }

        Flash(Text.T("Polls.Duplicated", copy.Value!.Title));
        return LocalRedirect($"/Polls/Edit?id={copy.Value.Id}");
    }
}
