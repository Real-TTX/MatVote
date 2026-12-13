using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>One row of the list of polls. <c>LastBallotAt</c> is the moment the last ballot came in or changed (UTC; null without ballots); <c>ClosedAt</c> when a closed poll ended (UTC).</summary>
public sealed record PollRow(long Id, string Title, PollStatus Status, int Questions, QuestionKind? FirstKind, int Ballots, DateTime UpdateDate, DateTime CreateDate, DateTime? ClosesAt, DateTime? LastBallotAt = null, DateTime? ClosedAt = null);

/// <summary>A poll by its id and title, and when it closes (UTC): the one of the overview that ends next.</summary>
public sealed record PollRef(long Id, string Title, DateTime ClosesAt);

/// <summary>
/// The overview above the list of polls: how many are running, how many are drafts, the ballots that came in today (since local midnight) and in all,
/// and the open poll that closes next (null when no open poll has a closing time).
/// </summary>
public sealed record PollOverview(int Open, int Drafts, int BallotsToday, int BallotsTotal, PollRef? NextClosing);

/// <summary>What the list of polls is asked for: <c>Status</c> is <c>open</c>, <c>draft</c> or <c>closed</c> (null = all); <c>Sort</c> is <c>changed</c>, <c>title</c>, <c>created</c> or <c>ballots</c>.</summary>
public sealed record PollQuery(string? Search, string? Status, string Sort, bool Descending);

public sealed record PollPage(IReadOnlyList<PollRow> Rows, int Total, int Matching);

/// <summary>How many polls a person has, by state (the badges of the menu).</summary>
public sealed record PollCounts(int All, int Open, int Drafts, int Closed);

/// <summary>The settings of a poll as they come from the page (not yet checked). <c>ClosesAt</c> is UTC.</summary>
public sealed record PollInput(string Title, string? Description, ResultVisibility Results, VoterNames Names, bool AllowChange, DateTime? ClosesAt);

/// <summary>A poll with its questions and their options, in order (the pages of the owner).</summary>
public sealed record PollDetail(Poll Poll, PollStatus Status, IReadOnlyList<Question> Questions, int Ballots);

/// <summary>What the head of every page of a poll shows: the tabs and the state (with the button that changes it).</summary>
public sealed record PollHeader(long Id, string Title, PollStatus Status, int Ballots, int Questions, DateTime? ClosesAt, Guid Token, VoterNames Names = VoterNames.Anonymous)
{
    public bool IsSecret => Names == VoterNames.Secret;
}

/// <summary>One ballot as the owner sees it in the list of ballots: <c>Answers</c> is the number of answer rows, <c>AnsweredQuestions</c> the number of questions it answered.</summary>
public sealed record BallotRow(long Id, string? VoterName, DateTime CreateDate, DateTime UpdateDate, int Answers, int AnsweredQuestions = 0);

public sealed record BallotPage(IReadOnlyList<BallotRow> Rows, int Total, int Matching);

/// <summary>A page of the voter roll of a secret ballot: the names only.</summary>
public sealed record RollPage(IReadOnlyList<string> Names, int Total, int Matching);

/// <summary>
/// The polls: list, create (with a first question), change, open and close, copy, delete, the link and the ballots. Every function takes the id of the person and
/// checks first that they own the poll (<see cref="PollAccess"/>); nothing here trusts the page.
/// </summary>
public static class PollService
{
    public const int TitleMax = 200;
    public const int DescriptionMax = 2000;

    /// <summary>The polls of the person, searched, filtered, sorted and paged.</summary>
    public static async Task<PollPage> ListAsync(AppDbContext db, long userId, PollQuery query, int page, int pageSize, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var all = PollAccess.Owned(db, userId);
        var total = await all.CountAsync(ct);
        var q = all;
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = $"%{Escape(query.Search.Trim())}%";
            q = q.Where(p => EF.Functions.ILike(p.Title, pattern, "\\") || (p.Description != null && EF.Functions.ILike(p.Description, pattern, "\\")));
        }

        q = query.Status switch
        {
            "open" => q.Where(p => p.Status == PollStatus.Open && (p.ClosesAt == null || p.ClosesAt > now)),
            "draft" => q.Where(p => p.Status == PollStatus.Draft),
            "closed" => q.Where(p => p.Status == PollStatus.Closed || (p.Status == PollStatus.Open && p.ClosesAt != null && p.ClosesAt <= now)),
            _ => q,
        };

        var matching = await q.CountAsync(ct);
        var rows = q.Select(p => new
        {
            p.Id,
            p.Title,
            p.Status,
            p.ClosesAt,
            p.ClosedAt,
            p.UpdateDate,
            p.CreateDate,
            Questions = p.Questions.Count,
            FirstKind = p.Questions.OrderBy(x => x.Position).Select(x => (QuestionKind?)x.Kind).FirstOrDefault(),
            Ballots = db.Ballots.Count(b => b.PollId == p.Id),
            LastBallotAt = db.Ballots.Where(b => b.PollId == p.Id).Max(b => (DateTime?)b.UpdateDate),
        });

        rows = (query.Sort, query.Descending) switch
        {
            ("title", false) => rows.OrderBy(r => r.Title).ThenBy(r => r.Id),
            ("title", true) => rows.OrderByDescending(r => r.Title).ThenBy(r => r.Id),
            ("created", false) => rows.OrderBy(r => r.CreateDate),
            ("created", true) => rows.OrderByDescending(r => r.CreateDate),
            ("ballots", false) => rows.OrderBy(r => r.Ballots).ThenByDescending(r => r.UpdateDate),
            ("ballots", true) => rows.OrderByDescending(r => r.Ballots).ThenByDescending(r => r.UpdateDate),
            (_, false) => rows.OrderBy(r => r.UpdateDate),
            _ => rows.OrderByDescending(r => r.UpdateDate),
        };

        var list = await rows.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct);
        return new PollPage(
            list.Select(r =>
            {
                var status = StatusOf(r.Status, r.ClosesAt, now);
                var closedAt = status == PollStatus.Closed ? r.ClosedAt ?? r.ClosesAt : null;
                return new PollRow(r.Id, r.Title, status, r.Questions, r.FirstKind, r.Ballots, r.UpdateDate, r.CreateDate, r.ClosesAt, r.LastBallotAt, closedAt);
            }).ToList(),
            total,
            matching);
    }

    /// <summary>
    /// The overview above the list of polls (of the person only): running polls, drafts, ballots today and in all, the open poll that closes next.
    /// "Today" begins at midnight in the time zone of the person (<paramref name="zone"/>); a ballot counts on the day it was first cast (a changed vote is not a new one).
    /// </summary>
    public static Task<PollOverview> OverviewAsync(AppDbContext db, long userId, string? zone, CancellationToken ct = default)
        => OverviewAsync(db, userId, zone, DateTime.UtcNow, ct);

    /// <summary><see cref="OverviewAsync(AppDbContext, long, string?, CancellationToken)"/> against a given moment as now (UTC).</summary>
    public static async Task<PollOverview> OverviewAsync(AppDbContext db, long userId, string? zone, DateTime utcNow, CancellationToken ct = default)
    {
        var owned = PollAccess.Owned(db, userId);
        var polls = await owned.Select(p => new { p.Id, p.Title, p.Status, p.ClosesAt }).ToListAsync(ct);
        var states = polls.Select(p => (p.Id, p.Title, p.ClosesAt, Status: StatusOf(p.Status, p.ClosesAt, utcNow))).ToList();

        var midnight = Dates.ToUtc(DateOnly.FromDateTime(Dates.Local(utcNow, zone)), TimeOnly.MinValue, zone);
        var ballots = db.Ballots.Where(b => owned.Select(p => p.Id).Contains(b.PollId));
        var total = await ballots.CountAsync(ct);
        var today = total == 0 ? 0 : await ballots.CountAsync(b => b.CreateDate >= midnight, ct);

        var next = states.Where(p => p.Status == PollStatus.Open && p.ClosesAt is not null)
            .OrderBy(p => p.ClosesAt).ThenBy(p => p.Id)
            .Select(p => new PollRef(p.Id, p.Title, p.ClosesAt!.Value))
            .FirstOrDefault();
        return new PollOverview(states.Count(p => p.Status == PollStatus.Open), states.Count(p => p.Status == PollStatus.Draft), today, total, next);
    }

    /// <summary>The polls the person changed last (the menu).</summary>
    public static async Task<IReadOnlyList<(long Id, string Title, PollStatus Status)>> RecentAsync(AppDbContext db, long userId, int count, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var rows = await PollAccess.Owned(db, userId).OrderByDescending(p => p.UpdateDate).Take(count)
            .Select(p => new { p.Id, p.Title, p.Status, p.ClosesAt }).ToListAsync(ct);
        return rows.Select(r => (r.Id, r.Title, StatusOf(r.Status, r.ClosesAt, now))).ToList();
    }

    public static async Task<PollCounts> CountsAsync(AppDbContext db, long userId, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        var rows = await PollAccess.Owned(db, userId).Select(p => new { p.Status, p.ClosesAt }).ToListAsync(ct);
        var states = rows.Select(r => StatusOf(r.Status, r.ClosesAt, now)).ToList();
        return new PollCounts(states.Count, states.Count(s => s == PollStatus.Open), states.Count(s => s == PollStatus.Draft), states.Count(s => s == PollStatus.Closed));
    }

    /// <summary>A poll of the person with its questions and options; <c>null</c> when it is not theirs.</summary>
    public static async Task<PollDetail?> GetAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        var poll = await db.Polls.AsNoTracking()
            .Include(p => p.Questions.OrderBy(q => q.Position)).ThenInclude(q => q.Options.OrderBy(o => o.Position))
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Id == pollId && p.OwnerId == userId, ct);
        if (poll is null)
        {
            return null;
        }

        var ballots = await db.Ballots.CountAsync(b => b.PollId == pollId, ct);
        return new PollDetail(poll, PollAccess.StatusOf(poll, DateTime.UtcNow), poll.Questions.OrderBy(q => q.Position).ToList(), ballots);
    }

    /// <summary>The head of the pages of a poll of the person; <c>null</c> when it is not theirs.</summary>
    public static async Task<PollHeader?> HeaderAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        var row = await PollAccess.Owned(db, userId).Where(p => p.Id == pollId)
            .Select(p => new { p.Id, p.Title, p.Status, p.ClosesAt, p.Token, p.Names, Questions = p.Questions.Count, Ballots = db.Ballots.Count(b => b.PollId == p.Id) })
            .FirstOrDefaultAsync(ct);
        return row is null ? null : new PollHeader(row.Id, row.Title, StatusOf(row.Status, row.ClosesAt, DateTime.UtcNow), row.Ballots, row.Questions, row.ClosesAt, row.Token, row.Names);
    }

    /// <summary>
    /// Creates a poll with its first question (a poll is never without one: the first question is what most polls are). <paramref name="open"/> starts it at once.
    /// </summary>
    public static async Task<Outcome<Poll>> CreateAsync(AppDbContext db, long userId, PollInput input, QuestionInput first, bool open, CancellationToken ct = default)
    {
        if (Check(input) is { } problem)
        {
            return Outcome<Poll>.Fail(problem.Message, problem.Field);
        }

        // a question without its own text asks what the title says
        if (string.IsNullOrWhiteSpace(first.Text))
        {
            first = first with { Text = input.Title };
        }

        var checkedQuestion = QuestionService.Check(first);
        if (!checkedQuestion.Ok)
        {
            return Outcome<Poll>.Fail(checkedQuestion.Error!, checkedQuestion.Field);
        }

        var now = DateTime.UtcNow;
        var poll = new Poll { OwnerId = userId, CreateUserId = userId };
        Apply(poll, input);
        if (open)
        {
            if (poll.ClosesAt is { } closes && closes <= now)
            {
                return Outcome<Poll>.Fail(Text.T("Polls.ClosesAt.Past"), nameof(PollInput.ClosesAt));
            }

            poll.Status = PollStatus.Open;
            poll.OpenedAt = now;
        }

        var question = new Question { Position = 1, CreateUserId = userId };
        QuestionService.Apply(question, checkedQuestion.Value!);
        poll.Questions.Add(question);
        foreach (var (o, i) in checkedQuestion.Value!.Options.Select((o, i) => (o, i)))
        {
            question.Options.Add(new QuestionOption { Position = i + 1, Text = o.Text, Note = o.Note, CreateUserId = userId });
        }

        db.Polls.Add(poll);
        await db.SaveChangesAsync(ct);
        return Outcome<Poll>.Success(poll);
    }

    /// <summary>Changes the settings of a poll (not its questions, not its state).</summary>
    public static async Task<Outcome<Poll>> UpdateAsync(AppDbContext db, long userId, long pollId, PollInput input, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<Poll>.Denied();
        }

        if (Check(input) is { } problem)
        {
            return Outcome<Poll>.Fail(problem.Message, problem.Field);
        }

        // a secret ballot is chosen before the first ballot: names given for the ballots cannot become secret afterwards, the roll cannot become names on ballots
        if ((input.Names == VoterNames.Secret) != (poll.Names == VoterNames.Secret) && await db.Ballots.IgnoreQueryFilters().AnyAsync(b => b.PollId == pollId, ct))
        {
            return Outcome<Poll>.Fail(Text.T("Polls.Names.SecretLocked"), nameof(PollInput.Names));
        }

        if (poll.Status == PollStatus.Open && input.ClosesAt is { } closes && closes <= DateTime.UtcNow && closes != poll.ClosesAt)
        {
            return Outcome<Poll>.Fail(Text.T("Polls.ClosesAt.Past"), nameof(PollInput.ClosesAt));
        }

        Apply(poll, input);
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<Poll>.Success(poll);
    }

    /// <summary>Opens (or opens again) or closes a poll. A poll opens only with a question and with a closing time that is still ahead.</summary>
    public static async Task<Outcome<Poll>> SetStatusAsync(AppDbContext db, long userId, long pollId, PollStatus status, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<Poll>.Denied();
        }

        var now = DateTime.UtcNow;
        switch (status)
        {
            case PollStatus.Open:
                if (!await db.Questions.AnyAsync(q => q.PollId == pollId, ct))
                {
                    return Outcome<Poll>.Fail(Text.T("Polls.Open.NoQuestion"));
                }

                if (poll.ClosesAt is { } closes && closes <= now)
                {
                    return Outcome<Poll>.Fail(Text.T("Polls.Open.ClosesAtPast"));
                }

                poll.Status = PollStatus.Open;
                poll.OpenedAt = now;
                poll.ClosedAt = null;
                break;
            case PollStatus.Closed:
                poll.Status = PollStatus.Closed;
                poll.ClosedAt = now;
                break;
            default:
                poll.Status = PollStatus.Draft;
                poll.ClosedAt = null;
                break;
        }

        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<Poll>.Success(poll);
    }

    /// <summary>Deletes a poll (softly: the housekeeping removes it for good after 30 days).</summary>
    public static async Task<bool> DeleteAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return false;
        }

        db.Polls.Remove(poll);
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>A copy of a poll with all its questions and options, as a draft with a new link and without ballots.</summary>
    public static async Task<Outcome<Poll>> DuplicateAsync(AppDbContext db, long userId, long pollId, string copyWord, CancellationToken ct = default)
    {
        if (await GetAsync(db, userId, pollId, ct) is not { } source)
        {
            return Outcome<Poll>.Denied();
        }

        var s = source.Poll;
        var title = $"{s.Title} ({copyWord})";
        var copy = new Poll
        {
            OwnerId = userId,
            Title = title.Length > TitleMax ? title[..TitleMax] : title,
            Description = s.Description,
            Results = s.Results,
            Names = s.Names,
            AllowChange = s.AllowChange,
        };
        foreach (var q in source.Questions)
        {
            var question = new Question
            {
                Position = q.Position,
                Kind = q.Kind,
                Text = q.Text,
                Description = q.Description,
                Required = q.Required,
                ShuffleOptions = q.ShuffleOptions,
                AllowAbstain = q.AllowAbstain,
                MaxChoices = q.MaxChoices,
                PointsBudget = q.PointsBudget,
                RatingMax = q.RatingMax,
                DrawCount = q.DrawCount,
                DrawFromVoters = q.DrawFromVoters,
            };
            foreach (var o in q.Options.OrderBy(o => o.Position))
            {
                question.Options.Add(new QuestionOption { Position = o.Position, Text = o.Text, Note = o.Note });
            }

            copy.Questions.Add(question);
        }

        db.Polls.Add(copy);
        await db.SaveChangesAsync(ct);
        await PollImageService.CopyAsync(db, pollId, copy, ct);
        return Outcome<Poll>.Success(copy);
    }

    /// <summary>A new secret for the link: every link given out so far stops working.</summary>
    public static async Task<bool> RenewTokenAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return false;
        }

        poll.Token = Guid.NewGuid();
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>Removes every ballot and every draw of a poll for good (to start again, for example after a test run).</summary>
    public static async Task<bool> ResetAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return false;
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Ballots.IgnoreQueryFilters().Where(b => b.PollId == pollId).ExecuteDeleteAsync(ct);
        await db.Draws.Where(d => d.Question!.PollId == pollId).ExecuteDeleteAsync(ct);
        await db.VoterRolls.Where(r => r.PollId == pollId).ExecuteDeleteAsync(ct);
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return true;
    }

    /// <summary>The ballots of a poll for its owner: who (if a name was given) and when, newest first; searched by name.</summary>
    public static async Task<BallotPage?> BallotsAsync(AppDbContext db, long userId, long pollId, string? search, bool oldestFirst, int page, int pageSize, CancellationToken ct = default)
    {
        if (!await PollAccess.Owned(db, userId).AnyAsync(p => p.Id == pollId, ct))
        {
            return null;
        }

        var all = db.Ballots.Where(b => b.PollId == pollId);
        var total = await all.CountAsync(ct);
        var q = all;
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = $"%{Escape(search.Trim())}%";
            q = q.Where(b => b.VoterName != null && EF.Functions.ILike(b.VoterName, pattern, "\\"));
        }

        var matching = await q.CountAsync(ct);
        q = oldestFirst ? q.OrderBy(b => b.CreateDate) : q.OrderByDescending(b => b.CreateDate);
        var rows = await q.Skip((page - 1) * pageSize).Take(pageSize)
            .Select(b => new BallotRow(b.Id, b.VoterName, b.CreateDate, b.UpdateDate, b.Answers.Count, b.Answers.Select(a => a.QuestionId).Distinct().Count())).ToListAsync(ct);
        return new BallotPage(rows, total, matching);
    }

    /// <summary>
    /// The voter roll of a secret ballot for its owner: the names, searched, A–Z or Z–A, paged (the roll has no times: there is nothing else to sort by).
    /// <c>null</c> when the poll is not theirs.
    /// </summary>
    public static async Task<RollPage?> RollAsync(AppDbContext db, long userId, long pollId, string? search, bool descending, int page, int pageSize, CancellationToken ct = default)
    {
        if (!await PollAccess.Owned(db, userId).AnyAsync(p => p.Id == pollId, ct))
        {
            return null;
        }

        var all = await ResultService.RollAsync(db, pollId, ct);
        IEnumerable<string> names = all;
        if (!string.IsNullOrWhiteSpace(search))
        {
            names = names.Where(n => n.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase));
        }

        var matching = names.ToList();
        if (descending)
        {
            matching.Reverse();
        }

        return new RollPage(matching.Skip((page - 1) * pageSize).Take(pageSize).ToList(), all.Count, matching.Count);
    }

    /// <summary>
    /// Takes one ballot out of the results (a test vote, a double one); it is deleted softly. Not in a secret ballot: its name would stay on the roll, and which name
    /// belongs to it nobody knows (a reset starts the poll again instead).
    /// </summary>
    public static async Task<bool> DeleteBallotAsync(AppDbContext db, long userId, long pollId, long ballotId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll || poll.Names == VoterNames.Secret)
        {
            return false;
        }

        var ballot = await db.Ballots.FirstOrDefaultAsync(b => b.Id == ballotId && b.PollId == pollId, ct);
        if (ballot is null)
        {
            return false;
        }

        db.Ballots.Remove(ballot);
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return true;
    }

    /// <summary>The housekeeping: open polls whose closing time has passed are written down as closed. Answers how many.</summary>
    public static Task<int> CloseExpiredAsync(AppDbContext db, CancellationToken ct = default)
    {
        var now = DateTime.UtcNow;
        return db.Polls.Where(p => p.Status == PollStatus.Open && p.ClosesAt != null && p.ClosesAt <= now)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.Status, PollStatus.Closed).SetProperty(p => p.ClosedAt, p => p.ClosesAt).SetProperty(p => p.Revision, p => p.Revision + 1), ct);
    }

    /// <summary>The state of a poll from its stored state and closing time.</summary>
    public static PollStatus StatusOf(PollStatus stored, DateTime? closesAt, DateTime utcNow)
        => stored == PollStatus.Open && closesAt is { } closes && closes <= utcNow ? PollStatus.Closed : stored;

    private static FieldError? Check(PollInput input)
    {
        if (string.IsNullOrWhiteSpace(input.Title))
        {
            return new FieldError(nameof(PollInput.Title), Text.T("Polls.Title.Required"));
        }

        if (input.Title.Trim().Length > TitleMax)
        {
            return new FieldError(nameof(PollInput.Title), Text.T("Common.TooLong", TitleMax));
        }

        if ((input.Description?.Trim().Length ?? 0) > DescriptionMax)
        {
            return new FieldError(nameof(PollInput.Description), Text.T("Common.TooLong", DescriptionMax));
        }

        if (!Enum.IsDefined(input.Results) || !Enum.IsDefined(input.Names))
        {
            return new FieldError(nameof(PollInput.Results), Text.T("Common.CheckForm"));
        }

        return null;
    }

    private static void Apply(Poll poll, PollInput input)
    {
        poll.Title = input.Title.Trim();
        poll.Description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        poll.Results = input.Results;
        poll.Names = input.Names;
        poll.AllowChange = input.AllowChange;
        poll.ClosesAt = input.ClosesAt is { } closes ? DateTime.SpecifyKind(closes, DateTimeKind.Utc) : null;
    }

    /// <summary>A search text as a LIKE pattern: its own % and _ are meant literally.</summary>
    internal static string Escape(string text) => text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal);
}
