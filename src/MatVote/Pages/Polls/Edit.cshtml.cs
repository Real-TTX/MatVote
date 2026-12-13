using MatVote.Controls;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// Create a poll (its title, settings and first question on one page) or change the settings of one (the tab General); delete it; start and close it (the state bar
/// of every tab posts here, handler Status). Only the owner reaches a poll: the business layer checks it again.
/// </summary>
public sealed class EditModel(AppDbContext db) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long? Id { get; set; }

    [BindProperty] public string Title { get; set; } = string.Empty;

    [BindProperty] public string Description { get; set; } = string.Empty;

    [BindProperty] public string Results { get; set; } = nameof(ResultVisibility.AfterVote);

    [BindProperty] public string Names { get; set; } = nameof(VoterNames.Anonymous);

    [BindProperty] public bool AllowChange { get; set; } = true;

    [BindProperty] public string ClosesDate { get; set; } = string.Empty;

    [BindProperty] public string ClosesTime { get; set; } = string.Empty;

    // ---- the first question (only when a poll is created)

    /// <summary>The kind of the first question; also taken from the address (<c>?kind=Draw</c>, the quick starts of the empty list), checked on the way in.</summary>
    [BindProperty(SupportsGet = true)] public string Kind { get; set; } = nameof(QuestionKind.SingleChoice);

    [BindProperty] public string QuestionText { get; set; } = string.Empty;

    [BindProperty] public string OptionsText { get; set; } = string.Empty;

    [BindProperty] public int PointsBudget { get; set; } = 10;

    [BindProperty] public bool AllowAbstain { get; set; }

    [BindProperty] public bool DrawFromVoters { get; set; }

    [BindProperty] public bool OpenNow { get; set; } = true;

    public bool IsNew => Id is null;

    public PollHeader? Head { get; private set; }

    /// <summary>A new header image (optional; PNG, JPEG or WebP, checked by the business layer).</summary>
    [BindProperty] public IFormFile? HeaderImage { get; set; }

    [BindProperty] public bool RemoveHeaderImage { get; set; }

    /// <summary>The address of the header image the poll has now, or null.</summary>
    public string? HeaderImageUrl { get; private set; }

    public List<Choice> KindChoices { get; } = QuestionService.Kinds
        .Select(k => new Choice(k.ToString(), Text.T("Kind." + k), Text.T("Kind." + k + ".Hint"), Icon: QuestionService.Icon(k))).ToList();

    public List<Choice> ResultChoices { get; } = Enum.GetValues<ResultVisibility>().Select(r => new Choice(r.ToString(), Text.T("Polls.Results." + r))).ToList();

    public List<Choice> NameChoices { get; } = Enum.GetValues<VoterNames>().Select(n => new Choice(n.ToString(), Text.T("Polls.Names." + n))).ToList();

    /// <summary>The kinds whose first question needs options (the field is shown only for them).</summary>
    public static string OptionKinds => string.Join(',', QuestionService.Kinds.Where(k => QuestionService.HasOptions(k)));

    public async Task<IActionResult> OnGetAsync()
    {
        if (Id is not { } id)
        {
            // ?kind= of the address: only a known kind, otherwise the default (the form must never show an unknown value)
            Kind = (QuestionService.ParseKind(Kind) ?? QuestionKind.SingleChoice).ToString();
            return Page();
        }

        if (await PollService.GetAsync(db, UserId, id, HttpContext.RequestAborted) is not { } detail)
        {
            return NotFound();
        }

        var p = detail.Poll;
        Title = p.Title;
        Description = p.Description ?? string.Empty;
        Results = p.Results.ToString();
        Names = p.Names.ToString();
        AllowChange = p.AllowChange;
        (ClosesDate, ClosesTime) = Dates.ToFields(p.ClosesAt, Me.TimeZone);
        HeaderImageUrl = PollImageService.Url(p);
        Head = await PollService.HeaderAsync(db, UserId, id, HttpContext.RequestAborted);
        return Page();
    }

    public async Task<IActionResult> OnPostAsync()
    {
        var input = Input();
        if (input is null)
        {
            return await AgainAsync();
        }

        // the image is checked before anything is saved, so a wrong file changes nothing
        byte[]? image = null;
        if (HeaderImage is { Length: > 0 } file)
        {
            if (file.Length > PollImageService.MaxBytes)
            {
                ModelState.AddModelError(nameof(HeaderImage), Text.T("Polls.Image.TooLarge", PollImageService.MaxBytes / 1024 / 1024));
                return await AgainAsync();
            }

            using var buffer = new MemoryStream();
            await file.CopyToAsync(buffer, HttpContext.RequestAborted);
            image = buffer.ToArray();
            if (PollImageService.Check(image) is { } problem)
            {
                ModelState.AddModelError(nameof(HeaderImage), problem);
                return await AgainAsync();
            }
        }

        if (Id is { } id)
        {
            var saved = await PollService.UpdateAsync(db, UserId, id, input, HttpContext.RequestAborted);
            if (saved.NotAllowed)
            {
                return NotFound();
            }

            if (!saved.Ok)
            {
                ModelState.AddModelError(FieldOf(saved.Field), saved.Error!);
                return await AgainAsync();
            }

            await SaveImageAsync(id, image);
            Flash(Text.T("Common.Saved"));
            return LocalRedirect($"/Polls/Edit?id={id}");
        }

        var kind = QuestionService.ParseKind(Kind) ?? QuestionKind.SingleChoice;
        var options = OptionsText.Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(o => new OptionInput(null, o, null)).ToList();
        var first = new QuestionInput(kind, QuestionText, null, Required: true, ShuffleOptions: false, AllowAbstain, MaxChoices: null, PointsBudget, RatingMax: 5, DrawCount: 1, DrawFromVoters, options);
        var created = await PollService.CreateAsync(db, UserId, input, first, OpenNow, HttpContext.RequestAborted);
        if (!created.Ok)
        {
            ModelState.AddModelError(FieldOf(created.Field), created.Error!);
            return await AgainAsync();
        }

        await SaveImageAsync(created.Value!.Id, image);
        Flash(Text.T(OpenNow ? "Polls.CreatedOpen" : "Polls.CreatedDraft", created.Value.Title));
        return LocalRedirect($"/Polls/Share?id={created.Value.Id}");
    }

    /// <summary>A new header image replaces the old one; without one, the box "remove" removes it.</summary>
    private async Task SaveImageAsync(long pollId, byte[]? image)
    {
        if (image is not null)
        {
            await PollImageService.SetAsync(db, UserId, pollId, image, HttpContext.RequestAborted);
        }
        else if (RemoveHeaderImage)
        {
            await PollImageService.RemoveAsync(db, UserId, pollId, HttpContext.RequestAborted);
        }
    }

    public async Task<IActionResult> OnPostDeleteAsync()
    {
        if (Id is not { } id || !await PollService.DeleteAsync(db, UserId, id, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("Common.DeletedNamed", Title));
        return LocalRedirect("/Polls");
    }

    /// <summary>The state bar of every tab: start, close, start again.</summary>
    public async Task<IActionResult> OnPostStatusAsync(string to, string? back)
    {
        if (Id is not { } id)
        {
            return NotFound();
        }

        var status = to switch
        {
            "open" => PollStatus.Open,
            "closed" => PollStatus.Closed,
            _ => PollStatus.Draft,
        };
        var changed = await PollService.SetStatusAsync(db, UserId, id, status, HttpContext.RequestAborted);
        if (changed.NotAllowed)
        {
            return NotFound();
        }

        if (changed.Ok)
        {
            Flash(Text.T(status == PollStatus.Open ? "Polls.Started" : status == PollStatus.Closed ? "Polls.Closed" : "Common.Saved"));
        }
        else
        {
            FlashError(changed.Error!);
        }

        return Back(back, $"/Polls/Edit?id={id}");
    }

    /// <summary>The settings of the form; <c>null</c> (with the error at the field) when the closing time is not a day and a time.</summary>
    private PollInput? Input()
    {
        DateTime? closes = null;
        if (ClosesDate.Trim().Length > 0)
        {
            var date = Dates.ParseIso(ClosesDate);
            var time = ClosesTime.Trim().Length == 0 ? new TimeOnly(23, 59) : Dates.ParseTime(ClosesTime);
            if (date is null || time is null)
            {
                ModelState.AddModelError(nameof(ClosesDate), Text.T("Polls.ClosesAt.Invalid"));
                return null;
            }

            closes = Dates.ToUtc(date.Value, time.Value, Me.TimeZone);
        }

        var results = Enum.TryParse<ResultVisibility>(Results, out var r) ? r : ResultVisibility.AfterVote;
        var names = Enum.TryParse<VoterNames>(Names, out var n) ? n : VoterNames.Anonymous;
        return new PollInput(Title, Description, results, names, AllowChange, closes);
    }

    /// <summary>The field of the form a message of the business layer belongs to.</summary>
    private static string FieldOf(string? field) => field switch
    {
        nameof(PollInput.ClosesAt) => nameof(ClosesDate),
        nameof(QuestionInput.Text) => nameof(QuestionText),
        nameof(QuestionInput.Options) => nameof(OptionsText),
        nameof(QuestionInput.PointsBudget) => nameof(PointsBudget),
        null => string.Empty,
        _ => field,
    };

    private async Task<IActionResult> AgainAsync()
    {
        if (Id is { } id)
        {
            Head = await PollService.HeaderAsync(db, UserId, id, HttpContext.RequestAborted);
            if (Head is null)
            {
                return NotFound();
            }

            HeaderImageUrl = (await PollService.GetAsync(db, UserId, id, HttpContext.RequestAborted)) is { } detail ? PollImageService.Url(detail.Poll) : null;
        }

        return Page();
    }
}
