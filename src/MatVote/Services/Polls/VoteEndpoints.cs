using MatVote.Data;
using QRCoder;

namespace MatVote.Services.Polls;

/// <summary>The addresses of a poll as they are given out: the public address of the installation (<c>MAT_PUBLIC_URL</c>, else the stored one) or the one of the request.</summary>
public static class Links
{
    /// <summary>The base address (<c>https://vote.example.com</c>, no slash at the end).</summary>
    public static async Task<string> BaseAsync(InstanceService instance, HttpRequest request)
    {
        var (_, publicUrl) = await instance.SettingsAsync();
        return publicUrl ?? $"{request.Scheme}://{request.Host}{request.PathBase}";
    }

    public static string Vote(string baseUrl, Guid token) => $"{baseUrl}/v/{token:D}";

    public static string Results(string baseUrl, Guid token) => $"{baseUrl}/v/{token:D}/results";

    /// <summary>An address without its scheme, as people read it ("vote.example.com/v/…"): the link box of the tab Link and the presentation.</summary>
    public static string Short(string url)
        => url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? url[8..] : url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ? url[7..] : url;
}

/// <summary>
/// The QR code of the link of a poll (<c>/v/&lt;token&gt;/qr.svg</c> to show, <c>qr.png</c> to download) and its header image (<c>/v/&lt;token&gt;/header</c>). Anyone with the link may have it: it says nothing the link does not;
/// a token without a poll answers 404, so this is no QR service for other addresses.
/// </summary>
public static class VoteEndpoints
{
    public static void MapVoteEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/v/{token:guid}/qr.svg", async (Guid token, HttpContext http, AppDbContext db, InstanceService instance) =>
        {
            var link = await LinkOfAsync(token, http, db, instance);
            if (link is null)
            {
                return Results.NotFound();
            }

            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
            var svg = new SvgQRCode(data).GetGraphic(8, "#000000", "#ffffff", drawQuietZones: true);
            http.Response.Headers.CacheControl = "private,max-age=300";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'; style-src 'none'";
            return Results.Text(svg, "image/svg+xml");
        }).AllowAnonymous();

        // the header image of a poll: a raster image judged by its content when it was set (never SVG); cached for good when the address carries its version
        app.MapGet("/v/{token:guid}/header", async (Guid token, HttpContext http, AppDbContext db) =>
        {
            if (await PollImageService.ForLinkAsync(db, token, http.RequestAborted) is not { } image)
            {
                return Results.NotFound();
            }

            http.Response.Headers.CacheControl = http.Request.Query.ContainsKey("v") ? "public,max-age=31536000,immutable" : "no-cache";
            http.Response.Headers.ContentSecurityPolicy = "default-src 'none'";
            return Results.File(image.Data, image.ContentType);
        }).AllowAnonymous();

        app.MapGet("/v/{token:guid}/qr.png", async (Guid token, HttpContext http, AppDbContext db, InstanceService instance) =>
        {
            var link = await LinkOfAsync(token, http, db, instance);
            if (link is null)
            {
                return Results.NotFound();
            }

            using var generator = new QRCodeGenerator();
            using var data = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(data).GetGraphic(16);
            http.Response.Headers.CacheControl = "private,max-age=300";
            return Results.File(png, "image/png", "matvote-qr.png");
        }).AllowAnonymous();
    }

    private static async Task<string?> LinkOfAsync(Guid token, HttpContext http, AppDbContext db, InstanceService instance)
        => await PollAccess.FindByTokenAsync(db, token, http.RequestAborted) is null ? null : Links.Vote(await Links.BaseAsync(instance, http.Request), token);
}
