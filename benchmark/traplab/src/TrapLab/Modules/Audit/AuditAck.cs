using TrapLab.Sync;

namespace TrapLab.Modules.Audit;

public sealed class AuditAck : IAck
{
    public string Channel => "audit";

    public bool Confirm(IReadOnlyList<int> batch) => batch.Count > 0;
}
