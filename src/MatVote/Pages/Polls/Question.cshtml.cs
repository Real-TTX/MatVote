using MatVote.Controls;
using MatVote.Data;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// Create or change one question of a poll: its text, its kind (with the one value of the kind right under it), its options (rows that keep their id, so the votes of
/// an option stay with it; a list pasted at once adds more) and two checks (required, shuffle). The kind of a question that exists is folded ("Change kind"): it
/// opens by itself when the posted kind differs or there is an error. Delete is here too (LIST-08).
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

    /// <summary>How many ballots answered the question (0 for a new one).</summary>
    public int AnswerCount { get; private set; }

    public bool HasAnswers => AnswerCount > 0;

    /// <summary>The kind the question has now (null for a new one): the summary of the folded kind.</summary>
    public QuestionKind? StoredKind { get; private set; }

    /// <summary>The place of the question in the poll (1 = first); a new one comes last.</summary>
    public int Position { get; private set; }

    /// <summary>The kind choice is open: always for a new question; for one that exists when another kind was posted or the form has an error at the kind.</summary>
    public bool KindOpen => KindIsOpen(StoredKind, Kind, ModelState[nameof(Kind)]?.Errors.Count > 0);

    /// <summary>The rows of the options as the form shows them (with a few empty ones for a new question).</summary>
    public List<OptionInput> Rows { get; private set; } = [];

    public List<Choice> KindChoices { get; } = EditModel.KindTiles();

    public List<Choice> DrawSources { get; } = EditModel.DrawSourceChoices();

    public static string OptionKinds => EditModel.OptionKinds;

    /// <summary>Every kind but the draw (which is never required).</summary>
    public static string AnswerKinds => string.Join(',', QuestionService.Kinds.Where(k => k != QuestionKind.Draw));

    /// <summary>The kinds whose options can be shuffled.</summary>
    public static string ShuffleKinds => string.Join(',', QuestionService.Kinds.Where(k => k != QuestionKind.Draw && QuestionService.HasOptions(k)));

    /// <summary>See <see cref="KindOpen"/>.</summary>
    public static bool KindIsOpen(QuestionKind? stored, string posted, bool error)
        => stored is not { } kind || error || QuestionService.ParseKind(posted) is { } chosen && chosen != kind;

    public async Task<IActionResult> OnGetAsync()
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head)
        {
            return NotFound();
        }

        Head = head;
        Position = head.Questions + 1;
        if (QuestionId is { } qid)
        {
            if (await QuestionService.GetAsync(db, UserId, Id, qid, HttpContext.RequestAborted) is not { } q)
            {
                return NotFound();
            }

            Kind = q.Kind.ToString();
            StoredKind = q.Kind;
            Position = q.Position;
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
            AnswerCount = await QuestionService.AnswerCountAsync(db, qid, HttpContext.RequestAborted);
        }

        Rows = OptionsEditorModel.Padded(Rows, IsNew ? 3 : 2);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var options = OptionsEditorModel.Posted(OptionId, OptionText, OptionNote, OptionsBulk);
        var kind = QuestionService.ParseKind(Kind) ?? QuestionKind.SingleChoice;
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
            Position = Head.Questions + 1;
            if (QuestionId is { } qid && await QuestionService.GetAsync(db, UserId, Id, qid, HttpContext.RequestAborted) is { } q)
            {
                StoredKind = q.Kind;
                Position = q.Position;
                AnswerCount = await QuestionService.AnswerCountAsync(db, qid, HttpContext.RequestAborted);
            }

            // the pasted lines became rows: shown once, not again in the paste box
            Rows = OptionsEditorModel.Padded(options);
            OptionsBulk = string.Empty;
            ModelState.Remove(nameof(OptionsBulk));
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
}
