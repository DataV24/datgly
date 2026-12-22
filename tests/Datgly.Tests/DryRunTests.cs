using System.Security.Cryptography;
using Datgly.Core;
using Datgly.Core.Install;

namespace Datgly.Tests;

public class DryRunTests
{
    private static Dictionary<string, string> Files(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories)
            .ToDictionary(f => f, f => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(f))));

    /// <summary>The paths that the dry run says it would create or change.</summary>
    private static List<string> Announced(string output) =>
        output.ReplaceLineEndings("\n").Split('\n')
            .Where(l => l.StartsWith("  create", StringComparison.Ordinal) || l.StartsWith("  change", StringComparison.Ordinal))
            .Select(l => l[13..]).Select(l => l[..l.IndexOf(": ", StringComparison.Ordinal)]).ToList();

    [Theory]
    [InlineData(true, true, false)]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, true, true)]
    public void DryRun_ChangesNothing_AndNamesExactlyWhatInstallChanges(bool git, bool claude, bool withFiles)
    {
        using var s = new InstallSandbox();
        s.Claude.IsAvailable = claude;
        var p = s.Folder("dry", git);
        if (withFiles)
        {
            InstallSandbox.Write(Path.Combine(p, ".claude", "settings.local.json"), "{ \"permissions\": { \"allow\": [] } }");
            InstallSandbox.Write(Path.Combine(p, "CLAUDE.local.md"), "My notes\n");
            InstallSandbox.Write(Path.Combine(p, "AGENTS.md"), "Rules\n");
        }
        var before = Files(s.Root);

        Assert.Equal(0, s.DryRun(p));

        var announced = Announced(s.Output);
        Assert.Equal(before, Files(s.Root));
        Assert.DoesNotContain(s.Claude.Calls, c => !c.StartsWith("mcp get", StringComparison.Ordinal));
        Assert.Equal(claude, s.Output.Contains("claude mcp add", StringComparison.Ordinal));

        Assert.Equal(0, s.Install(p));
        var changed = Files(s.Root).Where(f => !before.TryGetValue(f.Key, out var hash) || hash != f.Value).Select(f => f.Key);
        Assert.Equal(changed.Order(StringComparer.Ordinal), announced.Order(StringComparer.Ordinal));

        Assert.Equal(0, s.DryRun(p));
        Assert.Empty(Announced(s.Output));
    }

    [Fact]
    public void DryRun_StopsWhereInstallWouldStop()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("bad");
        InstallSandbox.Write(Path.Combine(p, ".claude", "settings.local.json"), "{ not json");
        Assert.Equal(1, s.DryRun(p));
        Assert.Contains("is not valid JSON", s.Output);
    }

    [Fact]
    public void DryRun_SpeaksTheLanguageOfTheProject()
    {
        using var s = new InstallSandbox();
        Assert.Equal(0, s.DryRun(s.Folder("es"), "es"));
        Assert.Contains("no se cambió nada", s.Output);
        Assert.Contains("  crearía", s.Output);
    }

    [Fact]
    public void DryRun_OnlyGoesWithInstall()
    {
        using var p = new TempProject();
        Assert.True(DatglyCommandLine.Parse(["install", "--project", p.Root, "--dry-run"], p.Root, out _)!.DryRun);
        Assert.Null(DatglyCommandLine.Parse(["uninstall", "--project", p.Root, "--dry-run"], p.Root, out var error));
        Assert.Contains("--dry-run only goes with install", error);
    }
}
