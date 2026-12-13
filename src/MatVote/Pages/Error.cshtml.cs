using MatVote.Services;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace MatVote.Pages;

/// <summary>Where the error page is drawn: the frame of the link (a voter has no account), the shell of a signed-in person, or the plain page without a menu.</summary>
public enum ErrorFrame
{
    Auth,
    Shell,
    Public,
}

/// <summary>What the error page shows: the keys of its texts, its icon and tone, and its frame.</summary>
public sealed record ErrorView(string Kind, string TitleKey, string TextKey, string Icon, string Tone, ErrorFrame Frame);

/// <summary>
/// The error page for every status code (re-executed with <c>?code=</c>) and for an exception. The address that failed decides the frame: under <c>/v/</c> (the link of a
/// poll) it is the frame of the link, and a 404 there is a link that does not work (its own words, no button: the voter can do nothing here but ask for the current link).
/// </summary>
[IgnoreAntiforgeryToken]
[ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
public sealed class ErrorModel(CurrentUser me) : PageModel
{
    public ErrorView View { get; private set; } = Describe(null, null, false);

    public void OnGet(int? code) => Set(code);

    public void OnPost(int? code) => Set(code);

    /// <summary>The view of an error: the status code (null = an exception), the address that failed, whether a person is signed in.</summary>
    public static ErrorView Describe(int? code, string? originalPath, bool signedIn)
    {
        var link = IsLinkPath(originalPath);
        var kind = code switch
        {
            404 => link ? "LinkNotFound" : "NotFound",
            403 => "Forbidden",
            400 => "BadRequest",
            429 => "TooMany",
            _ => "General",
        };

        // an unexpected error (500) stays on the plain page: the shell reads the menu from the database, which may be the very thing that failed
        var frame = link ? ErrorFrame.Public : signedIn && kind is not "General" ? ErrorFrame.Shell : ErrorFrame.Auth;
        return kind switch
        {
            "LinkNotFound" => new(kind, "Vote.LinkNotFound.Title", "Vote.LinkNotFound.Text", "link", "muted", frame),
            "NotFound" => new(kind, "Errors.NotFound.Title", "Errors.NotFound.Text", "search", "muted", frame),
            "Forbidden" => new(kind, "Errors.Forbidden.Title", "Errors.Forbidden.Text", "lock", "warning", frame),
            "BadRequest" => new(kind, "Errors.BadRequest.Title", "Errors.BadRequest.Text", "refresh", "warning", frame),
            "TooMany" => new(kind, "Errors.TooMany.Title", "Errors.TooMany.Text", "clock", "warning", frame),
            _ => new(kind, "Errors.General.Title", "Errors.General.Text", "alert", "warning", frame),
        };
    }

    /// <summary>Is the address one of the link of a poll (<c>/v/&lt;token&gt;</c>, its results, its QR code)?</summary>
    public static bool IsLinkPath(string? path)
        => path is not null && (path.Equals("/v", StringComparison.OrdinalIgnoreCase) || path.StartsWith("/v/", StringComparison.OrdinalIgnoreCase));

    private void Set(int? code)
    {
        var path = HttpContext.Features.Get<IStatusCodeReExecuteFeature>()?.OriginalPath
                   ?? HttpContext.Features.Get<IExceptionHandlerPathFeature>()?.Path;
        View = Describe(code, path, me.IsAuthenticated);
    }
}
