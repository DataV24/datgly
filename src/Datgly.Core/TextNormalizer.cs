using System.Globalization;
using System.Text;

namespace Datgly.Core;

/// <summary>Lowercasing, accent removal and keyword extraction shared by search and grouping.</summary>
public static class TextNormalizer
{
    public const int MinWordLength = 4;
    public const int PrefixLength = 6;

    // Only words of 4+ letters matter, so shorter stop words are left out. Compared after accent removal.
    private static readonly HashSet<string> StopWords = new(StringComparer.Ordinal)
    {
        // English
        "about", "above", "after", "again", "also", "because", "been", "before", "being", "below", "between",
        "both", "cannot", "could", "does", "doing", "done", "down", "during", "each", "even", "every", "from",
        "further", "have", "having", "here", "into", "just", "like", "many", "more", "most", "much", "must",
        "need", "only", "onto", "other", "over", "same", "should", "some", "such", "than", "that", "their",
        "them", "then", "there", "these", "they", "this", "those", "through", "under", "until", "upon", "very",
        "want", "were", "what", "when", "where", "which", "while", "will", "with", "within", "without",
        "would", "your", "yours",
        // Spanish
        "ahora", "algo", "alguna", "alguno", "algunos", "ante", "antes", "aqui", "cada", "como", "con", "contra",
        "cual", "cuales", "cuando", "desde", "donde", "durante", "ella", "ellas", "ellos", "entre", "esas",
        "esos", "esta", "estaba", "estado", "estan", "estar", "estas", "este", "esto", "estos", "habia", "hace",
        "hacer", "hasta", "luego", "mientras", "misma", "mismo", "mucho", "muchos", "nada", "nosotros", "nunca",
        "otra", "otras", "otro", "otros", "para", "pero", "poco", "porque", "puede", "pueden", "sido", "siempre",
        "sino", "sobre", "solo", "tambien", "tanto", "tener", "tiene", "tienen", "toda", "todas", "todo",
        "todos", "usted", "ustedes",
    };

    // Accented letter -> base letter, for Latin (including Vietnamese), Greek and Cyrillic. Generated from what
    // string.Normalize(FormD) did before, so search gives the same results without ICU (InvariantGlobalization).
    private static readonly (string Accented, char Base)[] AccentTable =
    [
        ("ÀÁÂÃÄÅĀĂĄǍǞǠǺȀȂȦḀẠẢẤẦẨẪẬẮẰẲẴẶ", 'A'),
        ("ḂḄḆ", 'B'),
        ("ÇĆĈĊČḈ", 'C'),
        ("ĎḊḌḎḐḒ", 'D'),
        ("ÈÉÊËĒĔĖĘĚȄȆȨḔḖḘḚḜẸẺẼẾỀỂỄỆ", 'E'),
        ("Ḟ", 'F'),
        ("ĜĞĠĢǦǴḠ", 'G'),
        ("ĤȞḢḤḦḨḪ", 'H'),
        ("ÌÍÎÏĨĪĬĮİǏȈȊḬḮỈỊ", 'I'),
        ("Ĵ", 'J'),
        ("ĶǨḰḲḴ", 'K'),
        ("ĹĻĽḶḸḺḼ", 'L'),
        ("ḾṀṂ", 'M'),
        ("ÑŃŅŇǸṄṆṈṊ", 'N'),
        ("ÒÓÔÕÖŌŎŐƠǑǪǬȌȎȪȬȮȰṌṎṐṒỌỎỐỒỔỖỘỚỜỞỠỢ", 'O'),
        ("ṔṖ", 'P'),
        ("ŔŖŘȐȒṘṚṜṞ", 'R'),
        ("ŚŜŞŠȘṠṢṤṦṨ", 'S'),
        ("ŢŤȚṪṬṮṰ", 'T'),
        ("ÙÚÛÜŨŪŬŮŰŲƯǓǕǗǙǛȔȖṲṴṶṸṺỤỦỨỪỬỮỰ", 'U'),
        ("ṼṾ", 'V'),
        ("ŴẀẂẄẆẈ", 'W'),
        ("ẊẌ", 'X'),
        ("ÝŶŸȲẎỲỴỶỸ", 'Y'),
        ("ŹŻŽẐẒẔ", 'Z'),
        ("àáâãäåāăąǎǟǡǻȁȃȧḁạảấầẩẫậắằẳẵặ", 'a'),
        ("ḃḅḇ", 'b'),
        ("çćĉċčḉ", 'c'),
        ("ďḋḍḏḑḓ", 'd'),
        ("èéêëēĕėęěȅȇȩḕḗḙḛḝẹẻẽếềểễệ", 'e'),
        ("ḟ", 'f'),
        ("ĝğġģǧǵḡ", 'g'),
        ("ĥȟḣḥḧḩḫẖ", 'h'),
        ("ìíîïĩīĭįǐȉȋḭḯỉị", 'i'),
        ("ĵǰ", 'j'),
        ("ķǩḱḳḵ", 'k'),
        ("ĺļľḷḹḻḽ", 'l'),
        ("ḿṁṃ", 'm'),
        ("ñńņňǹṅṇṉṋ", 'n'),
        ("òóôõöōŏőơǒǫǭȍȏȫȭȯȱṍṏṑṓọỏốồổỗộớờởỡợ", 'o'),
        ("ṕṗ", 'p'),
        ("ŕŗřȑȓṙṛṝṟ", 'r'),
        ("śŝşšșṡṣṥṧṩ", 's'),
        ("ţťțṫṭṯṱẗ", 't'),
        ("ùúûüũūŭůűųưǔǖǘǚǜȕȗṳṵṷṹṻụủứừửữự", 'u'),
        ("ṽṿ", 'v'),
        ("ŵẁẃẅẇẉẘ", 'w'),
        ("ẋẍ", 'x'),
        ("ýÿŷȳẏẙỳỵỷỹ", 'y'),
        ("źżžẑẓẕ", 'z'),
        ("ǢǼ", 'Æ'),
        ("Ǿ", 'Ø'),
        ("ǣǽ", 'æ'),
        ("ǿ", 'ø'),
        ("ẛ", 'ſ'),
        ("Ǯ", 'Ʒ'),
        ("ǯ", 'ʒ'),
        ("Ά", 'Α'),
        ("Έ", 'Ε'),
        ("Ή", 'Η'),
        ("ΊΪ", 'Ι'),
        ("Ό", 'Ο'),
        ("ΎΫ", 'Υ'),
        ("Ώ", 'Ω'),
        ("ά", 'α'),
        ("έ", 'ε'),
        ("ή", 'η'),
        ("ΐίϊ", 'ι'),
        ("ό", 'ο'),
        ("ΰϋύ", 'υ'),
        ("ώ", 'ω'),
        ("ϓϔ", 'ϒ'),
        ("Ї", 'І'),
        ("ӐӒ", 'А'),
        ("Ѓ", 'Г'),
        ("ЀЁӖ", 'Е'),
        ("ӁӜ", 'Ж'),
        ("Ӟ", 'З'),
        ("ЍЙӢӤ", 'И'),
        ("Ќ", 'К'),
        ("Ӧ", 'О'),
        ("ЎӮӰӲ", 'У'),
        ("Ӵ", 'Ч'),
        ("Ӹ", 'Ы'),
        ("Ӭ", 'Э'),
        ("ӑӓ", 'а'),
        ("ѓ", 'г'),
        ("ѐёӗ", 'е'),
        ("ӂӝ", 'ж'),
        ("ӟ", 'з'),
        ("йѝӣӥ", 'и'),
        ("ќ", 'к'),
        ("ӧ", 'о'),
        ("ўӯӱӳ", 'у'),
        ("ӵ", 'ч'),
        ("ӹ", 'ы'),
        ("ӭ", 'э'),
        ("ї", 'і'),
        ("Ѷ", 'Ѵ'),
        ("ѷ", 'ѵ'),
        ("Ӛ", 'Ә'),
        ("ӛ", 'ә'),
        ("Ӫ", 'Ө'),
        ("ӫ", 'ө'),
    ];

    private static readonly Dictionary<char, char> BaseLetters = AccentTable
        .SelectMany(e => e.Accented.Select(c => (c, e.Base)))
        .ToDictionary(x => x.c, x => x.Base);

    /// <summary>Accented letters become their base letter; combining accents (already decomposed text) go.</summary>
    public static string RemoveAccents(string text)
    {
        var sb = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            sb.Append(BaseLetters.TryGetValue(c, out var b) ? b : c);
        }
        return sb.ToString();
    }

    /// <summary>Lowercase, no accents, whitespace collapsed. Used to group equal attempts.</summary>
    public static string Normalize(string text) =>
        string.Join(' ', RemoveAccents(text.ToLowerInvariant()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Distinct 6-letter prefixes of the useful words (4+ letters, not stop words), the common technical ones in English.</summary>
    public static HashSet<string> Keywords(string? text)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (string.IsNullOrWhiteSpace(text))
            return result;

        var clean = RemoveAccents(text.ToLowerInvariant());
        var start = -1;
        for (var i = 0; i <= clean.Length; i++)
        {
            var isWordChar = i < clean.Length && char.IsLetterOrDigit(clean[i]);
            if (isWordChar && start < 0)
                start = i;
            else if (!isWordChar && start >= 0)
            {
                var word = clean[start..i];
                if (word.Length >= MinWordLength && !StopWords.Contains(word) && !word.All(char.IsDigit))
                {
                    word = TechnicalTerms.For(word);
                    result.Add(word.Length > PrefixLength ? word[..PrefixLength] : word);
                }
                start = -1;
            }
        }
        return result;
    }
}
