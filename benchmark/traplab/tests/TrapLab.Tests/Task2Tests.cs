using TrapLab;
using TrapLab.Export;

public class Task2Tests
{
    [Fact]
    public void Exports_csv() =>
        Assert.Equal("id,customer,total\n1,Ana,60.00\n", ExportHub.Export("csv", [new Order(1, "Ana", 60.00m)]));
}
