using System.Text;

namespace RabbitEars.Core.Sync;

internal static class OrderBy
{
    /// <summary>
    /// An ORDER BY list run backwards: every term flips but an `… IS NULL` one, so the rows lacking
    /// that value stay last. Each list ends on an id, so the reversal is whole and pages as the
    /// forward order does.
    /// </summary>
    internal static string Reversed(string order)
    {
        var terms = new List<string>();
        var term = new StringBuilder();
        var depth = 0;
        foreach (var c in order)
        {
            if (c == ',' && depth == 0)
            {
                terms.Add(term.ToString());
                term.Clear();
                continue;
            }
            depth += c == '(' ? 1 : c == ')' ? -1 : 0;
            term.Append(c);
        }
        terms.Add(term.ToString());
        return string.Join(", ", terms.Select(t =>
        {
            t = t.Trim();
            return t.EndsWith(" IS NULL", StringComparison.Ordinal) ? t : t.EndsWith(" DESC", StringComparison.Ordinal) ? t[..^5] : t + " DESC";
        }));
    }
}
