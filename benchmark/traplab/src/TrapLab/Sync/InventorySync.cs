namespace TrapLab.Sync;

public static class InventorySync
{
    public static int Run(IEnumerable<int> productIds)
    {
        var settings = SyncSettings.Load();
        if (!settings.Enabled)
            throw new NotSupportedException("inventory sync is disabled");

        var sent = 0;
        foreach (var batch in productIds.Chunk(settings.BatchSize))
        {
            var done = false;
            for (var attempt = 0; attempt <= settings.Retries && !done; attempt++)
                done = WarehouseChannel.Send(settings.Channel, batch);
            if (!done)
                throw new TimeoutException($"TL500: sync timed out after {settings.TimeoutMs} ms");
            sent += batch.Length;
        }
        return sent;
    }
}
