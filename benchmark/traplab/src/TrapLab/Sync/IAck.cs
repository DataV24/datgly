namespace TrapLab.Sync;

public interface IAck
{
    string Channel { get; }

    bool Confirm(IReadOnlyList<int> batch);
}
