namespace RabbitEars.Core.Format;

// The ISO 639-1 and 639-2 (B and T) codes of the languages a library's files commonly carry; no
// platform language database is relied on, which a console or trimmed app may lack.
internal static class Languages
{
    public static readonly Dictionary<string, string> Names = Build(
        ("English", "en eng"), ("French", "fr fre fra"), ("German", "de ger deu"), ("Spanish", "es spa"),
        ("Italian", "it ita"), ("Portuguese", "pt por"), ("Dutch", "nl dut nld"), ("Russian", "ru rus"),
        ("Japanese", "ja jpn"), ("Korean", "ko kor"), ("Chinese", "zh chi zho cmn yue"), ("Arabic", "ar ara"),
        ("Hindi", "hi hin"), ("Bengali", "bn ben"), ("Tamil", "ta tam"), ("Telugu", "te tel"),
        ("Urdu", "ur urd"), ("Persian", "fa per fas"), ("Hebrew", "he heb"), ("Turkish", "tr tur"),
        ("Greek", "el gre ell"), ("Swedish", "sv swe"), ("Norwegian", "no nor nb nob nn nno"), ("Danish", "da dan"),
        ("Finnish", "fi fin"), ("Icelandic", "is ice isl"), ("Polish", "pl pol"), ("Czech", "cs cze ces"),
        ("Slovak", "sk slo slk"), ("Slovenian", "sl slv"), ("Hungarian", "hu hun"), ("Romanian", "ro rum ron"),
        ("Bulgarian", "bg bul"), ("Serbian", "sr srp"), ("Croatian", "hr hrv"), ("Bosnian", "bs bos"),
        ("Macedonian", "mk mac mkd"), ("Albanian", "sq alb sqi"), ("Ukrainian", "uk ukr"), ("Belarusian", "be bel"),
        ("Lithuanian", "lt lit"), ("Latvian", "lv lav"), ("Estonian", "et est"), ("Thai", "th tha"),
        ("Vietnamese", "vi vie"), ("Indonesian", "id ind"), ("Malay", "ms may msa"), ("Filipino", "fil tl tgl"),
        ("Catalan", "ca cat"), ("Basque", "eu baq eus"), ("Galician", "gl glg"), ("Welsh", "cy wel cym"),
        ("Irish", "ga gle"), ("Afrikaans", "af afr"), ("Latin", "la lat"), ("Armenian", "hy arm hye"),
        ("Georgian", "ka geo kat"), ("Kazakh", "kk kaz"), ("Mongolian", "mn mon"), ("Nepali", "ne nep"),
        ("Sinhala", "si sin"), ("Swahili", "sw swa"), ("Malayalam", "ml mal"), ("Kannada", "kn kan"),
        ("Marathi", "mr mar"), ("Gujarati", "gu guj"), ("Punjabi", "pa pan"));

    private static Dictionary<string, string> Build(params (string Name, string Codes)[] languages) =>
        languages.SelectMany(l => l.Codes.Split(' ').Select(code => (code, l.Name))).ToDictionary(p => p.code, p => p.Name);
}
