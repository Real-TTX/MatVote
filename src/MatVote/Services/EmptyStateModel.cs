using Microsoft.AspNetCore.Html;

namespace MatVote.Services;

/// <summary>
/// The empty state of a list (MatDesign LIST-11), where the rows would be. A list that has nothing yet offers its first item in it (<c>mat-empty--first</c>, the toolkit then hides
/// the same primary button of the actions below); a list where nothing matches the tools offers to reset them. The first action has the icon <see cref="ActionIcon"/>;
/// <see cref="ActionSecondary"/> draws it as a secondary button (an action that is not "create": open the link, ...).
/// </summary>
public sealed record EmptyStateModel(
    string Icon, string Title, string Text, bool First, string? ActionUrl = null, string? ActionLabel = null, string? ResetUrl = null,
    string ActionIcon = "plus", bool ActionSecondary = false);

/// <summary>
/// A state card (partial <c>_StateCard</c>): a moment or a state of a page instead of its content ("Thank you", "Closed", "Link not found").
/// A large icon tile in a tone (<c>accent</c>, <c>success</c>, <c>warning</c>, <c>muted</c>), a title, a sentence, an extra line and the actions (the primary first).
/// <see cref="Fresh"/> lets the icon land (just happened, e.g. right after voting).
/// </summary>
public sealed record StateCardModel(
    string Icon, string Title, string? Text, string Tone = "accent", bool Fresh = false, IReadOnlyList<StateAction>? Actions = null, IHtmlContent? Extra = null);

/// <summary>A button of a state card.</summary>
public sealed record StateAction(string Label, string Href, string Icon, bool Primary);
