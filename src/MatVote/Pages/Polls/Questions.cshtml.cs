using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>The questions of a poll (the tab Questions): in their order, searched and filtered by kind; moved up and down; a new one added below.</summary>
public sealed class QuestionsModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    public PollHeader Head { get; private set; } = null!;

    public IReadOnlyList<Question> Rows { get; private set; } = [];

    public ToolbarModel Toolbar { get; private set; } = null!;

    /// <summary>The order can be changed only while the list shows every question in its order.</summary>
    public bool CanMove { get; private set; }

    public int Count { get; private set; }

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PollService.GetAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } detail)
        {
            return NotFound();
        }

        Head = (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted))!;
        var search = ListQuery.Text(Request, "q");
        var kind = Enum.TryParse<QuestionKind>(ListQuery.Text(Request, "kind"), out var k) && Enum.IsDefined(k) ? k : (QuestionKind?)null;
        var sort = ListQuery.Text(Request, "sort") == "text" ? "text" : "position";
        var desc = ListQuery.Descending(Request);

        IEnumerable<Question> rows = detail.Questions;
        if (search is not null)
        {
            rows = rows.Where(q => q.Text.Contains(search, StringComparison.OrdinalIgnoreCase)
                                   || q.Options.Any(o => o.Text.Contains(search, StringComparison.OrdinalIgnoreCase)));
        }

        if (kind is not null)
        {
            rows = rows.Where(q => q.Kind == kind);
        }

        rows = sort == "text"
            ? (desc ? rows.OrderByDescending(q => q.Text, StringComparer.CurrentCultureIgnoreCase) : rows.OrderBy(q => q.Text, StringComparer.CurrentCultureIgnoreCase))
            : (desc ? rows.OrderByDescending(q => q.Position) : rows.OrderBy(q => q.Position));
        Rows = rows.ToList();
        Count = detail.Questions.Count;
        CanMove = search is null && kind is null && sort == "position" && !desc;

        Toolbar = new ToolbarModel
        {
            Id = "questions",
            Action = "/Polls/Questions",
            Label = Text.T("Questions.Title"),
            Search = search,
            SearchField = true,
            SearchPlaceholder = Text.T("Questions.Search"),
            Filters = [new FilterField("kind", Text.T("Questions.Field.Kind"), QuestionService.Kinds.Select(x => new FilterOption(x.ToString(), Text.T("Kind." + x))).ToList(), kind?.ToString())],
            SortOptions = [new("position", Text.T("Questions.Sort.Position")), new("text", Text.T("Questions.Field.Text"))],
            Sort = sort,
            Descending = desc,
            DefaultSort = "position",
            Total = Count,
            Matching = Rows.Count,
            Noun = Text.T("Questions.Many"),
            NounOne = Text.T("Questions.One"),
            Keep = new Dictionary<string, string?> { ["id"] = Id.ToString(System.Globalization.CultureInfo.InvariantCulture) },
        };
        return Page();
    }

    public async Task<IActionResult> OnPostMoveAsync(long question, int by)
    {
        if (!await QuestionService.MoveAsync(db, UserId, Id, question, by, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        return LocalRedirect($"/Polls/Questions?id={Id}");
    }
}
