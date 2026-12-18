namespace TrapLab;

public sealed record Order(int Id, string Customer, decimal Total, string Currency = "USD");
