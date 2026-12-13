using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Mail;
using MatVote.Services.Polls;
using Microsoft.AspNetCore.Mvc;

namespace MatVote.Pages.Polls;

/// <summary>
/// The tab Link: the anonymous link of a poll to give out (copy, share, QR code, the presentation for a projector), the invitation by mail through MatSMTP, and a new link
/// that ends the old one.
/// </summary>
public sealed class ShareModel(AppDbContext db, InstanceService instance, MailService mail) : AppPageModel
{
    [BindProperty(SupportsGet = true)] public long Id { get; set; }

    [BindProperty] public string Addresses { get; set; } = string.Empty;

    [BindProperty] public string Message { get; set; } = string.Empty;

    public PollHeader Head { get; private set; } = null!;

    public string Link { get; private set; } = string.Empty;

    public string ResultsLink { get; private set; } = string.Empty;

    public bool MailAvailable => mail.IsConfigured;

    /// <summary>An administrator can set the mail up (the link to the connections); anybody else is told to ask.</summary>
    public bool IsAdmin => Me.IsAdmin;

    public string ShortLink => Links.Short(Link);

    public string ShortResultsLink => Links.Short(ResultsLink);

    public bool ResultsPublic { get; private set; }

    public async Task<IActionResult> OnGetAsync() => await LoadAsync() ? Page() : NotFound();

    public async Task<IActionResult> OnPostInviteAsync()
    {
        if (!await LoadAsync())
        {
            return NotFound();
        }

        var sent = await InviteService.InviteAsync(db, mail, UserId, Id, Addresses, Message, Link, Me.DisplayName, Me.TimeZone, HttpContext.RequestAborted);
        if (sent.NotAllowed)
        {
            return NotFound();
        }

        if (!sent.Ok)
        {
            ModelState.AddModelError(sent.Field ?? nameof(Addresses), sent.Error!);
            return Page();
        }

        Flash(InviteService.SentNote(sent.Value!.Sent));
        return LocalRedirect($"/Polls/Share?id={Id}");
    }

    public async Task<IActionResult> OnPostRenewAsync()
    {
        if (!await PollService.RenewTokenAsync(db, UserId, Id, HttpContext.RequestAborted))
        {
            return NotFound();
        }

        Flash(Text.T("Share.Renewed"));
        return LocalRedirect($"/Polls/Share?id={Id}");
    }

    private async Task<bool> LoadAsync()
    {
        if (await PollService.HeaderAsync(db, UserId, Id, HttpContext.RequestAborted) is not { } head)
        {
            return false;
        }

        Head = head;
        var baseUrl = await Links.BaseAsync(instance, Request);
        Link = Links.Vote(baseUrl, head.Token);
        ResultsLink = Links.Results(baseUrl, head.Token);
        var detail = await PollService.GetAsync(db, UserId, Id, HttpContext.RequestAborted);
        ResultsPublic = detail is not null && detail.Poll.Results != ResultVisibility.OwnerOnly;
        return true;
    }
}
