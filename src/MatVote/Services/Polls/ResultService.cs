using System.Globalization;
using System.Text;
using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>
/// One line of a result: an option (or yes, no, abstain). <c>Votes</c> is how many chose it (gave it points, stars, a place); <c>Score</c> what it is ranked by
/// (votes, points, the average of the stars, Borda points); <c>Percent</c> its share as shown; <c>Bar</c> the length of its bar (0..100, the first one is the longest).
/// </summary>
public sealed record ResultRow(long? OptionId, string Label, string? Note, int Votes, double Score, double Percent, double Bar, bool Leading, double? AveragePlace = null);

public sealed record TextAnswer(string Text, DateTime Date);

/// <summary>
/// A draw as it is shown: when, how many were in the pot, who was drawn (in order; <c>OptionIds</c> are the options behind the names, where there are any).
/// <c>Among</c>: the options a tie-break was drawn from, counted again from the ballots of that moment; <c>null</c> when that cannot be told any more.
/// </summary>
public sealed record DrawView(long Id, DateTime Date, int PoolSize, bool IsTieBreak, IReadOnlyList<string> Winners, IReadOnlyList<long>? OptionIds = null, IReadOnlyList<long>? Among = null);

/// <summary>The result of one question.</summary>
public sealed record QuestionResult(
    Question Question,
    int Answered,
    IReadOnlyList<ResultRow> Rows,
    IReadOnlyList<TextAnswer> Texts,
    int TextCount,
    IReadOnlyList<long> Tied,
    IReadOnlyList<DrawView> Draws,
    IReadOnlyList<string> Pool)
{
    /// <summary>Two or more options share the first place (and a draw can decide it).</summary>
    public bool HasTie => Tied.Count >= 2;

    /// <summary>
    /// The lot that decided the tie of the first place: the newest one, and only while it was drawn between the options that tie now.
    /// After more votes another tie is open again until a new lot decides it.
    /// </summary>
    public DrawView? TieBreak => Draws.FirstOrDefault(d => d.IsTieBreak) is { } lot && Decides(lot) ? lot : null;

    /// <summary>This option won the tie by lot.</summary>
    public bool WonByLot(long? optionId) => optionId is { } id && TieBreak?.OptionIds?.Contains(id) == true;

    private bool Decides(DrawView lot)
        => HasTie && lot.PoolSize == Tied.Count && lot.OptionIds is { Count: > 0 } winners && winners.All(Tied.Contains) && (lot.Among is null || lot.Among.ToHashSet().SetEquals(Tied));
}

/// <summary>The results of a poll. <c>Revision</c> changes with every ballot and every change: a page that shows an older one asks again.</summary>
public sealed record PollResults(Poll Poll, PollStatus Status, int Ballots, DateTime? LastBallot, IReadOnlyList<QuestionResult> Questions, long Revision);

/// <summary>
/// The counting. Everything is counted from the ballots that are not taken out; a ballot that was changed counts once, as it is now.
/// Yes/no, choices: votes; points: the sum of the points; stars: the average; ranking: the Borda count (the first of n places gets n-1 points, the last 0).
/// The owner gets the results of their polls (<see cref="ForOwnerAsync"/>); the link gets them only when the poll lets it (the page checks with <see cref="PollAccess.ResultsVisible"/>).
/// </summary>
public static class ResultService
{
    private const int TextsShown = 200;

    /// <summary>The results of a poll of the person; <c>null</c> when it is not theirs.</summary>
    public static async Task<PollResults?> ForOwnerAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        var poll = await Load(db).FirstOrDefaultAsync(p => p.Id == pollId && p.OwnerId == userId, ct);
        return poll is null ? null : await ComputeAsync(db, poll, ct);
    }

    /// <summary>The results of the poll of a link (the caller checks that they may be seen).</summary>
    public static async Task<PollResults?> ForLinkAsync(AppDbContext db, Guid token, CancellationToken ct = default)
    {
        var poll = await Load(db).FirstOrDefaultAsync(p => p.Token == token, ct);
        return poll is null ? null : await ComputeAsync(db, poll, ct);
    }

    /// <summary>Only the revision of a poll (for the live update: nothing changed, nothing to send).</summary>
    public static Task<long?> RevisionAsync(AppDbContext db, long pollId, CancellationToken ct = default)
        => db.Polls.Where(p => p.Id == pollId).Select(p => (long?)p.Revision).FirstOrDefaultAsync(ct);

    /// <summary>The winners of the newest draw of every question of a poll (the page of the link shows them under a draw).</summary>
    public static async Task<IReadOnlyDictionary<long, IReadOnlyList<string>>> LastDrawsAsync(AppDbContext db, long pollId, CancellationToken ct = default)
    {
        var draws = await db.Draws.AsNoTracking().Where(d => d.Question!.PollId == pollId && !d.IsTieBreak)
            .OrderByDescending(d => d.CreateDate)
            .Select(d => new { d.QuestionId, Winners = d.Winners.OrderBy(w => w.Position).Select(w => w.Label).ToList() })
            .ToListAsync(ct);
        return draws.GroupBy(d => d.QuestionId).ToDictionary(g => g.Key, g => (IReadOnlyList<string>)g.First().Winners);
    }

    private static IQueryable<Poll> Load(AppDbContext db)
        => db.Polls.AsNoTracking().Include(p => p.Questions.OrderBy(q => q.Position)).ThenInclude(q => q.Options.OrderBy(o => o.Position)).AsSplitQuery();

    private static async Task<PollResults> ComputeAsync(AppDbContext db, Poll poll, CancellationToken ct)
    {
        var ballots = await db.Ballots.AsNoTracking().Where(b => b.PollId == poll.Id)
            .Select(b => new { b.Id, b.VoterName, b.CreateDate, b.UpdateDate }).ToListAsync(ct);
        var names = ballots.ToDictionary(b => b.Id, b => b.VoterName);
        var answers = await db.Answers.AsNoTracking()
            .Where(a => a.Ballot!.PollId == poll.Id && a.Ballot.UpdateState != SoftEntity.Deleted)
            .Select(a => new Row(a.BallotId, a.QuestionId, a.OptionId, a.Value, a.Text, a.UpdateDate))
            .ToListAsync(ct);
        var draws = await db.Draws.AsNoTracking().Where(d => d.Question!.PollId == poll.Id)
            .OrderByDescending(d => d.CreateDate).ThenByDescending(d => d.Id)
            .Select(d => new { d.QuestionId, View = new DrawView(d.Id, d.CreateDate, d.PoolSize, d.IsTieBreak, d.Winners.OrderBy(w => w.Position).Select(w => w.Label).ToList(),
                d.Winners.Where(w => w.OptionId != null).OrderBy(w => w.Position).Select(w => w.OptionId!.Value).ToList(), null) })
            .ToListAsync(ct);

        // the ballots that were taken out matter only for one question: could one of them have counted when a tie was decided?
        var gone = draws.Exists(d => d.View.IsTieBreak)
            ? await db.Ballots.IgnoreQueryFilters().AsNoTracking().Where(b => b.PollId == poll.Id && b.UpdateState == SoftEntity.Deleted).Select(b => new { b.CreateDate, b.UpdateDate }).ToListAsync(ct)
            : [];

        // a secret ballot draws among the voters from its roll (the ballots have no names)
        IReadOnlyList<string>? roll = poll.Names == VoterNames.Secret ? await RollAsync(db, poll.Id, ct) : null;
        var byQuestion = answers.ToLookup(a => a.QuestionId);
        var results = poll.Questions.OrderBy(q => q.Position).Select(q =>
        {
            var rows = byQuestion[q.Id].Where(a => names.ContainsKey(a.BallotId)).ToList();
            var questionDraws = draws.Where(d => d.QuestionId == q.Id).Select(d => d.View).ToList();
            var result = Count(q, rows, questionDraws, names, roll);
            if (result.TieBreak is not { } lot || ballots.Any(b => b.CreateDate <= lot.Date && b.UpdateDate > lot.Date) || gone.Exists(b => b.CreateDate <= lot.Date && b.UpdateDate > lot.Date))
            {
                return result; // no lot, or a ballot from before it was changed or taken out since: what stood then cannot be counted again
            }

            // the options that tied when the lot was drawn: the same count with the ballots of that moment
            var before = ballots.Where(b => b.CreateDate <= lot.Date).Select(b => b.Id).ToHashSet();
            var among = Count(q, rows.Where(r => before.Contains(r.BallotId)).ToList(), [], names, roll).Tied;
            return result with { Draws = questionDraws.Select(d => d.Id == lot.Id ? d with { Among = among } : d).ToList() };
        }).ToList();

        return new PollResults(poll, PollAccess.StatusOf(poll, DateTime.UtcNow), ballots.Count, ballots.Count == 0 ? null : ballots.Max(b => b.UpdateDate), results, poll.Revision);
    }

    private sealed record Row(long BallotId, long QuestionId, long? OptionId, int? Value, string? Text, DateTime Date);

    /// <summary>The voter roll of a secret ballot (sorted names; empty while nobody voted).</summary>
    public static async Task<IReadOnlyList<string>> RollAsync(AppDbContext db, long pollId, CancellationToken ct = default)
        => await db.VoterRolls.AsNoTracking().Where(r => r.PollId == pollId).Select(r => r.Names).FirstOrDefaultAsync(ct) ?? [];

    private static QuestionResult Count(Question q, List<Row> rows, IReadOnlyList<DrawView> draws, IReadOnlyDictionary<long, string?> names, IReadOnlyList<string>? roll)
    {
        var answered = rows.Select(r => r.BallotId).Distinct().Count();
        var options = q.Options.OrderBy(o => o.Position).ToList();
        List<ResultRow> result;
        IReadOnlyList<TextAnswer> texts = [];
        var textCount = 0;
        IReadOnlyList<string> pool = [];

        switch (q.Kind)
        {
            case QuestionKind.YesNo:
            {
                var yes = rows.Count(r => r.Value == (int)YesNoAnswer.Yes);
                var no = rows.Count(r => r.Value == (int)YesNoAnswer.No);
                var abstain = rows.Count(r => r.Value == (int)YesNoAnswer.Abstain);
                var max = Math.Max(yes, Math.Max(no, abstain));
                result =
                [
                    new ResultRow(null, Text.T("Vote.Yes"), null, yes, yes, Share(yes, answered), Share(yes, answered), yes == max && yes > 0),
                    new ResultRow(null, Text.T("Vote.No"), null, no, no, Share(no, answered), Share(no, answered), no == max && no > 0),
                ];
                if (q.AllowAbstain)
                {
                    result.Add(new ResultRow(null, Text.T("Vote.Abstain"), null, abstain, abstain, Share(abstain, answered), Share(abstain, answered), false));
                }

                return new QuestionResult(q, answered, result, texts, textCount, [], draws, pool);
            }

            case QuestionKind.SingleChoice or QuestionKind.MultipleChoice:
            {
                var votes = options.Select(o => (Option: o, Votes: rows.Count(r => r.OptionId == o.Id))).ToList();
                var max = votes.Count == 0 ? 0 : votes.Max(v => v.Votes);
                result = votes.Select(v => new ResultRow(v.Option.Id, v.Option.Text, v.Option.Note, v.Votes, v.Votes, Share(v.Votes, answered), Share(v.Votes, max), v.Votes == max && max > 0)).ToList();
                break;
            }

            case QuestionKind.Points:
            {
                var sums = options.Select(o => (Option: o, Points: rows.Where(r => r.OptionId == o.Id).Sum(r => r.Value ?? 0), Voters: rows.Count(r => r.OptionId == o.Id))).ToList();
                var total = sums.Sum(s => s.Points);
                var max = sums.Count == 0 ? 0 : sums.Max(s => s.Points);
                result = sums.Select(s => new ResultRow(s.Option.Id, s.Option.Text, s.Option.Note, s.Voters, s.Points, Share(s.Points, total), Share(s.Points, max), s.Points == max && max > 0)).ToList();
                break;
            }

            case QuestionKind.Rating:
            {
                var stars = options.Select(o =>
                {
                    var given = rows.Where(r => r.OptionId == o.Id).Select(r => r.Value ?? 0).ToList();
                    return (Option: o, Count: given.Count, Average: given.Count == 0 ? 0 : given.Average());
                }).ToList();
                var max = stars.Count == 0 ? 0 : stars.Max(s => s.Average);
                result = stars.Select(s => new ResultRow(s.Option.Id, s.Option.Text, s.Option.Note, s.Count, Math.Round(s.Average, 2), Share(s.Average, q.RatingMax), Share(s.Average, q.RatingMax),
                    s.Count > 0 && Math.Abs(s.Average - max) < 1e-9)).ToList();
                break;
            }

            case QuestionKind.Ranking:
            {
                var n = options.Count;
                var borda = options.Select(o =>
                {
                    var places = rows.Where(r => r.OptionId == o.Id && r.Value is > 0).Select(r => r.Value!.Value).ToList();
                    return (Option: o, Points: places.Sum(p => n - p), Average: places.Count == 0 ? (double?)null : Math.Round(places.Average(), 2), Count: places.Count);
                }).ToList();
                var total = borda.Sum(b => b.Points);
                var max = borda.Count == 0 ? 0 : borda.Max(b => b.Points);
                result = borda.Select(b => new ResultRow(b.Option.Id, b.Option.Text, b.Option.Note, b.Count, b.Points, Share(b.Points, total), Share(b.Points, max), b.Points == max && max > 0, b.Average)).ToList();
                break;
            }

            case QuestionKind.Text:
            {
                var all = rows.Where(r => !string.IsNullOrWhiteSpace(r.Text)).OrderByDescending(r => r.Date).ToList();
                textCount = all.Count;
                texts = all.Take(TextsShown).Select(r => new TextAnswer(r.Text!, r.Date)).ToList();
                return new QuestionResult(q, answered, [], texts, textCount, [], draws, pool);
            }

            case QuestionKind.Draw:
            {
                pool = q.DrawFromVoters
                    ? roll ?? rows.Where(r => r.Value == 1).Select(r => names.GetValueOrDefault(r.BallotId) ?? "?").ToList()
                    : options.Select(o => o.Text).ToList();
                return new QuestionResult(q, q.DrawFromVoters ? pool.Count : 0, [], texts, textCount, [], draws, pool);
            }

            default:
                result = [];
                break;
        }

        // the order of a result: the first place first; options with the same score keep the order of the question
        result = result.Select((r, i) => (r, i)).OrderByDescending(x => x.r.Score).ThenBy(x => x.i).Select(x => x.r).ToList();
        var tied = result.Where(r => r.Leading && r.OptionId is not null).Select(r => r.OptionId!.Value).ToList();
        return new QuestionResult(q, answered, result, texts, textCount, tied.Count >= 2 ? tied : [], draws, pool);
    }

    private static double Share(double part, double whole) => whole <= 0 ? 0 : Math.Round(part * 100.0 / whole, 1);

    /// <summary>The ballots of a poll of the person as CSV (one line per ballot, one column per question; UTF-8 with a BOM for spreadsheets). <c>null</c> when it is not theirs.</summary>
    public static async Task<byte[]?> CsvAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        var poll = await Load(db).FirstOrDefaultAsync(p => p.Id == pollId && p.OwnerId == userId, ct);
        if (poll is null)
        {
            return null;
        }

        var questions = poll.Questions.OrderBy(q => q.Position).ToList();
        var options = questions.SelectMany(q => q.Options).ToDictionary(o => o.Id, o => o.Text);
        var ballots = await db.Ballots.AsNoTracking().Where(b => b.PollId == pollId).OrderBy(b => b.CreateDate)
            .Select(b => new { b.Id, b.VoterName, b.CreateDate, b.UpdateDate, Answers = b.Answers.Select(a => new { a.QuestionId, a.OptionId, a.Value, a.Text }).ToList() })
            .ToListAsync(ct);

        var csv = new StringBuilder();
        var head = new List<string> { Text.T("Csv.Ballot"), Text.T("Csv.Date") };
        // a secret ballot has no names on its ballots: no column for them (its roll is not part of the export of the ballots)
        if (poll.Names != VoterNames.Secret && (poll.Names != VoterNames.Anonymous || questions.Any(q => q.Kind == QuestionKind.Draw && q.DrawFromVoters)))
        {
            head.Add(Text.T("Csv.Name"));
        }

        var withName = head.Count == 3;
        head.AddRange(questions.Select(q => q.Text));
        csv.AppendLine(string.Join(';', head.Select(Cell)));
        var number = 1;
        foreach (var b in ballots)
        {
            var line = new List<string> { (number++).ToString(CultureInfo.InvariantCulture), b.UpdateDate.ToString("yyyy-MM-dd HH:mm:ss'Z'", CultureInfo.InvariantCulture) };
            if (withName)
            {
                line.Add(b.VoterName ?? string.Empty);
            }

            foreach (var q in questions)
            {
                var mine = b.Answers.Where(a => a.QuestionId == q.Id).ToList();
                string Label(long? id) => id is { } x && options.TryGetValue(x, out var t) ? t : string.Empty;
                line.Add(q.Kind switch
                {
                    QuestionKind.YesNo => mine.FirstOrDefault()?.Value switch
                    {
                        (int)YesNoAnswer.Yes => Text.T("Vote.Yes"),
                        (int)YesNoAnswer.No => Text.T("Vote.No"),
                        (int)YesNoAnswer.Abstain => Text.T("Vote.Abstain"),
                        _ => string.Empty,
                    },
                    QuestionKind.SingleChoice or QuestionKind.MultipleChoice => string.Join(", ", mine.Select(a => Label(a.OptionId))),
                    QuestionKind.Points or QuestionKind.Rating => string.Join(", ", mine.Select(a => $"{Label(a.OptionId)}: {a.Value}")),
                    QuestionKind.Ranking => string.Join(" > ", mine.OrderBy(a => a.Value).Select(a => Label(a.OptionId))),
                    QuestionKind.Text => mine.FirstOrDefault()?.Text ?? string.Empty,
                    QuestionKind.Draw => mine.Count > 0 ? Text.T("Csv.Joined") : string.Empty,
                    _ => string.Empty,
                });
            }

            csv.AppendLine(string.Join(';', line.Select(Cell)));
        }

        return [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())];
    }

    /// <summary>A cell of the CSV: quoted when needed; a cell that a spreadsheet would read as a formula gets an apostrophe first.</summary>
    private static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@\t\r".Contains(value[0], StringComparison.Ordinal))
        {
            value = "'" + value;
        }

        return value.IndexOfAny([';', '"', '\n', '\r', ',']) >= 0 ? "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"" : value;
    }
}
