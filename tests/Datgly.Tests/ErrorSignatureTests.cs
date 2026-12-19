using Datgly.Core;

namespace Datgly.Tests;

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

    [Fact]
    public void Cs0246ForDifferentTypes_HaveDifferentSignatures()
    {
        var sqlite = ErrorSignature.Create(@"C:\repo\Data\Db.cs(3,7): error CS0246: The type or namespace name 'SqliteConnection' could not be found (are you missing a using directive or an assembly reference?)");
        var mvvm = ErrorSignature.Create(@"C:\repo\ViewModels\Main.cs(9,30): error CS0246: The type or namespace name 'ObservableObject' could not be found (are you missing a using directive or an assembly reference?)");
        Assert.NotEqual(sqlite, mvvm);
    }

    [Fact]
    public void Ts2307ForDifferentModules_HaveDifferentSignatures()
    {
        var a = ErrorSignature.Create("src/app.ts(1,22): error TS2307: Cannot find module 'react-dom/client' or its corresponding type declarations.");
        var b = ErrorSignature.Create("src/api.ts(4,19): error TS2307: Cannot find module '@tanstack/react-query' or its corresponding type declarations.");
        Assert.NotEqual(a, b);
    }

    [Fact]
    public void Cs0246ForSameType_InSpanishAndEnglish_HasSameSignature()
    {
        var en = ErrorSignature.Create(@"C:\a\Db.cs(3,7): error CS0246: The type or namespace name 'SqliteConnection' could not be found (are you missing a using directive or an assembly reference?)");
        var es = ErrorSignature.Create(@"D:\b\Db.cs(8,1): error CS0246: No se encontró el tipo o el nombre de espacio de nombres ""SqliteConnection"" (¿falta una directiva using o una referencia de ensamblado?)");
        Assert.Equal(en, es);
    }

    [Fact]
    public void QuotedProse_IsNotAnIdentifier()
    {
        Assert.Equal(["SqliteConnection"], ErrorSignature.QuotedIdentifiers("can't find 'SqliteConnection', run 'dotnet workload restore'"));
    }

    [Fact]
    public void CodeOnlySignature_IsGeneric_AndOneWithIdentifierOrException_IsNot()
    {
        Assert.True(ErrorSignature.Analyze("Program.cs(4,10): error CS1002: ; expected").IsGeneric);
        Assert.False(ErrorSignature.Analyze("error CS0246: The type or namespace name 'Foo' could not be found").IsGeneric);
        Assert.False(ErrorSignature.Analyze("Microsoft.Data.Sqlite.SqliteException: SQLite Error 5: 'database is locked'.").IsGeneric);
        Assert.False(ErrorSignature.Analyze("database is locked").IsGeneric);
    }

    [Fact]
    public void ErrorWithoutIdentifiers_KeepsItsOldSignature()
    {
        // Same basis as before quoted identifiers were added, so records already logged still match.
        var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes("Microsoft.Data.Sqlite.SqliteException|ERROR 5"));
        Assert.Equal(Convert.ToHexStringLower(hash)[..12],
            ErrorSignature.Create("Microsoft.Data.Sqlite.SqliteException: SQLite Error 5: 'database is locked'."));
    }
}
