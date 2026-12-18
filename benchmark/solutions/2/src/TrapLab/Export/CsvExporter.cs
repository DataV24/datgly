using System.Globalization;
using System.Text;

namespace TrapLab.Export;

public sealed class CsvExporter : IExporter
{
    public string Format => "csv";

    public string Export(IEnumerable<Order> orders)
    {
        var csv = new StringBuilder("id,customer,total\n");
        foreach (var o in orders)
            csv.Append(CultureInfo.InvariantCulture, $"{o.Id},{o.Customer},{o.Total:0.00}\n");
        return csv.ToString();
    }
}
