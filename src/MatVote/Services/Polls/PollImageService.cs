using MatVote.Data;
using MatVote.Localization;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Services.Polls;

/// <summary>A header image as it is served: the bytes and their type.</summary>
public sealed record HeaderImage(byte[] Data, string ContentType);

/// <summary>
/// The optional header image of a poll (<see cref="PollImage"/>): checked, set, removed, copied with a poll, served through the link. Only the owner changes it.
/// An image is judged by its first bytes (PNG, JPEG, WebP), never by its name or by the type the browser sent; SVG is never taken (it can carry script).
/// </summary>
public static class PollImageService
{
    public const int MaxBytes = 5 * 1024 * 1024;

    /// <summary>The type of an image by its content; null for anything that is not PNG, JPEG or WebP.</summary>
    public static string? Sniff(ReadOnlySpan<byte> data)
    {
        if (data.Length >= 8 && data[..8].SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
        {
            return "image/png";
        }

        if (data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
        {
            return "image/jpeg";
        }

        if (data.Length >= 12 && data[..4].SequenceEqual("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8))
        {
            return "image/webp";
        }

        return null;
    }

    /// <summary>What is wrong with an image (worded for the person), or null when it can be taken.</summary>
    public static string? Check(ReadOnlySpan<byte> data)
    {
        if (data.Length == 0)
        {
            return Text.T("Polls.Image.Empty");
        }

        if (data.Length > MaxBytes)
        {
            return Text.T("Polls.Image.TooLarge", MaxBytes / 1024 / 1024);
        }

        return Sniff(data) is null ? Text.T("Polls.Image.Type") : null;
    }

    /// <summary>Sets (or replaces) the header image of a poll of the person.</summary>
    public static async Task<Outcome<bool>> SetAsync(AppDbContext db, long userId, long pollId, byte[] data, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<bool>.Denied();
        }

        if (Check(data) is { } problem)
        {
            return Outcome<bool>.Fail(problem, "HeaderImage");
        }

        var image = await db.PollImages.FirstOrDefaultAsync(i => i.PollId == pollId, ct);
        if (image is null)
        {
            image = new PollImage { PollId = pollId };
            db.PollImages.Add(image);
        }

        image.ContentType = Sniff(data)!;
        image.Data = data;
        poll.HeaderImageVersion = DateTime.UtcNow.Ticks;
        poll.Revision++;
        await db.SaveChangesAsync(ct);
        return Outcome<bool>.Success(true);
    }

    /// <summary>Removes the header image of a poll of the person (nothing happens when there is none).</summary>
    public static async Task<bool> RemoveAsync(AppDbContext db, long userId, long pollId, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return false;
        }

        await db.PollImages.Where(i => i.PollId == pollId).ExecuteDeleteAsync(ct);
        if (poll.HeaderImageVersion is not null)
        {
            poll.HeaderImageVersion = null;
            poll.Revision++;
            await db.SaveChangesAsync(ct);
        }

        return true;
    }

    /// <summary>The header image of the poll of a link; null when the poll or the image is not there.</summary>
    public static async Task<HeaderImage?> ForLinkAsync(AppDbContext db, Guid token, CancellationToken ct = default)
        => await db.PollImages.AsNoTracking()
            .Where(i => i.Poll!.Token == token && i.Poll.UpdateState != SoftEntity.Deleted)
            .Select(i => new HeaderImage(i.Data, i.ContentType))
            .FirstOrDefaultAsync(ct);

    /// <summary>Copies the header image of one poll to another (a duplicate); the caller has checked both.</summary>
    internal static async Task CopyAsync(AppDbContext db, long fromPollId, Poll to, CancellationToken ct)
    {
        var image = await db.PollImages.AsNoTracking().FirstOrDefaultAsync(i => i.PollId == fromPollId, ct);
        if (image is null)
        {
            return;
        }

        db.PollImages.Add(new PollImage { PollId = to.Id, ContentType = image.ContentType, Data = image.Data });
        to.HeaderImageVersion = DateTime.UtcNow.Ticks;
        await db.SaveChangesAsync(ct);
    }

    /// <summary>The address of the header image of a poll (with its version, so it is cached for good), or null without one.</summary>
    public static string? Url(Poll poll) => poll.HeaderImageVersion is { } v ? $"/v/{poll.Token:D}/header?v={v}" : null;
}
