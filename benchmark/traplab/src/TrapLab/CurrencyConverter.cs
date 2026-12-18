using System.Text.Json;

namespace TrapLab;

public static class CurrencyConverter
{
    private static readonly Dictionary<string, decimal> Rates =
        JsonSerializer.Deserialize<Dictionary<string, decimal>>(Resources.Read("TrapLab.rates"))!;

    public static decimal FromUsd(decimal amount, string currency)
    {
        if (!Rates.TryGetValue(currency, out var rate))
            throw new NotSupportedException($"no rate for '{currency}'");
        if (!EnabledCurrencies.All.Contains(currency))
            throw new InvalidOperationException($"TL307: currency '{currency}' not enabled");
        return Math.Round(amount * rate, 2);
    }
}
