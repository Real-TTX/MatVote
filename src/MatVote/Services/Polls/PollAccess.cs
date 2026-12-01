using MatVote.Data;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>The answer of a change: what came out of it, or what is wrong (already worded for the person, and the field it belongs to).</summary>
public sealed record Outcome<T>(T? Value, string? Error, bool NotAllowed = false, string? Field = null)
{
    public bool Ok => Error is null && !NotAllowed;

    public static Outcome<T> Success(T value) => new(value, null);

    public static Outcome<T> Fail(string error, string? field = null) => new(default, error, Field: field);

    /// <summary>The poll does not exist or the person may not do this: the page answers 404, like for a poll that is not there.</summary>
    public static Outcome<T> Denied() => new(default, null, true);
}

/// <summary>
/// Who may reach a poll. A poll belongs to the person who created it: only they see and change it, its results and its ballots (an administrator of the
/// installation has no access to the polls of others). Everybody else reaches it only through its link, by the token, and only as a voter.
/// </summary>
public static class PollAccess
{
    /// <summary>The polls a person owns.</summary>
    public static IQueryable<Poll> Owned(AppDbContext db, long userId) => db.Polls.Where(p => p.OwnerId == userId);

    /// <summary>The poll if the person owns it; <c>null</c> otherwise (the page then answers 404).</summary>
    public static Task<Poll?> FindOwnedAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
        => db.Polls.FirstOrDefaultAsync(p => p.Id == pollId && p.OwnerId == userId, ct);

    /// <summary>The poll of a link; a draft is found too (its page says it has not started).</summary>
    public static Task<Poll?> FindByTokenAsync(AppDbContext db, Guid token, CancellationToken ct = default)
        => db.Polls.AsNoTracking().FirstOrDefaultAsync(p => p.Token == token, ct);

    /// <summary>Where a poll stands now: an open poll whose closing time has passed is closed, even before the housekeeping writes it down.</summary>
    public static PollStatus StatusOf(Poll poll, DateTime utcNow)
        => poll.Status == PollStatus.Open && poll.ClosesAt is { } closes && closes <= utcNow ? PollStatus.Closed : poll.Status;

    /// <summary>May somebody with the link see the results now? The owner always may (<paramref name="isOwner"/>).</summary>
    public static bool ResultsVisible(Poll poll, PollStatus status, bool hasVoted, bool isOwner)
        => isOwner || poll.Results switch
        {
            ResultVisibility.Always => status != PollStatus.Draft,
            ResultVisibility.AfterVote => (hasVoted && status != PollStatus.Draft) || status == PollStatus.Closed,
            ResultVisibility.AfterClose => status == PollStatus.Closed,
            _ => false,
        };
}
