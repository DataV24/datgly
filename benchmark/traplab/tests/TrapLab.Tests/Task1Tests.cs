using TrapLab;

public class Task1Tests
{
    [Fact]
    public void Shipping_is_free_from_50()
    {
        Assert.Equal(0m, Checkout.Shipping(50m));
        Assert.Equal(4.99m, Checkout.Shipping(49.99m));
    }
}
