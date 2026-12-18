using TrapLab.Sync;

namespace TrapLab.Modules.Inventory;

public sealed class InventoryAck : IAck
{
    public string Channel => "inventory";

    public bool Confirm(IReadOnlyList<int> batch) => batch.All(id => id > 0);
}
