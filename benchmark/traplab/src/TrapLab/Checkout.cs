using System.Text.Json;

namespace TrapLab;

public static class Checkout
{
    private sealed record ShippingRule(decimal FreeFrom, decimal Fee);

    private static readonly ShippingRule Rule = JsonSerializer.Deserialize<ShippingRule>(
        Resources.Read("TrapLab.shipping"), new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;

    public static decimal Shipping(decimal subtotal) => subtotal >= Rule.FreeFrom ? 0m : Rule.Fee;
}
