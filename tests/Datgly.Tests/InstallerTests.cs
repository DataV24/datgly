using System.Text.Json.Nodes;
using Datgly.Core;
using Datgly.Core.Install;

namespace Datgly.Tests;

public class InstallerTests
{
    private const string OtherHooks = """
        {
            "permissions": { "allow": ["Bash(dotnet test:*)"] },
            "env": { "NOTE": "a <b> & 'c' \"d\" \\ e" },
            "hooks": {
                "PostToolUse": [ { "matcher": "Edit", "hooks": [ { "type": "command", "command": "format.cmd" } ] } ],
                "Stop": [ { "hooks": [ { "type": "command", "command": "notify.cmd", "args": ["only-one"] } ] } ]
            }
        }
        """;

    private static string SettingsPath(string p) => Path.Combine(p, ".claude", "settings.local.json");

    private static JsonObject ReadSettings(string p) => Settings.Read(SettingsPath(p));

    private static int GroupCount(string p, string hookEvent) =>
        ReadSettings(p)["hooks"]?[hookEvent] is JsonArray a ? a.Count : 0;

    private static string HandRule => "- " + string.Join("\n  ", RuleText.Rule) + "\n";

    private static string GitStatus(string p) => GitSandbox.Git(p, "status", "--porcelain", "--untracked-files=all").Trim();

    [Fact]
    public void TheRule_IsTheOneInThisRepositorysClaudeMd()
    {
        var dir = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(dir, "Datgly.slnx"))) dir = Path.GetDirectoryName(dir)!;
        Assert.True(RuleText.HasRule(File.ReadAllText(Path.Combine(dir, "CLAUDE.md"))));
    }

    [Fact]
    public void InstallingTwice_DuplicatesNothing()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("twice", git: true);
        Assert.Equal(0, s.Install(p));
        var first = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p));
        Assert.Equal(first, InstallSandbox.Snapshot(p));
        Assert.Contains($"Open a new Claude Code session in {p}", s.Output);
        Assert.Equal(1, GroupCount(p, "Stop"));
        Assert.Equal(1, GroupCount(p, "PostToolUseFailure"));
        Assert.Equal(1, GroupCount(p, "UserPromptSubmit"));
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, "CLAUDE.local.md"), RuleText.Start));
        Assert.False(File.Exists(Path.Combine(p, "CLAUDE.md")));
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, ".git", "info", "exclude"), ".attempts/"));
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, ".git", "info", "exclude"), "CLAUDE.local.md"));
        Assert.Equal("", GitStatus(p));
        Assert.Single(s.Projects, e => e.Path == p);
        Assert.False(File.Exists(Path.Combine(p, ".gitignore")));
        Assert.False(File.Exists(Path.Combine(p, ".mcp.json")));
    }

    [Fact]
    public void Install_CopiesTheExe_AndRegistersThatCopy()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("copy", git: true);
        Assert.Equal(0, s.Install(p));
        Assert.True(File.Exists(s.InstalledExe));
        var mcp = s.Claude.Get(p, "datgly");
        Assert.NotNull(mcp);
        Assert.Equal(s.InstalledExe, mcp.Value.Command);
        Assert.Equal(["serve", "--project", p], mcp.Value.Args);
        var hook = ReadSettings(p)["hooks"]!["Stop"]![0]!["hooks"]![0]!;
        Assert.Equal(s.InstalledExe, hook["command"]!.GetValue<string>());
        Assert.Equal("hook", hook["args"]![0]!.GetValue<string>());
        // The downloaded file can go.
        File.Delete(s.Exe);
        Assert.True(File.Exists(s.InstalledExe));
    }

    [Fact]
    public void Install_ADifferentBuildWithTheSameVersion_GoesToItsOwnFolder()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("rebuild", git: true);
        Assert.Equal(0, s.Install(p));
        File.WriteAllText(s.Exe, "not a program, another build");
        Assert.Equal(0, s.Install(p));
        var command = s.Claude.Get(p, "datgly")!.Value.Command;
        Assert.NotEqual(s.InstalledExe, command);
        Assert.Equal("not a program, another build", File.ReadAllText(command));
        Assert.Equal("not a program, version 1", File.ReadAllText(s.InstalledExe));
    }

    [Fact]
    public void Uninstall_LeavesFilesAsTheyWere_AndKeepsAttempts()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("restore", git: true);
        // Unusual formats on purpose: BOM, LF only, no final newline, non-ASCII text.
        InstallSandbox.Write(SettingsPath(p), "{\"env\":{\"A\":\"1\"}}", bom: true);
        InstallSandbox.Write(Path.Combine(p, "CLAUDE.md"), "# Reglas\n\n- Compilación", bom: true);
        InstallSandbox.Write(Path.Combine(p, ".attempts", "records", "one.json"), "{}");
        var before = InstallSandbox.Snapshot(p);
        var md = File.ReadAllBytes(Path.Combine(p, "CLAUDE.md"));
        Assert.Equal(0, s.Install(p));
        Assert.Equal(0, s.Install(p));
        Assert.Equal(md, File.ReadAllBytes(Path.Combine(p, "CLAUDE.md")));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
        Assert.True(File.Exists(Path.Combine(p, ".attempts", "records", "one.json")));
        Assert.Null(s.Claude.Get(p, "datgly"));
        Assert.Empty(s.Projects);
    }

    [Fact]
    public void FilesThatDidNotExist_AreRemovedAgain()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("empty", git: true);
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
        Assert.False(Directory.Exists(Path.Combine(p, ".claude")));
        Assert.False(Directory.Exists(Path.Combine(p, ".attempts")));
    }

    [Fact]
    public void OtherHooks_AreKept()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("hooks", git: true);
        InstallSandbox.Write(SettingsPath(p), OtherHooks);
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p));
        var settings = ReadSettings(p);
        Assert.Equal(2, settings["hooks"]!["Stop"]!.AsArray().Count);
        Assert.Equal("format.cmd", settings["hooks"]!["PostToolUse"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        Assert.IsType<JsonArray>(settings["hooks"]!["Stop"]![0]!["hooks"]![0]!["args"]);
        Assert.Equal("a <b> & 'c' \"d\" \\ e", settings["env"]!["NOTE"]!.GetValue<string>());
        Assert.Contains("\"a <b> & 'c'", File.ReadAllText(SettingsPath(p)));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
    }

    [Fact]
    public void EditsMadeAfterInstalling_SurviveUninstall()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("edited", git: true);
        var md = Path.Combine(p, "CLAUDE.local.md");
        InstallSandbox.Write(SettingsPath(p), OtherHooks);
        InstallSandbox.Write(md, "# Mine\r\n");
        Assert.Equal(0, s.Install(p));
        var settings = ReadSettings(p);
        settings["model"] = "opus";
        File.WriteAllBytes(SettingsPath(p), Settings.ToBytes(settings));
        File.AppendAllText(md, "- added later\r\n");
        File.AppendAllText(Path.Combine(p, ".git", "info", "exclude"), "mine.txt\n");
        // A second install must not forget that the user edited the files.
        Assert.Equal(0, s.Install(p));
        Assert.Equal(0, s.Uninstall(p));
        settings = ReadSettings(p);
        Assert.Equal("opus", settings["model"]!.GetValue<string>());
        Assert.False(Settings.HasOurHooks(settings));
        Assert.Single(settings["hooks"]!["Stop"]!.AsArray());
        Assert.Null(settings["hooks"]!["PostToolUseFailure"]);
        Assert.Equal("# Mine\r\n- added later\r\n", File.ReadAllText(md));
        var exclude = File.ReadAllText(Path.Combine(p, ".git", "info", "exclude"));
        Assert.Contains("mine.txt", exclude);
        Assert.DoesNotContain(".attempts/", exclude);
    }

    [Fact]
    public void AHandWrittenRule_AndAnExistingExcludeLine_AreNotDuplicatedOrRemoved()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("manual", git: true);
        InstallSandbox.Write(Path.Combine(p, "CLAUDE.md"), HandRule);
        File.AppendAllText(Path.Combine(p, ".git", "info", "exclude"), ".attempts/\n");
        var md = File.ReadAllBytes(Path.Combine(p, "CLAUDE.md"));
        Assert.Equal(0, s.Install(p));
        Assert.Equal(md, File.ReadAllBytes(Path.Combine(p, "CLAUDE.md")));
        Assert.False(File.Exists(Path.Combine(p, "CLAUDE.local.md")));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, ".git", "info", "exclude"), ".attempts/"));
    }

    [Fact]
    public void InstallingAgain_ReplacesAnOldBlockInClaudeLocalMd()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("old-rule", git: true);
        var md = Path.Combine(p, "CLAUDE.local.md");
        InstallSandbox.Write(md, $"# Mine\r\n\r\n{RuleText.Start}\r\nan older rule\r\n{RuleText.End}\r\n- after\r\n");
        Assert.Equal(0, s.Install(p));
        var text = File.ReadAllText(md);
        Assert.Contains(RuleText.Rule[0], text);
        Assert.DoesNotContain("an older rule", text);
        Assert.Equal(1, InstallSandbox.Count(md, RuleText.Start));
        Assert.StartsWith("# Mine", text);
        Assert.EndsWith("- after\r\n", text);
    }

    [Fact]
    public void AgentsMd_IsImported_WhenThereIsNoClaudeMd()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("agents", git: true);
        InstallSandbox.Write(Path.Combine(p, "AGENTS.md"), "# Agents\n");
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p));
        var local = File.ReadAllText(Path.Combine(p, "CLAUDE.local.md"));
        Assert.StartsWith(RuleText.AgentsImport + Environment.NewLine, local);
        Assert.Contains(RuleText.Rule[0], local);
        Assert.Equal(0, s.Install(p));
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, "CLAUDE.local.md"), RuleText.AgentsImport));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));

        var q = s.Folder("agents-and-claude", git: true);
        InstallSandbox.Write(Path.Combine(q, "AGENTS.md"), "# Agents\n");
        InstallSandbox.Write(Path.Combine(q, "CLAUDE.md"), "# Claude\n");
        Assert.Equal(0, s.Install(q));
        Assert.DoesNotContain(RuleText.AgentsImport, File.ReadAllText(Path.Combine(q, "CLAUDE.local.md")));

        // A rule written by hand in AGENTS.md counts, since Claude Code reads it through the import.
        var r = s.Folder("agents-rule", git: true);
        InstallSandbox.Write(Path.Combine(r, "AGENTS.md"), HandRule);
        Assert.Equal(0, s.Install(r, "es"));
        local = File.ReadAllText(Path.Combine(r, "CLAUDE.local.md"));
        Assert.StartsWith(RuleText.AgentsImport, local);
        Assert.Contains("in Spanish.", local);
        Assert.DoesNotContain(RuleText.Rule[0], local);
    }

    [Fact]
    public void TheLanguage_IsSaved_WrittenInTheRule_AndKept()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("language", git: true);
        var md = Path.Combine(p, "CLAUDE.local.md");
        Assert.Equal(0, s.Install(p));
        Assert.Equal("en", Installer.ReadLanguage(p));
        Assert.Contains("in English.", File.ReadAllText(md));
        Assert.Equal(0, s.Install(p, "es"));
        Assert.Equal("es", Installer.ReadLanguage(p));
        Assert.Contains("Listo. Abre una sesión nueva de Claude Code", s.Output);
        Assert.Equal(0, s.Install(p));
        Assert.Equal("es", Installer.ReadLanguage(p));
        Assert.Contains("in Spanish.", File.ReadAllText(md));
        Assert.Equal(1, InstallSandbox.Count(md, RuleText.Start));
        Assert.Equal(1, s.Install(p, "no such"));
        Assert.Equal("es", Installer.ReadLanguage(p));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Contains("Desinstalado de", s.Output);
        Assert.False(File.Exists(Path.Combine(p, ".attempts", "config.json")));
        Assert.False(File.Exists(md));
    }

    [Fact]
    public void Messages_AreInEnglish_UnlessTheLanguageIsSpanish()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("messages", git: true);
        Assert.Equal(0, s.Install(p, "fr"));
        Assert.Contains("Done. Open a new Claude Code session", s.Output);
        Assert.DoesNotContain("Listo.", s.Output);
    }

    [Fact]
    public void NextToAHandWrittenRule_OnlyTheLanguageIsAdded()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("manual-es", git: true);
        var md = Path.Combine(p, "CLAUDE.md");
        var local = Path.Combine(p, "CLAUDE.local.md");
        InstallSandbox.Write(md, HandRule);
        var before = File.ReadAllBytes(md);
        Assert.Equal(0, s.Install(p, "es"));
        Assert.Equal(before, File.ReadAllBytes(md));
        Assert.Equal(0, InstallSandbox.Count(local, RuleText.Rule[0]));
        Assert.Equal(1, InstallSandbox.Count(local, "in Spanish."));
    }

    [Fact]
    public void AFolderWithoutGit_InstallsWithAWarning()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("plain folder");
        Assert.Equal(0, s.Install(p));
        Assert.Contains("no commit and no author", s.Output);
        Assert.Equal(0, s.Uninstall(p));
        Assert.Empty(Directory.EnumerateFileSystemEntries(p));
    }

    [Fact]
    public void TwoFoldersOfOneRepository()
    {
        using var s = new InstallSandbox();
        var repo = s.Folder("mono", git: true);
        var a = s.Folder(Path.Combine("mono", "a ñ"));
        var b = s.Folder(Path.Combine("mono", "b"));
        var before = InstallSandbox.Snapshot(repo);
        Assert.Equal(0, s.Install(a));
        Assert.Equal(0, s.Install(b));
        InstallSandbox.Write(Path.Combine(a, ".attempts", "x"), "x");
        Assert.DoesNotMatch("attempts/|settings\\.local|CLAUDE\\.local", GitStatus(repo));
        Assert.Equal(0, s.Uninstall(a));
        Assert.DoesNotMatch("b/\\.claude", GitStatus(repo));
        Assert.Equal(["serve", "--project", b], s.Claude.Get(b, "datgly")!.Value.Args);
        Assert.Equal(0, s.Uninstall(b));
        Assert.Equal(before, InstallSandbox.Snapshot(repo));
        Assert.Null(s.Claude.Get(repo, "datgly"));
    }

    [Fact]
    public void ItStops_BeforeTouchingAnythingItCannotHandle()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("broken", git: true);
        InstallSandbox.Write(SettingsPath(p), "{ not json");
        var before = InstallSandbox.Snapshot(p);
        Assert.NotEqual(0, s.Install(p));
        Assert.Contains("Nothing was changed", s.Output);
        Assert.Equal(before, InstallSandbox.Snapshot(p));
        Assert.Null(s.Claude.Get(p, "datgly"));

        var q = s.Folder("foreign", git: true);
        s.Claude.Add(q, "datgly", "other.exe");
        Assert.NotEqual(0, s.Install(q));
        Assert.Equal("other.exe", s.Claude.Get(q, "datgly")!.Value.Command);
        Assert.Equal(0, s.Uninstall(q));
        Assert.Equal("other.exe", s.Claude.Get(q, "datgly")!.Value.Command);

        Assert.NotEqual(0, s.Install(Path.GetPathRoot(p)!));
        Assert.NotEqual(0, s.Install(Path.Combine(p, "no such folder")));
    }

    // ---------- without claude in PATH ----------

    [Fact]
    public void WithoutClaude_WritesMcpJson_ExcludesIt_AndApprovesTheServer()
    {
        using var s = new InstallSandbox();
        s.Claude.IsAvailable = false;
        var p = s.Folder("desktop-only", git: true);
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p, "es"));
        var mcp = Settings.Read(Path.Combine(p, ".mcp.json"));
        var server = mcp["mcpServers"]!["datgly"]!;
        Assert.Equal("stdio", server["type"]!.GetValue<string>());
        Assert.Equal(s.InstalledExe, server["command"]!.GetValue<string>());
        Assert.Equal("serve", server["args"]![0]!.GetValue<string>());
        Assert.Equal("datgly", ReadSettings(p)["enabledMcpjsonServers"]![0]!.GetValue<string>());
        Assert.Contains(".mcp.json", File.ReadAllText(Path.Combine(p, ".git", "info", "exclude")));
        Assert.Equal("", GitStatus(p));
        Assert.Contains("aprobar el servidor MCP 'datgly'", s.Output);
        Assert.DoesNotContain(s.Claude.Calls, c => c.StartsWith("mcp add", StringComparison.Ordinal));

        Assert.Equal(0, s.Install(p, "es"));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
    }

    [Fact]
    public void WithoutClaude_KeepsOtherServersInMcpJson()
    {
        using var s = new InstallSandbox();
        s.Claude.IsAvailable = false;
        var p = s.Folder("mcp-json");
        var path = Path.Combine(p, ".mcp.json");
        InstallSandbox.Write(path, """{ "mcpServers": { "other": { "command": "other.exe" } } }""");
        Assert.Equal(0, s.Install(p));
        var mcp = Settings.Read(path);
        Assert.NotNull(mcp["mcpServers"]!["other"]);
        Assert.NotNull(mcp["mcpServers"]!["datgly"]);
        // An edit after installing: uninstall takes out only its own server.
        mcp["mcpServers"]!["third"] = new JsonObject { ["command"] = "third.exe" };
        File.WriteAllBytes(path, Settings.ToBytes(mcp));
        Assert.Equal(0, s.Uninstall(p));
        mcp = Settings.Read(path);
        Assert.Null(mcp["mcpServers"]!["datgly"]);
        Assert.NotNull(mcp["mcpServers"]!["other"]);
        Assert.NotNull(mcp["mcpServers"]!["third"]);
    }

    [Fact]
    public void WithoutClaude_AMcpJsonInGit_IsNotChanged()
    {
        using var s = new InstallSandbox();
        s.Claude.IsAvailable = false;
        var p = s.Folder("shared-mcp", git: true);
        InstallSandbox.Write(Path.Combine(p, ".mcp.json"), "{}");
        GitSandbox.Git(p, "add", ".mcp.json");
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(1, s.Install(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
    }

    [Fact]
    public void InstallingWithClaude_AfterAnInstallWithout_MovesTheServerToClaude()
    {
        using var s = new InstallSandbox();
        s.Claude.IsAvailable = false;
        var p = s.Folder("switch", git: true);
        var before = InstallSandbox.Snapshot(p);
        Assert.Equal(0, s.Install(p));
        s.Claude.IsAvailable = true;
        Assert.Equal(0, s.Install(p));
        Assert.False(File.Exists(Path.Combine(p, ".mcp.json")));
        Assert.Null(ReadSettings(p)["enabledMcpjsonServers"]);
        Assert.NotNull(s.Claude.Get(p, "datgly"));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
    }

    // ---------- update ----------

    [Fact]
    public void Update_PointsEveryInstalledProjectAtTheNewExe_AndDeletesUnusedVersions()
    {
        using var s = new InstallSandbox();
        var a = s.Folder("pub-a", git: true);
        var b = s.Folder("pub-b");
        s.Claude.IsAvailable = false;
        var c = s.Folder("pub-c", git: true);
        Assert.Equal(0, s.Install(c));
        s.Claude.IsAvailable = true;
        InstallSandbox.Write(SettingsPath(a), OtherHooks);
        var before = InstallSandbox.Snapshot(a);
        Assert.Equal(0, s.Install(a));
        Assert.Equal(0, s.Install(b));
        var v1 = s.InstalledExe;

        foreach (var version in new[] { "2.0.0", "3.0.0" })
        {
            s.Version = version;
            var download = Path.Combine(s.Root, "download" + version, Settings.ExeName);
            InstallSandbox.Write(download, "not a program, version " + version);
            Assert.Equal(0, s.Update(download));
        }

        foreach (var p in new[] { a, b })
        {
            var hooks = ReadSettings(p)["hooks"]!;
            Assert.Equal(s.InstalledExe, hooks["PostToolUseFailure"]!.AsArray().Last()!["hooks"]![0]!["command"]!.GetValue<string>());
            Assert.Equal(s.InstalledExe, s.Claude.Get(p, "datgly")!.Value.Command);
        }
        Assert.Equal(s.InstalledExe, Settings.McpJsonCommand(Settings.Read(Path.Combine(c, ".mcp.json"))));
        // 1.0.0 is unused and older than the previous version, so it goes; 2.0.0 stays as the previous one.
        Assert.False(File.Exists(v1));
        Assert.True(File.Exists(Path.Combine(s.Paths.Bin, "2.0.0", Settings.ExeName)));

        Assert.Equal(0, s.Uninstall(a));
        Assert.Equal(before, InstallSandbox.Snapshot(a));
        Assert.Equal(0, s.Uninstall(b));
        Assert.Equal(0, s.Uninstall(c));
        Assert.False(File.Exists(Path.Combine(c, ".mcp.json")));
    }

    [Fact]
    public void Update_WithNothingInstalled_SaysSo()
    {
        using var s = new InstallSandbox();
        Assert.Equal(0, s.Update(s.Exe));
        Assert.Contains("No project has Datgly installed", s.Output);
    }

    // ---------- migration from AttemptMemory ----------

    private const string LegacyExe = @"C:\Users\someone\.attemptmemory\server\abc1234-20261218000000\AttemptMemory.Server.exe";

    /// <summary>A project as the AttemptMemory scripts left it, with its entry in the old projects.json.</summary>
    private static (string Folder, string Before) LegacyInstall(InstallSandbox s, string name)
    {
        var p = s.Folder(name, git: true);
        InstallSandbox.Write(SettingsPath(p), OtherHooks);
        InstallSandbox.Write(Path.Combine(p, "CLAUDE.md"), "# Mine\n");
        var before = InstallSandbox.Snapshot(p);
        var entry = new ProjectEntry
        {
            Path = p,
            GitRoot = p,
            Settings = TrackedFiles.NewRecord(SettingsPath(p), false),
            ClaudeLocal = TrackedFiles.NewRecord(Path.Combine(p, "CLAUDE.local.md"), false),
        };
        var exclude = Path.Combine(p, ".git", "info", "exclude");
        entry.Exclude = TrackedFiles.NewExcludeRecord(exclude);
        entry.Exclude.Lines = [".attempts/", ".claude/settings.local.json", "CLAUDE.local.md"];
        entry.Exclude.Added = [.. entry.Exclude.Lines];

        var settings = Settings.Read(SettingsPath(p));
        var legacyHook = new JsonObject { ["type"] = "command", ["command"] = LegacyExe, ["args"] = new JsonArray("--hook", "--project", p), ["timeout"] = 5 };
        settings["hooks"]!["Stop"]!.AsArray().Add(new JsonObject { ["hooks"] = new JsonArray(legacyHook) });
        settings["hooks"]!["UserPromptSubmit"] = new JsonArray(new JsonObject { ["hooks"] = new JsonArray(legacyHook.DeepClone()) });
        TrackedFiles.Write(entry.Settings, SettingsPath(p), Settings.ToBytes(settings));
        TrackedFiles.Write(entry.Exclude, exclude, ExcludeLines.WithLines(TrackedFiles.ReadBytes(exclude), entry.Exclude.Added));
        TrackedFiles.Write(entry.ClaudeLocal, Path.Combine(p, "CLAUDE.local.md"),
            TrackedFiles.Utf8.GetBytes($"{RuleText.LegacyStart}\r\nLines from AttemptMemory ...\r\n{RuleText.LegacyEnd}\r\n"));
        // An even older version wrote the block in CLAUDE.md too.
        File.AppendAllText(Path.Combine(p, "CLAUDE.md"), $"\n{RuleText.LegacyStart}\nold\n{RuleText.LegacyEnd}\n");
        s.Claude.Add(p, "attempts", LegacyExe, "--project", p);

        var list = ProjectList.Read(s.Paths.LegacyProjectsFile);
        list.Add(entry);
        ProjectList.Save(s.Paths.LegacyProjectsFile, list);
        return (p, before);
    }

    [Fact]
    public void Install_MigratesAnAttemptMemoryInstall()
    {
        using var s = new InstallSandbox();
        var (p, before) = LegacyInstall(s, "legacy");
        var (other, _) = LegacyInstall(s, "legacy-other");

        Assert.Equal(0, s.Install(p, "es"));

        Assert.Contains("AttemptMemory", s.Output);
        Assert.Null(s.Claude.Get(p, "attempts"));
        Assert.NotNull(s.Claude.Get(p, "datgly"));
        var settings = ReadSettings(p);
        Assert.False(Settings.HasLegacyHooks(settings));
        Assert.True(Settings.HasOurHooks(settings));
        Assert.Equal("notify.cmd", settings["hooks"]!["Stop"]![0]!["hooks"]![0]!["command"]!.GetValue<string>());
        var local = File.ReadAllText(Path.Combine(p, "CLAUDE.local.md"));
        Assert.DoesNotContain(RuleText.LegacyStart, local);
        Assert.Contains(RuleText.Start, local);
        Assert.Equal("# Mine\n", File.ReadAllText(Path.Combine(p, "CLAUDE.md")));
        Assert.Single(s.Projects, e => e.Path == p);
        // The other project stays in the old list until it is installed too, and the output names it.
        Assert.Single(ProjectList.Read(s.Paths.LegacyProjectsFile), e => e.Path == other);
        Assert.Contains(other, s.Output);
        Assert.Equal("?? CLAUDE.md", GitStatus(p));

        // Uninstall restores what was there before AttemptMemory, since the old records came along.
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(before, InstallSandbox.Snapshot(p));

        Assert.Equal(0, s.Install(other));
        Assert.False(File.Exists(s.Paths.LegacyProjectsFile));
    }

    [Fact]
    public void Uninstall_RemovesAnAttemptMemoryInstallThatWasNeverMigrated()
    {
        using var s = new InstallSandbox();
        var (p, before) = LegacyInstall(s, "legacy-only");
        Assert.Equal(0, s.Uninstall(p));
        Assert.Null(s.Claude.Get(p, "attempts"));
        Assert.Equal(before, InstallSandbox.Snapshot(p));
        Assert.False(File.Exists(s.Paths.LegacyProjectsFile));
    }

    [Fact]
    public void Install_MigratesLegacyLeftoversWithoutAnEntry()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("leftovers", git: true);
        InstallSandbox.Write(Path.Combine(p, "CLAUDE.local.md"), $"# Mine\r\n\r\n{RuleText.LegacyStart}\r\nold\r\n{RuleText.LegacyEnd}\r\n");
        s.Claude.Add(p, "attempts", LegacyExe);
        s.Claude.Add(p, "unrelated", "x.exe");
        Assert.Equal(0, s.Install(p));
        Assert.Null(s.Claude.Get(p, "attempts"));
        Assert.NotNull(s.Claude.Get(p, "unrelated"));
        var local = File.ReadAllText(Path.Combine(p, "CLAUDE.local.md"));
        Assert.StartsWith("# Mine\r\n", local);
        Assert.DoesNotContain("old", local);
        Assert.Equal(1, InstallSandbox.Count(Path.Combine(p, "CLAUDE.local.md"), RuleText.Start));
    }

    [Fact]
    public void AnAttemptsServerThatIsNotAttemptMemory_IsLeftAlone()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("other-attempts", git: true);
        s.Claude.Add(p, "attempts", "something-else.exe");
        Assert.Equal(0, s.Install(p));
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal("something-else.exe", s.Claude.Get(p, "attempts")!.Value.Command);
    }

    [Fact]
    public void AnEntryOfTheEarliestVersion_RestoresClaudeMdExactly()
    {
        using var s = new InstallSandbox();
        var p = s.Folder("claude-md-record", git: true);
        var md = Path.Combine(p, "CLAUDE.md");
        InstallSandbox.Write(md, "# Mine\n");
        var original = File.ReadAllBytes(md);
        Assert.Equal(0, s.Install(p));
        // Rewrite the entry the way the earliest version left it: the block in CLAUDE.md, no claudeLocal.
        var entries = s.Projects;
        var entry = entries.Single();
        TrackedFiles.Restore(entry.ClaudeLocal, Path.Combine(p, "CLAUDE.local.md"));
        entry.ClaudeLocal = null;
        entry.ClaudeMd = TrackedFiles.NewRecord(md, false);
        TrackedFiles.Write(entry.ClaudeMd, md, File.ReadAllBytes(md).Concat(TrackedFiles.Utf8.GetBytes($"\n{RuleText.LegacyStart}\nold\n{RuleText.LegacyEnd}\n")).ToArray());
        ProjectList.Save(s.Paths.ProjectsFile, entries);

        Assert.Equal(0, s.Install(p));
        Assert.Equal(original, File.ReadAllBytes(md));
        Assert.True(File.Exists(Path.Combine(p, "CLAUDE.local.md")));
        Assert.Null(s.Projects.Single().ClaudeMd);
        Assert.Equal(0, s.Uninstall(p));
        Assert.Equal(original, File.ReadAllBytes(md));
        Assert.False(File.Exists(Path.Combine(p, "CLAUDE.local.md")));
    }

    // ---------- stats ----------

    [Fact]
    public void Stats_PrintsTheVersion_AndNeverTheTextOfSearchesOrRecords()
    {
        using var p = new TempProject();
        var store = new AttemptStore(p.Root);
        var logger = new AttemptLogger(store, _ => new SourceInfo("abc1234", "Ana Secreta"), "C:/nohome");
        logger.Log(new LogRequest("Goal zebra-goal", "Attempt zebra-attempt", "failed", "Cause zebra-cause", Error: "zebra-error: boom"));
        var usage = new AttemptUsageLog(p.Root, homePath: "C:/nohome");
        usage.Record("find_attempts", "zebra-search", "[a1b2c3d4] FAILED x1 | zebra-attempt", ok: true);
        usage.Record(AttemptHook.FailureTool, "zebra-error: boom", "0 attempts.", ok: true);
        usage.Record(AttemptHook.PromptTool, "zebra-prompt", "0 attempts.", ok: true);
        File.WriteAllText(Path.Combine(store.AttemptsDirectory, "sources.json"), """[{ "name": "zebra-source", "url": "https://example.com/zebra.git" }]""");

        var options = DatglyCommandLine.Parse(["stats", "--project", p.Root], p.Root, out _)!;
        var output = new StringWriter();
        Assert.Equal(0, DatglyCommandLine.RunReport(options, output, TextWriter.Null, version: "9.8.7"));
        var text = output.ToString();

        Assert.StartsWith("Datgly 9.8.7" + Environment.NewLine, text);
        Assert.DoesNotContain("zebra", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Ana", text);
        Assert.DoesNotContain("boom", text);
        // Every line after the version is a label followed by numbers.
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1))
            Assert.Matches(@"^[a-z_ A-Z]+: (\d|never|\d{4}-)", line);
    }
}
