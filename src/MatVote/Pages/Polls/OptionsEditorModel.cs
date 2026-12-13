using System.Globalization;
using MatVote.Services.Polls;

namespace MatVote.Pages.Polls;

/// <summary>
/// The editor of the options (partial <c>_OptionsEditor</c>, on the creation of a poll and in the question editor): the rows (each keeps its id, so its votes stay),
/// the error of the options, the box to paste many at once (<paramref name="BulkName"/> is its field: <c>OptionsBulk</c> or <c>OptionsText</c>), and a hint under the rows.
/// </summary>
public sealed record OptionsEditorModel(IReadOnlyList<OptionInput> Rows, string? Error, string? Bulk, string? Hint, string BulkName = "OptionsBulk", string? BulkError = null)
{
    /// <summary>The paste box is open when it holds something or has an error (otherwise it waits folded).</summary>
    public bool BulkOpen => !string.IsNullOrWhiteSpace(Bulk) || BulkError is not null;

    /// <summary>
    /// The options as the form posted them: the rows in their order (empty ones left out, an id only when it is a number), then the lines of the paste box.
    /// </summary>
    public static List<OptionInput> Posted(IReadOnlyList<string> ids, IReadOnlyList<string> texts, IReadOnlyList<string> notes, string? bulk)
    {
        var list = new List<OptionInput>();
        for (var i = 0; i < texts.Count; i++)
        {
            var id = i < ids.Count && long.TryParse(ids[i], NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : (long?)null;
            var note = i < notes.Count ? notes[i] : null;
            if (!string.IsNullOrWhiteSpace(texts[i]))
            {
                list.Add(new OptionInput(id, texts[i], note));
            }
        }

        list.AddRange((bulk ?? string.Empty).Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(line => new OptionInput(null, line, null)));
        return list;
    }

    /// <summary>The rows with empty ones at the end, so that options can be added without the script: at least <paramref name="least"/>, and one empty more than filled.</summary>
    public static List<OptionInput> Padded(IEnumerable<OptionInput> rows, int least = 2)
    {
        var list = rows.ToList();
        var count = Math.Max(least, list.Count + 1);
        while (list.Count < count)
        {
            list.Add(new OptionInput(null, string.Empty, null));
        }

        return list;
    }
}
