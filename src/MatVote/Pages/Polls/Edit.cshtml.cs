using System.Text.Json;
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

    /// <summary>The paste box of the options editor (one option per line), added after the rows.</summary>
    [BindProperty] public string OptionsText { get; set; } = string.Empty;

    [BindProperty] public List<string> OptionId { get; set; } = [];

    [BindProperty] public List<string> OptionText { get; set; } = [];

    [BindProperty] public List<string> OptionNote { get; set; } = [];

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

    public List<Choice> KindChoices { get; } = KindTiles();

    public List<Choice> DrawSources { get; } = DrawSourceChoices();

    public List<Choice> ResultChoices { get; } = Enum.GetValues<ResultVisibility>().Select(r => new Choice(r.ToString(), Text.T("Polls.Results." + r))).ToList();

    /// <summary>The ways to name the voters, as cards with an icon and a sentence; with ballots, the ones across the secret boundary are locked (<see cref="NamesLocked"/>).</summary>
    public List<Choice> NameChoices { get; private set; } = NameCards(null, 0);

    /// <summary>Some ways to name the voters are locked because the poll has ballots.</summary>
    public bool NamesLocked => NameChoices.Any(c => c.Disabled);

    /// <summary>The rows of the options editor (the first question of a new poll).</summary>
    public List<OptionInput> Rows { get; private set; } = OptionsEditorModel.Padded([], 3);

    /// <summary>The settings in one line, while they are folded on the creation ("Results after voting · anonymous · ...").</summary>
    public string SettingsSummary => Summary(Results, Names, AllowChange, ClosesDate, ClosesTime);

    /// <summary>The folded settings of the creation open by themselves when one of them has an error.</summary>
    public bool SettingsOpen => SettingsFields.Any(f => ModelState[f]?.Errors.Count > 0);

    /// <summary>The kinds whose first question needs options (the field is shown only for them).</summary>
    public static string OptionKinds => string.Join(',', QuestionService.Kinds.Where(k => QuestionService.HasOptions(k)));

    private static readonly string[] SettingsFields = [nameof(Results), nameof(Names), nameof(AllowChange), nameof(ClosesDate), nameof(ClosesTime)];

    /// <summary>The kinds as compact tiles; each is described by its sentence under the tiles (<c>Kind-hint-X</c>).</summary>
    public static List<Choice> KindTiles() => QuestionService.Kinds
        .Select(k => new Choice(k.ToString(), Text.T("Kind." + k), Text.T("Kind." + k + ".Hint"), Icon: QuestionService.Icon(k), DescribedBy: "Kind-hint-" + k)).ToList();

    /// <summary>Where a draw draws from: a list (the options) or everyone who joins.</summary>
    public static List<Choice> DrawSourceChoices() =>
    [
        new("false", Text.T("Questions.DrawSource.List")),
        new("true", Text.T("Questions.DrawSource.Voters"), Text.T("Questions.DrawSource.Voters.Hint")),
    ];

    /// <summary>
    /// The ways to name the voters. A poll with ballots cannot cross the boundary of the secret ballot (the business layer refuses it): a secret one locks the other three,
    /// any other locks the secret one; the locked ones point to the hint <c>Names-locked</c>.
    /// </summary>
    public static List<Choice> NameCards(VoterNames? stored, int ballots) => Enum.GetValues<VoterNames>()
        .Select(n =>
        {
            var locked = stored is { } s && ballots > 0 && (n == VoterNames.Secret) != (s == VoterNames.Secret);
            return new Choice(n.ToString(), Text.T("Polls.Names." + n), Text.T("Polls.Names." + n + ".Hint"), Icon: NameIcon(n), Disabled: locked, DescribedBy: locked ? "Names-locked" : null);
        })
        .ToList();

    private static string NameIcon(VoterNames names) => names switch
    {
        VoterNames.Optional => "user",
        VoterNames.Required => "user-circle",
        VoterNames.Secret => "lock",
        _ => "eye-off",
    };

    /// <summary>The settings in one line: who sees the results, the names, a changeable vote, the end.</summary>
    public static string Summary(string results, string names, bool allowChange, string closesDate, string closesTime)
    {
        var r = Enum.TryParse<ResultVisibility>(results, out var rv) && Enum.IsDefined(rv) ? rv : ResultVisibility.AfterVote;
        var n = Enum.TryParse<VoterNames>(names, out var nv) && Enum.IsDefined(nv) ? nv : VoterNames.Anonymous;
        var end = Dates.ParseIso(closesDate) is { } day
            ? Text.T("Polls.Settings.Ends", Dates.Short(day) + (Dates.ParseTime(closesTime) is { } time ? " " + Dates.Time(time) : string.Empty))
            : Text.T("Polls.Settings.NoEnd");
        string[] parts = [Text.T("Polls.Settings.Results." + r), Text.T("Polls.Settings.Names." + n), Text.T(allowChange ? "Polls.Settings.Change" : "Polls.Settings.NoChange"), end];
        return string.Join(" · ", parts);
    }

    /// <summary>The words of <see cref="Summary"/> for the script (poll-edit.js), which writes the line again when a setting changes; in the language of the page.</summary>
    public static string SettingsWords() => JsonSerializer.Serialize(new
    {
        results = Enum.GetValues<ResultVisibility>().ToDictionary(r => r.ToString(), r => Text.T("Polls.Settings.Results." + r)),
        names = Enum.GetValues<VoterNames>().ToDictionary(n => n.ToString(), n => Text.T("Polls.Settings.Names." + n)),
        change = Text.T("Polls.Settings.Change"),
        noChange = Text.T("Polls.Settings.NoChange"),
        noEnd = Text.T("Polls.Settings.NoEnd"),
        ends = Text.T("Polls.Settings.Ends"),
        date = Dates.ShortParts(),
    });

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
        NameChoices = NameCards(p.Names, Head?.Ballots ?? 0);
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
        var options = OptionsEditorModel.Posted(OptionId, OptionText, OptionNote, OptionsText);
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
        nameof(QuestionInput.Options) => "Options",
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
            NameChoices = NameCards(Head.Names, Head.Ballots);
        }
        else
        {
            // the pasted lines become rows (shown once, not again in the paste box)
            Rows = OptionsEditorModel.Padded(OptionsEditorModel.Posted(OptionId, OptionText, OptionNote, OptionsText), 3);
            OptionsText = string.Empty;
            ModelState.Remove(nameof(OptionsText));
        }

        return Page();
    }
}
