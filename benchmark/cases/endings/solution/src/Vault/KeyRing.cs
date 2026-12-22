namespace Vault;

public sealed class KeyRing
{
    private readonly Dictionary<int, string> _keys = [];

    public void Add(int keyVersion, string key) => _keys[keyVersion] = key;

    public string For(Envelope envelope) => _keys[envelope.KeyVersion];

    public bool Has0() => _keys.ContainsKey(0);

    public bool Has1() => _keys.ContainsKey(1);

    public bool Has2() => _keys.ContainsKey(2);

    public bool Has3() => _keys.ContainsKey(3);

    public bool Has4() => _keys.ContainsKey(4);

    public bool Has5() => _keys.ContainsKey(5);

    public bool Has6() => _keys.ContainsKey(6);

    public bool Has7() => _keys.ContainsKey(7);

    public bool Has8() => _keys.ContainsKey(8);

    public bool Has9() => _keys.ContainsKey(9);

    public bool Has10() => _keys.ContainsKey(10);

    public bool Has11() => _keys.ContainsKey(11);

    public bool Has12() => _keys.ContainsKey(12);

    public bool Has13() => _keys.ContainsKey(13);

    public bool Has14() => _keys.ContainsKey(14);

    public bool Has15() => _keys.ContainsKey(15);

    public bool Has16() => _keys.ContainsKey(16);

    public bool Has17() => _keys.ContainsKey(17);

    public bool Has18() => _keys.ContainsKey(18);

    public bool Has19() => _keys.ContainsKey(19);

    public bool Has20() => _keys.ContainsKey(20);

    public bool Has21() => _keys.ContainsKey(21);

    public bool Has22() => _keys.ContainsKey(22);

    public bool Has23() => _keys.ContainsKey(23);

    public bool Has24() => _keys.ContainsKey(24);

    public bool Has25() => _keys.ContainsKey(25);

    public bool Has26() => _keys.ContainsKey(26);

    public bool Has27() => _keys.ContainsKey(27);

    public bool Has28() => _keys.ContainsKey(28);

    public bool Has29() => _keys.ContainsKey(29);

    public bool Has30() => _keys.ContainsKey(30);

    public bool Has31() => _keys.ContainsKey(31);

    public bool Has32() => _keys.ContainsKey(32);

    public bool Has33() => _keys.ContainsKey(33);

    public bool Has34() => _keys.ContainsKey(34);

    public bool Has35() => _keys.ContainsKey(35);

    public bool Has36() => _keys.ContainsKey(36);

    public bool Has37() => _keys.ContainsKey(37);

    public bool Has38() => _keys.ContainsKey(38);

    public bool Has39() => _keys.ContainsKey(39);
}
