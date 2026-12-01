namespace MatVote.Data;

/// <summary>What every record has: an Id (BIGINT) and who created and changed it, and when (the columns are filled by <see cref="AppDbContext"/>).</summary>
public abstract class Entity
{
    public long Id { get; set; }

    public DateTime CreateDate { get; set; }

    public long? CreateUserId { get; set; }

    public DateTime UpdateDate { get; set; }

    public long? UpdateUserId { get; set; }
}

/// <summary>A record that supports soft delete: 0 = deleted, 1 = created, 2 = updated. A deleted record is hidden by a query filter.</summary>
public abstract class SoftEntity : Entity
{
    public const short Deleted = 0;
    public const short Created = 1;
    public const short Updated = 2;

    public short UpdateState { get; set; } = Created;
}

public enum UserRole
{
    Admin = 1,
    User = 2,
}

/// <summary>Where a poll stands. Only an open poll takes ballots; a closing time (<see cref="Poll.ClosesAt"/>) closes it by itself.</summary>
public enum PollStatus
{
    /// <summary>Being prepared: the link shows "not started yet".</summary>
    Draft = 0,

    /// <summary>Takes ballots.</summary>
    Open = 1,

    /// <summary>Takes no more ballots; the results stay.</summary>
    Closed = 2,
}

/// <summary>Who sees the results through the link. The owner always sees them.</summary>
public enum ResultVisibility
{
    /// <summary>Everybody with the link, also before voting (live).</summary>
    Always = 0,

    /// <summary>Everybody who has voted, and everybody once the poll is closed.</summary>
    AfterVote = 1,

    /// <summary>Everybody, but only once the poll is closed.</summary>
    AfterClose = 2,

    /// <summary>Only the owner.</summary>
    OwnerOnly = 3,
}

/// <summary>Whether a voter gives a name. The answers are never linked to an account or an address: a name is only what the voter types.</summary>
public enum VoterNames
{
    /// <summary>No name is asked for.</summary>
    Anonymous = 0,

    /// <summary>A name may be given.</summary>
    Optional = 1,

    /// <summary>A name must be given.</summary>
    Required = 2,

    /// <summary>
    /// A secret ballot with a list of voters: a name must be given, but it goes onto the voter roll of the poll (<see cref="VoterRoll"/>: sorted, without times),
    /// never onto the ballot. Nobody can tell from MatVote which answers belong to which name, not even the owner.
    /// </summary>
    Secret = 3,
}

/// <summary>What a question asks for, and so how it is answered and counted.</summary>
public enum QuestionKind
{
    /// <summary>Yes or no (and, if allowed, abstain).</summary>
    YesNo = 1,

    /// <summary>One option of a list (a film, a game, a date ...).</summary>
    SingleChoice = 2,

    /// <summary>Several options of a list (up to <see cref="Question.MaxChoices"/>).</summary>
    MultipleChoice = 3,

    /// <summary>A budget of points (<see cref="Question.PointsBudget"/>) spread over the options.</summary>
    Points = 4,

    /// <summary>Stars for every option (1 .. <see cref="Question.RatingMax"/>).</summary>
    Rating = 5,

    /// <summary>The options put in order; counted by the Borda count.</summary>
    Ranking = 6,

    /// <summary>A free text.</summary>
    Text = 7,

    /// <summary>A random draw: from the options, or among the people who join (<see cref="Question.DrawFromVoters"/>). The owner draws.</summary>
    Draw = 8,
}

/// <summary>A yes/no answer (the <see cref="Answer.Value"/> of a <see cref="QuestionKind.YesNo"/> question).</summary>
public enum YesNoAnswer
{
    No = 0,
    Yes = 1,
    Abstain = 2,
}

public sealed class User : SoftEntity
{
    /// <summary>The address to sign in with; unique, stored in lower case.</summary>
    public string Email { get; set; } = string.Empty;

    public string DisplayName { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public UserRole Role { get; set; } = UserRole.User;

    public bool IsActive { get; set; } = true;

    /// <summary>The IANA time zone dates are shown in.</summary>
    public string TimeZone { get; set; } = "Europe/Berlin";

    /// <summary>The language of the interface: en or de; empty = the language of the browser.</summary>
    public string Language { get; set; } = string.Empty;

    public int FailedLogins { get; set; }

    public DateTime? LockoutUntil { get; set; }

    public DateTime? LastLoginDate { get; set; }

    /// <summary>system, light or dark.</summary>
    public string Theme { get; set; } = "system";

    /// <summary>standard, paper, contrast or oled.</summary>
    public string Scheme { get; set; } = "standard";

    /// <summary>The person of MatIdentity (the claim <c>sub</c>) this account is linked with; null = a local account only.</summary>
    public string? ExternalSubject { get; set; }
}

/// <summary>A signed-in browser. The cookie carries the <see cref="Token"/>; the session lives in the database.</summary>
public sealed class UserSession : Entity
{
    public Guid Token { get; set; } = Guid.NewGuid();

    public long UserId { get; set; }

    public User? User { get; set; }

    public DateTime LastSeenDate { get; set; }

    public DateTime ExpiresDate { get; set; }

    public bool IsRevoked { get; set; }

    public string? UserAgent { get; set; }

    public string? IpAddress { get; set; }

    /// <summary>The ID token of a sign-in through MatIdentity (for the sign-out there); null for a local sign-in. A secret: never exported.</summary>
    public string? IdentityToken { get; set; }

    /// <summary>The session of MatIdentity (the claim <c>sid</c>) this session started with: the back-channel logout ends it by this.</summary>
    public string? IdentitySessionId { get; set; }
}

/// <summary>A poll: a title, a few settings and one or more questions, answered through an anonymous link (<c>/v/&lt;token&gt;</c>).</summary>
public sealed class Poll : SoftEntity
{
    public string Title { get; set; } = string.Empty;

    public string? Description { get; set; }

    public long OwnerId { get; set; }

    public User? Owner { get; set; }

    public PollStatus Status { get; set; } = PollStatus.Draft;

    /// <summary>The secret of the link; a new one ends every link that was given out.</summary>
    public Guid Token { get; set; } = Guid.NewGuid();

    public ResultVisibility Results { get; set; } = ResultVisibility.AfterVote;

    public VoterNames Names { get; set; } = VoterNames.Anonymous;

    /// <summary>A voter may change their ballot while the poll is open.</summary>
    public bool AllowChange { get; set; } = true;

    /// <summary>The poll closes by itself at this moment (UTC); null = only by hand.</summary>
    public DateTime? ClosesAt { get; set; }

    /// <summary>When it was opened last (UTC).</summary>
    public DateTime? OpenedAt { get; set; }

    /// <summary>When it was closed (UTC), by hand or by <see cref="ClosesAt"/>.</summary>
    public DateTime? ClosedAt { get; set; }

    /// <summary>Counts every change of the questions and every ballot: a page that holds an older number knows its results are old.</summary>
    public long Revision { get; set; }

    /// <summary>The header image (<see cref="PollImage"/>): null = none; else a number that changes with every new image (the address of the image carries it, so it can be cached for good).</summary>
    public long? HeaderImageVersion { get; set; }

    public ICollection<Question> Questions { get; set; } = [];
}

/// <summary>One question of a poll. What a kind needs beyond the text is in the few columns of its kind; the others are ignored.</summary>
public sealed class Question : Entity
{
    public long PollId { get; set; }

    public Poll? Poll { get; set; }

    /// <summary>The order in the poll, from 1.</summary>
    public int Position { get; set; }

    public QuestionKind Kind { get; set; } = QuestionKind.SingleChoice;

    public string Text { get; set; } = string.Empty;

    public string? Description { get; set; }

    /// <summary>A ballot is only taken with an answer to it.</summary>
    public bool Required { get; set; } = true;

    /// <summary>Each voter sees the options in another random order (against the advantage of the first place).</summary>
    public bool ShuffleOptions { get; set; }

    /// <summary>Yes/no: a third answer "abstain".</summary>
    public bool AllowAbstain { get; set; }

    /// <summary>Multiple choice: at most this many options (null = all).</summary>
    public int? MaxChoices { get; set; }

    /// <summary>Points: what every voter spreads over the options.</summary>
    public int PointsBudget { get; set; } = 10;

    /// <summary>Rating: the number of stars (3 .. 10).</summary>
    public int RatingMax { get; set; } = 5;

    /// <summary>Draw: the number of winners.</summary>
    public int DrawCount { get; set; } = 1;

    /// <summary>Draw: among the voters who join (they give a name), instead of among the options.</summary>
    public bool DrawFromVoters { get; set; }

    public ICollection<QuestionOption> Options { get; set; } = [];
}

/// <summary>One option of a question (a film, a game, a date ...).</summary>
public sealed class QuestionOption : Entity
{
    public long QuestionId { get; set; }

    public Question? Question { get; set; }

    public int Position { get; set; }

    public string Text { get; set; } = string.Empty;

    /// <summary>A line under the option (a year, a link, a short description).</summary>
    public string? Note { get; set; }
}

/// <summary>
/// The answers of one voter. The browser keeps the <see cref="Token"/> in a cookie, so it can change its ballot (if the poll allows it) and is not counted twice.
/// Nothing links a ballot to an account or an address.
/// </summary>
public sealed class Ballot : SoftEntity
{
    public long PollId { get; set; }

    public Poll? Poll { get; set; }

    public Guid Token { get; set; } = Guid.NewGuid();

    /// <summary>The name the voter typed (only when the poll asks for one, or to join a draw).</summary>
    public string? VoterName { get; set; }

    public ICollection<Answer> Answers { get; set; } = [];
}

/// <summary>
/// One answer of a ballot. A choice is a row per chosen option; points, stars and places are a row per option with <see cref="Value"/>; yes/no is
/// <see cref="Value"/> (<see cref="YesNoAnswer"/>); a text is <see cref="Text"/>; joining a draw is <see cref="Value"/> 1.
/// </summary>
public sealed class Answer : Entity
{
    public long BallotId { get; set; }

    public Ballot? Ballot { get; set; }

    public long QuestionId { get; set; }

    public Question? Question { get; set; }

    public long? OptionId { get; set; }

    public QuestionOption? Option { get; set; }

    public int? Value { get; set; }

    public string? Text { get; set; }
}

/// <summary>A random draw of a question: among its options, among the voters who joined, or among the options that tie for the first place.</summary>
public sealed class Draw : Entity
{
    public long QuestionId { get; set; }

    public Question? Question { get; set; }

    /// <summary>A draw that decides a tie of the results (not a question of the kind Draw).</summary>
    public bool IsTieBreak { get; set; }

    /// <summary>How many were in the pot.</summary>
    public int PoolSize { get; set; }

    public ICollection<DrawWinner> Winners { get; set; } = [];
}

/// <summary>One winner of a draw, in the order they were drawn. The label is kept as it was, so a later change of an option or a name does not change the past.</summary>
public sealed class DrawWinner : Entity
{
    public long DrawId { get; set; }

    public Draw? Draw { get; set; }

    public int Position { get; set; }

    public long? OptionId { get; set; }

    public long? BallotId { get; set; }

    public string Label { get; set; } = string.Empty;
}

/// <summary>
/// The voter roll of a secret ballot (<see cref="VoterNames.Secret"/>): the names of everybody who voted, one row per poll, kept sorted. On purpose there is no row
/// per name, no time per name and no order of arrival: nothing links a name to a ballot. A name is added in the same transaction as a new ballot.
/// </summary>
public sealed class VoterRoll : Entity
{
    public long PollId { get; set; }

    public Poll? Poll { get; set; }

    /// <summary>The names, sorted alphabetically (a name given twice is listed twice).</summary>
    public List<string> Names { get; set; } = [];
}

/// <summary>
/// The header image of a poll, shown above its title on the pages of the link and in the presentation. A table of its own, so that no query of a poll carries the
/// bytes. Only PNG, JPEG and WebP, judged by their content (never by the name or the type the browser sent).
/// </summary>
public sealed class PollImage : Entity
{
    public long PollId { get; set; }

    public Poll? Poll { get; set; }

    /// <summary>image/png, image/jpeg or image/webp.</summary>
    public string ContentType { get; set; } = string.Empty;

    public byte[] Data { get; set; } = [];
}

/// <summary>The few settings of the whole installation (one row, Id 1).</summary>
public sealed class SystemSetting : Entity
{
    /// <summary>Whether anyone may create an account. Closed until an administrator opens it (Administration → System): the first account of an installation can always
    /// sign up (it becomes the administrator), after it the administrators create the accounts.</summary>
    public bool RegistrationOpen { get; set; }

    /// <summary>The address the app is reached at from outside (for the links in mails); empty = the address of the request.</summary>
    public string? PublicUrl { get; set; }
}
