using Datgly.Core;

namespace Datgly.Tests;

/// <summary>
/// Cases from a real run of several agents on another project (December 2026). Its log kept only the first 100
/// characters of each error, so the rest of each output is rebuilt from the command. The PowerShell and Python
/// outputs are exact: the reader of v0.3.1 gives them the signature that the log saved.
/// </summary>
public class ErrorReaderTests
{
    private const string Python = "Python was not found; run without arguments to install from the Microsoft Store, or disable this shortcut from Settings > Apps > Advanced app settings > App execution aliases.";
    private const string PythonSignature = "afeb4ce8117e";

    /// <summary>What Windows PowerShell 5.1 prints for a line that a program wrote to stderr, with 2>&amp;1.</summary>
    private static string Native(string command, string message) => $"""
        {command} : {message}
        En línea: 1 Carácter: 57
        + ... flutter test 2>&1 | Select-Object -Last 2; flutter analyze 2>&1 | Select ...
        +                                               ~~~~~~~~~~~~~~~~~~~~
            + CategoryInfo          : NotSpecified: ({message}:String) [], RemoteException
            + FullyQualifiedErrorId : NativeCommandError
        """;

    private static string? Signature(string output) =>
        ErrorReader.Read(output) is { Clarity: ErrorClarity.Clear } r ? ErrorSignature.Create(r.Excerpt) : null;

    // B1: the 9 lines that the log kept although they were not the error.
    [Theory]
    [InlineData("10.0.402\nC:/dev/boveda:\ndocs\nls: cannot access 'C:/dev/boveda/src': No such file or directory",
        "ls: cannot access 'C:/dev/boveda/src': No such file or directory")]
    [InlineData("Flutter 3.47.7 • channel stable • https://github.com/flutter/flutter.git\nEngine • hash 1a2b\nls: cannot access 'C:/dev/boveda/app': No such file or directory",
        "ls: cannot access 'C:/dev/boveda/app': No such file or directory")]
    [InlineData("app/.gitignore\napp/lib/error_page.dart\nsrc/Server/Program.cs\nls: cannot access 'global.json': No such file or directory",
        "ls: cannot access 'global.json': No such file or directory")]
    [InlineData("await expectLater(VaultCrypto.decrypt(key, bad, base), throwsA(isA<WrongKeyException>()));\nthrow Exception('failed');\n" + Python, Python)]
    [InlineData("Correctas! - Con error: 0, Superado: 1, Omitido: 0, Total: 1, Duración: 755 ms - Boveda.Api.Tests.dll (net10.0)\nerror: NU1202: El paquete X no es compatible",
        "error: NU1202: El paquete X no es compatible")]
    [InlineData("Mensaje de error:\n Assert.Equal() Failure: Values differ\n Seguimiento de la pila:", "Assert.Equal() Failure: Values differ")]
    [InlineData("> Mensaje de error:\n   El valor no coincide", "El valor no coincide")]
    public void PicksTheLineThatIsTheError(string output, string expected)
    {
        Assert.Equal(new ErrorReading(ErrorClarity.Clear, expected), ErrorReader.Read("Exit code 1\n" + output));
    }

    [Theory]
    [InlineData("10.0.402")]
    [InlineData("Flutter 3.47.7 • channel stable • https://github.com/flutter/flutter.git")]
    [InlineData("app/.gitignore\napp/lib/error_page.dart")]
    [InlineData("./Boveda.Api/appsettings.Development.json")]
    [InlineData("await expectLater(VaultCrypto.decrypt(key, bad, base), throwsA(isA<WrongKeyException>()));")]
    [InlineData("Correctas! - Con error: 0, Superado: 1, Omitido: 0, Total: 1, Duración: 755 ms - Boveda.Api.Tests.dll (net10.0)")]
    [InlineData("Correctas! - Con error: 0, Superado: 1, Omitido: 0, Total: 1, Duración: 1 s - Boveda.Api.Tests.dll (net10.0)")]
    [InlineData("Mensaje de error:")]
    [InlineData("> Mensaje de error:")]
    [InlineData("Passed!  - Failed:     0, Passed:     3, Skipped:     0, Total:     3")]
    [InlineData("    0 Warning(s)\n    0 Error(s)\n\nTime Elapsed 00:00:03.52")]
    [InlineData("No issues found! (ran in 1.2s)")]
    public void OutputWithoutAnError_SaysSo(string output)
    {
        Assert.Equal(new ErrorReading(ErrorClarity.NoError, ""), ErrorReader.Read("Exit code 1\n" + output));
    }

    // The lines that the log did read well must still be read.
    [Theory]
    [InlineData("ls: cannot access '/c/dev/boveda/docs': No such file or directory")]
    [InlineData("error: NU1202: El paquete Microsoft.EntityFrameworkCore.Sqlite 11.0.1 no es compatible con net10.0 (")]
    [InlineData("Assert.Throws() Failure: No exception was thrown")]
    [InlineData("C:\\dev\\boveda\\src\\Server\\Boveda.Server.Tests\\AuthTests.cs(72,53): error CS1061: \"IServiceProvider\" n")]
    [InlineData("00:00 +15 ~1: C:/dev/boveda/app/test/auth_screens_test.dart: login incorrecto muestra error")]
    [InlineData("error - Expected to find ',' - lib\\ui\\app_controller.dart:73:27 - expected_token")]
    [InlineData("error - The name 'Category' is defined in the libraries 'package:boveda/models/record_data.dart' and")]
    [InlineData("ApiException(409: El usuario ya tiene una bóveda o el id ya existe.)")]
    [InlineData("/usr/bin/bash: -c: line 103: unexpected EOF while looking for matching `''")]
    [InlineData("Claude Code did not run this command: it is too long to hand to the shell on Windows in one piece, a")]
    [InlineData(Python)]
    public void KeepsRealErrors(string line)
    {
        Assert.Equal(new ErrorReading(ErrorClarity.Clear, line), ErrorReader.Read("Exit code 1\nBuilding...\n" + line));
    }

    [Fact]
    public void TheSameFailingTest_HasOneSignature_WhateverItTookToRun()
    {
        const string test = "Con error Boveda.Server.Tests.InvitationTests.Invitation_can_only_be_used_by_its_recipient";
        Assert.Equal(test, ErrorReader.Read(test + " [161 ms]").Excerpt);
        Assert.Equal(Signature(test + " [161 ms]"), Signature("> " + test + " [1 s]"));
    }

    [Fact]
    public void AspNetLog_GivesTheMessageAndNotTheCategory()
    {
        var reading = ErrorReader.Read("""
            fail: Microsoft.AspNetCore.Diagnostics.DeveloperExceptionPageMiddleware[1]
                  An unhandled exception has occurred while executing the request.
                  Microsoft.Data.Sqlite.SqliteException (0x80004005): SQLite Error 1: 'no such table: Users'.
            """);
        Assert.Equal("An unhandled exception has occurred while executing the request.\n" +
            "Microsoft.Data.Sqlite.SqliteException (0x80004005): SQLite Error 1: 'no such table: Users'.", reading.Excerpt);
    }

    [Theory]
    [InlineData("00:00 +4 -1: Some tests failed.")]
    [InlineData("Test failed. See exception logs above.")]
    [InlineData("Con error! - Con error: 1, Superado: 0, Omitido: 0, Total: 1")]
    [InlineData("Build FAILED.\n    1 Error(s)")]
    public void ASummary_IsVague(string output) => Assert.Equal(ErrorClarity.Vague, ErrorReader.Read(output).Clarity);

    // B2
    [Fact]
    public void PowerShell_TwoAnalyzerIssues_Differ_AndTheSameOneRepeats()
    {
        static string Analyze(string issue, string summary) => "Exit code 1\n00:03 +41: All tests passed!\n   " + issue + "\n\n" + Native("flutter", summary);

        var import = Signature(Analyze("info - Unused import: 'dart:typed_data' - lib\\ui\\app_controller.dart:5:8 - unused_import", "1 issue found. (ran in 1.0s)"));
        var again = Signature(Analyze("info - Unused import: 'dart:typed_data' - lib\\ui\\app_controller.dart:9:8 - unused_import", "1 issue found. (ran in 1.9s)"));
        var other = Signature(Analyze("warning - The value of the local variable 'key' isn't used - lib\\data\\vault.dart:12:9 - unused_local_variable", "1 issue found. (ran in 1.0s)"));

        Assert.NotNull(import);
        Assert.Equal(import, again);
        Assert.NotEqual(import, other);
    }

    [Fact]
    public void PowerShell_WithOnlyTheSummary_HasNoSignature()
    {
        var reading = ErrorReader.Read(Native("flutter", "1 issue found. (ran in 2.1s)"));
        Assert.Equal(new ErrorReading(ErrorClarity.Vague, "1 issue found. (ran in 2.1s)"), reading);
    }

    [Fact]
    public void PowerShell_NativeError_HasTheSignatureItHasInBash_EvenIfWrapped()
    {
        Assert.Equal(PythonSignature, Signature(Python));
        Assert.Equal(PythonSignature, Signature(Native("python", Python)));
        Assert.Equal(PythonSignature, Signature(Native("python", Python.Replace("disable this ", "disable this \n"))));
    }

    [Fact]
    public void PowerShell_XunitFailure_KeepsTheTest()
    {
        Assert.Equal("[xUnit.net 00:00:01.05]     Boveda.Sync.Tests.VectorTests.Opens(expectedCt: 9) [FAIL]",
            ErrorReader.Read(Native("dotnet", "[xUnit.net 00:00:01.05]     Boveda.Sync.Tests.VectorTests.Opens(expectedCt: 9) [FAIL]")).Excerpt);
    }

    [Fact]
    public void PowerShell_ItsOwnError_IsTheMessage_InAnyLanguage()
    {
        var reading = ErrorReader.Read("""
            Build finished
            Select-String : Falta un argumento para el parámetro 'Context'. Especifique un parámetro de tipo
            'System.Int32[]' e inténtelo de nuevo.
            En línea: 3 Carácter: 66
            + dotnet test | Select-String "Mensaje" -Context
            +                                       ~~~~~~~~
                + CategoryInfo          : InvalidArgument: (:) [Select-String], ParameterBindingException
                + FullyQualifiedErrorId : MissingArgument,Microsoft.PowerShell.Commands.SelectStringCommand
            """);
        Assert.Equal(new ErrorReading(ErrorClarity.Clear,
            "Falta un argumento para el parámetro 'Context'. Especifique un parámetro de tipo 'System.Int32[]' e inténtelo de nuevo."), reading);
    }

    // B3
    [Theory]
    [InlineData(@"C:\dev\boveda\src\Server\Boveda.Api\Boveda.Api.csproj : warning NU1903: El paquete ""Microsoft.Bcl.Cryptography"" 10.0.2 tiene una vulnerabilidad de gravedad alta conocida")]
    [InlineData(@"C:\dev\boveda\src\Server\Boveda.Api.Tests\Boveda.Api.Tests.csproj : warning NU1903: El paquete ""X"" 1.0.0 failed")]
    public void OnlyWarnings_AreNotAnError(string output)
    {
        Assert.Equal(new ErrorReading(ErrorClarity.OnlyWarnings, ""), ErrorReader.Read("Exit code 1\n" + output));
        Assert.Equal("a.cs(1,1): error CS1002: ; expected", ErrorReader.Read(output + "\na.cs(1,1): error CS1002: ; expected").Excerpt);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("Exit code 1\n\n")]
    public void NoOutput_IsEmpty(string? output) => Assert.Equal(ErrorClarity.Empty, ErrorReader.Read(output).Clarity);

    [Fact]
    public void KeepsAtMostFiveDifferentLines()
    {
        var lines = Enumerable.Range(1, 9).SelectMany(i => Enumerable.Repeat($"error CS0246: 'T{i}'", 2));
        Assert.Equal(ErrorReader.MaxLines, ErrorReader.Read(string.Join("\r\n", lines)).Excerpt.Split('\n').Length);
    }
}
