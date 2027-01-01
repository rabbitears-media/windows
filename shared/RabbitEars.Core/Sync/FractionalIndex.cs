namespace RabbitEars.Core.Sync;

/// <summary>An entry rank that cannot be made, as for a stored rank that is no fractional index.</summary>
public sealed class FractionalIndexException(string message) : Exception(message);

/// <summary>
/// rocicorp/fractional-indexing's generateKeyBetween with its default alphabets, as the server's Go
/// port (roci.dev/fracdex) returns it: the same inputs give the same keys. Digits ascend in byte
/// order, so keys sort correctly under SQLite's BINARY collation.
/// </summary>
internal static class FractionalIndex
{
    private const string Digits = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    // Integer-part heads: A-Z give lengths 27...2, a-z give lengths 2...27.
    private const string Heads = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz";

    private static readonly string SmallestInteger = Heads[0] + new string(Digits[0], Heads.Length / 2);

    /// <summary>A key sorting after lower and before upper; null for an end with nothing beyond it.</summary>
    public static string Key(string? lower, string? upper)
    {
        if (lower is not null) Validate(lower);
        if (upper is not null) Validate(upper);
        // Upstream accepts either order and swaps.
        if (lower is not null && upper is not null && string.CompareOrdinal(lower, upper) >= 0 && lower != upper) (lower, upper) = (upper, lower);
        return Between(lower, upper);
    }

    /// <summary>count keys in order between lower and upper.</summary>
    public static List<string> Keys(string? lower, string? upper, int count)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0) return [];
        if (count == 1) return [Key(lower, upper)];
        if (upper is null)
        {
            var mid = Key(lower, upper);
            var result = new List<string> { mid };
            for (var i = 1; i < count; i++) result.Add(mid = Key(mid, upper));
            return result;
        }
        if (lower is null)
        {
            var mid = Key(lower, upper);
            var result = new List<string> { mid };
            for (var i = 1; i < count; i++) result.Add(mid = Key(lower, mid));
            result.Reverse();
            return result;
        }
        var half = count / 2;
        var pivot = Key(lower, upper);
        return [.. Keys(lower, pivot, half), pivot, .. Keys(pivot, upper, count - half - 1)];
    }

    private static string Between(string? lower, string? upper)
    {
        if (lower is null)
        {
            if (upper is null) return Heads[26].ToString() + Digits[0];
            var ib = IntegerPart(upper);
            if (ib == SmallestInteger) return ib + Midpoint("", upper[ib.Length..]);
            if (string.CompareOrdinal(ib, upper) < 0) return ib;
            return Decrement(ib) ?? throw new FractionalIndexException("Ranks are exhausted.");
        }
        if (upper is null)
        {
            var ia = IntegerPart(lower);
            return Increment(ia) ?? ia + Midpoint(lower[ia.Length..], null);
        }
        var low = IntegerPart(lower);
        var high = IntegerPart(upper);
        if (low == high) return low + Midpoint(lower[low.Length..], upper[high.Length..]);
        var index = Increment(low) ?? throw new FractionalIndexException("Ranks are exhausted.");
        return string.CompareOrdinal(index, upper) < 0 ? index : low + Midpoint(lower[low.Length..], null);
    }

    // lower may be empty and upper is null or non-empty; neither may end in the zero digit.
    private static string Midpoint(string lower, string? upper)
    {
        var zero = Digits[0];
        if (upper is not null && string.CompareOrdinal(lower, upper) >= 0) throw new FractionalIndexException($"{lower} is not before {upper}.");
        if (lower.EndsWith(zero) || upper?.EndsWith(zero) == true) throw new FractionalIndexException("A rank ends in a zero.");
        if (upper is { Length: > 0 })
        {
            var common = 0;
            while (common < upper.Length && (common < lower.Length ? lower[common] : zero) == upper[common]) common++;
            if (common > 0) return upper[..common] + Midpoint(lower.Length > common ? lower[common..] : "", upper[common..]);
        }
        var digitA = lower.Length > 0 ? Digits.IndexOf(lower[0]) : 0;
        var digitB = upper is null ? Digits.Length : Digits.IndexOf(upper[0]);
        // JS Math.round of the half-integers that arise here.
        if (digitB - digitA > 1) return Digits[(digitA + digitB + 1) / 2].ToString();
        if (upper is { Length: > 1 }) return upper[0].ToString();
        return Digits[digitA] + Midpoint(lower.Length > 0 ? lower[1..] : "", null);
    }

    private static int IntegerLength(char head)
    {
        var index = Heads.IndexOf(head);
        if (index < 0) throw new FractionalIndexException($"{head} is not a rank head.");
        var half = Heads.Length / 2;
        return index < half ? half - index + 1 : index - half + 2;
    }

    private static string IntegerPart(string key)
    {
        var length = IntegerLength(key[0]);
        return length <= key.Length ? key[..length] : throw new FractionalIndexException($"{key} is not a rank.");
    }

    private static void Validate(string key)
    {
        if (key.Length == 0 || key == SmallestInteger || key.Skip(1).Any(c => !Digits.Contains(c))) throw new FractionalIndexException($"{key} is not a rank.");
        if (key.Length > IntegerPart(key).Length && key[^1] == Digits[0]) throw new FractionalIndexException($"{key} is not a rank.");
    }

    // Null when the integer is the largest.
    private static string? Increment(string integer) => Step(integer, 1, Digits[0], Digits.Length);

    // Null when the integer is the smallest.
    private static string? Decrement(string integer) => Step(integer, -1, Digits[^1], -1);

    private static string? Step(string integer, int delta, char carry, int limit)
    {
        var trailing = "";
        for (var index = integer.Length - 1; index >= 1; index--)
        {
            var value = Digits.IndexOf(integer[index]) + delta;
            if (value == limit) trailing = carry + trailing;
            else return integer[0] + integer[1..index] + Digits[value] + trailing;
        }
        var next = Heads.IndexOf(integer[0]) + delta;
        if (next < 0 || next >= Heads.Length) return null;
        var head = Heads[next];
        var grown = IntegerLength(head) - IntegerLength(integer[0]);
        return grown > 0 ? head + trailing + carry : grown < 0 ? head + trailing[1..] : head + trailing;
    }
}
