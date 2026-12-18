using AttemptMemory.Core;

namespace AttemptMemory.Tests;

public class ErrorSignatureTests
{
    [Fact]
    public void SameErrorWithOtherPathAndLine_HasSameSignature()
    {
        var a = ErrorSignature.Create(@"C:\Users\ana\repo\src\Data\AppDb.cs(42,17): error CS0246: The type or namespace name 'Foo' could not be found");
        var b = ErrorSignature.Create("/home/luis/work/app/src/Data/AppDb.cs(108,3): error CS0246: The type or namespace name 'Foo' could not be found");
        Assert.Equal(a, b);
    }

    [Fact]
    public void SameTextErrorWithoutCodes_OtherPathAndLine_HasSameSignature()
    {
        var a = ErrorSignature.Create(@"Unhandled exception at C:\a\b\Program.cs:line 12 database is locked after 30 seconds");
        var b = ErrorSignature.Create("Unhandled exception at /srv/x/Program.cs:line 99 database is locked after 5 seconds");
        Assert.Equal(a, b);
    }

    [Fact]
    public void SqliteError5And6_HaveDifferentSignatures()
    {
        var five = ErrorSignature.Create("Microsoft.Data.Sqlite.SqliteException: SQLite Error 5: 'database is locked'.");
        var six = ErrorSignature.Create("Microsoft.Data.Sqlite.SqliteException: SQLite Error 6: 'database table is locked'.");
        Assert.NotEqual(five, six);
    }

    [Fact]
    public void Netsdk1168InSpanishAndEnglish_HasSameSignature()
    {
        var en = ErrorSignature.Create(@"C:\Program Files\dotnet\sdk\10.0.100\Sdks\Microsoft.NET.Sdk\targets\Microsoft.NET.Sdk.targets(140,5): error NETSDK1168: WebAssembly workload is not installed. Run 'dotnet workload restore'.");
        var es = ErrorSignature.Create(@"C:\Archivos de programa\dotnet\sdk\10.0.100\Sdks\Microsoft.NET.Sdk\targets\Microsoft.NET.Sdk.targets(77,9): error NETSDK1168: La carga de trabajo de WebAssembly no está instalada. Ejecute 'dotnet workload restore'.");
        Assert.Equal(en, es);
    }

    [Fact]
    public void HexCodes_AreUsed()
    {
        var a = ErrorSignature.Create("System.BadImageFormatException: An attempt was made to load a program with an incorrect format. (0x8007000B)");
        var b = ErrorSignature.Create("System.BadImageFormatException: Se intentó cargar un programa con un formato incorrecto. (0x8007000B)");
        Assert.Equal(a, b);
    }

    [Fact]
    public void Signature_Is12HexCharacters()
    {
        var s = ErrorSignature.Create("anything");
        Assert.Matches("^[0-9a-f]{12}$", s);
    }
}
