using System.Globalization;

namespace RabbitEars.Core.Settings;

/// <summary>A track language code as Settings names it.</summary>
internal static class Languages
{
    // shortcut: names come from the OS's ICU data; under InvariantGlobalization every name falls back to its code.
    public static string Name(string code)
    {
        try
        {
            var culture = CultureInfo.GetCultureInfo(code);
            if (!culture.EnglishName.StartsWith("Unknown", StringComparison.Ordinal) && culture.EnglishName != code) return culture.EnglishName;
        }
        catch (CultureNotFoundException)
        {
        }
        return code.ToUpperInvariant();
    }
}
