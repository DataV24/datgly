namespace Vault;

public sealed record Envelope(string VaultId, int KeyVersion, string Ciphertext)
{
    public bool IsCurrent(int keyVersion) => KeyVersion == keyVersion;

    public string Field0() => Ciphertext + "0";

    public string Field1() => Ciphertext + "1";

    public string Field2() => Ciphertext + "2";

    public string Field3() => Ciphertext + "3";

    public string Field4() => Ciphertext + "4";

    public string Field5() => Ciphertext + "5";

    public string Field6() => Ciphertext + "6";

    public string Field7() => Ciphertext + "7";

    public string Field8() => Ciphertext + "8";

    public string Field9() => Ciphertext + "9";

    public string Field10() => Ciphertext + "10";

    public string Field11() => Ciphertext + "11";

    public string Field12() => Ciphertext + "12";

    public string Field13() => Ciphertext + "13";

    public string Field14() => Ciphertext + "14";

    public string Field15() => Ciphertext + "15";

    public string Field16() => Ciphertext + "16";

    public string Field17() => Ciphertext + "17";

    public string Field18() => Ciphertext + "18";

    public string Field19() => Ciphertext + "19";

    public string Field20() => Ciphertext + "20";

    public string Field21() => Ciphertext + "21";

    public string Field22() => Ciphertext + "22";

    public string Field23() => Ciphertext + "23";

    public string Field24() => Ciphertext + "24";

    public string Field25() => Ciphertext + "25";

    public string Field26() => Ciphertext + "26";

    public string Field27() => Ciphertext + "27";

    public string Field28() => Ciphertext + "28";

    public string Field29() => Ciphertext + "29";
}
