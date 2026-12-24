using System.Security.Cryptography;
using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>
/// The random draws. Only the owner of a poll draws. The randomness is the one of the operating system for keys (<see cref="RandomNumberGenerator"/>), so nobody can
/// predict a draw; every draw is kept with its winners as they were named then, so the result cannot change afterwards.
/// </summary>
public static class DrawService
{
    /// <summary>
    /// Draws the winners of a question of the kind Draw (from its options or among the voters who joined), or, with <paramref name="tieBreak"/>, one of the
    /// options that share the first place of another question.
    /// </summary>
    public static async Task<Outcome<DrawView>> DrawAsync(AppDbContext db, long userId, long pollId, long questionId, bool tieBreak, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<DrawView>.Denied();
        }

        var results = await ResultService.ForOwnerAsync(db, userId, pollId, ct);
        var result = results?.Questions.FirstOrDefault(q => q.Question.Id == questionId);
        if (result is null)
        {
            return Outcome<DrawView>.Denied();
        }

        List<(string Label, long? OptionId, long? BallotId)> pot;
        int count;
        if (tieBreak)
        {
            if (!result.HasTie)
            {
                return Outcome<DrawView>.Fail(Text.T("Draw.NoTie"));
            }

            pot = result.Rows.Where(r => r.OptionId is { } id && result.Tied.Contains(id)).Select(r => (r.Label, r.OptionId, (long?)null)).ToList();
            count = 1;
        }
        else
        {
            var question = result.Question;
            if (question.Kind != QuestionKind.Draw)
            {
                return Outcome<DrawView>.Denied();
            }

            if (question.DrawFromVoters && poll.Names == VoterNames.Secret)
            {
                // a secret ballot: everybody on the roll is in the pot (no ballot carries a name)
                pot = result.Pool.Select(n => (n, (long?)null, (long?)null)).ToList();
            }
            else if (question.DrawFromVoters)
            {
                var joined = await db.Answers.AsNoTracking()
                    .Where(a => a.QuestionId == questionId && a.Value == 1 && a.Ballot!.UpdateState != SoftEntity.Deleted && a.Ballot.VoterName != null)
                    .OrderBy(a => a.BallotId)
                    .Select(a => new { a.Ballot!.VoterName, a.BallotId })
                    .ToListAsync(ct);
                pot = joined.Select(x => (x.VoterName!, (long?)null, (long?)x.BallotId)).ToList();
            }
            else
            {
                pot = question.Options.OrderBy(o => o.Position).Select(o => (o.Text, (long?)o.Id, (long?)null)).ToList();
            }

            if (pot.Count == 0)
            {
                return Outcome<DrawView>.Fail(Text.T("Draw.Empty"));
            }

            count = Math.Min(question.DrawCount, pot.Count);
        }

        var winners = Pick(pot, count);
        var draw = new Draw { QuestionId = questionId, IsTieBreak = tieBreak, PoolSize = pot.Count };
        var position = 1;
        foreach (var w in winners)
        {
            draw.Winners.Add(new DrawWinner { Position = position++, Label = w.Label.Length > 200 ? w.Label[..200] : w.Label, OptionId = w.OptionId, BallotId = w.BallotId });
        }

        db.Draws.Add(draw);
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<DrawView>.Success(new DrawView(draw.Id, draw.CreateDate, draw.PoolSize, tieBreak, draw.Winners.Select(w => w.Label).ToList(),
            draw.Winners.Where(w => w.OptionId is not null).Select(w => w.OptionId!.Value).ToList()));
    }

    /// <summary>Takes <paramref name="count"/> different entries out of the pot at random (the first part of a Fisher-Yates shuffle).</summary>
    public static IReadOnlyList<T> Pick<T>(IReadOnlyList<T> pot, int count)
    {
        var list = pot.ToList();
        count = Math.Clamp(count, 0, list.Count);
        for (var i = 0; i < count; i++)
        {
            var j = RandomNumberGenerator.GetInt32(i, list.Count);
            (list[i], list[j]) = (list[j], list[i]);
        }

        return list.Take(count).ToList();
    }
}
