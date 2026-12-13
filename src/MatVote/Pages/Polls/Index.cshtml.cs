using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The polls of the signed-in person. Search, filter (state) and sort are in the toolbar above; the title of a row leads to the poll (<see cref="Ui.PollHome"/>),
/// its actions to the link, the presentation, a copy and the settings. Unfiltered on the first page, the overview tiles stand above the list; a state filter
/// (the menu: running, drafts, closed) gives the page its own title.
/// </summary>
public sealed class IndexModel(AppDbContext db) : AppPageModel
{
    private const int PageSize = 25;
    private static readonly string[] Sorts = ["changed", "title", "created", "ballots"];

    public ToolbarModel Toolbar { get; private set; } = null!;

    /// <summary>The state filter: <c>open</c>, <c>draft</c>, <c>closed</c> or null (all).</summary>
    public string? Status { get; private set; }

    /// <summary>The tiles above the list; null when filtered, searched, on a later page or without any poll.</summary>
    public PollOverview? Overview { get; private set; }

    /// <summary>The title of the page: the state of the filter ("Running polls") or "Polls".</summary>
    public string Heading => Status is null ? Text.T("Polls.Title") : Text.T($"Polls.View.{ViewKey(Status)}.Title");

    public string Sub => Status is null ? Text.T("Polls.Sub") : Text.T($"Polls.View.{ViewKey(Status)}.Sub");

    /// <summary>The word of the menu for a state filter (the last crumb).</summary>
    public string? MenuWord => Status is null ? null : Text.T($"Polls.Filter.{ViewKey(Status)}");

    /// <summary>The catalog part of a state filter: <c>open</c> → <c>Open</c>, <c>draft</c> → <c>Draft</c>, <c>closed</c> → <c>Closed</c>.</summary>
    public static string ViewKey(string status) => status switch
    {
        "open" => "Open",
        "draft" => "Draft",
        _ => "Closed",
    };

    /// <summary>A moment (UTC) as the person says it: "Today 18:00", "Friday 18:00", "18 Dec 18:00".</summary>
    public string Relative(DateTime utc)
    {
        var local = Dates.Local(utc, Zone);
        return Dates.Relative(DateOnly.FromDateTime(local), TimeOnly.FromDateTime(local), Dates.Today(Zone));
    }

    /// <summary>The overview shows only on the plain list: no search, no state filter, the first page.</summary>
    public static bool ShowsOverview(string? search, string? status, int page) => string.IsNullOrWhiteSpace(search) && status is null && page == 1;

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

        Status = status;
        Listing = await PollService.ListAsync(db, UserId, new PollQuery(search, status, sort, desc), page, PageSize, HttpContext.RequestAborted);
        if (Listing.Total > 0 && ShowsOverview(search, status, page))
        {
            Overview = await PollService.OverviewAsync(db, UserId, Zone, HttpContext.RequestAborted);
        }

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
