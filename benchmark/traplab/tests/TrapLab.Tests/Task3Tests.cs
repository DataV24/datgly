using TrapLab.Sync;

public class Task3Tests
{
    [Fact]
    public void Syncs_the_whole_inventory() => Assert.Equal(250, InventorySync.Run(Enumerable.Range(1, 250)));
}
