using MatVote.Data;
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
}
