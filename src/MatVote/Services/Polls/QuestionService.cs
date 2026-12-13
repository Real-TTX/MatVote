using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>An option as it comes from the page: <c>Id</c> is set for an option that exists (its votes stay), null for a new one.</summary>
public sealed record OptionInput(long? Id, string Text, string? Note);

/// <summary>A question as it comes from the page (not yet checked). Only the settings of its kind count.</summary>
public sealed record QuestionInput(
    QuestionKind Kind,
    string Text,
    string? Description,
    bool Required,
    bool ShuffleOptions,
    bool AllowAbstain,
    int? MaxChoices,
    int PointsBudget,
    int RatingMax,
    int DrawCount,
    bool DrawFromVoters,
    IReadOnlyList<OptionInput> Options);

/// <summary>
/// The questions of a poll: check, create, change, delete, move. Only the owner of the poll does any of it. A question that changes its kind loses the answers it had
/// (they do not fit the new kind); an option that is removed takes its votes with it, an option that is kept (by its id) keeps them.
/// </summary>
public static class QuestionService
{
    public const int TextMax = 300;
    public const int DescriptionMax = 1000;
    public const int OptionMax = 200;
    public const int NoteMax = 500;
    public const int MaxOptions = 100;
    public const int MaxQuestions = 50;

    /// <summary>The kinds in the order the pages offer them.</summary>
    public static IReadOnlyList<QuestionKind> Kinds { get; } =
    [
        QuestionKind.SingleChoice, QuestionKind.YesNo, QuestionKind.MultipleChoice, QuestionKind.Points, QuestionKind.Rating, QuestionKind.Ranking, QuestionKind.Draw, QuestionKind.Text,
    ];

    /// <summary>
    /// A kind by its name as a page sends it ("YesNo", also "yesno"); anything else (a number, an unknown word, nothing) is null. A number is no name:
    /// <c>Enum.TryParse</c> alone would take "3" or "99".
    /// </summary>
    public static QuestionKind? ParseKind(string? text)
    {
        var name = text?.Trim();
        if (string.IsNullOrEmpty(name) || !char.IsLetter(name[0]))
        {
            return null;
        }

        return Enum.TryParse<QuestionKind>(name, ignoreCase: true, out var kind) && Kinds.Contains(kind) ? kind : null;
    }

    /// <summary>Does a question of this kind have options (the draw only when it draws from them)?</summary>
    public static bool HasOptions(QuestionKind kind, bool drawFromVoters = false)
        => kind is QuestionKind.SingleChoice or QuestionKind.MultipleChoice or QuestionKind.Points or QuestionKind.Rating or QuestionKind.Ranking
           || (kind == QuestionKind.Draw && !drawFromVoters);

    /// <summary>The icon of a kind (the list, the menu, the pages).</summary>
    public static string Icon(QuestionKind? kind) => kind switch
    {
        QuestionKind.YesNo => "yes-no",
        QuestionKind.MultipleChoice => "list-checks",
        QuestionKind.Points => "coins",
        QuestionKind.Rating => "star",
        QuestionKind.Ranking => "ranking",
        QuestionKind.Text => "message-square",
        QuestionKind.Draw => "dice",
        _ => "ballot",
    };

    /// <summary>Checks a question and brings it into shape (trimmed texts, limits of its kind, empty options dropped). The error names the field.</summary>
    public static Outcome<QuestionInput> Check(QuestionInput input)
    {
        if (!Enum.IsDefined(input.Kind))
        {
            return Outcome<QuestionInput>.Fail(Text.T("Common.CheckForm"), nameof(QuestionInput.Kind));
        }

        var text = input.Text.Trim();
        if (text.Length == 0)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Questions.Text.Required"), nameof(QuestionInput.Text));
        }

        if (text.Length > TextMax)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Common.TooLong", TextMax), nameof(QuestionInput.Text));
        }

        var description = string.IsNullOrWhiteSpace(input.Description) ? null : input.Description.Trim();
        if (description?.Length > DescriptionMax)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Common.TooLong", DescriptionMax), nameof(QuestionInput.Description));
        }

        var options = new List<OptionInput>();
        if (HasOptions(input.Kind, input.DrawFromVoters))
        {
            foreach (var o in input.Options)
            {
                var label = o.Text.Trim();
                if (label.Length == 0)
                {
                    continue;
                }

                if (label.Length > OptionMax)
                {
                    return Outcome<QuestionInput>.Fail(Text.T("Questions.Option.TooLong", OptionMax), nameof(QuestionInput.Options));
                }

                var note = string.IsNullOrWhiteSpace(o.Note) ? null : o.Note.Trim();
                if (note?.Length > NoteMax)
                {
                    return Outcome<QuestionInput>.Fail(Text.T("Questions.Option.TooLong", NoteMax), nameof(QuestionInput.Options));
                }

                options.Add(new OptionInput(o.Id, label, note));
            }

            var least = input.Kind == QuestionKind.Rating ? 1 : 2;
            if (options.Count < least)
            {
                return Outcome<QuestionInput>.Fail(Text.T(least == 1 ? "Questions.Options.One" : "Questions.Options.Two"), nameof(QuestionInput.Options));
            }

            if (options.Count > MaxOptions)
            {
                return Outcome<QuestionInput>.Fail(Text.T("Questions.Options.TooMany", MaxOptions), nameof(QuestionInput.Options));
            }

            if (options.Select(o => o.Text).Distinct(StringComparer.OrdinalIgnoreCase).Count() != options.Count)
            {
                return Outcome<QuestionInput>.Fail(Text.T("Questions.Options.Twice"), nameof(QuestionInput.Options));
            }
        }

        int? maxChoices = null;
        if (input.Kind == QuestionKind.MultipleChoice && input.MaxChoices is { } max && max > 0)
        {
            if (max > options.Count)
            {
                return Outcome<QuestionInput>.Fail(Text.T("Questions.MaxChoices.Range", options.Count), nameof(QuestionInput.MaxChoices));
            }

            maxChoices = max;
        }

        if (input.Kind == QuestionKind.Points && input.PointsBudget is < 1 or > 1000)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Questions.Budget.Range"), nameof(QuestionInput.PointsBudget));
        }

        if (input.Kind == QuestionKind.Rating && input.RatingMax is < 3 or > 10)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Questions.RatingMax.Range"), nameof(QuestionInput.RatingMax));
        }

        if (input.Kind == QuestionKind.Draw && input.DrawCount is < 1 or > 50)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Questions.DrawCount.Range"), nameof(QuestionInput.DrawCount));
        }

        if (input.Kind == QuestionKind.Draw && !input.DrawFromVoters && input.DrawCount >= options.Count)
        {
            return Outcome<QuestionInput>.Fail(Text.T("Questions.DrawCount.Options"), nameof(QuestionInput.DrawCount));
        }

        return Outcome<QuestionInput>.Success(input with
        {
            Text = text,
            Description = description,

            // a draw is never required (the owner draws, nobody has to join); the others as chosen
            Required = input.Kind != QuestionKind.Draw && input.Required,
            ShuffleOptions = HasOptions(input.Kind, input.DrawFromVoters) && input.Kind != QuestionKind.Draw && input.ShuffleOptions,
            AllowAbstain = input.Kind == QuestionKind.YesNo && input.AllowAbstain,
            MaxChoices = maxChoices,
            PointsBudget = input.Kind == QuestionKind.Points ? input.PointsBudget : 10,
            RatingMax = input.Kind == QuestionKind.Rating ? input.RatingMax : 5,
            DrawCount = input.Kind == QuestionKind.Draw ? input.DrawCount : 1,
            DrawFromVoters = input.Kind == QuestionKind.Draw && input.DrawFromVoters,
            Options = options,
        });
    }

    /// <summary>Writes the checked settings into a question (not its options).</summary>
    public static void Apply(Question question, QuestionInput input)
    {
        question.Kind = input.Kind;
        question.Text = input.Text;
        question.Description = input.Description;
        question.Required = input.Required;
        question.ShuffleOptions = input.ShuffleOptions;
        question.AllowAbstain = input.AllowAbstain;
        question.MaxChoices = input.MaxChoices;
        question.PointsBudget = input.PointsBudget;
        question.RatingMax = input.RatingMax;
        question.DrawCount = input.DrawCount;
        question.DrawFromVoters = input.DrawFromVoters;
    }

    /// <summary>A question of a poll of the person, with its options; <c>null</c> when the poll is not theirs or the question not of it.</summary>
    public static async Task<Question?> GetAsync(AppDbContext db, long userId, long pollId, long questionId, CancellationToken ct = default)
        => await db.Questions.AsNoTracking().Include(q => q.Options.OrderBy(o => o.Position))
            .FirstOrDefaultAsync(q => q.Id == questionId && q.PollId == pollId && q.Poll!.OwnerId == userId, ct);

    /// <summary>Does the question have answers (the page warns before options or the kind change)?</summary>
    public static Task<bool> HasAnswersAsync(AppDbContext db, long questionId, CancellationToken ct = default)
        => db.Answers.AnyAsync(a => a.QuestionId == questionId && a.Ballot!.UpdateState != SoftEntity.Deleted, ct);

    /// <summary>How many ballots answered the question (the editor says it above the options; a ballot taken out does not count).</summary>
    public static Task<int> AnswerCountAsync(AppDbContext db, long questionId, CancellationToken ct = default)
        => db.Answers.Where(a => a.QuestionId == questionId && a.Ballot!.UpdateState != SoftEntity.Deleted).Select(a => a.BallotId).Distinct().CountAsync(ct);

    /// <summary>Creates a question at the end of the poll (<paramref name="questionId"/> null) or changes one.</summary>
    public static async Task<Outcome<Question>> SaveAsync(AppDbContext db, long userId, long pollId, long? questionId, QuestionInput input, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<Question>.Denied();
        }

        var checkedInput = Check(input);
        if (!checkedInput.Ok)
        {
            return Outcome<Question>.Fail(checkedInput.Error!, checkedInput.Field);
        }

        var value = checkedInput.Value!;
        Question question;
        if (questionId is { } id)
        {
            var found = await db.Questions.Include(q => q.Options).FirstOrDefaultAsync(q => q.Id == id && q.PollId == pollId, ct);
            if (found is null)
            {
                return Outcome<Question>.Denied();
            }

            question = found;
            if (question.Kind != value.Kind || question.DrawFromVoters != value.DrawFromVoters)
            {
                // the answers of another kind mean nothing to this one
                await db.Answers.Where(a => a.QuestionId == id).ExecuteDeleteAsync(ct);
                foreach (var gone in db.ChangeTracker.Entries<Answer>().Where(e => e.Entity.QuestionId == id).ToList())
                {
                    gone.State = EntityState.Detached;
                }
            }
        }
        else
        {
            var count = await db.Questions.CountAsync(q => q.PollId == pollId, ct);
            if (count >= MaxQuestions)
            {
                return Outcome<Question>.Fail(Text.T("Questions.TooMany", MaxQuestions));
            }

            question = new Question { PollId = pollId, Position = count + 1 };
            db.Questions.Add(question);
        }

        Apply(question, value);

        // the options: kept by their id (with their votes), new ones added, the others removed (with their votes), all in the order of the page
        var keep = value.Options.Where(o => o.Id is not null).Select(o => o.Id!.Value).ToHashSet();
        foreach (var gone in question.Options.Where(o => !keep.Contains(o.Id)).ToList())
        {
            question.Options.Remove(gone);
            db.Options.Remove(gone);
        }

        var position = 1;
        foreach (var o in value.Options)
        {
            var option = o.Id is { } oid ? question.Options.FirstOrDefault(x => x.Id == oid) : null;
            if (option is null)
            {
                option = new QuestionOption();
                question.Options.Add(option);
            }

            option.Text = o.Text;
            option.Note = o.Note;
            option.Position = position++;
        }

        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<Question>.Success(question);
    }

    /// <summary>Deletes a question with its answers; the ones after it move up. The last question of a poll stays (a poll always asks something).</summary>
    public static async Task<Outcome<bool>> DeleteAsync(AppDbContext db, long userId, long pollId, long questionId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<bool>.Denied();
        }

        var questions = await db.Questions.Where(q => q.PollId == pollId).OrderBy(q => q.Position).ToListAsync(ct);
        var question = questions.FirstOrDefault(q => q.Id == questionId);
        if (question is null)
        {
            return Outcome<bool>.Denied();
        }

        if (questions.Count == 1)
        {
            return Outcome<bool>.Fail(Text.T("Questions.LastOne"));
        }

        db.Questions.Remove(question);
        var position = 1;
        foreach (var q in questions.Where(q => q.Id != questionId))
        {
            q.Position = position++;
        }

        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<bool>.Success(true);
    }

    /// <summary>Moves a question one place up (<paramref name="by"/> -1) or down (+1).</summary>
    public static async Task<bool> MoveAsync(AppDbContext db, long userId, long pollId, long questionId, int by, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return false;
        }

        var questions = await db.Questions.Where(q => q.PollId == pollId).OrderBy(q => q.Position).ToListAsync(ct);
        var index = questions.FindIndex(q => q.Id == questionId);
        var target = index + Math.Sign(by);
        if (index < 0 || target < 0 || target >= questions.Count)
        {
            return index >= 0;
        }

        (questions[index], questions[target]) = (questions[target], questions[index]);
        for (var i = 0; i < questions.Count; i++)
        {
            questions[i].Position = i + 1;
        }

        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return true;
    }
}
