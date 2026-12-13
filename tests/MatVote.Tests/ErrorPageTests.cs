using MatVote.Localization;
using MatVote.Pages;

namespace MatVote.Tests;

/// <summary>The error page: a dead link of a poll gets its own words in the frame of the link; other errors are the plain page or the shell.</summary>
public sealed class ErrorPageTests
{
    [Theory]
    [InlineData("/v/0b9c3e1c-0000-0000-0000-000000000000")]
    [InlineData("/v/abc/results")]
    [InlineData("/V/abc")]
    public void A_dead_link_of_a_poll_is_a_link_that_does_not_work(string path)
    {
        var view = ErrorModel.Describe(404, path, signedIn: true);
        Assert.Equal("LinkNotFound", view.Kind);
        Assert.Equal(ErrorFrame.Public, view.Frame);
        Assert.Equal("Vote.LinkNotFound.Title", view.TitleKey);
        Assert.Equal("link", view.Icon);
    }

    [Fact]
    public void Another_error_on_the_link_stays_in_the_frame_of_the_link()
    {
        var view = ErrorModel.Describe(429, "/v/abc", signedIn: false);
        Assert.Equal("TooMany", view.Kind);
        Assert.Equal(ErrorFrame.Public, view.Frame);
    }

    [Theory]
    [InlineData("/Polls/Results", true, ErrorFrame.Shell)]
    [InlineData("/Polls/Results", false, ErrorFrame.Auth)]
    [InlineData("/video", false, ErrorFrame.Auth)]
    [InlineData(null, true, ErrorFrame.Shell)]
    public void A_missing_page_is_not_found(string? path, bool signedIn, ErrorFrame frame)
    {
        var view = ErrorModel.Describe(404, path, signedIn);
        Assert.Equal("NotFound", view.Kind);
        Assert.Equal(frame, view.Frame);
        Assert.Equal("search", view.Icon);
    }

    [Fact]
    public void An_unexpected_error_stays_on_the_plain_page()
    {
        Assert.Equal(ErrorFrame.Auth, ErrorModel.Describe(null, "/Polls", signedIn: true).Frame);
        Assert.Equal("General", ErrorModel.Describe(500, "/Polls", signedIn: true).Kind);
    }

    [Theory]
    [InlineData(404, "/v/x")]
    [InlineData(404, "/Polls")]
    [InlineData(403, null)]
    [InlineData(400, null)]
    [InlineData(429, null)]
    [InlineData(500, null)]
    public void Every_kind_has_its_texts(int code, string? path)
    {
        var view = ErrorModel.Describe(code, path, signedIn: false);
        Assert.True(TextCatalog.Entries.ContainsKey(view.TitleKey), view.TitleKey);
        Assert.True(TextCatalog.Entries.ContainsKey(view.TextKey), view.TextKey);
    }
}
