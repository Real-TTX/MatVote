using MatVote.Data;
using MatVote.Localization;
using MatVote.Pages;
using VoteModel = MatVote.Pages.Vote.IndexModel;
using MatVote.Services.Polls;

namespace MatVote.Tests;

/// <summary>
/// What the owner's tabs Link and Ballots and the pages of the link show beyond the counting: the short link, how many questions a ballot answered,
/// what a voter chose ("Your choice" in the results), whether the visitor of the results voted.
/// </summary>
public sealed class BallotViewTests
{
    private static QuestionInput Question(QuestionKind kind, params string[] options)
        => new(kind, kind.ToString(), null, Required: false, ShuffleOptions: false, AllowAbstain: false, MaxChoices: null, PointsBudget: 10, RatingMax: 5, DrawCount: 1, DrawFromVoters: false,
            options.Select(o => new OptionInput(null, o, null)).ToList());

    private static string Id(long id) => id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [Fact]
    public void A_link_is_shown_without_its_scheme()
    {
        Assert.Equal("vote.example.com/v/abc", Links.Short("https://vote.example.com/v/abc"));
        Assert.Equal("127.0.0.1:9312/v/abc", Links.Short("http://127.0.0.1:9312/v/abc"));
        Assert.Equal("vote.example.com", Links.Short("vote.example.com"));
    }

    [DbFact]
    public async Task The_list_of_ballots_says_how_many_questions_each_answered()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var created = await PollService.CreateAsync(t.Db, alice.Id, new PollInput("Team", null, ResultVisibility.Always, VoterNames.Optional, true, null), Question(QuestionKind.MultipleChoice, "A", "B", "C"), true);
        var poll = (await PollService.GetAsync(t.Db, alice.Id, created.Value!.Id))!;
        var choice = poll.Questions[0];
        var text = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Poll.Id, null, Question(QuestionKind.Text))).Value!;
        var yes = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Poll.Id, null, Question(QuestionKind.YesNo))).Value!;

        // two options of one question are one answered question
        var options = choice.Options.Select(o => Id(o.Id)).ToArray();
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Poll.Token, Guid.NewGuid(), new BallotSubmission("Ann", new Dictionary<string, string[]>
        {
            [BallotService.Field(choice.Id)] = [options[0], options[1]],
            [BallotService.Field(text.Id)] = ["fine"],
        }))).Saved);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Poll.Token, Guid.NewGuid(), new BallotSubmission(null, new Dictionary<string, string[]>
        {
            [BallotService.Field(yes.Id)] = ["no"],
        }))).Saved);

        var page = await PollService.BallotsAsync(t.Db, alice.Id, poll.Poll.Id, null, oldestFirst: true, 1, 50);
        Assert.Equal([2, 1], page!.Rows.Select(r => r.AnsweredQuestions));
        Assert.Equal([3, 1], page.Rows.Select(r => r.Answers));
    }

    [Fact]
    public void Every_kind_says_in_short_what_it_asks_for()
    {
        Assert.Equal("Eine Antwort", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.SingleChoice })));
        Assert.Equal("Bis zu 2", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.MultipleChoice, MaxChoices = 2 })));
        Assert.Equal("Beliebig viele", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.MultipleChoice })));
        Assert.Equal("10 Punkte verteilen", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.Points, PointsBudget = 10 })));
        Assert.Equal("1 = wenig · 5 = sehr", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.Rating, RatingMax = 5 })));
        Assert.Equal("Verlosung · 2 Gewinner", Languages.In("de", () => VoteModel.Hint(new Question { Kind = QuestionKind.Draw, DrawCount = 2 })));
        Assert.Equal("Yes or no", Languages.In("en", () => VoteModel.Hint(new Question { Kind = QuestionKind.YesNo })));
    }

    [Fact]
    public void The_progress_counts_answered_questions_but_no_draw()
    {
        var yes = new Question { Id = 1, Kind = QuestionKind.YesNo };
        var points = new Question { Id = 2, Kind = QuestionKind.Points, Options = [new QuestionOption { Id = 20 }, new QuestionOption { Id = 21 }] };
        var stars = new Question { Id = 3, Kind = QuestionKind.Rating, Options = [new QuestionOption { Id = 30 }] };
        var text = new Question { Id = 4, Kind = QuestionKind.Text };
        var rank = new Question { Id = 5, Kind = QuestionKind.Ranking };
        var draw = new Question { Id = 6, Kind = QuestionKind.Draw, DrawFromVoters = true };
        var questions = new[] { yes, points, stars, text, rank, draw }.Select(q => new VoteQuestion(q, q.Options.ToList(), [])).ToList();
        VoteView View(Dictionary<string, string[]> values) => new(new Poll(), PollStatus.Open, questions, false, null, values);

        // a ranking always has an order; zero points, no star and blank text are no answer
        Assert.Equal((1, 5), VoteModel.Progress(View(new() { ["q2_o20"] = ["0"], ["q3_o30"] = ["0"], ["q4"] = ["  "], ["q6"] = ["1"] })));
        Assert.Equal((5, 5), VoteModel.Progress(View(new() { ["q1"] = ["no"], ["q2_o21"] = ["3"], ["q3_o30"] = ["4"], ["q4"] = ["fine"] })));
        Assert.False(VoteModel.Counts(draw));
    }

    [DbFact]
    public async Task The_results_of_the_link_know_what_this_voter_chose()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var created = await PollService.CreateAsync(t.Db, alice.Id, new PollInput("Team", null, ResultVisibility.Always, VoterNames.Anonymous, true, null), Question(QuestionKind.MultipleChoice, "A", "B", "C"), true);
        var poll = (await PollService.GetAsync(t.Db, alice.Id, created.Value!.Id))!;
        var choice = poll.Questions[0];
        var yes = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Poll.Id, null, Question(QuestionKind.YesNo))).Value!;
        var pts = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Poll.Id, null, Question(QuestionKind.Points, "X", "Y"))).Value!;
        var rank = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Poll.Id, null, Question(QuestionKind.Ranking, "R1", "R2", "R3"))).Value!;
        long O(Question q, string text) => q.Options.Single(o => o.Text == text).Id;

        var voter = Guid.NewGuid();
        Assert.Null(VoterChoice.From(await BallotService.LoadAsync(t.Db, poll.Poll.Token, voter)));
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Poll.Token, voter, new BallotSubmission(null, new Dictionary<string, string[]>
        {
            [BallotService.Field(choice.Id)] = [Id(O(choice, "B")), Id(O(choice, "C"))],
            [BallotService.Field(yes.Id)] = ["no"],
            [BallotService.Field(pts.Id, O(pts, "Y"))] = ["7"],
            [BallotService.Field(rank.Id)] = [Id(O(rank, "R3")), Id(O(rank, "R1")), Id(O(rank, "R2"))],
        }))).Saved, "ballot");

        var mine = VoterChoice.From(await BallotService.LoadAsync(t.Db, poll.Poll.Token, voter))!;
        Assert.True(mine.Picked(choice.Id, O(choice, "B")));
        Assert.False(mine.Picked(choice.Id, O(choice, "A")));
        Assert.True(mine.Said(yes.Id, "no"));
        Assert.False(mine.Said(yes.Id, "yes"));
        Assert.Equal(7, mine.Value(pts.Id, O(pts, "Y")));
        Assert.Null(mine.Value(pts.Id, O(pts, "X")));
        Assert.Equal(1, mine.Place(rank.Id, O(rank, "R3")));
        Assert.Equal(3, mine.Place(rank.Id, O(rank, "R2")));
    }
}
