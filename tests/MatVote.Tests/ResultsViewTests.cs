using MatVote.Data;
using MatVote.Localization;
using MatVote.Pages;
using MatVote.Services.Polls;

namespace MatVote.Tests;

/// <summary>The rules of the results partial: "At a glance", the places of a ranking, the line under a draw, when the results are final or empty.</summary>
public sealed class ResultsViewTests
{
    private static ResultRow Row(long id, string label, int votes, double score, double percent, bool leading, double? place = null)
        => new(id, label, null, votes, score, percent, percent, leading, place);

    private static QuestionResult Result(QuestionKind kind, IReadOnlyList<ResultRow> rows, int answered = 6, IReadOnlyList<long>? tied = null, IReadOnlyList<DrawView>? draws = null,
        int textCount = 0, bool fromVoters = false)
        => new(new Question { Id = 1, Kind = kind, Text = "Q", DrawFromVoters = fromVoters, RatingMax = 5 }, answered, rows, [], textCount, tied ?? [], draws ?? [], []);

    private static readonly DateTime Drawn = new(2026, 12, 12, 8, 5, 0, DateTimeKind.Utc);

    [Fact]
    public void At_a_glance_names_the_leader_with_its_share()
    {
        var q = Result(QuestionKind.SingleChoice, [Row(1, "Kletterwald", 3, 3, 50, true), Row(2, "Kanu", 1, 1, 16.7, false)]);
        var line = Languages.In("de", () => ResultsView.Summary(q));
        Assert.Equal("Kletterwald", line.Outcome);
        Assert.Equal("50 %", line.Value);
        Assert.False(line.Tie);
    }

    [Fact]
    public void At_a_glance_says_a_tie_until_a_draw_decides_it()
    {
        var rows = new[] { Row(1, "19. Juni", 3, 3, 50, true), Row(2, "26. Juni", 3, 3, 50, true), Row(3, "3. Juli", 2, 2, 33.3, false) };
        var open = Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.MultipleChoice, rows, tied: [1, 2])));
        Assert.Equal("Gleichstand: 19. Juni, 26. Juni", open.Outcome);
        Assert.True(open.Tie);

        var decided = Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.MultipleChoice, rows, tied: [1, 2], draws: [new DrawView(9, Drawn, 2, true, ["26. Juni"], [2])])));
        Assert.Equal("26. Juni", decided.Outcome);
        Assert.False(decided.Tie);
    }

    [Fact]
    public void Nobody_has_won_a_tie_until_the_lot_decides_it()
    {
        var rows = new[] { Row(1, "19. Juni", 3, 3, 50, true), Row(2, "26. Juni", 3, 3, 50, true), Row(3, "3. Juli", 2, 2, 33.3, false) };
        var open = Result(QuestionKind.MultipleChoice, rows, tied: [1, 2]);
        Assert.Equal([true, true, false], rows.Select(r => ResultsView.Tied(open, r)));
        Assert.DoesNotContain(rows, r => ResultsView.Won(open, r));

        var decided = Result(QuestionKind.MultipleChoice, rows, tied: [1, 2], draws: [new DrawView(9, Drawn, 2, true, ["26. Juni"], [2])]);
        Assert.DoesNotContain(rows, r => ResultsView.Tied(decided, r));
        Assert.Equal([false, true, false], rows.Select(r => ResultsView.Won(decided, r)));

        // a lot between other options decides nothing: its winner is not in the tie, more options tie now, or others were in the pot
        foreach (var old in new[] { new DrawView(9, Drawn, 2, true, ["3. Juli"], [3]), new DrawView(9, Drawn, 3, true, ["26. Juni"], [2]), new DrawView(9, Drawn, 2, true, ["26. Juni"], [2], [2, 3]) })
        {
            var again = open with { Draws = [old] };
            Assert.Null(again.TieBreak);
            Assert.Equal([true, true, false], rows.Select(r => ResultsView.Tied(again, r)));
            Assert.DoesNotContain(rows, r => ResultsView.Won(again, r));
            Assert.True(ResultsView.Summary(again).Tie);
        }

        var clear = Result(QuestionKind.SingleChoice, [Row(1, "Kletterwald", 3, 3, 50, true), Row(2, "Kanu", 1, 1, 16.7, false)]);
        Assert.Equal([true, false], clear.Rows.Select(r => ResultsView.Won(clear, r)));
    }

    [Fact]
    public void Cards_stand_in_pairs_and_one_left_alone_takes_the_row()
    {
        var bars = Result(QuestionKind.SingleChoice, []);
        var few = Result(QuestionKind.Text, []) with { Texts = [new("a", Drawn)] };
        var many = few with { Texts = [new("a", Drawn), new("b", Drawn), new("c", Drawn), new("d", Drawn)] };

        Assert.Equal([], ResultsView.Wide([]));
        Assert.Equal([true], ResultsView.Wide([bars]));
        Assert.Equal([false, false], ResultsView.Wide([bars, few]));
        Assert.Equal([false, false, true], ResultsView.Wide([bars, bars, bars]));
        Assert.Equal([true, true, false, false], ResultsView.Wide([bars, many, bars, bars]));
    }

    [Fact]
    public void At_a_glance_of_yes_no_points_stars_ranking_texts_and_draws()
    {
        Assert.Equal(("Ja", "66,7 %"), Languages.In("de", () =>
        {
            var l = ResultsView.Summary(Result(QuestionKind.YesNo, [Row(0, "Ja", 4, 4, 66.7, true), Row(0, "Nein", 1, 1, 16.7, false)]));
            return (l.Outcome, l.Value);
        }));
        Assert.True(Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.YesNo, [Row(0, "Ja", 2, 2, 50, true), Row(0, "Nein", 2, 2, 50, true)])).Tie));
        Assert.Equal("25 Punkte", Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Points, [Row(1, "Grillabend", 6, 25, 41.7, true)])).Value));
        Assert.Equal("1 point", Languages.In("en", () => ResultsView.Summary(Result(QuestionKind.Points, [Row(1, "Grill", 1, 1, 100, true)])).Value));
        Assert.Equal("4,3 ★", Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Rating, [Row(1, "Essen", 6, 4.33, 86.6, true)])).Value));
        Assert.Equal("Ø Platz 1,7", Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Ranking, [Row(1, "Italienisch", 6, 14, 40, true, 1.67)])).Value));
        Assert.Equal("4 Antworten", Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Text, [], textCount: 4)).Outcome));
        Assert.Equal("1 Antwort", Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Text, [], textCount: 1)).Outcome));
        Assert.Equal("Anna Becker, Sophie Schulz", ResultsView.Summary(Result(QuestionKind.Draw, [], draws: [new DrawView(3, Drawn, 4, false, ["Anna Becker", "Sophie Schulz"])])).Outcome);

        var none = Languages.In("de", () => ResultsView.Summary(Result(QuestionKind.Draw, [])));
        Assert.Equal("Noch nicht gezogen", none.Outcome);
        Assert.True(none.Muted);
        Assert.True(ResultsView.Summary(Result(QuestionKind.SingleChoice, [Row(1, "A", 0, 0, 0, false)], answered: 0)).Muted);
    }

    [Fact]
    public void The_same_score_shares_a_place()
    {
        var rows = new[] { Row(1, "A", 6, 14, 0, true), Row(2, "B", 6, 10, 0, false), Row(3, "C", 6, 10, 0, false), Row(4, "D", 6, 2, 0, false) };
        Assert.Equal([1, 2, 2, 4], ResultsView.Places(rows));
    }

    [Fact]
    public void The_line_under_a_draw_says_when_and_from_how_many()
    {
        Assert.Equal("Gezogen am 12.12.2026 um 09:05 aus 4 Namen", Languages.In("de", () => ResultsView.DrawMeta(new DrawView(1, Drawn, 4, false, ["A"]), true, "Europe/Berlin")));
        Assert.Equal("Gezogen am 12.12.2026 um 09:05 aus 6 Optionen", Languages.In("de", () => ResultsView.DrawMeta(new DrawView(1, Drawn, 6, false, ["A"]), false, "Europe/Berlin")));
        Assert.Equal("Drawn on 12/12/2026 at 09:05 from 1 option", Languages.In("en", () => ResultsView.DrawMeta(new DrawView(1, Drawn, 1, false, ["A"]), false, "Europe/Berlin")));
    }

    [Fact]
    public void Results_are_final_when_closed_and_empty_without_ballots_unless_a_draw_of_options_can_be_shown()
    {
        var poll = new Poll { Id = 1, Title = "P" };
        PollResults Of(PollStatus status, int ballots, params QuestionKind[] kinds)
            => new(poll, status, ballots, null, kinds.Select(k => Result(k, [])).ToList(), 1);

        Assert.True(new ResultsView(Of(PollStatus.Closed, 3, QuestionKind.YesNo), false, "Europe/Berlin", null).Final);
        Assert.False(new ResultsView(Of(PollStatus.Open, 3, QuestionKind.YesNo), false, "Europe/Berlin", null).Final);
        Assert.True(new ResultsView(Of(PollStatus.Open, 0, QuestionKind.YesNo, QuestionKind.Text), true, "Europe/Berlin", null).Empty);
        Assert.False(new ResultsView(Of(PollStatus.Open, 1, QuestionKind.YesNo), true, "Europe/Berlin", null).Empty);
        Assert.False(new ResultsView(Of(PollStatus.Open, 0, QuestionKind.Draw), true, "Europe/Berlin", null).Empty);
    }
}
