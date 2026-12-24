using MatVote.Controls;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.AspNetCore.Routing;

namespace MatVote.Tests;

/// <summary>The helpers of the markup (Ui, Dates) and the attributes of the controls (mv-field, mv-buttons) that the pages build on.</summary>
public sealed class UiTests
{
    [Fact]
    public void A_draft_leads_to_its_questions_every_other_poll_to_its_results()
    {
        Assert.Equal("/Polls/Questions?id=7", Ui.PollHome(7, PollStatus.Draft));
        Assert.Equal("/Polls/Results?id=7", Ui.PollHome(7, PollStatus.Open));
        Assert.Equal("/Polls/Results?id=7", Ui.PollHome(7, PollStatus.Closed));
    }

    [Fact]
    public void The_plus_of_the_top_bar_is_only_on_the_list_of_polls()
    {
        Assert.True(MenuService.ShowsNewButton("/Polls"));
        Assert.True(MenuService.ShowsNewButton("/polls/"));
        Assert.False(MenuService.ShowsNewButton("/Polls/Results"));
        Assert.False(MenuService.ShowsNewButton("/Polls/Edit"));
        Assert.False(MenuService.ShowsNewButton("/About"));
        Assert.False(MenuService.ShowsNewButton("/Account"));
        Assert.False(MenuService.ShowsNewButton(null));
    }

    [Fact]
    public void The_overview_shows_on_the_plain_first_page_and_a_filter_names_the_page()
    {
        Assert.True(Pages.Polls.IndexModel.ShowsOverview(null, null, 1));
        Assert.False(Pages.Polls.IndexModel.ShowsOverview("film", null, 1));
        Assert.False(Pages.Polls.IndexModel.ShowsOverview(null, "open", 1));
        Assert.False(Pages.Polls.IndexModel.ShowsOverview(null, null, 2));
        Assert.Equal("Open", Pages.Polls.IndexModel.ViewKey("open"));
        Assert.Equal("Draft", Pages.Polls.IndexModel.ViewKey("draft"));
        Assert.Equal("Closed", Pages.Polls.IndexModel.ViewKey("closed"));
    }

    [Fact]
    public void The_folded_settings_say_in_one_line_what_is_set()
    {
        Assert.Equal("Ergebnisse nach der Stimmabgabe · anonym · Stimme änderbar · kein Enddatum",
            Languages.In("de", () => Pages.Polls.EditModel.Summary("AfterVote", "Anonymous", true, "", "")));
        Assert.Equal("results only for you · secret ballot · vote cannot be changed · ends Fri 18 Dec 18:00",
            Languages.In("en", () => Pages.Polls.EditModel.Summary("OwnerOnly", "Secret", false, "2026-12-18", "18:00")));
        // the words the script writes the line with (poll-edit.js) are the same ones
        var words = Languages.In("en", Pages.Polls.EditModel.SettingsWords);
        Assert.All(new[] { "results only for you", "secret ballot", "vote cannot be changed", "ends {0}", "Fri", "Dec" }, w => Assert.Contains(w, words, StringComparison.Ordinal));
        // nonsense from the form falls back to the defaults
        Assert.StartsWith("results after voting · anonymous", Languages.In("en", () => Pages.Polls.EditModel.Summary("99", "x", true, "", "")));
    }

    [Fact]
    public void With_ballots_the_names_cannot_cross_the_secret_boundary()
    {
        Assert.DoesNotContain(Pages.Polls.EditModel.NameCards(VoterNames.Anonymous, 0), c => c.Disabled);
        Assert.DoesNotContain(Pages.Polls.EditModel.NameCards(null, 5), c => c.Disabled);

        var open = Pages.Polls.EditModel.NameCards(VoterNames.Optional, 3);
        Assert.Equal(["Secret"], open.Where(c => c.Disabled).Select(c => c.Value));
        Assert.Equal("Names-locked", open.Single(c => c.Disabled).DescribedBy);

        var secret = Pages.Polls.EditModel.NameCards(VoterNames.Secret, 3);
        Assert.Equal(["Anonymous", "Optional", "Required"], secret.Where(c => c.Disabled).Select(c => c.Value));
        Assert.All(secret, c => Assert.NotNull(c.Hint));
    }

    [Fact]
    public void The_kind_of_a_question_that_exists_opens_only_when_it_changes_or_has_an_error()
    {
        Assert.True(Pages.Polls.QuestionModel.KindIsOpen(null, "SingleChoice", false));
        Assert.False(Pages.Polls.QuestionModel.KindIsOpen(QuestionKind.Rating, "Rating", false));
        Assert.True(Pages.Polls.QuestionModel.KindIsOpen(QuestionKind.Rating, "Draw", false));
        Assert.True(Pages.Polls.QuestionModel.KindIsOpen(QuestionKind.Rating, "Rating", true));
        Assert.False(Pages.Polls.QuestionModel.KindIsOpen(QuestionKind.Rating, "nonsense", false));
    }

    [Fact]
    public void The_options_editor_takes_the_rows_in_order_then_the_pasted_lines()
    {
        var posted = Pages.Polls.OptionsEditorModel.Posted(["7", "", "x"], ["Dune", "  ", "Matrix"], ["2021", "", ""], "Amélie\n\n Alien \n");
        Assert.Equal(["Dune", "Matrix", "Amélie", "Alien"], posted.Select(o => o.Text));
        Assert.Equal([7L, null, null, null], posted.Select(o => o.Id));
        Assert.Equal("2021", posted[0].Note);

        Assert.Equal(3, Pages.Polls.OptionsEditorModel.Padded([], 3).Count);
        Assert.Equal(5, Pages.Polls.OptionsEditorModel.Padded(posted).Count); // one empty row more than filled
        Assert.False(new Pages.Polls.OptionsEditorModel([], null, " ", null).BulkOpen);
        Assert.True(new Pages.Polls.OptionsEditorModel([], null, "Dune", null).BulkOpen);
    }

    [Fact]
    public void The_pill_of_a_state_is_a_dot_and_a_word_and_only_an_open_poll_pulses()
    {
        Assert.Equal("mat-pill mat-pill--ok", Ui.Status(PollStatus.Open).Class);
        Assert.Equal("mat-pill mat-pill--warn", Ui.Status(PollStatus.Draft).Class);
        Assert.Equal("mat-pill", Ui.Status(PollStatus.Closed).Class);
        Assert.Equal(" mat-pill--busy", Ui.StatusBusy(PollStatus.Open));
        Assert.Equal(string.Empty, Ui.StatusBusy(PollStatus.Draft));
        Assert.Equal(string.Empty, Ui.StatusBusy(PollStatus.Closed));
    }

    [Fact]
    public void A_count_takes_the_word_for_one_or_for_many()
    {
        Assert.Equal("1 Einladung ist unterwegs.", Languages.In("de", () => Ui.Count(1, "Invite.Sent")));
        Assert.Equal("3 Einladungen sind unterwegs.", Languages.In("de", () => Ui.Count(3, "Invite.Sent")));
        Assert.Equal("0 invitations are on their way.", Languages.In("en", () => Ui.Count(0, "Invite.Sent")));
    }

    // 13 Dec 2026, 10:00 UTC = 11:00 in Berlin
    private static readonly DateTime Now = new(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_moment_of_today_or_yesterday_is_said_so_in_the_zone_of_the_person()
    {
        Assert.Equal("Heute, 08:05", Languages.In("de", () => Dates.StampRelative(new DateTime(2026, 12, 13, 7, 5, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));
        Assert.Equal("Today, 08:05", Languages.In("en", () => Dates.StampRelative(new DateTime(2026, 12, 13, 7, 5, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));
        Assert.Equal("Gestern, 23:30", Languages.In("de", () => Dates.StampRelative(new DateTime(2026, 12, 12, 22, 30, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));

        // 23:30 UTC on the 12th is already the 13th in Berlin, and still the 12th in New York (where it is 05:00 on the 13th)
        Assert.Equal("Heute, 00:30", Languages.In("de", () => Dates.StampRelative(new DateTime(2026, 12, 12, 23, 30, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));
        Assert.Equal("Gestern, 18:30", Languages.In("de", () => Dates.StampRelative(new DateTime(2026, 12, 12, 23, 30, 0, DateTimeKind.Utc), "America/New_York", Now)));
    }

    [Fact]
    public void An_older_moment_is_a_stamp_and_nothing_is_a_dash()
    {
        Assert.Equal("10.12.2026 10:00", Languages.In("de", () => Dates.StampRelative(new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));
        Assert.Equal("10/12/2026 10:00", Languages.In("en", () => Dates.StampRelative(new DateTime(2026, 12, 10, 9, 0, 0, DateTimeKind.Utc), "Europe/Berlin", Now)));
        Assert.Equal("–", Dates.StampRelative(null, "Europe/Berlin", Now));
        Assert.Equal("–", Dates.StampRelative(null, null));
    }

    [Fact]
    public void Compact_choices_have_the_class_and_no_sentence_and_a_choice_can_be_locked_alone()
    {
        var html = Render(new FieldTagHelper
        {
            Name = "Names",
            Kind = "choices",
            Label = "Names",
            Compact = true,
            Value = "Optional",
            Options =
            [
                new Choice("Optional", "Optional", "A sentence", Icon: "user"),
                new Choice("Secret", "Secret", "Another sentence", Icon: "lock", Disabled: true, DescribedBy: "names-locked"),
            ],
        });
        Assert.Contains("mat-choices mv-choices mv-choices--compact", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<small", html, StringComparison.Ordinal);
        Assert.Contains("id=\"Names-1\" name=\"Names\" value=\"Secret\" disabled aria-describedby=\"names-locked\"", html, StringComparison.Ordinal);
        Assert.Contains("value=\"Optional\" checked />", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_choice_with_a_sentence_is_described_by_it()
    {
        var html = Render(new FieldTagHelper
        {
            Name = "Kind",
            Kind = "choices",
            Label = "Kind",
            Options = [new Choice("YesNo", "Yes / no", "A sentence", Icon: "check", DescribedBy: "kind-note")],
        });
        Assert.DoesNotContain("mv-choices--compact", html, StringComparison.Ordinal);
        Assert.Contains("aria-describedby=\"Kind-0-hint kind-note\"", html, StringComparison.Ordinal);
        Assert.Contains("<small id=\"Kind-0-hint\">A sentence</small>", html, StringComparison.Ordinal);
    }

    [Fact]
    public void A_short_stepper_has_its_class_and_its_unit()
    {
        var html = Render(new FieldTagHelper { Name = "PointsBudget", Kind = "stepper", Label = "Points", Short = true, Unit = "Punkte", Value = 10 });
        Assert.Contains("class=\"mat-field mv-field--short\"", html, StringComparison.Ordinal);
        Assert.Contains("<div class=\"mat-stepper\" data-stepper data-unit=\"Punkte\">", html, StringComparison.Ordinal);

        var plain = Render(new FieldTagHelper { Name = "Title", Label = "Title" });
        Assert.Contains("class=\"mat-field\"", plain, StringComparison.Ordinal);
        Assert.DoesNotContain("data-unit", plain, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_sticky_button_row_has_the_class_of_the_toolkit()
    {
        Assert.StartsWith("<div class=\"mat-btn-row mat-btn-row--sticky mv-btn-row\">", await RenderAsync(new ButtonRowTagHelper { Save = "Save", Sticky = true }), StringComparison.Ordinal);
        Assert.StartsWith("<div class=\"mat-btn-row mv-btn-row\">", await RenderAsync(new ButtonRowTagHelper { Save = "Save" }), StringComparison.Ordinal);
    }

    private static ViewContext NewViewContext() => new()
    {
        HttpContext = new DefaultHttpContext(),
        ViewData = new ViewDataDictionary(new EmptyModelMetadataProvider(), new ModelStateDictionary()),
        RouteData = new RouteData(),
        ActionDescriptor = new Microsoft.AspNetCore.Mvc.Abstractions.ActionDescriptor(),
    };

    private static (TagHelperContext Context, TagHelperOutput Output) Tag(string name) => (
        new TagHelperContext([], new Dictionary<object, object>(), "t"),
        new TagHelperOutput(name, [], (_, _) => Task.FromResult<TagHelperContent>(new DefaultTagHelperContent())));

    private static string Render(FieldTagHelper field)
    {
        field.ViewContext = NewViewContext();
        var (context, output) = Tag("mv-field");
        field.Process(context, output);
        return output.Content.GetContent();
    }

    private static async Task<string> RenderAsync(ButtonRowTagHelper row)
    {
        row.ViewContext = NewViewContext();
        var (context, output) = Tag("mv-buttons");
        await row.ProcessAsync(context, output);
        return output.Content.GetContent();
    }
}
