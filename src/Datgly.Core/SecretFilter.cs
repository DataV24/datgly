using System.Text.RegularExpressions;

namespace Datgly.Core;

/// <summary>Rejects records that look like they hold secrets and hides the user's home folder.</summary>
/// <remarks>
/// <see cref="Check"/> runs on every record that is logged, published or fetched and only uses rules with a fixed,
/// well-known shape (token prefixes, connection-string keys, PEM headers), so it almost never fires on normal text.
/// <see cref="CheckForPublish"/> adds an entropy check before records leave the machine, for keys with no known prefix.
/// </remarks>
public static partial class SecretFilter
{
    /// <summary>Shannon entropy (bits per character) from which a value counts as random. gitleaks uses 3.5 for generic keys.</summary>
    public const double AssignmentEntropy = 3.5;
    public const double TokenEntropy = 4.0;
    public const int MinAssignmentLength = 16;
    public const int MinTokenLength = 32;

    // Token prefixes are case-sensitive and must start a word, so "task-..." or "the bearer of" are not flagged.
    // Shapes follow the gitleaks default rules.
    private static readonly (Regex Pattern, string Kind)[] Rules =
    [
        (new(@"(?i:\b(?:password|passwd|pwd)=)"), "password="),
        (new(@"(?i:\b(?:AccountKey|SharedAccessKey|SharedAccessSignature)=)"), "Azure key"),
        (new(@"[?&]sig=[A-Za-z0-9%+/=]{20,}"), "Azure SAS signature"),
        (new(@"(?<![A-Za-z0-9])Bearer [A-Za-z0-9]"), "Bearer"),
        (new(@"-----BEGIN"), "-----BEGIN"),
        (new(@"(?<![A-Za-z0-9])(?:ghp|github_pat)_[A-Za-z0-9]"), "GitHub token"),
        (new(@"(?<![A-Za-z0-9])(?:gho|ghu|ghs|ghr)_[A-Za-z0-9]{20,}"), "GitHub token"),
        (new(@"(?<![A-Za-z0-9])glpat-[A-Za-z0-9_\-]{20,}"), "GitLab token"),
        (new(@"(?<![A-Za-z0-9])npm_[A-Za-z0-9]{36}"), "npm token"),
        (new(@"(?<![A-Za-z0-9])pypi-AgEIcHlwaS5vcmc[A-Za-z0-9_\-]{20,}"), "PyPI token"),
        (new(@"(?<![A-Za-z0-9])sk-[A-Za-z0-9_\-]{20,}"), "sk- key"),
        (new(@"(?<![A-Za-z0-9])(?:sk|rk)_(?:live|test)_[A-Za-z0-9]{10,}"), "Stripe key"),
        (new(@"(?<![A-Za-z0-9])whsec_[A-Za-z0-9]{20,}"), "Stripe webhook secret"),
        (new(@"(?<![A-Za-z0-9])xox[abposr]-[A-Za-z0-9\-]{10,}"), "Slack token"),
        (new(@"hooks\.slack\.com/(?:services|workflows)/[A-Za-z0-9/_\-]{20,}"), "Slack webhook"),
        (new(@"(?<![A-Za-z0-9])AIza[0-9A-Za-z_\-]{35}"), "Google API key"),
        (new(@"(?<![A-Za-z0-9])(?:AKIA|ASIA)[A-Z0-9]{12,}"), "AWS key"),
        (new(@"(?<![A-Za-z0-9])hf_[A-Za-z0-9]{30,}"), "Hugging Face token"),
        (new(@"(?<![A-Za-z0-9])SG\.[A-Za-z0-9_\-]{20,}\.[A-Za-z0-9_\-]{20,}"), "SendGrid key"),
        (new(@"(?<![A-Za-z0-9])shp(?:at|ca|pa|ss)_[a-fA-F0-9]{32}"), "Shopify token"),
        (new(@"(?<![A-Za-z0-9])dop_v1_[a-f0-9]{64}"), "DigitalOcean token"),
        (new(@"(?<![A-Za-z0-9_\-])eyJ[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}\.[A-Za-z0-9_\-]{10,}"), "JWT"),
        // scheme://user:password@host. Placeholders such as ***, <password> or ${PASSWORD} are allowed.
        (new(@"\b[A-Za-z][A-Za-z0-9+.\-]*://[^\s/:@]+:(?!(?:\*+|<[^>@\s]*>|\$\{[^}@\s]*\}|\$[A-Za-z_]\w*)@)[^\s/@]+@"), "user:password@ in a URL"),
    ];

    // api_key = "...", "client_secret": "...", token: ... The value is then judged by its entropy.
    [GeneratedRegex(@"(?i)\b[\w.\-]*(?:api[_\-.]?key|secret|token|access[_\-.]?key|auth[_\-.]?key|credential|private[_\-.]?key)[\w.\-]*[""']?\s*(?:=|:|=>)\s*[""']?(?<value>[A-Za-z0-9_\-+/=.~]{16,})")]
    private static partial Regex AssignmentPattern();

    // A long run of key-like characters. Integrity hashes (sha512-...) are skipped.
    [GeneratedRegex(@"(?<![A-Za-z0-9_\-+/=])(?!sha(?:1|256|384|512)-)(?<value>[A-Za-z0-9_\-+/=]{32,})(?![A-Za-z0-9_\-+/=])")]
    private static partial Regex TokenPattern();

    [GeneratedRegex(@"^(?:[0-9a-fA-F]+|[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12})$")]
    private static partial Regex HexOrGuid();

    /// <summary>Throws if any text field contains something that looks like a secret. The secret itself is never echoed.</summary>
    public static void Check(AttemptRecord record) => Check(record, highEntropy: false);

    /// <summary>
    /// <see cref="Check"/> plus random-looking values: keys assigned to names like api_key or secret, and long
    /// tokens that mix upper case, lower case and digits. Used before records leave the machine.
    /// </summary>
    public static void CheckForPublish(AttemptRecord record) => Check(record, highEntropy: true);

    private static void Check(AttemptRecord record, bool highEntropy)
    {
        foreach (var (field, value) in Texts(record))
        {
            var kind = Find(value) ?? (highEntropy ? FindRandom(value) : null);
            if (kind is not null)
                throw new AttemptValidationException(
                    $"rejected: {field} looks like it contains a secret ({kind}). Remove it and log again.");
        }
    }

    // Not secrets by themselves, but they describe a private network, a computer or where a secret is.
    private static readonly (Regex Pattern, string Kind)[] SensitiveRules =
    [
        (new(@"(?i)\b[a-z][a-z0-9+.\-]*://(?:[^\s/@]+@)?(?:10(?:\.\d{1,3}){3}|192\.168(?:\.\d{1,3}){2}|172\.(?:1[6-9]|2\d|3[01])(?:\.\d{1,3}){2}|(?!localhost\b)[a-z0-9\-]+(?=[:/\s]|$)|[a-z0-9.\-]+\.(?:local|internal|intranet|corp|lan|home)\b)"), "internal address"),
        (new(@"(?<![\\\w:])\\\\[\w.\-]+\\\w"), "network share"),
        (new(@"(?i)(?:\b[a-z]:[\\/]users[\\/]|(?<![\w.])/(?:home|Users)/)(?!public\b)[\w.\-]+"), "home folder"),
        (new(@"(?i)(?<![\w])(?:id_(?:rsa|dsa|ecdsa|ed25519)\b|[\w.\-]*\.(?:pem|pfx|p12|key|kdbx|ppk)\b|\.env(?:\.[\w\-]+)?\b|\.npmrc\b|\.pgpass\b)"), "file that usually holds a secret"),
        (new(@"(?i)\b(?:password|passwd|pwd|contraseña)\s*(?::|=>)\s*[""']?(?![*<$])[^\s""']{6,}"), "possible password"),
    ];

    /// <summary>What a person should look at before the record leaves the computer. It is not a rejection.</summary>
    public static List<string> FindSensitive(AttemptRecord record) =>
        Texts(record)
            .SelectMany(t => SensitiveRules.Where(r => r.Pattern.IsMatch(t.Value)).Select(r => $"{t.Field}: {r.Kind}"))
            .Distinct()
            .ToList();

    public static bool ContainsSecret(string text) => Find(text) is not null;

    /// <summary>The kind of the first known secret shape in the text, or null.</summary>
    public static string? Find(string text)
    {
        foreach (var (pattern, kind) in Rules)
            if (pattern.IsMatch(text))
                return kind;
        return null;
    }

    /// <summary>The kind of the first random-looking value in the text, or null.</summary>
    public static string? FindRandom(string text)
    {
        foreach (Match m in AssignmentPattern().Matches(text))
        {
            var value = m.Groups["value"].Value;
            if (!HexOrGuid().IsMatch(value) && Entropy(value) >= AssignmentEntropy)
                return "high-entropy value assigned to a key name";
        }
        foreach (Match m in TokenPattern().Matches(text))
        {
            var value = m.Groups["value"].Value;
            if (!HexOrGuid().IsMatch(value)
                && value.Any(char.IsUpper) && value.Any(char.IsLower) && value.Any(char.IsDigit)
                && Entropy(value) >= TokenEntropy)
                return "high-entropy token";
        }
        return null;
    }

    /// <summary>Shannon entropy of the text in bits per character.</summary>
    public static double Entropy(string text)
    {
        if (text.Length == 0)
            return 0;
        return text.GroupBy(c => c)
            .Select(g => (double)g.Count() / text.Length)
            .Sum(p => -p * Math.Log2(p));
    }

    /// <summary>Replaces the user's home folder with ~ in every text field.</summary>
    public static AttemptRecord RedactHome(AttemptRecord record, string? homePath = null)
    {
        homePath ??= Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (string.IsNullOrWhiteSpace(homePath))
            return record;

        string R(string s) => RedactHome(s, homePath);
        return record with
        {
            Goal = R(record.Goal),
            Attempt = R(record.Attempt),
            Cause = R(record.Cause),
            Files = record.Files.Select(R).ToList(),
            Conditions = record.Conditions.ToDictionary(kv => R(kv.Key), kv => R(kv.Value), StringComparer.OrdinalIgnoreCase),
        };
    }

    public static string RedactHome(string text, string homePath)
    {
        var trimmed = homePath.TrimEnd('\\', '/');
        if (trimmed.Length == 0)
            return text;
        var alt = trimmed.Replace('\\', '/');
        var result = text.Replace(trimmed, "~", StringComparison.OrdinalIgnoreCase);
        return alt == trimmed ? result : result.Replace(alt, "~", StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<(string Field, string Value)> Texts(AttemptRecord r)
    {
        yield return ("goal", r.Goal);
        yield return ("attempt", r.Attempt);
        yield return ("cause", r.Cause);
        foreach (var (k, v) in r.Conditions)
        {
            yield return ("conditions", k);
            yield return ("conditions", v);
        }
        foreach (var f in r.Files)
            yield return ("files", f);
        if (r.Confirms is not null) yield return ("confirms", r.Confirms);
        if (r.Replaces is not null) yield return ("replaces", r.Replaces);
    }
}
