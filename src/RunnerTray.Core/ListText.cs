using System.Text;

namespace RunnerTray;

/// <summary>
/// A list as one line of text for a Settings box: entries separated by commas or semicolons. An entry
/// that has a comma, a semicolon or a double quote is written in double quotes ("Build, test"), with a
/// double quote inside written twice. So every entry, for example any workflow name, comes back the same.
/// </summary>
public static class ListText
{
    /// <summary>The entries as text, for example <c>api, "web/Build, test"</c>.</summary>
    public static string Format(IEnumerable<string> entries) =>
        string.Join(", ", entries.Select(e => e.AsSpan().IndexOfAny(Special) >= 0 ? $"\"{e.Replace("\"", "\"\"", StringComparison.Ordinal)}\"" : e));

    private static readonly System.Buffers.SearchValues<char> Special = System.Buffers.SearchValues.Create(",;\"");

    /// <summary>
    /// Reads text from <see cref="Format"/> or typed by the user. Commas and semicolons outside quotes
    /// separate entries. Entries are trimmed; empty entries are left out. A quote that is not closed ends at
    /// the end of the text.
    /// </summary>
    public static List<string> Parse(string? text)
    {
        var entries = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        var s = text ?? "";
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < s.Length && s[i + 1] == '"')
                {
                    current.Append('"');
                    i++;
                }
                else if (c == '"')
                {
                    quoted = false;
                }
                else
                {
                    current.Append(c);
                }
            }
            else if (c == '"')
            {
                quoted = true;
            }
            else if (c is ',' or ';' or '\r' or '\n')
            {
                Add(entries, current);
            }
            else
            {
                current.Append(c);
            }
        }

        Add(entries, current);
        return entries;
    }

    private static void Add(List<string> entries, StringBuilder current)
    {
        var entry = current.ToString().Trim();
        if (entry.Length > 0)
        {
            entries.Add(entry);
        }

        current.Clear();
    }
}
