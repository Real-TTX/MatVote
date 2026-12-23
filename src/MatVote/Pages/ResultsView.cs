using System.Globalization;
using MatVote.Data;
using MatVote.Localization;
using MatVote.Services;
using MatVote.Services.Polls;

namespace MatVote.Pages;

/// <summary>
/// What the one partial of the results (<c>_Results</c>) needs: the results, whether the owner looks (then the draws, the tie-breaks and the names of a draw are offered),
/// the time zone of the dates, the address it asks again for the live update, the draw that was just made (it is revealed with a short animation), and whether it is the
/// presentation (<see cref="Large"/>), and what this voter chose (<see cref="Mine"/>: only on the results page of the link, for the voter's own browser; never the owner's
/// tab or the projector) – "Your choice" beside the options.
/// </summary>
public sealed record ResultsView(PollResults Results, bool Owner, string Zone, string? FragmentUrl, long? RevealDraw = null, bool Large = false, VoterChoice? Mine = null)
{
    /// <summary>The poll is closed: the results are final (no live update any more).</summary>
    public bool Final => Results.Status == PollStatus.Closed;

    /// <summary>No ballot yet and nothing to show without one (a draw among options can be drawn without ballots).</summary>
    public bool Empty => Results.Ballots == 0 && Results.Questions.All(q => q.Question.Kind != QuestionKind.Draw || q.Question.DrawFromVoters);

    /// <summary>The newest draw of a question (not a tie-break), or null.</summary>
    public static DrawView? LastDraw(QuestionResult q) => q.Draws.FirstOrDefault(d => !d.IsTieBreak);

    /// <summary>A moment as a short fact: "Fr. 18. Dez., 18:00" / "Fri 18 Dec, 18:00".</summary>
    public static string When(DateTime utc, string zone)
    {
        var local = Dates.Local(utc, zone);
        return $"{Dates.Short(DateOnly.FromDateTime(local))}, {local.ToString("HH:mm", CultureInfo.InvariantCulture)}";
    }

    /// <summary>The line under a draw: "Gezogen am 12.12.2026 um 09:05 aus 4 Namen" (among the voters) or "… aus 6 Optionen".</summary>
    public static string DrawMeta(DrawView draw, bool fromVoters, string zone)
    {
        var local = Dates.Local(draw.Date, zone);
        var date = local.ToString(Languages.IsGerman ? "dd.MM.yyyy" : "dd/MM/yyyy", CultureInfo.InvariantCulture);
        var time = local.ToString("HH:mm", CultureInfo.InvariantCulture);
        var key = (fromVoters ? "Draw.Meta.Voters" : "Draw.Meta.Options") + (draw.PoolSize == 1 ? "One" : string.Empty);
        return Text.T(key, date, time, draw.PoolSize.ToString(CultureInfo.CurrentCulture));
    }

    /// <summary>
    /// The places of a ranking as shown beside its rows (the rows come sorted, the first place first): the same score shares a place ("1, 2, 2, 4").
    /// </summary>
    public static IReadOnlyList<int> Places(IReadOnlyList<ResultRow> rows)
        => rows.Select(r => 1 + rows.Count(o => o.Score > r.Score + 1e-9)).ToList();

    /// <summary>The row leads, but shares the first place with another and no lot has decided yet: nobody has won.</summary>
    public static bool Tied(QuestionResult q, ResultRow row) => row.Leading && q.HasTie && q.TieBreak is null;

    /// <summary>The row won its question: it leads alone, or the lot decided the tie for it.</summary>
    public static bool Won(QuestionResult q, ResultRow row)
        => q.HasTie ? q.TieBreak is { } tieBreak && tieBreak.Winners.Contains(row.Label) : row.Leading;

    /// <summary>
    /// Which cards take a whole row where two fit side by side: a question with many written answers, and a card that would otherwise stand alone in its row
    /// (the next one is a whole row, or it is the last).
    /// </summary>
    public static IReadOnlyList<bool> Wide(IReadOnlyList<QuestionResult> questions)
    {
        bool Long(QuestionResult q) => q.Question.Kind == QuestionKind.Text && q.Texts.Count > 3;
        var wide = new bool[questions.Count];
        for (var i = 0; i < questions.Count; i++)
        {
            if (Long(questions[i]) || i + 1 == questions.Count || Long(questions[i + 1]))
            {
                wide[i] = true;
            }
            else
            {
                i++; // the pair: this one and the next side by side
            }
        }

        return wide;
    }

    /// <summary>
    /// One line of "At a glance": the outcome of a question in words (the leader, a tie, the drawn names, the number of text answers) and the value of the leader
    /// (its share, its points, its stars, its average place); <c>Value</c> is null where there is none.
    /// </summary>
    public static SummaryLine Summary(QuestionResult q)
    {
        var kind = q.Question.Kind;
        if (kind == QuestionKind.Draw)
        {
            return LastDraw(q) is { } draw ? new SummaryLine(string.Join(", ", draw.Winners), null) : new SummaryLine(Text.T("Results.Summary.NotDrawn"), null, Muted: true);
        }

        if (kind == QuestionKind.Text)
        {
            return q.TextCount == 0 ? new SummaryLine(Text.T("Results.Summary.None"), null, Muted: true) : new SummaryLine(Ui.Count(q.TextCount, "Results.Summary.Texts"), null, Plain: true);
        }

        if (q.Answered == 0 || q.Rows.Count == 0)
        {
            return new SummaryLine(Text.T("Results.Summary.None"), null, Muted: true);
        }

        if (kind == QuestionKind.YesNo)
        {
            var yes = q.Rows[0];
            var no = q.Rows[1];
            if (yes.Votes == no.Votes)
            {
                return new SummaryLine(Text.T("Results.Summary.Tie", $"{yes.Label}, {no.Label}"), null, Tie: true);
            }

            var winner = yes.Votes > no.Votes ? yes : no;
            return new SummaryLine(winner.Label, Ui.Percent(winner.Percent));
        }

        var leaders = q.Rows.Where(r => r.Leading).ToList();
        if (leaders.Count == 0)
        {
            return new SummaryLine(Text.T("Results.Summary.None"), null, Muted: true);
        }

        var lead = leaders[0];
        var value = Value(kind, lead);
        if (q.HasTie)
        {
            return q.TieBreak is { } tb
                ? new SummaryLine(string.Join(", ", tb.Winners), value)
                : new SummaryLine(Text.T("Results.Summary.Tie", string.Join(", ", leaders.Select(l => l.Label))), value, Tie: true);
        }

        return new SummaryLine(lead.Label, value);
    }

    /// <summary>The value of a row in short (the end of a line of "At a glance").</summary>
    private static string Value(QuestionKind kind, ResultRow row) => kind switch
    {
        QuestionKind.Points => Ui.Count((int)Math.Round(row.Score), "Results.Value.Points"),
        QuestionKind.Rating => $"{Ui.Number(row.Score, 1)} ★",
        QuestionKind.Ranking => Text.T("Results.Value.Place", Ui.Number(row.AveragePlace ?? 0, 1)),
        _ => Ui.Percent(row.Percent),
    };
}

/// <summary>
/// What one voter chose, read from their own ballot (<see cref="BallotService.LoadAsync"/>, the form fields by name): the results page of the link marks it.
/// </summary>
public sealed record VoterChoice(IReadOnlyDictionary<string, string[]> Values)
{
    /// <summary>The choice of a voter who has voted; null for anybody else.</summary>
    public static VoterChoice? From(VoteView? view) => view is { HasVoted: true } ? new VoterChoice(view.Values) : null;

    private string[] Of(string field) => Values.TryGetValue(field, out var v) ? v : [];

    private static string Key(long id) => id.ToString(CultureInfo.InvariantCulture);

    /// <summary>A choice question: this option was chosen.</summary>
    public bool Picked(long questionId, long optionId) => Of(BallotService.Field(questionId)).Contains(Key(optionId));

    /// <summary>A yes/no question: the answer was this one ("yes", "no", "abstain").</summary>
    public bool Said(long questionId, string answer) => Of(BallotService.Field(questionId)).Contains(answer);

    /// <summary>Points or stars given to an option (null for none).</summary>
    public int? Value(long questionId, long optionId)
        => int.TryParse(Of(BallotService.Field(questionId, optionId)).FirstOrDefault(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    /// <summary>The place a ranking gave an option (1 = first; null when it was not ranked).</summary>
    public int? Place(long questionId, long optionId)
    {
        var index = Array.IndexOf(Of(BallotService.Field(questionId)), Key(optionId));
        return index < 0 ? null : index + 1;
    }
}

/// <summary>A line of "At a glance": the outcome in words, the value of the leader, whether it is a tie, whether there is nothing yet (shown muted), whether it names no winner (Plain: the number of text answers, no trophy).</summary>
public sealed record SummaryLine(string Outcome, string? Value, bool Tie = false, bool Muted = false, bool Plain = false);
