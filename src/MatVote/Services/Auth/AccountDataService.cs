using System.Text.Json;
using System.Text.Json.Serialization;
using MatVote.Data;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Auth;

/// <summary>
/// The data of a person under the GDPR: the export of everything that is about them (Art. 15 and 20, a JSON file), and the erasure of the account (Art. 17).
/// <para>
/// The export holds the account and its settings, the polls the person owns (settings, questions, options, the number of ballots and the draws) and the sessions (and whether
/// the account is linked with a person of MatIdentity). No secret: no password hash, no token of a session or of a link, no ID token. The answers of the voters are not
/// the person's data (they are anonymous); the owner exports them from the results of a poll as CSV.
/// </para>
/// <para>
/// The erasure deletes for good (the account is not just hidden): the polls the person owns with their questions, ballots and draws, and their sessions.
/// </para>
/// </summary>
public sealed class AccountDataService(AppDbContext db)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    /// <summary>The export as JSON (UTF-8).</summary>
    public async Task<byte[]> ExportAsync(long userId, CancellationToken ct = default)
    {
        var user = await db.Users.AsNoTracking().FirstAsync(u => u.Id == userId, ct);
        var polls = await db.Polls.IgnoreQueryFilters().AsNoTracking().Where(p => p.OwnerId == userId)
            .Include(p => p.Questions).ThenInclude(q => q.Options)
            .AsSplitQuery()
            .OrderBy(p => p.Id).ToListAsync(ct);
        var pollIds = polls.Select(p => p.Id).ToList();
        var ballots = await db.Ballots.AsNoTracking().Where(b => pollIds.Contains(b.PollId)).GroupBy(b => b.PollId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(ct);
        var draws = await db.Draws.AsNoTracking().Where(d => pollIds.Contains(d.Question!.PollId))
            .Select(d => new { d.Question!.PollId, d.QuestionId, d.CreateDate, d.IsTieBreak, d.PoolSize, Winners = d.Winners.OrderBy(w => w.Position).Select(w => w.Label).ToList() })
            .ToListAsync(ct);

        var export = new
        {
            Format = "MatVote export 1",
            ExportedAt = DateTime.UtcNow,
            Account = new
            {
                user.Email,
                user.DisplayName,
                user.Role,
                user.TimeZone,
                user.Language,
                user.Theme,
                user.Scheme,
                user.CreateDate,
                user.LastLoginDate,
                LinkedWithMatIdentity = user.ExternalSubject != null,
            },
            Polls = polls.Select(p => new
            {
                p.Id,
                p.Title,
                p.Description,
                p.Status,
                p.Results,
                p.Names,
                p.AllowChange,
                p.ClosesAt,
                p.OpenedAt,
                p.ClosedAt,
                p.CreateDate,
                p.UpdateDate,
                Deleted = p.UpdateState == SoftEntity.Deleted ? true : (bool?)null,
                Ballots = ballots.FirstOrDefault(b => b.Key == p.Id)?.Count ?? 0,
                Questions = p.Questions.OrderBy(q => q.Position).Select(q => new
                {
                    q.Position,
                    q.Kind,
                    q.Text,
                    q.Description,
                    q.Required,
                    q.ShuffleOptions,
                    q.AllowAbstain,
                    q.MaxChoices,
                    q.PointsBudget,
                    q.RatingMax,
                    q.DrawCount,
                    q.DrawFromVoters,
                    Options = q.Options.OrderBy(o => o.Position).Select(o => new { o.Text, o.Note }).ToList(),
                    Draws = draws.Where(d => d.QuestionId == q.Id).Select(d => new { Date = d.CreateDate, d.IsTieBreak, d.PoolSize, d.Winners }).ToList(),
                }).ToList(),
            }).ToList(),
            Sessions = await db.Sessions.AsNoTracking().Where(s => s.UserId == userId)
                .Select(s => new { s.CreateDate, s.LastSeenDate, s.ExpiresDate, s.IsRevoked, s.UserAgent, s.IpAddress }).ToListAsync(ct),
        };

        return JsonSerializer.SerializeToUtf8Bytes(export, Json);
    }

    /// <summary>Erases the account for good (see the class). The caller checks the password and that it is not the last administrator.</summary>
    public async Task EraseAsync(long userId, CancellationToken ct = default)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // the account: the database deletes its sessions and its polls (with their questions, options, ballots, answers and draws) with it
        await db.Users.IgnoreQueryFilters().Where(u => u.Id == userId).ExecuteDeleteAsync(ct);
        await tx.CommitAsync(ct);
    }

    /// <summary>Is the person the last active administrator (who must not go, or nobody can run the installation)?</summary>
    public async Task<bool> IsLastAdminAsync(long userId)
        => await db.Users.AnyAsync(u => u.Id == userId && u.Role == UserRole.Admin && u.IsActive)
           && !await db.Users.AnyAsync(u => u.Id != userId && u.Role == UserRole.Admin && u.IsActive);
}
