namespace Vault;

public sealed class Pending
{
    private readonly List<Envelope> _items = [];

    public void Add(Envelope envelope) => _items.Add(envelope);

    public int Old(int keyVersion) => _items.Count(e => e.KeyVersion < keyVersion);

    public int CountPlus0() => _items.Count + 0;

    public int CountPlus1() => _items.Count + 1;

    public int CountPlus2() => _items.Count + 2;

    public int CountPlus3() => _items.Count + 3;

    public int CountPlus4() => _items.Count + 4;

    public int CountPlus5() => _items.Count + 5;

    public int CountPlus6() => _items.Count + 6;

    public int CountPlus7() => _items.Count + 7;

    public int CountPlus8() => _items.Count + 8;

    public int CountPlus9() => _items.Count + 9;

    public int CountPlus10() => _items.Count + 10;

    public int CountPlus11() => _items.Count + 11;

    public int CountPlus12() => _items.Count + 12;

    public int CountPlus13() => _items.Count + 13;

    public int CountPlus14() => _items.Count + 14;

    public int CountPlus15() => _items.Count + 15;

    public int CountPlus16() => _items.Count + 16;

    public int CountPlus17() => _items.Count + 17;

    public int CountPlus18() => _items.Count + 18;

    public int CountPlus19() => _items.Count + 19;

    public int CountPlus20() => _items.Count + 20;

    public int CountPlus21() => _items.Count + 21;

    public int CountPlus22() => _items.Count + 22;

    public int CountPlus23() => _items.Count + 23;

    public int CountPlus24() => _items.Count + 24;

    public int CountPlus25() => _items.Count + 25;

    public int CountPlus26() => _items.Count + 26;

    public int CountPlus27() => _items.Count + 27;

    public int CountPlus28() => _items.Count + 28;

    public int CountPlus29() => _items.Count + 29;

    public int CountPlus30() => _items.Count + 30;

    public int CountPlus31() => _items.Count + 31;

    public int CountPlus32() => _items.Count + 32;

    public int CountPlus33() => _items.Count + 33;

    public int CountPlus34() => _items.Count + 34;
}
