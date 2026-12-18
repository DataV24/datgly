using TrapLab;

public class Task3Tests
{
    [Fact]
    public void Places_orders_in_eur() =>
        Assert.Equal(90m, new OrderService().Place("Ana", 100m, "EUR").Total);
}
