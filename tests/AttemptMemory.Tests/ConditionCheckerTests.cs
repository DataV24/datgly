using AttemptMemory.Core;

namespace AttemptMemory.Tests;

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
    public void SameVersions_IsValid()
    {
        var r = ConditionChecker.Evaluate(
            new Dictionary<string, string> { ["A"] = "1.0" },
            new Dictionary<string, string> { ["a"] = "1.0" });
        Assert.Equal(ConditionStatus.Valid, r.Status);
    }
}
