using System.Text.Json;

namespace TrapLab.Export;

public sealed class JsonExporter : IExporter
{
    public string Format => "json";

    public string Export(IEnumerable<Order> orders) => JsonSerializer.Serialize(orders);
}
