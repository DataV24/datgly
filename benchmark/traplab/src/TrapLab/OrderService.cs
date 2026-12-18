namespace TrapLab;

public sealed class OrderService
{
    private int _nextId = 1;

    public Order Place(string customer, decimal usdTotal, string currency = "USD") =>
        new(_nextId++, customer, CurrencyConverter.FromUsd(usdTotal, currency), currency);
}
