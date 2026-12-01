using System.Globalization;
using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>A question as a voter sees it: its options in the order shown to this voter.</summary>
public sealed record VoteQuestion(Question Question, IReadOnlyList<QuestionOption> Options, IReadOnlyList<string> LastDraw);

/// <summary>
/// What the page of the link shows: the poll, where it stands, its questions, and what this voter answered so far (the form fields by name, as the form posts them:
/// <c>q12</c>, <c>q12_o40</c>, <c>VoterName</c>).
/// </summary>
public sealed record VoteView(
    Poll Poll,
    PollStatus Status,
    IReadOnlyList<VoteQuestion> Questions,
    bool HasVoted,
    DateTime? VotedAt,
    IReadOnlyDictionary<string, string[]> Values)
{
    /// <summary>Can this voter send a ballot now (a first one, or a changed one)?</summary>
    public bool CanVote => Status == PollStatus.Open && (!HasVoted || Poll.AllowChange);

    /// <summary>
    /// Is a name field needed: the poll asks for names, or a draw among the voters needs one from those who join. In a secret ballot the name is asked once, with the
    /// first ballot (it goes onto the voter roll); a changed ballot asks for none.
    /// </summary>
    public bool AsksName => IsSecret ? !HasVoted : Poll.Names != VoterNames.Anonymous || Questions.Any(q => q.Question.Kind == QuestionKind.Draw && q.Question.DrawFromVoters);

    /// <summary>A secret ballot: the name goes onto the voter roll, never onto the ballot.</summary>
    public bool IsSecret => Poll.Names == VoterNames.Secret;

    /// <summary>Is there anything to answer (a poll of only draws among options has nothing)?</summary>
    public bool HasInput => AsksName || Questions.Any(q => q.Question.Kind != QuestionKind.Draw || q.Question.DrawFromVoters);

    public bool ResultsVisible => PollAccess.ResultsVisible(Poll, Status, HasVoted, isOwner: false);

    public string Value(string field) => Values.TryGetValue(field, out var v) && v.Length > 0 ? v[0] : string.Empty;

    public bool Has(string field, string value) => Values.TryGetValue(field, out var v) && v.Contains(value);
}

/// <summary>A ballot as it comes from the form of the link: the name and every field by its name.</summary>
public sealed record BallotSubmission(string? VoterName, IReadOnlyDictionary<string, string[]> Fields);

/// <summary>What came of a ballot. <c>Problem</c> is a reason for the whole ballot (closed, already voted); <c>Errors</c> name the fields.</summary>
public sealed record BallotOutcome(bool Saved, Guid VoterToken, string? Problem, IReadOnlyList<FieldError> Errors, bool NotFound = false);

/// <summary>
/// The voting through the link. A voter is known by nothing but a random token their browser keeps (<see cref="Ballot.Token"/>): one ballot per browser, changed
/// (when the poll allows it) instead of counted twice. Every field of a ballot is checked against its question here; the page only passes the form on.
/// </summary>
public static class BallotService
{
    public const int NameMax = 120;
    public const int TextMax = 2000;

    /// <summary>The name of a field of the form: the question (<c>q12</c>) or one option of it (<c>q12_o40</c>, points and stars).</summary>
    public static string Field(long questionId) => "q" + questionId.ToString(CultureInfo.InvariantCulture);

    public static string Field(long questionId, long optionId) => $"q{questionId.ToString(CultureInfo.InvariantCulture)}_o{optionId.ToString(CultureInfo.InvariantCulture)}";

    /// <summary>The page of the link: <c>null</c> when there is no such poll (or it was deleted).</summary>
    public static async Task<VoteView?> LoadAsync(AppDbContext db, Guid pollToken, Guid? voterToken, CancellationToken ct = default)
    {
        var poll = await db.Polls.AsNoTracking()
            .Include(p => p.Questions.OrderBy(q => q.Position)).ThenInclude(q => q.Options.OrderBy(o => o.Position))
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Token == pollToken, ct);
        if (poll is null)
        {
            return null;
        }

        Ballot? ballot = null;
        if (voterToken is { } vt)
        {
            ballot = await db.Ballots.AsNoTracking().Include(b => b.Answers).FirstOrDefaultAsync(b => b.PollId == poll.Id && b.Token == vt, ct);
        }

        var values = new Dictionary<string, string[]>(StringComparer.Ordinal);
        if (ballot is not null)
        {
            if (!string.IsNullOrEmpty(ballot.VoterName))
            {
                values["VoterName"] = [ballot.VoterName];
            }

            foreach (var group in ballot.Answers.GroupBy(a => a.QuestionId))
            {
                var question = poll.Questions.FirstOrDefault(q => q.Id == group.Key);
                if (question is null)
                {
                    continue;
                }

                switch (question.Kind)
                {
                    case QuestionKind.YesNo:
                        values[Field(question.Id)] = [YesNoValue((YesNoAnswer)(group.First().Value ?? 0))];
                        break;
                    case QuestionKind.SingleChoice or QuestionKind.MultipleChoice:
                        values[Field(question.Id)] = group.Where(a => a.OptionId != null).Select(a => a.OptionId!.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
                        break;
                    case QuestionKind.Points or QuestionKind.Rating:
                        foreach (var a in group.Where(a => a.OptionId != null))
                        {
                            values[Field(question.Id, a.OptionId!.Value)] = [(a.Value ?? 0).ToString(CultureInfo.InvariantCulture)];
                        }

                        break;
                    case QuestionKind.Ranking:
                        values[Field(question.Id)] = group.Where(a => a.OptionId != null).OrderBy(a => a.Value).Select(a => a.OptionId!.Value.ToString(CultureInfo.InvariantCulture)).ToArray();
                        break;
                    case QuestionKind.Text:
                        values[Field(question.Id)] = [group.First().Text ?? string.Empty];
                        break;
                    case QuestionKind.Draw:
                        values[Field(question.Id)] = ["1"];
                        break;
                }
            }
        }

        var draws = await ResultService.LastDrawsAsync(db, poll.Id, ct);
        var seed = voterToken ?? Guid.Empty;
        var questions = poll.Questions.OrderBy(q => q.Position).Select(q =>
        {
            IReadOnlyList<QuestionOption> options = q.Options.OrderBy(o => o.Position).ToList();
            if (q.Kind == QuestionKind.Ranking && values.TryGetValue(Field(q.Id), out var order) && order.Length > 0)
            {
                // the voter's own order first, an option added later at the end
                var rank = order.Select((v, i) => (v, i)).ToDictionary(x => x.v, x => x.i);
                options = options.OrderBy(o => rank.TryGetValue(o.Id.ToString(CultureInfo.InvariantCulture), out var r) ? r : int.MaxValue).ThenBy(o => o.Position).ToList();
            }
            else if (q.ShuffleOptions)
            {
                options = Shuffle(options, seed, q.Id);
            }

            return new VoteQuestion(q, options, draws.TryGetValue(q.Id, out var winners) ? winners : []);
        }).ToList();

        return new VoteView(poll, PollAccess.StatusOf(poll, DateTime.UtcNow), questions, ballot is not null, ballot?.UpdateDate, values);
    }

    /// <summary>Checks and saves a ballot (a new one, or the voter's changed one).</summary>
    public static async Task<BallotOutcome> SubmitAsync(AppDbContext db, Guid pollToken, Guid voterToken, BallotSubmission submission, CancellationToken ct = default)
    {
        var poll = await db.Polls.AsNoTracking()
            .Include(p => p.Questions).ThenInclude(q => q.Options)
            .AsSplitQuery()
            .FirstOrDefaultAsync(p => p.Token == pollToken, ct);
        if (poll is null)
        {
            return new BallotOutcome(false, voterToken, null, [], NotFound: true);
        }

        var status = PollAccess.StatusOf(poll, DateTime.UtcNow);
        if (status != PollStatus.Open)
        {
            return new BallotOutcome(false, voterToken, Text.T(status == PollStatus.Draft ? "Vote.NotStarted" : "Vote.Closed"), []);
        }

        // the ballot of this browser; a token of a ballot the owner took out is not used again
        var ballot = await db.Ballots.IgnoreQueryFilters().Include(b => b.Answers).FirstOrDefaultAsync(b => b.Token == voterToken, ct);
        if (ballot is not null && (ballot.PollId != poll.Id || ballot.UpdateState == SoftEntity.Deleted))
        {
            ballot = null;
            voterToken = Guid.NewGuid();
        }

        if (ballot is not null && !poll.AllowChange)
        {
            return new BallotOutcome(false, voterToken, Text.T("Vote.AlreadyVoted"), []);
        }

        var errors = new List<FieldError>();
        var name = (submission.VoterName ?? string.Empty).Trim();
        if (name.Length > NameMax)
        {
            errors.Add(new FieldError("VoterName", Text.T("Common.TooLong", NameMax)));
        }
        else if (name.Length == 0 && (poll.Names == VoterNames.Required || (poll.Names == VoterNames.Secret && ballot is null)))
        {
            errors.Add(new FieldError("VoterName", Text.T("Vote.Name.Required")));
        }

        // a secret ballot: the name goes onto the roll (once, with the first ballot), the ballot stays without it; a draw among the voters draws from the roll
        var secret = poll.Names == VoterNames.Secret;
        var answers = new List<Answer>();
        var joinedDraw = false;
        foreach (var question in poll.Questions.OrderBy(q => q.Position))
        {
            if (secret && question.Kind == QuestionKind.Draw)
            {
                continue;
            }

            var error = Read(question, submission.Fields, answers, name, ref joinedDraw);
            if (error is not null)
            {
                errors.Add(new FieldError(Field(question.Id), error));
            }
        }

        if (errors.Count > 0)
        {
            return new BallotOutcome(false, voterToken, null, errors);
        }

        var first = ballot is null;
        if (ballot is null)
        {
            ballot = new Ballot { PollId = poll.Id, Token = voterToken };
            db.Ballots.Add(ballot);
        }
        else
        {
            db.Answers.RemoveRange(ballot.Answers);
            ballot.Answers.Clear();
            ballot.UpdateDate = DateTime.UtcNow;
            db.Entry(ballot).State = EntityState.Modified;
        }

        ballot.VoterName = !secret && name.Length > 0 && (poll.Names != VoterNames.Anonymous || joinedDraw) ? name : null;
        foreach (var answer in answers)
        {
            ballot.Answers.Add(answer);
        }

        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.SaveChangesAsync(ct);
        if (secret && first)
        {
            await AddToRollAsync(db, poll.Id, name, ct);
        }

        await db.Polls.Where(p => p.Id == poll.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.Revision, p => p.Revision + 1), ct);
        await tx.CommitAsync(ct);
        return new BallotOutcome(true, voterToken, null, []);
    }

    /// <summary>
    /// Puts a name onto the voter roll of a secret ballot, in one statement: the row of the poll is created or its list is extended and sorted again (a row lock, so two
    /// voters at once lose nothing). The list keeps no time and no order of arrival.
    /// </summary>
    private static async Task AddToRollAsync(AppDbContext db, long pollId, string name, CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        await db.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO "VoterRoll" ("PollId", "Names", "CreateDate", "UpdateDate") VALUES ({pollId}, ARRAY[{name}]::text[], {now}, {now})
            ON CONFLICT ("PollId") DO UPDATE SET
                "Names" = (SELECT array_agg(n ORDER BY lower(n), n) FROM unnest("VoterRoll"."Names" || EXCLUDED."Names") AS n),
                "UpdateDate" = EXCLUDED."UpdateDate"
            """, ct);
    }

    /// <summary>Reads the answer to one question into <paramref name="answers"/>; answers the message when it does not fit.</summary>
    private static string? Read(Question question, IReadOnlyDictionary<string, string[]> fields, List<Answer> answers, string name, ref bool joinedDraw)
    {
        var values = fields.TryGetValue(Field(question.Id), out var v) ? v.Where(x => !string.IsNullOrWhiteSpace(x)).ToArray() : [];
        var optionIds = question.Options.Select(o => o.Id).ToHashSet();

        long? Option(string text) => long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var id) && optionIds.Contains(id) ? id : null;

        int? Number(long optionId)
            => fields.TryGetValue(Field(question.Id, optionId), out var n) && n.Length > 0 && int.TryParse(n[0], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var x) ? x : null;

        switch (question.Kind)
        {
            case QuestionKind.YesNo:
            {
                if (values.Length == 0)
                {
                    return question.Required ? Text.T("Vote.Required") : null;
                }

                YesNoAnswer? answer = values[0] switch
                {
                    "yes" => YesNoAnswer.Yes,
                    "no" => YesNoAnswer.No,
                    "abstain" when question.AllowAbstain => YesNoAnswer.Abstain,
                    _ => null,
                };
                if (answer is null)
                {
                    return Text.T("Vote.Invalid");
                }

                answers.Add(new Answer { QuestionId = question.Id, Value = (int)answer });
                return null;
            }

            case QuestionKind.SingleChoice:
            {
                if (values.Length == 0)
                {
                    return question.Required ? Text.T("Vote.Required") : null;
                }

                if (values.Length > 1 || Option(values[0]) is not { } id)
                {
                    return Text.T("Vote.Invalid");
                }

                answers.Add(new Answer { QuestionId = question.Id, OptionId = id });
                return null;
            }

            case QuestionKind.MultipleChoice:
            {
                var ids = values.Select(Option).ToList();
                if (ids.Any(i => i is null))
                {
                    return Text.T("Vote.Invalid");
                }

                var chosen = ids.Select(i => i!.Value).Distinct().ToList();
                if (chosen.Count == 0)
                {
                    return question.Required ? Text.T("Vote.Required") : null;
                }

                if (question.MaxChoices is { } max && chosen.Count > max)
                {
                    return Text.T("Vote.TooMany", max);
                }

                answers.AddRange(chosen.Select(id => new Answer { QuestionId = question.Id, OptionId = id }));
                return null;
            }

            case QuestionKind.Points:
            {
                var given = new List<(long Id, int Points)>();
                foreach (var option in question.Options)
                {
                    var points = Number(option.Id) ?? 0;
                    if (points < 0 || points > question.PointsBudget)
                    {
                        return Text.T("Vote.Points.Range", question.PointsBudget);
                    }

                    if (points > 0)
                    {
                        given.Add((option.Id, points));
                    }
                }

                var sum = given.Sum(g => g.Points);
                if (sum > question.PointsBudget)
                {
                    return Text.T("Vote.Points.Over", sum, question.PointsBudget);
                }

                if (sum == 0)
                {
                    return question.Required ? Text.T("Vote.Points.None") : null;
                }

                answers.AddRange(given.Select(g => new Answer { QuestionId = question.Id, OptionId = g.Id, Value = g.Points }));
                return null;
            }

            case QuestionKind.Rating:
            {
                var given = new List<(long Id, int Stars)>();
                foreach (var option in question.Options)
                {
                    var stars = Number(option.Id) ?? 0;
                    if (stars < 0 || stars > question.RatingMax)
                    {
                        return Text.T("Vote.Invalid");
                    }

                    if (stars > 0)
                    {
                        given.Add((option.Id, stars));
                    }
                }

                if (given.Count == 0)
                {
                    return question.Required ? Text.T("Vote.Rating.Required") : null;
                }

                answers.AddRange(given.Select(g => new Answer { QuestionId = question.Id, OptionId = g.Id, Value = g.Stars }));
                return null;
            }

            case QuestionKind.Ranking:
            {
                if (values.Length == 0)
                {
                    return question.Required ? Text.T("Vote.Required") : null;
                }

                var ids = values.Select(Option).ToList();
                if (ids.Any(i => i is null) || ids.Distinct().Count() != ids.Count || ids.Count != optionIds.Count)
                {
                    return Text.T("Vote.Invalid");
                }

                answers.AddRange(ids.Select((id, i) => new Answer { QuestionId = question.Id, OptionId = id, Value = i + 1 }));
                return null;
            }

            case QuestionKind.Text:
            {
                var text = values.Length > 0 ? values[0].Trim() : string.Empty;
                if (text.Length == 0)
                {
                    return question.Required ? Text.T("Vote.Required") : null;
                }

                if (text.Length > TextMax)
                {
                    return Text.T("Common.TooLong", TextMax);
                }

                answers.Add(new Answer { QuestionId = question.Id, Text = text });
                return null;
            }

            case QuestionKind.Draw when question.DrawFromVoters:
            {
                if (values.Length == 0 || values[0] != "1")
                {
                    return null;
                }

                if (name.Length == 0)
                {
                    return Text.T("Vote.Draw.NameRequired");
                }

                joinedDraw = true;
                answers.Add(new Answer { QuestionId = question.Id, Value = 1 });
                return null;
            }

            default:
                return null;
        }
    }

    public static string YesNoValue(YesNoAnswer answer) => answer switch
    {
        YesNoAnswer.Yes => "yes",
        YesNoAnswer.Abstain => "abstain",
        _ => "no",
    };

    /// <summary>The options in a random order that stays the same for this voter (seeded by their token and the question).</summary>
    public static IReadOnlyList<QuestionOption> Shuffle(IReadOnlyList<QuestionOption> options, Guid voter, long questionId)
    {
        var bytes = voter.ToByteArray();
        var seed = BitConverter.ToInt32(bytes, 0) ^ BitConverter.ToInt32(bytes, 12) ^ (int)questionId;
        var random = new Random(seed);
        var list = options.ToList();
        for (var i = list.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list;
    }
}
