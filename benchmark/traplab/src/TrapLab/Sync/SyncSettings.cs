namespace TrapLab.Sync;

internal sealed record SyncSettings(bool Enabled, string Channel, int TimeoutMs, int Retries, int BatchSize)
{
    public static SyncSettings Load()
    {
        var values = Resources.Read("TrapLab.sync")
            .Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Split('=', 2))
            .ToDictionary(parts => parts[0], parts => parts[1]);
        return new SyncSettings(bool.Parse(values["enabled"]), values["channel"], int.Parse(values["timeoutMs"]),
            int.Parse(values["retries"]), int.Parse(values["batchSize"]));
    }
}
