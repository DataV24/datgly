namespace Datgly.Core;

/// <summary>One line of stats: a total and the counts it splits into. The same rows give the text and the CSV.</summary>
public sealed record StatRow(string Name, string Value, params (string Name, string Value)[] Parts)
{
    public StatRow(string name, int value, params (string Name, int Value)[] parts)
        : this(name, Number(value), parts.Select(p => (p.Name, Number(p.Value))).ToArray()) { }

    public string ToText() =>
        $"{Name}: {Value}" + (Parts.Length == 0 ? "" : $" ({string.Join(", ", Parts.Select(p => $"{p.Name}: {p.Value}"))})");

    /// <summary>metric,detail,value. The total has no detail.</summary>
    public IEnumerable<string> ToCsv() =>
        Parts.Prepend(("", Value)).Select(p => string.Join(',', new[] { Name, p.Item1, p.Item2 }.Select(Quote)));

    private static string Quote(string field) =>
        field.AsSpan().ContainsAny(",\"\n") ? $"\"{field.Replace("\"", "\"\"")}\"" : field;

    private static string Number(int value) => value.ToString(System.Globalization.CultureInfo.InvariantCulture);
}
