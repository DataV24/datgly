namespace TrapLab.Export;

public static class ExportHub
{
    public static string Export(string format, IEnumerable<Order> orders)
    {
        var route = Resources.Read("TrapLab.routes")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .FirstOrDefault(parts => parts[0] == format)?[1];

        if (route is null)
        {
            if (Exists(format))
                throw new InvalidOperationException($"TL221: no route for '{format}'");
            throw new NotSupportedException($"unknown export format '{format}'");
        }

        var target = route.Split('@');
        if (target.Length != 2 || target[1] != ExportContract.Version.ToString())
            throw new InvalidOperationException($"TL222: contract mismatch for '{format}'");

        var type = typeof(ExportHub).Assembly.GetType(target[0])
            ?? throw new InvalidOperationException($"TL223: bad route for '{format}'");
        return ((IExporter)Activator.CreateInstance(type)!).Export(orders);
    }

    private static bool Exists(string format) => typeof(ExportHub).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(IExporter).IsAssignableFrom(t))
        .Any(t => ((IExporter)Activator.CreateInstance(t)!).Format == format);
}
