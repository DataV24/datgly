using Datgly.Core;

namespace Datgly.Tests;

public class ConditionCheckerTests
{
    [Fact]
    public void NoConditions_HasNothingToCheck()
    {
        var r = ConditionChecker.Evaluate(new Dictionary<string, string>(), new Dictionary<string, string> { ["A"] = "1" });
        Assert.Equal(ConditionStatus.NoConditions, r.Status);
    }

    [Fact]
    public void ReportsChangesAndMissing()
    {
        var r = ConditionChecker.Evaluate(
            new Dictionary<string, string> { ["A"] = "1.0", ["B"] = "2.0", ["C"] = "3.0" },
            new Dictionary<string, string> { ["A"] = "1.0", ["B"] = "2.1" });
        Assert.Equal(ConditionStatus.Changed, r.Status);
        Assert.Equal(["B 2.0->2.1", "C 3.0->missing"], r.Changes);
    }

    [Fact]
    public void ACommandThatTimedOut_IsNotMeasured_InsteadOfMissing()
    {
        using var p = new TempProject();
        var environment = ProjectEnvironment.Read(p.Root, ["@python", "@node"],
            (key, _) => key == "@python" ? throw new TimeoutException() : null);

        var slow = ConditionChecker.Evaluate(new Dictionary<string, string> { ["@Python"] = "3.12.1" }, environment);
        Assert.Equal(ConditionStatus.NotMeasured, slow.Status);
        Assert.Equal(["@Python"], slow.NotMeasured);

        // node answered, or is not installed: that is a real change.
        var both = ConditionChecker.Evaluate(new Dictionary<string, string> { ["@python"] = "3.12.1", ["@node"] = "20.11.0" }, environment);
        Assert.Equal(ConditionStatus.Changed, both.Status);
        Assert.Equal(["@node 20.11.0->missing"], both.Changes);
        Assert.Equal(["@python"], both.NotMeasured);
    }

    [Fact]
    public void SameVersions_IsValid()
    {
        var r = ConditionChecker.Evaluate(
            new Dictionary<string, string> { ["A"] = "1.0" },
            new Dictionary<string, string> { ["a"] = "1.0" });
        Assert.Equal(ConditionStatus.Valid, r.Status);
    }
}
