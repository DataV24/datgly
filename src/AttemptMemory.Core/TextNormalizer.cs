using System.Globalization;
using System.Text;

namespace AttemptMemory.Core;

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

    public static string RemoveAccents(string text)
    {
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Lowercase, no accents, whitespace collapsed. Used to group equal attempts.</summary>
    public static string Normalize(string text) =>
        string.Join(' ', RemoveAccents(text.ToLowerInvariant()).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Distinct 6-letter prefixes of the useful words (4+ letters, not stop words).</summary>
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
                    result.Add(word.Length > PrefixLength ? word[..PrefixLength] : word);
                start = -1;
            }
        }
        return result;
    }
}
