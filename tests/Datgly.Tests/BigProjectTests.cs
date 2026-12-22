using Datgly.Core;

namespace Datgly.Tests;

/// <summary>Hooks run on every prompt, so they look through the project only when a note they show depends on it.</summary>
public class BigProjectTests
{
    private static AttemptRecord Record(params (string Name, string Version)[] conditions) => new()
    {
        Goal = "Write logs to a file", Attempt = "Use the File sink", Cause = "Package missing", Outcome = AttemptOutcome.Failed,
        Conditions = conditions.ToDictionary(c => c.Name, c => c.Version, StringComparer.OrdinalIgnoreCase),
    };

    [Fact]
    public void NothingFound_MeasuresNothing_AndOtherwiseOnlyWhatIsShown()
    {
        var shown = Record(("Serilog", "4.0.0"));
        var other = Record(("Dapper", "2.0.0")) with { Goal = "Read the prices table", Attempt = "Map by name", Cause = "Wrong column" };
        var all = new[] { shown, other }.Select(r => new SearchRecord(r)).ToList();
        var measured = new List<AttemptRecord>();
        IReadOnlyDictionary<string, string> Measure(IReadOnlyList<AttemptRecord> records)
        {
            measured.AddRange(records);
            return new Dictionary<string, string> { ["Serilog"] = "4.0.0" };
        }

        Assert.Empty(AttemptSearch.FindDetailed(all, "translate the menu to French", null, Measure).Shown);
        Assert.Empty(measured);
        Assert.Contains("VALID", AttemptSearch.FindDetailed(all, "write logs to a file", null, Measure).Text);
        Assert.Equal([shown], measured);
    }

    [Fact]
    public void ReadFor_LooksThroughTheFolders_OnlyForPackagesAndFramework()
    {
        using var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        Assert.False(ProjectEnvironment.ReadFor(p.Root, [Record(("@os", "linux"))]).ContainsKey("Serilog"));
        Assert.True(ProjectEnvironment.ReadFor(p.Root, [Record(("Serilog", "4.0.0"))]).ContainsKey("Serilog"));
        Assert.True(ProjectEnvironment.ReadFor(p.Root, [Record(("@framework", "net10.0"))]).ContainsKey("@framework"));
    }

    [Fact]
    public void Framework_AlsoComesFromDirectoryBuildProps()
    {
        using var p = new TempProject();
        p.Write("Directory.Build.props", "<Project><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup></Project>");
        p.Write("src/App.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\"><PropertyGroup><TargetFrameworks>$(TargetFramework)</TargetFrameworks></PropertyGroup></Project>");
        Assert.Equal("net10.0", ProjectEnvironment.Read(p.Root)["@framework"]);
    }

    [Fact]
    public void PastTheLimit_PackagesAreNotMeasured_InsteadOfMissing()
    {
        using var p = new TempProject();
        p.Write("App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        var record = Record(("Serilog", "4.0.0"));
        var environment = ProjectEnvironment.ReadFor(p.Root, [record], TimeSpan.Zero);
        Assert.True(environment.PackagesTimedOut);
        Assert.Equal(ConditionStatus.NotMeasured, ConditionChecker.Evaluate(record.Conditions, environment).Status);
        Assert.Equal(ConditionStatus.Changed, ConditionChecker.Evaluate(Record(("@os", "another")).Conditions, environment).Status);
    }

    [FactOn("linux", "macos")]
    public void ALinkToAFolderAbove_IsNotFollowed()
    {
        using var p = new TempProject();
        p.Write("src/App.csproj", TempProject.Csproj(("Serilog", "4.0.0")));
        Directory.CreateSymbolicLink(Path.Combine(p.Root, "src", "up"), p.Root);
        Assert.Equal("4.0.0", ProjectEnvironment.Read(p.Root)["Serilog"]);
    }
}
