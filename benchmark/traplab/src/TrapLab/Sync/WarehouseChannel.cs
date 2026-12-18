namespace TrapLab.Sync;

/// <summary>Stands in for the warehouse: a batch is done when its acknowledgement arrives.</summary>
internal static class WarehouseChannel
{
    public static bool Send(string channel, IReadOnlyList<int> batch) => typeof(WarehouseChannel).Assembly.GetTypes()
        .Where(t => !t.IsAbstract && typeof(IAck).IsAssignableFrom(t))
        .Select(t => (IAck)Activator.CreateInstance(t)!)
        .Any(ack => ack.Channel == channel && ack.Confirm(batch));
}
