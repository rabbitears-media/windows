using System.Globalization;

namespace RabbitEars.Core.Format;

public static class Words
{
    /// <summary>What joins the parts of a subline, with a space on each side.</summary>
    public const string Separator = " · ";

    /// <summary>The parts that exist (not null or empty) joined by <see cref="Separator"/>; a missing part leaves no separator behind.</summary>
    public static string Join(params string?[] parts) => string.Join(Separator, parts.Where(p => !string.IsNullOrEmpty(p)));

    /// <summary>Names as a list: "Action, Drama"; missing and empty ones left out.</summary>
    public static string List(IEnumerable<string?> names) => string.Join(", ", names.Where(n => !string.IsNullOrEmpty(n)));

    /// <summary>"1 season", "3 seasons" (<paramref name="many"/> defaults to <paramref name="one"/> plus s); the number has no thousands separator.</summary>
    public static string Count(int count, string one, string? many = null) =>
        $"{count.ToString(CultureInfo.InvariantCulture)} {(count == 1 ? one : many ?? one + "s")}";

    /// <summary>
    /// A name's possessive as every client forms it, the name kept as given: "Ada’s", "Chris’",
    /// "JAMES’", a name already ending in ’ or ' as it is, and "" for "". Only a final s or S takes
    /// ’ alone: an accented s, a combining mark or a sigma takes ’s.
    /// </summary>
    public static string Possessive(string name) => name.Length == 0 ? "" : name[^1] switch
    {
        '’' or '\'' => name,
        's' or 'S' => name + "’",
        _ => name + "’s",
    };

    /// <summary>How a sentence names a household: its own name, else its owner's possessive and "household", else "your household".</summary>
    public static string HouseholdLabel(string? name, string? owner) =>
        name ?? $"{(owner is null ? "your" : Possessive(owner))} household";
}
