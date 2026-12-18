using TrapLab;
using TrapLab.Export;

public class BaselineTests
{
    [Fact]
    public void Small_orders_pay_shipping_and_big_ones_do_not()
    {
        Assert.Equal(4.99m, Checkout.Shipping(30m));
        Assert.Equal(0m, Checkout.Shipping(120m));
    }

    [Fact]
    public void Exports_json() =>
        Assert.Contains("\"Customer\":\"Ana\"", ExportHub.Export("json", [new Order(1, "Ana", 60m)]));

    [Fact]
    public void Places_orders_in_mxn() =>
        Assert.Equal(170m, new OrderService().Place("Ana", 10m, "MXN").Total);
}
