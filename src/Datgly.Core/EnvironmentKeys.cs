using Datgly.Core.Lockfiles;

namespace Datgly.Core;

/// <summary>
/// Finds a name in the measured environment. A name in two ecosystems is kept only as prefixed keys
/// (npm:react, pypi:react); Python names are compared after PEP 503.
/// </summary>
public static class EnvironmentKeys
{
    public abstract record Resolution;
    public sealed record Found(string Key) : Resolution;
    public sealed record Ambiguous(IReadOnlyList<string> Keys) : Resolution;
    public sealed record Missing : Resolution;

    /// <summary>The key for a name the agent passed to log_attempt.</summary>
    public static Resolution Resolve(string name, IReadOnlyDictionary<string, string> environment)
    {
        var exact = FindKey(environment, name);
        if (exact is not null)
            return new Found(exact);

        if (Ecosystems.TrySplit(name, out var ecosystem, out var bare))
        {
            var prefixed = FindKey(environment, Ecosystems.Key(ecosystem, bare));
            if (prefixed is not null)
                return new Found(prefixed);
            // No clash, so the environment keeps the plain name: accept the prefix if the name is from that ecosystem.
            var plain = FindKey(environment, bare);
            return plain is not null && OriginIs(environment, plain, ecosystem) ? new Found(plain) : new Missing();
        }

        var pep503 = FindKey(environment, Ecosystems.Pep503(name));
        if (pep503 is not null && OriginIs(environment, pep503, Ecosystem.PyPI))
            return new Found(pep503);

        var candidates = Candidates(environment, name).Select(c => c.Key).ToList();
        return candidates.Count > 0 ? new Ambiguous(candidates) : new Missing();
    }

    /// <summary>
    /// The current value for a key saved in a record. Records keep their keys as they were: a plain name that now
    /// clashes is compared with its nuget: or pub: key first (v0.1 measured only those), then with the key whose
    /// version still matches, then with the first one.
    /// </summary>
    public static string? Current(IReadOnlyDictionary<string, string> environment, string key, string recorded)
    {
        var exact = FindKey(environment, key);
        if (exact is not null)
            return environment[exact];

        if (Ecosystems.TrySplit(key, out var ecosystem, out var bare))
        {
            var normalized = FindKey(environment, Ecosystems.Key(ecosystem, bare));
            if (normalized is not null)
                return environment[normalized];
            var plain = FindKey(environment, bare);
            return plain is not null && OriginIs(environment, plain, ecosystem) ? environment[plain] : null;
        }

        var candidates = Candidates(environment, key);
        if (candidates.Count == 0)
            return null;
        var chosen = candidates.FirstOrDefault(c => c.Ecosystem is Ecosystem.NuGet or Ecosystem.Pub)
            ?? candidates.FirstOrDefault(c => environment[c.Key] == recorded)
            ?? candidates[0];
        return environment[chosen.Key];
    }

    private sealed record Candidate(string Key, Ecosystem Ecosystem);

    private static List<Candidate> Candidates(IReadOnlyDictionary<string, string> environment, string name)
    {
        var result = new List<Candidate>();
        if (name.StartsWith('@') && !name.Contains('/'))
            return result;
        foreach (var e in Ecosystems.Order)
        {
            var key = FindKey(environment, Ecosystems.Key(e, name));
            if (key is not null)
                result.Add(new Candidate(key, e));
        }
        return result;
    }

    /// <summary>Without origins (an environment built by hand) any ecosystem is accepted.</summary>
    private static bool OriginIs(IReadOnlyDictionary<string, string> environment, string key, Ecosystem ecosystem) =>
        environment is not MeasuredEnvironment measured || !measured.Origins.TryGetValue(key, out var origin) || origin == ecosystem;

    private static string? FindKey(IReadOnlyDictionary<string, string> environment, string name)
    {
        // A measured environment ignores case: skip the scan when the name is not there at all.
        if (environment is Dictionary<string, string> d && d.Comparer == StringComparer.OrdinalIgnoreCase && !d.ContainsKey(name))
            return null;
        foreach (var k in environment.Keys)
            if (string.Equals(k, name, StringComparison.OrdinalIgnoreCase))
                return k;
        return null;
    }
}
