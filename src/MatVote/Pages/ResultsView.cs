using MatVote.Services.Polls;

namespace MatVote.Pages;

/// <summary>
/// What the one partial of the results (<c>_Results</c>) needs: the results, whether the owner looks (then the draws, the tie-breaks and the names of a draw are offered),
/// the time zone of the dates, the address it asks again for the live update, and the draw that was just made (it is revealed with a short animation).
/// </summary>
public sealed record ResultsView(PollResults Results, bool Owner, string Zone, string? FragmentUrl, long? RevealDraw = null, bool Large = false);
