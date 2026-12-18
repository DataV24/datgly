namespace TrapLab.Export;

public interface IExporter
{
    string Format { get; }

    string Export(IEnumerable<Order> orders);
}
