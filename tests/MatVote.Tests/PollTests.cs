using System.Text;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services.Polls;
using Microsoft.EntityFrameworkCore;

namespace MatVote.Tests;

/// <summary>
/// The business layer of the polls on a real PostgreSQL: who may reach a poll, the ballots of every kind of question and their checks, the counting, the draws,
/// the questions and their options (votes stay with an option), the closing time, the CSV export. Plus the rules that need no database.
/// </summary>
public sealed class PollTests
{
    private static PollInput Settings(string title = "Film night", ResultVisibility results = ResultVisibility.AfterVote, VoterNames names = VoterNames.Anonymous, bool allowChange = true, DateTime? closes = null)
        => new(title, null, results, names, allowChange, closes);

    private static QuestionInput Question(QuestionKind kind, params string[] options)
        => new(kind, kind.ToString(), null, Required: true, ShuffleOptions: false, AllowAbstain: false, MaxChoices: null, PointsBudget: 10, RatingMax: 5, DrawCount: 1, DrawFromVoters: false,
            options.Select(o => new OptionInput(null, o, null)).ToList());

    private static async Task<(Poll Poll, Question Question)> CreateAsync(AppDbContext db, long owner, QuestionInput first, PollInput? settings = null, bool open = true)
    {
        var created = await PollService.CreateAsync(db, owner, settings ?? Settings(), first, open);
        Assert.True(created.Ok, created.Error);
        var detail = await PollService.GetAsync(db, owner, created.Value!.Id);
        return (detail!.Poll, detail.Questions[0]);
    }

    private static BallotSubmission Ballot(params (string Field, string[] Values)[] fields)
        => new(null, fields.ToDictionary(f => f.Field, f => f.Values));

    private static string Option(Question q, string text) => q.Options.Single(o => o.Text == text).Id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    [DbFact]
    public async Task A_single_choice_is_counted_once_per_browser_and_can_be_changed()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.SingleChoice, "Dune", "Matrix", "Amélie"));
        var field = BallotService.Field(q.Id);

        var voters = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToList();
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voters[0], Ballot((field, [Option(q, "Dune")])))).Saved);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voters[1], Ballot((field, [Option(q, "Dune")])))).Saved);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voters[2], Ballot((field, [Option(q, "Matrix")])))).Saved);

        // the third browser changes its mind: still three ballots
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voters[2], Ballot((field, [Option(q, "Amélie")])))).Saved);

        var results = await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id);
        Assert.Equal(3, results!.Ballots);
        var rows = results.Questions[0].Rows;
        Assert.Equal(("Dune", 2, true), (rows[0].Label, rows[0].Votes, rows[0].Leading));
        Assert.Equal(66.7, rows[0].Percent);
        Assert.Equal(0, rows.Single(r => r.Label == "Matrix").Votes);
        Assert.False(results.Questions[0].HasTie);

        var view = await BallotService.LoadAsync(t.Db, poll.Token, voters[2]);
        Assert.True(view!.HasVoted);
        Assert.True(view.Has(field, Option(q, "Amélie")));
    }

    [DbFact]
    public async Task A_poll_that_allows_no_change_takes_one_ballot_per_browser()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings(allowChange: false));
        var voter = Guid.NewGuid();

        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voter, Ballot((BallotService.Field(q.Id), ["yes"])))).Saved);
        var again = await BallotService.SubmitAsync(t.Db, poll.Token, voter, Ballot((BallotService.Field(q.Id), ["no"])));
        Assert.False(again.Saved);
        Assert.NotNull(again.Problem);

        var results = await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id);
        Assert.Equal((1, 0), (results!.Questions[0].Rows[0].Votes, results.Questions[0].Rows[1].Votes)); // yes, no
    }

    [DbFact]
    public async Task Every_answer_is_checked_against_its_question()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, single) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.SingleChoice, "A", "B"));
        var multi = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.MultipleChoice, "X", "Y", "Z") with { MaxChoices = 2 })).Value!;
        var points = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.Points, "P", "Q") with { PointsBudget = 5 })).Value!;
        var ranking = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.Ranking, "R1", "R2", "R3"))).Value!;
        var text = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.Text) with { Required = false })).Value!;

        var other = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.SingleChoice, "Foreign", "Option"));
        var foreignOption = other.Question.Options.First().Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string Id(QuestionOption o) => o.Id.ToString(System.Globalization.CultureInfo.InvariantCulture);
        var m = multi.Options.OrderBy(o => o.Position).ToList();
        var p = points.Options.OrderBy(o => o.Position).ToList();
        var r = ranking.Options.OrderBy(o => o.Position).ToList();

        var bad = await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission(null, new Dictionary<string, string[]>
        {
            [BallotService.Field(single.Id)] = [foreignOption], // an option of another poll
            [BallotService.Field(multi.Id)] = [Id(m[0]), Id(m[1]), Id(m[2])], // three of at most two
            [BallotService.Field(points.Id, p[0].Id)] = ["4"],
            [BallotService.Field(points.Id, p[1].Id)] = ["3"], // seven of five points
            [BallotService.Field(ranking.Id)] = [Id(r[0]), Id(r[1])], // a place missing
        }));
        Assert.False(bad.Saved);
        Assert.Equal(
            new[] { single.Id, multi.Id, points.Id, ranking.Id }.Select(id => BallotService.Field(id)).Order(),
            bad.Errors.Select(e => e.Field).Order());

        var good = await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission(null, new Dictionary<string, string[]>
        {
            [BallotService.Field(single.Id)] = [Option(single, "B")],
            [BallotService.Field(multi.Id)] = [Id(m[0]), Id(m[2])],
            [BallotService.Field(points.Id, p[0].Id)] = ["5"],
            [BallotService.Field(points.Id, p[1].Id)] = ["0"],
            [BallotService.Field(ranking.Id)] = [Id(r[2]), Id(r[0]), Id(r[1])],
            [BallotService.Field(text.Id)] = ["  "], // optional and empty
        }));
        Assert.True(good.Saved, string.Join(", ", good.Errors.Select(e => e.Message)));

        var results = (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions;
        Assert.Equal("R3", results.Single(x => x.Question.Id == ranking.Id).Rows[0].Label);
        Assert.Equal(2, results.Single(x => x.Question.Id == ranking.Id).Rows[0].Score); // first of three places: 2 Borda points
        Assert.Equal(5, results.Single(x => x.Question.Id == points.Id).Rows[0].Score);
        Assert.Equal(0, results.Single(x => x.Question.Id == text.Id).TextCount);
    }

    [DbFact]
    public async Task Only_the_owner_reaches_a_poll_not_even_an_administrator()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var admin = await t.AddUserAsync("Admin", UserRole.Admin);
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo));

        Assert.Null(await PollService.GetAsync(t.Db, admin.Id, poll.Id));
        Assert.Null(await PollService.HeaderAsync(t.Db, admin.Id, poll.Id));
        Assert.Null(await ResultService.ForOwnerAsync(t.Db, admin.Id, poll.Id));
        Assert.Null(await ResultService.CsvAsync(t.Db, admin.Id, poll.Id));
        Assert.True((await PollService.UpdateAsync(t.Db, admin.Id, poll.Id, Settings("Mine now"))).NotAllowed);
        Assert.True((await PollService.SetStatusAsync(t.Db, admin.Id, poll.Id, PollStatus.Closed)).NotAllowed);
        Assert.True((await PollService.DuplicateAsync(t.Db, admin.Id, poll.Id, "copy")).NotAllowed);
        Assert.True((await QuestionService.SaveAsync(t.Db, admin.Id, poll.Id, q.Id, Question(QuestionKind.Text))).NotAllowed);
        Assert.True((await DrawService.DrawAsync(t.Db, admin.Id, poll.Id, q.Id, tieBreak: true)).NotAllowed);
        Assert.False(await PollService.RenewTokenAsync(t.Db, admin.Id, poll.Id));
        Assert.False(await PollService.ResetAsync(t.Db, admin.Id, poll.Id));
        Assert.False(await PollService.DeleteAsync(t.Db, admin.Id, poll.Id));
        Assert.Empty((await PollService.ListAsync(t.Db, admin.Id, new PollQuery(null, null, "changed", true), 1, 25)).Rows);

        Assert.True(await PollService.DeleteAsync(t.Db, alice.Id, poll.Id));
        Assert.Null(await BallotService.LoadAsync(t.Db, poll.Token, null));
    }

    [DbFact]
    public async Task A_draft_and_a_closed_poll_take_no_ballot_and_the_closing_time_closes_it()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (draft, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), open: false);
        var ballot = Ballot((BallotService.Field(q.Id), ["yes"]));
        Assert.NotNull((await BallotService.SubmitAsync(t.Db, draft.Token, Guid.NewGuid(), ballot)).Problem);

        Assert.True((await PollService.SetStatusAsync(t.Db, alice.Id, draft.Id, PollStatus.Open)).Ok);
        Assert.True((await BallotService.SubmitAsync(t.Db, draft.Token, Guid.NewGuid(), ballot)).Saved);

        // a closing time in the past is refused while the poll is open ...
        Assert.False((await PollService.UpdateAsync(t.Db, alice.Id, draft.Id, Settings(closes: DateTime.UtcNow.AddMinutes(-5)))).Ok);

        // ... and a poll whose time has run out is closed, also before the housekeeping writes it down
        await t.Db.Polls.Where(p => p.Id == draft.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ClosesAt, DateTime.UtcNow.AddSeconds(-1)));
        Assert.Equal(PollStatus.Closed, (await BallotService.LoadAsync(t.Db, draft.Token, null))!.Status);
        Assert.NotNull((await BallotService.SubmitAsync(t.Db, draft.Token, Guid.NewGuid(), ballot)).Problem);
        Assert.Equal(1, await PollService.CloseExpiredAsync(t.Db));
        Assert.Equal(PollStatus.Closed, (await t.Db.Polls.AsNoTracking().SingleAsync(p => p.Id == draft.Id)).Status);
    }

    [DbFact]
    public async Task A_renamed_option_keeps_its_votes_a_removed_one_takes_them_along()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.SingleChoice, "Pizza", "Sushi", "Tacos"));
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(q.Id), [Option(q, "Pizza")])));
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(q.Id), [Option(q, "Tacos")])));
        Assert.True(await QuestionService.HasAnswersAsync(t.Db, q.Id));
        Assert.Equal(2, await QuestionService.AnswerCountAsync(t.Db, q.Id));

        var pizza = q.Options.Single(o => o.Text == "Pizza");
        var sushi = q.Options.Single(o => o.Text == "Sushi");
        var changed = Question(QuestionKind.SingleChoice) with { Options = [new OptionInput(sushi.Id, "Sushi", null), new OptionInput(pizza.Id, "Pizza Napoli", null), new OptionInput(null, "Curry", null)] };
        Assert.True((await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, q.Id, changed)).Ok);

        var rows = (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions[0].Rows;
        Assert.Equal(["Pizza Napoli", "Sushi", "Curry"], rows.Select(r => r.Label));
        Assert.Equal(1, rows[0].Votes);
        Assert.Equal(1, (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions[0].Answered);

        // another kind: the answers of the old one go
        Assert.True((await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, q.Id, Question(QuestionKind.YesNo))).Ok);
        Assert.False(await QuestionService.HasAnswersAsync(t.Db, q.Id));
        Assert.Equal(0, await QuestionService.AnswerCountAsync(t.Db, q.Id));

        // the last question stays
        Assert.False((await QuestionService.DeleteAsync(t.Db, alice.Id, poll.Id, q.Id)).Ok);
    }

    [DbFact]
    public async Task A_draw_picks_different_winners_and_a_tie_is_decided_by_lot()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, draw) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.Draw, "A", "B", "C", "D") with { DrawCount = 2 });
        var drawn = await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, draw.Id, tieBreak: false);
        Assert.True(drawn.Ok, drawn.Error);
        Assert.Equal(2, drawn.Value!.Winners.Distinct().Count());
        Assert.All(drawn.Value.Winners, w => Assert.Contains(w, new[] { "A", "B", "C", "D" }));

        // among the voters: joining needs a name
        var voters = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.Draw) with { DrawFromVoters = true })).Value!;
        var noName = await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(voters.Id), ["1"])));
        Assert.Contains(noName.Errors, e => e.Field == BallotService.Field(voters.Id));
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission("Kim", new Dictionary<string, string[]> { [BallotService.Field(voters.Id)] = ["1"] }))).Saved);
        var winner = await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, voters.Id, tieBreak: false);
        Assert.Equal(["Kim"], winner.Value!.Winners);

        // a tie of a choice
        var choice = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.SingleChoice, "Red", "Blue", "Green"))).Value!;
        Assert.False((await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, choice.Id, tieBreak: true)).Ok);
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(choice.Id), [Option(choice, "Red")])));
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(choice.Id), [Option(choice, "Blue")])));
        var result = (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions.Single(x => x.Question.Id == choice.Id);
        Assert.True(result.HasTie);
        var tie = await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, choice.Id, tieBreak: true);
        Assert.Contains(tie.Value!.Winners.Single(), new[] { "Red", "Blue" });
        Assert.NotNull((await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions.Single(x => x.Question.Id == choice.Id).TieBreak);
    }

    [DbFact]
    public async Task A_lot_counts_only_for_the_tie_it_was_drawn_for()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.SingleChoice, "Anton", "Berta", "Clara"));
        async Task VoteAsync(string option, Guid? voter = null)
            => Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, voter ?? Guid.NewGuid(), Ballot((BallotService.Field(q.Id), [Option(q, option)])))).Saved);
        async Task<QuestionResult> ResultAsync() => (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Questions.Single();
        async Task<string> DrawAsync() => (await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, q.Id, tieBreak: true)).Value!.Winners.Single();

        await VoteAsync("Anton");
        await VoteAsync("Berta");
        var winner = await DrawAsync();
        var loser = winner == "Anton" ? "Berta" : "Anton";
        Assert.Equal(winner, Assert.Single((await ResultAsync()).TieBreak!.Winners));

        // the same tie one vote higher: the lot still decides it
        var changing = Guid.NewGuid();
        await VoteAsync("Anton", changing);
        Assert.False((await ResultAsync()).HasTie);
        await VoteAsync("Berta");
        Assert.NotNull((await ResultAsync()).TieBreak);

        // the winner of the lot ties with an option that was not in the pot: open again, until a new lot
        await VoteAsync(winner);
        await VoteAsync("Clara");
        await VoteAsync("Clara");
        await VoteAsync("Clara");
        var other = await ResultAsync();
        Assert.True(other.HasTie);
        Assert.Null(other.TieBreak);
        Assert.Contains(await DrawAsync(), new[] { winner, "Clara" });
        Assert.NotNull((await ResultAsync()).TieBreak);

        // the old winner is last, two others tie: nobody has won
        await VoteAsync(loser);
        await VoteAsync(loser);
        await VoteAsync("Clara");
        var last = await ResultAsync();
        Assert.Equal(2, last.Tied.Count);
        Assert.Null(last.TieBreak);
        Assert.DoesNotContain(last.Rows, r => Pages.ResultsView.Won(last, r));

        // a ballot from before the lot is changed afterwards, the tie stays the same: the lot stays
        winner = await DrawAsync();
        await VoteAsync("Anton", changing);
        Assert.Equal(winner, Assert.Single((await ResultAsync()).TieBreak!.Winners));
    }

    [DbFact]
    public async Task A_ballot_taken_out_no_longer_counts_and_the_export_lists_the_others()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.Text), Settings(names: VoterNames.Optional));
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission("Ann", new Dictionary<string, string[]> { [BallotService.Field(q.Id)] = ["=HYPERLINK(\"x\")"] }));
        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission("Ben", new Dictionary<string, string[]> { [BallotService.Field(q.Id)] = ["fine; thanks"] }));

        var page = await PollService.BallotsAsync(t.Db, alice.Id, poll.Id, "ann", oldestFirst: true, 1, 50);
        Assert.Equal((2, 1), (page!.Total, page.Matching));
        Assert.True(await PollService.DeleteBallotAsync(t.Db, alice.Id, poll.Id, page.Rows[0].Id));

        var results = await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id);
        Assert.Equal(1, results!.Ballots);
        Assert.Equal(["fine; thanks"], results.Questions[0].Texts.Select(x => x.Text));

        await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), new BallotSubmission(null, new Dictionary<string, string[]> { [BallotService.Field(q.Id)] = ["=1+1"] }));
        var csv = Encoding.UTF8.GetString(await ResultService.CsvAsync(t.Db, alice.Id, poll.Id) ?? []);
        Assert.Contains("\"fine; thanks\"", csv, StringComparison.Ordinal);
        Assert.Contains("'=1+1", csv, StringComparison.Ordinal); // a formula is never a formula in a spreadsheet
        Assert.DoesNotContain("Ann", csv, StringComparison.Ordinal);

        Assert.True(await PollService.ResetAsync(t.Db, alice.Id, poll.Id));
        Assert.Equal(0, (await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id))!.Ballots);
    }

    [DbFact]
    public async Task A_secret_ballot_keeps_the_names_apart_from_the_answers()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var (poll, q) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings(names: VoterNames.Secret));
        var draw = (await QuestionService.SaveAsync(t.Db, alice.Id, poll.Id, null, Question(QuestionKind.Draw) with { DrawFromVoters = true })).Value!;
        var field = BallotService.Field(q.Id);
        BallotSubmission Vote(string? name, string answer) => new(name, new Dictionary<string, string[]> { [field] = [answer], [BallotService.Field(draw.Id)] = ["1"] });

        // the name is required for the first ballot
        var nameless = await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Vote(null, "yes"));
        Assert.Contains(nameless.Errors, e => e.Field == "VoterName");

        var zoe = Guid.NewGuid();
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, zoe, Vote("Zoe", "yes"))).Saved);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Vote("anna", "no"))).Saved);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Vote("Ben", "yes"))).Saved);

        // a changed ballot needs no name and adds none
        Assert.False((await BallotService.LoadAsync(t.Db, poll.Token, zoe))!.AsksName);
        Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, zoe, Vote(null, "no"))).Saved);

        // no ballot carries a name or a draw entry, the roll is sorted and has no times per name
        Assert.All(await t.Db.Ballots.AsNoTracking().Where(b => b.PollId == poll.Id).ToListAsync(), b => Assert.Null(b.VoterName));
        Assert.False(await t.Db.Answers.AnyAsync(a => a.QuestionId == draw.Id));
        Assert.Equal(["anna", "Ben", "Zoe"], await ResultService.RollAsync(t.Db, poll.Id));
        Assert.Equal(["Zoe", "Ben", "anna"], (await PollService.RollAsync(t.Db, alice.Id, poll.Id, null, descending: true, 1, 50))!.Names);
        Assert.Null(await PollService.RollAsync(t.Db, (await t.AddUserAsync("Mallory")).Id, poll.Id, null, false, 1, 50));

        var results = await ResultService.ForOwnerAsync(t.Db, alice.Id, poll.Id);
        Assert.Equal((1, 2), (results!.Questions[0].Rows[0].Votes, results.Questions[0].Rows[1].Votes)); // yes (Ben), no (anna, Zoe)
        var csv = Encoding.UTF8.GetString(await ResultService.CsvAsync(t.Db, alice.Id, poll.Id) ?? []);
        Assert.DoesNotContain("Zoe", csv, StringComparison.Ordinal);
        Assert.DoesNotContain("anna", csv, StringComparison.Ordinal);

        // the draw among the voters draws from the roll
        var drawn = await DrawService.DrawAsync(t.Db, alice.Id, poll.Id, draw.Id, tieBreak: false);
        Assert.Contains(drawn.Value!.Winners.Single(), new[] { "anna", "Ben", "Zoe" });

        // no single ballot can be taken out, and the secret ballot is switched only before the first ballot
        var ballot = await t.Db.Ballots.AsNoTracking().FirstAsync(b => b.PollId == poll.Id);
        Assert.False(await PollService.DeleteBallotAsync(t.Db, alice.Id, poll.Id, ballot.Id));
        Assert.Equal(nameof(PollInput.Names), (await PollService.UpdateAsync(t.Db, alice.Id, poll.Id, Settings(names: VoterNames.Required))).Field);
        Assert.True(await PollService.ResetAsync(t.Db, alice.Id, poll.Id));
        Assert.Empty(await ResultService.RollAsync(t.Db, poll.Id));
        Assert.True((await PollService.UpdateAsync(t.Db, alice.Id, poll.Id, Settings(names: VoterNames.Required))).Ok);
    }

    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 13];

    [DbFact]
    public async Task A_header_image_is_set_by_the_owner_served_by_the_link_and_copied_with_the_poll()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var mallory = await t.AddUserAsync("Mallory");
        var (poll, _) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo));

        Assert.True((await PollImageService.SetAsync(t.Db, mallory.Id, poll.Id, Png)).NotAllowed);
        Assert.Equal("HeaderImage", (await PollImageService.SetAsync(t.Db, alice.Id, poll.Id, "<svg onload=alert(1)>"u8.ToArray())).Field);
        Assert.Null(await PollImageService.ForLinkAsync(t.Db, poll.Token));

        Assert.True((await PollImageService.SetAsync(t.Db, alice.Id, poll.Id, Png)).Ok);
        var served = await PollImageService.ForLinkAsync(t.Db, poll.Token);
        Assert.Equal("image/png", served!.ContentType);
        var detail = await PollService.GetAsync(t.Db, alice.Id, poll.Id);
        Assert.StartsWith($"/v/{poll.Token:D}/header?v=", PollImageService.Url(detail!.Poll));

        var copy = await PollService.DuplicateAsync(t.Db, alice.Id, poll.Id, "copy");
        Assert.NotNull(await PollImageService.ForLinkAsync(t.Db, copy.Value!.Token));

        Assert.False(await PollImageService.RemoveAsync(t.Db, mallory.Id, poll.Id));
        Assert.True(await PollImageService.RemoveAsync(t.Db, alice.Id, poll.Id));
        Assert.Null(await PollImageService.ForLinkAsync(t.Db, poll.Token));
        Assert.Null(PollImageService.Url((await PollService.GetAsync(t.Db, alice.Id, poll.Id))!.Poll));
    }

    [DbFact]
    public async Task The_overview_counts_the_own_polls_and_the_ballots_of_today_and_the_list_knows_the_last_ballot()
    {
        await using var t = await TestDatabase.CreateAsync();
        var alice = await t.AddUserAsync("Alice");
        var mallory = await t.AddUserAsync("Mallory");
        var now = DateTime.UtcNow;
        var (later, qLater) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings("Later", closes: now.AddDays(3)));
        var (soon, qSoon) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings("Soon", closes: now.AddHours(5)));
        var (draft, _) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings("Draft"), open: false);
        var (ended, _) = await CreateAsync(t.Db, alice.Id, Question(QuestionKind.YesNo), Settings("Ended", closes: now.AddDays(1)));
        var (theirs, qTheirs) = await CreateAsync(t.Db, mallory.Id, Question(QuestionKind.YesNo), Settings("Theirs", closes: now.AddHours(1)));

        async Task VoteAsync(Poll poll, Question q) => Assert.True((await BallotService.SubmitAsync(t.Db, poll.Token, Guid.NewGuid(), Ballot((BallotService.Field(q.Id), ["yes"])))).Saved);
        await VoteAsync(later, qLater);
        await VoteAsync(later, qLater);
        await VoteAsync(soon, qSoon);
        await VoteAsync(soon, qSoon);
        await VoteAsync(theirs, qTheirs);

        // one ballot of "Later" came in three days ago; one of "Soon" is taken out; the closing time of "Ended" passed (not yet written down)
        var old = await t.Db.Ballots.Where(b => b.PollId == later.Id).OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
        await t.Db.Ballots.Where(b => b.Id == old).ExecuteUpdateAsync(s => s.SetProperty(b => b.CreateDate, now.AddDays(-3)).SetProperty(b => b.UpdateDate, now.AddDays(-3)));
        var taken = await t.Db.Ballots.Where(b => b.PollId == soon.Id).OrderBy(b => b.Id).Select(b => b.Id).FirstAsync();
        Assert.True(await PollService.DeleteBallotAsync(t.Db, alice.Id, soon.Id, taken));
        await t.Db.Polls.Where(p => p.Id == ended.Id).ExecuteUpdateAsync(s => s.SetProperty(p => p.ClosesAt, now.AddMinutes(-5)));

        var o = await PollService.OverviewAsync(t.Db, alice.Id, "Europe/Berlin");
        Assert.Equal((2, 1), (o.Open, o.Drafts));
        Assert.Equal(3, o.BallotsTotal);
        Assert.Equal(2, o.BallotsToday);
        Assert.Equal(soon.Id, o.NextClosing!.Id);
        Assert.Equal("Soon", o.NextClosing.Title);

        // nobody else's poll, ballot or closing time
        var empty = await PollService.OverviewAsync(t.Db, (await t.AddUserAsync("Bob")).Id, "Europe/Berlin");
        Assert.Equal(new PollOverview(0, 0, 0, 0, null), empty);

        var rows = (await PollService.ListAsync(t.Db, alice.Id, new PollQuery(null, null, "title", false), 1, 25)).Rows.ToDictionary(r => r.Title);
        Assert.Null(rows["Draft"].LastBallotAt);
        Assert.NotNull(rows["Later"].LastBallotAt);
        Assert.True(rows["Later"].LastBallotAt > now.AddDays(-1)); // the newer of the two
        Assert.Equal(PollStatus.Closed, rows["Ended"].Status);
        Assert.NotNull(rows["Ended"].ClosedAt);
        Assert.Null(rows["Soon"].ClosedAt);
        Assert.Equal(draft.Id, rows["Draft"].Id);
    }

    [Fact]
    public void A_kind_from_the_address_is_only_a_known_name()
    {
        Assert.Equal(QuestionKind.Draw, QuestionService.ParseKind("Draw"));
        Assert.Equal(QuestionKind.YesNo, QuestionService.ParseKind(" yesno "));
        Assert.Null(QuestionService.ParseKind("3"));
        Assert.Null(QuestionService.ParseKind("99"));
        Assert.Null(QuestionService.ParseKind("Nonsense"));
        Assert.Null(QuestionService.ParseKind(null));
        Assert.Null(QuestionService.ParseKind(string.Empty));
    }

    [Fact]
    public void A_header_image_is_judged_by_its_content()
    {
        Assert.Equal("image/png", PollImageService.Sniff(Png));
        Assert.Equal("image/jpeg", PollImageService.Sniff([0xFF, 0xD8, 0xFF, 0xE0]));
        Assert.Equal("image/webp", PollImageService.Sniff("RIFF\0\0\0\0WEBPVP8 "u8));
        Assert.Null(PollImageService.Sniff("<svg xmlns=\"http://www.w3.org/2000/svg\"/>"u8));
        Assert.Null(PollImageService.Sniff("GIF89a"u8));
        Assert.NotNull(PollImageService.Check([]));
        Assert.NotNull(PollImageService.Check(new byte[PollImageService.MaxBytes + 1]));
        Assert.Null(PollImageService.Check(Png));
    }

    [Theory]
    [InlineData(ResultVisibility.Always, PollStatus.Open, false, true)]
    [InlineData(ResultVisibility.Always, PollStatus.Draft, false, false)]
    [InlineData(ResultVisibility.AfterVote, PollStatus.Open, false, false)]
    [InlineData(ResultVisibility.AfterVote, PollStatus.Open, true, true)]
    [InlineData(ResultVisibility.AfterVote, PollStatus.Closed, false, true)]
    [InlineData(ResultVisibility.AfterClose, PollStatus.Open, true, false)]
    [InlineData(ResultVisibility.AfterClose, PollStatus.Closed, false, true)]
    [InlineData(ResultVisibility.OwnerOnly, PollStatus.Closed, true, false)]
    public void The_results_are_shown_as_the_poll_says(ResultVisibility visibility, PollStatus status, bool voted, bool shown)
        => Assert.Equal(shown, PollAccess.ResultsVisible(new Poll { Results = visibility }, status, voted, isOwner: false));

    [Fact]
    public void The_owner_always_sees_the_results() => Assert.True(PollAccess.ResultsVisible(new Poll { Results = ResultVisibility.OwnerOnly }, PollStatus.Draft, false, isOwner: true));

    [Fact]
    public void A_question_is_brought_into_shape()
    {
        var one = QuestionService.Check(Question(QuestionKind.SingleChoice, "Only one"));
        Assert.Equal(nameof(QuestionInput.Options), one.Field);
        Assert.Equal(nameof(QuestionInput.Options), QuestionService.Check(Question(QuestionKind.SingleChoice, "Same", "same")).Field);
        Assert.Equal(nameof(QuestionInput.PointsBudget), QuestionService.Check(Question(QuestionKind.Points, "A", "B") with { PointsBudget = 0 }).Field);
        Assert.Equal(nameof(QuestionInput.DrawCount), QuestionService.Check(Question(QuestionKind.Draw, "A", "B") with { DrawCount = 2 }).Field);

        // a yes/no question has no options, a draw is never required, empty rows are dropped
        Assert.Empty(QuestionService.Check(Question(QuestionKind.YesNo, "ignored", "too")).Value!.Options);
        Assert.False(QuestionService.Check(Question(QuestionKind.Draw) with { DrawFromVoters = true }).Value!.Required);
        Assert.Equal(2, QuestionService.Check(Question(QuestionKind.Ranking, "A", " ", "B")).Value!.Options.Count);
    }

    [Fact]
    public void The_options_are_shuffled_the_same_way_for_the_same_voter()
    {
        var options = Enumerable.Range(1, 12).Select(i => new QuestionOption { Id = i, Text = i.ToString(System.Globalization.CultureInfo.InvariantCulture) }).ToList();
        var voter = Guid.NewGuid();
        var once = BallotService.Shuffle(options, voter, 7).Select(o => o.Id).ToList();
        Assert.Equal(once, BallotService.Shuffle(options, voter, 7).Select(o => o.Id));
        Assert.Equal(options.Select(o => o.Id).Order(), once.Order());
    }

    [Fact]
    public void Invitation_addresses_are_read_from_a_list()
    {
        var (valid, invalid) = InviteService.Parse("anna@example.com, ben@example.org;\nanna@example.com\nnot-an-address");
        Assert.Equal(["anna@example.com", "ben@example.org"], valid);
        Assert.Equal(["not-an-address"], invalid);
    }

    [Fact]
    public void The_note_after_sending_counts_one_invitation_in_the_singular()
    {
        Assert.Equal("1 Einladung ist unterwegs.", Languages.In("de", () => InviteService.SentNote(1)));
        Assert.Equal("3 Einladungen sind unterwegs.", Languages.In("de", () => InviteService.SentNote(3)));
        Assert.Equal("1 invitation is on its way.", Languages.In("en", () => InviteService.SentNote(1)));
        Assert.Equal("3 invitations are on their way.", Languages.In("en", () => InviteService.SentNote(3)));
    }

    [Fact]
    public void A_draw_never_picks_the_same_entry_twice()
    {
        for (var i = 0; i < 50; i++)
        {
            var picked = DrawService.Pick(["a", "b", "c", "d", "e"], 3);
            Assert.Equal(3, picked.Distinct().Count());
        }

        Assert.Equal(2, DrawService.Pick(["a", "b"], 5).Count);
    }
}
