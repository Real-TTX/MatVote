using MatVote.Data;
using MatVote.Services.Polls;

namespace MatVote.Services;

/// <summary>What the menu shows: how many polls the person has by state, and the ones they changed last.</summary>
public sealed class MenuModel
{
    public IReadOnlyList<(long Id, string Title, PollStatus Status)> Recent { get; init; } = [];

    public PollCounts Counts { get; init; } = new(0, 0, 0, 0);
}

/// <summary>One menu of the switcher at the foot of the menu.</summary>
public sealed record MenuArea(string Id, string Title, string Icon);

public sealed class MenuService(AppDbContext db, CurrentUser me)
{
    private MenuModel? _model;

    /// <summary>The menus of the switcher: the polls, the settings of the person and, for an administrator, the administration.</summary>
    public static IReadOnlyList<MenuArea> Areas(bool admin)
    {
        var list = new List<MenuArea>
        {
            new("polls", Localization.Text.T("Shell.Area.Polls"), "ballot"),
            new("settings", Localization.Text.T("Settings.Title"), "settings"),
        };
        if (admin)
        {
            list.Add(new MenuArea("admin", Localization.Text.T("Admin.Title"), "shield"));
        }

        return list;
    }

    /// <summary>The menu a page belongs to, by its address.</summary>
    public static string AreaOf(string? path)
    {
        path ??= "/";
        bool Under(string prefix) => path.Equals(prefix, StringComparison.OrdinalIgnoreCase) || path.StartsWith(prefix + "/", StringComparison.OrdinalIgnoreCase);
        if (Under("/Admin"))
        {
            return "admin";
        }

        return Under("/Account") ? "settings" : "polls";
    }

    public async Task<MenuModel> GetAsync()
    {
        if (_model is not null)
        {
            return _model;
        }

        var userId = me.RequiredId;
        _model = new MenuModel
        {
            Recent = await PollService.RecentAsync(db, userId, 6),
            Counts = await PollService.CountsAsync(db, userId),
        };
        return _model;
    }
}
