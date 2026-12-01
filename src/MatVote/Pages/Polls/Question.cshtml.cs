using System.Globalization;
using MatVote.Controls;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// Create or change one question of a poll: its kind, its text, the settings of its kind and its options (rows that keep their id, so the votes of an option stay
/// with it; a list pasted at once adds more). Delete is here too (LIST-08).
/// </summary>
public sealed class QuestionModel(AppDbContext db) : AppPageModel
{
    /// <summary>The poll.</summary>
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    /// <summary>The question; null for a new one.</summary>
    [BindProperty(SupportsGet = true, Name = "question")] public long? QuestionId { get; set; }

    [BindProperty] public string Kind { get; set; } = nameof(QuestionKind.SingleChoice);

    [BindProperty] public string Text { get; set; } = string.Empty;

    [BindProperty] public string Description { get; set; } = string.Empty;

    [BindProperty] public bool Required { get; set; } = true;

    [BindProperty] public bool ShuffleOptions { get; set; }

    [BindProperty] public bool AllowAbstain { get; set; }

    [BindProperty] public int MaxChoices { get; set; }

    [BindProperty] public int PointsBudget { get; set; } = 10;

    [BindProperty] public int RatingMax { get; set; } = 5;

    [BindProperty] public int DrawCount { get; set; } = 1;

    [BindProperty] public bool DrawFromVoters { get; set; }

    [BindProperty] public List<string> OptionId { get; set; } = [];

    [BindProperty] public List<string> OptionText { get; set; } = [];

    [BindProperty] public List<string> OptionNote { get; set; } = [];

    [BindProperty] public string OptionsBulk { get; set; } = string.Empty;

    public bool IsNew => QuestionId is null;

    public PollHeader Head { get; private set; } = null!;

    public bool HasAnswers { get; private set; }

    /// <summary>The rows of the options as the form shows them (with a few empty ones for a new question).</summary>
    public List<OptionInput> Rows { get; private set; } = [];

    public List<Choice> KindChoices { get; } = QuestionService.Kinds
        .Select(k => new Choice(k.ToString(), Localization.Text.T("Kind." + k), Localization.Text.T("Kind." + k + ".Hint"), Icon: QuestionService.Icon(k))).ToList();

    public static string OptionKinds => EditModel.OptionKinds;

    /// <summary>Every kind but the draw (which is never required).</summary>
    public static string AnswerKinds => string.Join(',', QuestionService.Kinds.Where(k => k != QuestionKind.Draw));

    /// <summary>The kinds whose options can be shuffled.</summary>
    public static string ShuffleKinds => string.Join(',', QuestionService.Kinds.Where(k => k != QuestionKind.Draw && QuestionService.HasOptions(k)));

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        if (QuestionId is { } qid)
        {
            if (await QuestionService.GetAsync(db, UserId, Id, qid, HttpContext.RequestAborted) is not { } q)
            {
                return NotFound();
            }

            Kind = q.Kind.ToString();
            Text = q.Text;
            Description = q.Description ?? string.Empty;
            Required = q.Required;
            ShuffleOptions = q.ShuffleOptions;
            AllowAbstain = q.AllowAbstain;
            MaxChoices = q.MaxChoices ?? 0;
            PointsBudget = q.PointsBudget;
            RatingMax = q.RatingMax;
            DrawCount = q.DrawCount;
            DrawFromVoters = q.DrawFromVoters;
            Rows = q.Options.OrderBy(o => o.Position).Select(o => new OptionInput(o.Id, o.Text, o.Note)).ToList();
            HasAnswers = await QuestionService.HasAnswersAsync(db, qid, HttpContext.RequestAborted);
        }

        PadRows();
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var options = PostedOptions();
        var kind = Enum.TryParse<QuestionKind>(Kind, out var k) && Enum.IsDefined(k) ? k : QuestionKind.SingleChoice;
        var input = new QuestionInput(kind, Text, Description, Required, ShuffleOptions, AllowAbstain, MaxChoices > 0 ? MaxChoices : null, PointsBudget, RatingMax, DrawCount, DrawFromVoters, options);
        var saved = await QuestionService.SaveAsync(db, UserId, Id, QuestionId, input, HttpContext.RequestAborted);
        if (saved.NotAllowed)
        {
            return NotFound();
        }

        if (!saved.Ok)
        {
            ModelState.AddModelError(saved.Field ?? string.Empty, saved.Error!);
            Head = (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted))!;
            Rows = options.ToList();
            OptionsBulk = string.Empty;
            HasAnswers = QuestionId is { } qid && await QuestionService.HasAnswersAsync(db, qid, HttpContext.RequestAborted);
            PadRows();
            return Page();
        }

        Flash(Localization.Text.T(IsNew ? "Questions.Added" : "Common.Saved"));
        return LocalRedirect($"/Polls/Questions?id={Id}");
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (QuestionId is not { } qid)
        {
            return NotFound();
        }

        var deleted = await QuestionService.DeleteAsync(db, UserId, Id, qid, HttpContext.RequestAborted);
        if (deleted.NotAllowed)
        {
            return NotFound();
        }

        if (!deleted.Ok)
        {
            FlashError(deleted.Error!);
            return LocalRedirect($"/Polls/Question?id={Id}&question={qid}");
        }

        Flash(Localization.Text.T("Questions.Deleted"));
        return LocalRedirect($"/Polls/Questions?id={Id}");
    }

    /// <summary>The rows of the form in their order, then the lines of the pasted list.</summary>
    private List<OptionInput> PostedOptions()
    {
        var list = new List<OptionInput>();
        for (var i = 0; i < OptionText.Count; i++)
        {
            var id = i < OptionId.Count && long.TryParse(OptionId[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : (long?)null;
            var note = i < OptionNote.Count ? OptionNote[i] : null;
            if (!string.IsNullOrWhiteSpace(OptionText[i]))
            {
                list.Add(new OptionInput(id, OptionText[i], note));
            }
        }

        list.AddRange(OptionsBulk.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => new OptionInput(null, line, null)));
        return list;
    }

    /// <summary>Empty rows so that options can be added without the script (it adds more on demand).</summary>
    private void PadRows()
    {
        var least = Math.Max(2, Rows.Count + 1);
        while (Rows.Count < least)
        {
            Rows.Add(new OptionInput(null, string.Empty, null));
        }
    }
}
