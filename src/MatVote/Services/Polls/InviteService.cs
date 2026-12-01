using System.Net.Mail;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services.Mail;

namespace MatVote.Services.Polls;

/// <summary>What came of an invitation: how many mails went out, and the addresses that are not addresses.</summary>
public sealed record InviteOutcome(int Sent, IReadOnlyList<string> Invalid, string? Error = null);

/// <summary>
/// Sends the link of a poll by mail through MatSMTP (only when MatSMTP is set up). The mail holds the link and the words of the owner; the addresses are used for
/// this mail only and kept nowhere, so the poll stays anonymous: nobody can tell from MatVote who was invited or who voted.
/// </summary>
public static class InviteService
{
    public const int MaxAddresses = 100;
    public const int MessageMax = 1000;

    /// <summary>The addresses of a text (one per line, or separated by commas, semicolons or spaces), each once.</summary>
    public static (List<string> Valid, List<string> Invalid) Parse(string text)
    {
        var valid = new List<string>();
        var invalid = new List<string>();
        foreach (var part in text.Split([',', ';', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (MailAddress.TryCreate(part, out var address) && address.Address.Contains('.', StringComparison.Ordinal) && address.Address == part)
            {
                if (!valid.Contains(address.Address, StringComparer.OrdinalIgnoreCase))
                {
                    valid.Add(address.Address);
                }
            }
            else
            {
                invalid.Add(part);
            }
        }

        return (valid, invalid);
    }

    /// <summary>Puts a mail with the link into the queue for every address. Only the owner of an open poll invites.</summary>
    public static async Task<Outcome<InviteOutcome>> InviteAsync(AppDbContext db, MailService mail, long userId, long pollId, string addresses, string? message, string link, string senderName, string zone, CancellationToken ct = default)
    {
        if (await PollAccess.FindOwnedAsync(db, userId, pollId, ct) is not { } poll)
        {
            return Outcome<InviteOutcome>.Denied();
        }

        if (!mail.IsConfigured)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Invite.NoMail"));
        }

        if (PollAccess.StatusOf(poll, DateTime.UtcNow) != PollStatus.Open)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Invite.NotOpen"), "Addresses");
        }

        var (valid, invalid) = Parse(addresses);
        if (invalid.Count > 0)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Invite.Invalid", string.Join(", ", invalid.Take(5))), "Addresses");
        }

        if (valid.Count == 0)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Invite.None"), "Addresses");
        }

        if (valid.Count > MaxAddresses)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Invite.TooMany", MaxAddresses), "Addresses");
        }

        var words = (message ?? string.Empty).Trim();
        if (words.Length > MessageMax)
        {
            return Outcome<InviteOutcome>.Fail(Text.T("Common.TooLong", MessageMax), "Message");
        }

        var subject = Text.T("Invite.Mail.Subject", poll.Title);
        var body = Text.T("Invite.Mail.Intro", senderName, poll.Title) + "\n\n"
                   + (words.Length > 0 ? words + "\n\n" : string.Empty)
                   + Text.T("Invite.Mail.Link") + "\n" + link + "\n\n"
                   + (poll.ClosesAt is { } closes ? Text.T("Invite.Mail.Closes", Dates.Stamp(closes, zone)) + "\n\n" : string.Empty)
                   + Text.T("Invite.Mail.Anonymous") + "\n\n-- \nMatVote";
        foreach (var address in valid)
        {
            mail.Enqueue(new OutgoingMail(address, string.Empty, subject, body));
        }

        return Outcome<InviteOutcome>.Success(new InviteOutcome(valid.Count, []));
    }

    /// <summary>The note after sending: one invitation in the singular ("1 Einladung ist unterwegs"), more in the plural.</summary>
    public static string SentNote(int sent) => Text.T(sent == 1 ? "Invite.SentOne" : "Invite.Sent", sent);
}
