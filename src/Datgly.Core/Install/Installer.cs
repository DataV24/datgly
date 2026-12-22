using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Datgly.Core.Install;

/// <summary>
/// datgly install, uninstall and update. Install copies the running program to ~/.datgly/bin/&lt;version&gt;/,
/// registers the MCP server and the hooks with that copy, writes the usage rule in CLAUDE.local.md and keeps
/// all of it out of git. Running it again changes nothing. Uninstall puts every file back and never deletes
/// .attempts/, which holds the user's records. An AttemptMemory install (the old name) is migrated.
/// </summary>
public sealed partial class Installer(DatglyPaths paths, IClaudeCli claude, TextWriter output)
{
    private string _language = "en";

    private void Say(string english, string spanish) => output.WriteLine(_language == "es" ? spanish : english);

    private void Warn(string english, string spanish) => Say("warning: " + english, "aviso: " + spanish);

    private InstallException Failure(string english, string spanish) => new(_language == "es" ? spanish : english);

    public static string NormalizePath(string path)
    {
        var full = Path.GetFullPath(path);
        return full == Path.GetPathRoot(full) ? full : full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    // ---------- install ----------

    /// <summary>
    /// Returns the exit code. Problems found before any change leave everything as it was. With <paramref name="dryRun"/>
    /// it makes the same checks, says what it would change and changes nothing.
    /// </summary>
    public int Install(string project, string? language, string currentExe, string version, bool dryRun = false)
    {
        try
        {
            return InstallCore(project, language, currentExe, version, dryRun);
        }
        catch (InstallException ex)
        {
            output.WriteLine(ex.Message);
            return 1;
        }
    }

    private int InstallCore(string project, string? language, string currentExe, string version, bool dryRun)
    {
        var directory = NormalizePath(project);
        var saved = Directory.Exists(directory) ? ReadLanguage(directory) : null;
        language = language?.Trim().ToLowerInvariant();
        _language = language ?? saved ?? RuleText.DefaultLanguage;

        // 1. Check everything before changing anything.
        if (!Directory.Exists(directory))
            throw Failure($"Folder not found: {directory}", $"No se encontró la carpeta: {directory}");
        if (directory == Path.GetPathRoot(directory))
            throw Failure("Choose a project folder, not the root of a drive.", "Elige la carpeta de un proyecto, no la raíz de un disco.");
        if (language is not null && !RuleText.IsLanguageCode(language))
        {
            _language = saved ?? RuleText.DefaultLanguage;
            throw Failure($"--language takes a language code such as es or en, not '{language}'. Nothing was changed.",
                $"--language recibe un código de idioma como es o en, no '{language}'. No se cambió nada.");
        }
        language ??= saved ?? RuleText.DefaultLanguage;

        var settingsPath = Path.Combine(directory, ".claude", "settings.local.json");
        var localPath = Path.Combine(directory, RuleText.LocalFile);
        var mcpJsonPath = Path.Combine(directory, ".mcp.json");
        var settings = ReadOrFail(settingsPath);
        var git = GitContext.Read(directory);
        var useLocal = claude.IsAvailable;
        string? legacyMcp = null;
        JsonObject? mcpJson = null;
        if (useLocal)
        {
            var command = ClaudeCli.LocalMcpCommand(claude, directory, Settings.ServerName);
            if (command is not null && !Settings.IsDatglyCommand(command))
                throw Failure($"There is already an MCP server named 'datgly' here that is not Datgly ({command}). Nothing was changed.",
                    $"Ya hay aquí un servidor MCP llamado 'datgly' que no es Datgly ({command}). No se cambió nada.");
            var old = ClaudeCli.LocalMcpCommand(claude, directory, Settings.LegacyServerName);
            if (Settings.IsLegacyExe(old)) legacyMcp = old;
        }
        else
        {
            mcpJson = ReadOrFail(mcpJsonPath);
            var command = Settings.McpJsonCommand(mcpJson);
            if (command is not null && !Settings.IsDatglyCommand(command))
                throw Failure($"{mcpJsonPath} already has an MCP server named 'datgly' that is not Datgly ({command}). Nothing was changed.",
                    $"{mcpJsonPath} ya tiene un servidor MCP llamado 'datgly' que no es Datgly ({command}). No se cambió nada.");
            if (File.Exists(mcpJsonPath) && git is not null && GitContext.IsTracked(directory, ".mcp.json"))
                throw Failure($"claude was not found in PATH, and this project's .mcp.json is in git, so Datgly cannot add itself there without changing a shared file. Install the claude command (https://code.claude.com/docs) and run install again. Nothing was changed.",
                    $"No se encontró claude en el PATH, y el .mcp.json de este proyecto está en git: Datgly no puede agregarse ahí sin cambiar un archivo compartido. Instala el comando claude (https://code.claude.com/docs) y vuelve a correr install. No se cambió nada.");
        }

        var entries = ProjectList.Read(paths.ProjectsFile);
        var entry = ProjectList.Find(entries, directory);
        var legacyEntries = ProjectList.Read(paths.LegacyProjectsFile);
        var legacyEntry = ProjectList.Find(legacyEntries, directory);
        var migrating = legacyMcp is not null || legacyEntry is not null || Settings.HasLegacyHooks(settings)
            || TrackedFiles.ReadText(localPath).Contains(RuleText.LegacyStart)
            || TrackedFiles.ReadText(Path.Combine(directory, "CLAUDE.md")).Contains(RuleText.LegacyStart);
        if (dryRun)
        {
            Preview(directory, language, BinaryTarget(currentExe, version), git, settings, mcpJson, legacyMcp, entry ?? legacyEntry);
            return 0;
        }
        if (migrating)
            Say("Found an AttemptMemory install (Datgly's old name); moving it to Datgly.",
                "Encontré una instalación de AttemptMemory (el nombre anterior de Datgly); la paso a Datgly.");

        // 2. The .exe, copied where it stays, so the downloaded one can be moved or deleted.
        var exe = InstallBinary(currentExe, version);
        Say($"Copied Datgly {version} to {exe}", $"Copié Datgly {version} a {exe}");

        // 3. Remember how things were, before touching them. An AttemptMemory entry keeps its records.
        if (entry is null)
        {
            if (legacyEntry is not null)
            {
                entry = legacyEntry;
                legacyEntries.Remove(legacyEntry);
            }
            else
            {
                entry = new ProjectEntry
                {
                    Path = directory,
                    CreatedClaudeDir = !Directory.Exists(Path.GetDirectoryName(settingsPath)),
                    Settings = TrackedFiles.NewRecord(settingsPath, Settings.HasOurHooks(settings) || Settings.HasLegacyHooks(settings)),
                };
            }
            entries.Add(entry);
        }
        var localText = TrackedFiles.ReadText(localPath);
        entry.ClaudeLocal ??= TrackedFiles.NewRecord(localPath, localText.Contains(RuleText.Start) || localText.Contains(RuleText.LegacyStart));
        if (git is not null)
        {
            entry.GitRoot = git.Root;
            entry.Exclude ??= TrackedFiles.NewExcludeRecord(git.Exclude);
            entry.Exclude.Lines = git.Lines(!useLocal);
        }

        // 4. The MCP server. First, because it is the step most likely to fail.
        if (useLocal)
        {
            if (legacyMcp is not null)
            {
                claude.Run(directory, "mcp", "remove", Settings.LegacyServerName, "-s", "local");
                Say("Removed the old MCP server 'attempts' (AttemptMemory)", "Quité el servidor MCP viejo 'attempts' (AttemptMemory)");
            }
            claude.Run(directory, "mcp", "remove", Settings.ServerName, "-s", "local");
            var r = claude.Run(directory, "mcp", "add", "--transport", "stdio", Settings.ServerName, "-s", "local", "--", exe, "serve", "--project", directory);
            if (r.ExitCode != 0)
                throw Failure($"claude mcp add failed: {r.Message}\nNo project files were changed.",
                    $"Falló claude mcp add: {r.Message}\nNo se cambió ningún archivo del proyecto.");
            Say($"Registered the MCP server 'datgly' with claude mcp add (local scope), pointing at {directory}",
                $"Registré el servidor MCP 'datgly' con claude mcp add (alcance local), apuntando a {directory}");
            if (entry.Mcp == "file" && RemoveMcpJson(entry, directory))
                Say($"Removed the 'datgly' server from {mcpJsonPath}: claude mcp add replaces it",
                    $"Quité el servidor 'datgly' de {mcpJsonPath}: claude mcp add lo reemplaza");
            entry.Mcp = "local";
        }
        else
        {
            entry.McpJson ??= TrackedFiles.NewRecord(mcpJsonPath, Settings.McpJsonCommand(mcpJson!) is not null);
            Settings.SetMcpJsonServer(mcpJson!, exe, directory);
            if (!Settings.SameAs(mcpJsonPath, mcpJson!))
                TrackedFiles.Write(entry.McpJson, mcpJsonPath, Settings.ToBytes(mcpJson!));
            Say($"claude was not found in PATH, so the MCP server 'datgly' is in {mcpJsonPath}",
                $"No encontré claude en el PATH, así que el servidor MCP 'datgly' quedó en {mcpJsonPath}");
            if (entry.Mcp != "file" && legacyEntry is not null)
                Warn("without claude in PATH the old MCP server 'attempts' could not be removed. Remove it with: claude mcp remove attempts -s local",
                    "sin claude en el PATH no pude quitar el servidor MCP viejo 'attempts'. Quítalo con: claude mcp remove attempts -s local");
            entry.Mcp = "file";
        }
        SaveLists(entries, legacyEntries, legacyEntry is not null);

        // 5. Hooks, and the approval of the .mcp.json server.
        var hadLegacyHooks = Settings.RemoveHooks(settings, Settings.IsLegacyHook);
        Settings.AddOurHooks(settings, exe, directory);
        if (useLocal) Settings.RemoveMcpJsonApproval(settings);
        else Settings.ApproveMcpJsonServer(settings);
        if (!Settings.SameAs(settingsPath, settings))
        {
            TrackedFiles.Write(entry.Settings, settingsPath, Settings.ToBytes(settings));
            Say($"Added the {string.Join(", ", Settings.HookEvents)} hooks to {settingsPath}",
                $"Agregué los hooks {string.Join(", ", Settings.HookEvents)} a {settingsPath}");
            if (!useLocal)
                Say("and approved the 'datgly' server of .mcp.json there (enabledMcpjsonServers)",
                    "y ahí mismo aprobé el servidor 'datgly' de .mcp.json (enabledMcpjsonServers)");
        }
        else Say($"The hooks are already in {settingsPath}", $"Los hooks ya están en {settingsPath}");
        if (hadLegacyHooks) Say("Removed the old AttemptMemory hooks", "Quité los hooks viejos de AttemptMemory");

        // 6. git exclude.
        if (git is not null)
        {
            var bytes = TrackedFiles.ReadBytes(git.Exclude);
            var missing = ExcludeLines.Missing(bytes, entry.Exclude!.Lines);
            if (missing.Count > 0)
            {
                entry.Exclude.Added = entry.Exclude.Added.Concat(missing).Distinct(StringComparer.Ordinal).ToList();
                SaveLists(entries, legacyEntries, false);
                TrackedFiles.Write(entry.Exclude, git.Exclude, ExcludeLines.WithLines(bytes, missing));
                Say($"Added {string.Join(", ", missing)} to {git.Exclude}, so git ignores them",
                    $"Agregué {string.Join(", ", missing)} a {git.Exclude}, para que git los ignore");
            }
            else Say($"{git.Exclude} already excludes them", $"{git.Exclude} ya los excluye");
        }

        // 7. The rule in CLAUDE.local.md. A block that an earlier version left in CLAUDE.md goes first.
        if (RemoveLegacyRule(entry, directory))
            Say($"Removed the usage rule that an earlier version wrote in {Path.Combine(directory, "CLAUDE.md")}",
                $"Quité la regla de uso que una versión anterior escribió en {Path.Combine(directory, "CLAUDE.md")}");
        SaveLists(entries, legacyEntries, false);
        var current = TrackedFiles.ReadBytes(localPath);
        var next = RuleText.LocalBytesWithRule(directory, entry.GitRoot, language);
        if (next is not null && TrackedFiles.Base64(next) != TrackedFiles.Base64(current))
        {
            TrackedFiles.Write(entry.ClaudeLocal, localPath, next);
            if (current is null && TrackedFiles.ReadText(localPath).StartsWith(RuleText.AgentsImport, StringComparison.Ordinal))
                Say($"Wrote the usage rule in {localPath}, after an import of AGENTS.md so Claude Code keeps reading it",
                    $"Escribí la regla de uso en {localPath}, después de importar AGENTS.md para que Claude Code lo siga leyendo");
            else Say($"Wrote the usage rule in {localPath}", $"Escribí la regla de uso en {localPath}");
        }
        else if (RuleText.RuleElsewhere(directory))
            Say("The usage rule is already in the project's instructions", "La regla de uso ya está en las instrucciones del proyecto");
        else Say($"The usage rule is already in {localPath}", $"La regla de uso ya está en {localPath}");
        SaveLists(entries, legacyEntries, false);

        // 8. The language of the records.
        if (ReadLanguage(directory) != language) WriteLanguage(directory, language);
        Say($"Records are written in '{language}' (.attempts{Path.DirectorySeparatorChar}config.json)",
            $"Los registros se escriben en '{language}' (.attempts{Path.DirectorySeparatorChar}config.json)");

        // 9. What the user should know.
        if (git is null)
            Warn($"{directory} has no git (or git was not found): records will have no commit and no author.",
                $"{directory} no tiene git (o no encontré git): los registros no tendrán commit ni autor.");
        else if (git.Prefix.Length > 0 && useLocal)
            Warn($"this folder is inside the git repository {git.Root}. Claude Code keeps local MCP servers per repository, so 'datgly' applies to all of it, with --project pointing here.",
                $"esta carpeta está dentro del repositorio git {git.Root}. Claude Code guarda los servidores MCP locales por repositorio, así que 'datgly' aplica a todo el repositorio, con --project apuntando aquí.");
        if (migrating)
        {
            var others = legacyEntries.Select(e => e.Path).ToList();
            if (others.Count > 0)
                Say($"Other projects still have AttemptMemory: {string.Join(", ", others)}. Run datgly install in each of them.",
                    $"Otros proyectos todavía tienen AttemptMemory: {string.Join(", ", others)}. Corre datgly install en cada uno.");
            else if (Directory.Exists(paths.LegacyHome))
                Say($"Datgly no longer uses {paths.LegacyHome}; you can delete that folder.",
                    $"Datgly ya no usa {paths.LegacyHome}; puedes borrar esa carpeta.");
        }
        Say("", "");
        if (!useLocal)
            Say("The first time, Claude Code may ask you to approve the MCP server 'datgly' from .mcp.json: approve it. If it shows as pending approval, open claude in that folder once and approve it.",
                "La primera vez, Claude Code puede pedirte aprobar el servidor MCP 'datgly' de .mcp.json: apruébalo. Si aparece como pendiente de aprobación, abre claude una vez en esa carpeta y apruébalo.");
        Say($"Done. Open a new Claude Code session in {directory} to load Datgly; close the one you have open there first.",
            $"Listo. Abre una sesión nueva de Claude Code en {directory} para cargar Datgly; si tienes una abierta ahí, ciérrala primero.");
        return 0;
    }

    /// <summary>
    /// What install would do, one line per file. It computes each file the way install does and compares it with what is
    /// there; it writes nothing and only asks claude which servers it has. <paramref name="settings"/> and
    /// <paramref name="mcpJson"/> are changed in memory.
    /// </summary>
    private void Preview(string directory, string language, string exe, GitContext? git, JsonObject settings, JsonObject? mcpJson,
        string? legacyMcp, ProjectEntry? entry)
    {
        void Line(string path, bool changes, string english, string spanish)
        {
            if (!changes) Say($"  no change  {path}", $"  sin cambios {path}");
            else if (File.Exists(path)) Say($"  change     {path}: {english}", $"  cambiaría   {path}: {spanish}");
            else Say($"  create     {path}: {english}", $"  crearía     {path}: {spanish}");
        }

        Say($"Dry run for {directory}. This is what install would do; nothing was changed.",
            $"Simulación para {directory}. Esto es lo que haría install; no se cambió nada.");
        Line(exe, !File.Exists(exe), "a copy of this program", "una copia de este programa");
        Line(paths.ProjectsFile, entry is null || !File.Exists(paths.ProjectsFile),
            "remembers this project and how its files were, for update and uninstall", "recuerda este proyecto y cómo estaban sus archivos, para update y uninstall");

        var mcpJsonPath = Path.Combine(directory, ".mcp.json");
        if (mcpJson is null)
        {
            if (legacyMcp is not null)
                Say("  run        claude mcp remove attempts -s local", "  correría    claude mcp remove attempts -s local");
            Say($"  run        claude mcp add --transport stdio {Settings.ServerName} -s local -- \"{exe}\" serve --project \"{directory}\" (replaces the one there, if any)",
                $"  correría    claude mcp add --transport stdio {Settings.ServerName} -s local -- \"{exe}\" serve --project \"{directory}\" (reemplaza al que haya)");
            if (entry?.Mcp == "file" && File.Exists(mcpJsonPath))
                Line(mcpJsonPath, true, "without the datgly server, which claude mcp add replaces", "sin el servidor datgly, que claude mcp add reemplaza");
        }
        else
        {
            Settings.SetMcpJsonServer(mcpJson, exe, directory);
            Line(mcpJsonPath, !Settings.SameAs(mcpJsonPath, mcpJson), "the datgly MCP server (claude was not found in PATH)", "el servidor MCP datgly (no encontré claude en el PATH)");
        }

        var settingsPath = Path.Combine(directory, ".claude", "settings.local.json");
        Settings.RemoveHooks(settings, Settings.IsLegacyHook);
        Settings.AddOurHooks(settings, exe, directory);
        if (mcpJson is null) Settings.RemoveMcpJsonApproval(settings);
        else Settings.ApproveMcpJsonServer(settings);
        Line(settingsPath, !Settings.SameAs(settingsPath, settings),
            $"the hooks {string.Join(", ", Settings.HookEvents)}", $"los hooks {string.Join(", ", Settings.HookEvents)}");

        if (git is not null)
        {
            var missing = ExcludeLines.Missing(TrackedFiles.ReadBytes(git.Exclude), git.Lines(mcpJson is not null));
            var lines = string.Join(", ", missing);
            Line(git.Exclude, missing.Count > 0, $"excludes {lines} from git", $"excluye {lines} de git");
        }

        var claudePath = Path.Combine(directory, "CLAUDE.md");
        var claudeText = TrackedFiles.ReadText(claudePath);
        if (claudeText.Contains(RuleText.Start) || claudeText.Contains(RuleText.LegacyStart))
            Line(claudePath, true, "without the block an earlier version wrote", "sin el bloque que escribió una versión anterior");

        var localPath = Path.Combine(directory, RuleText.LocalFile);
        var next = RuleText.LocalBytesWithRule(directory, git?.Root, language);
        Line(localPath, next is not null && TrackedFiles.Base64(next) != TrackedFiles.Base64(TrackedFiles.ReadBytes(localPath)),
            "the usage rule, between markers", "la regla de uso, entre marcas");
        Line(Path.Combine(directory, ".attempts", "config.json"), ReadLanguage(directory) != language,
            $"the language of the records ({language})", $"el idioma de los registros ({language})");
    }

    // ---------- uninstall ----------

    public int Uninstall(string project)
    {
        try
        {
            return UninstallCore(project);
        }
        catch (InstallException ex)
        {
            output.WriteLine(ex.Message);
            return 1;
        }
    }

    private int UninstallCore(string project)
    {
        var directory = NormalizePath(project);
        _language = (Directory.Exists(directory) ? ReadLanguage(directory) : null) ?? RuleText.DefaultLanguage;
        var entries = ProjectList.Read(paths.ProjectsFile);
        var legacyEntries = ProjectList.Read(paths.LegacyProjectsFile);
        var entry = ProjectList.Find(entries, directory);
        var legacyEntry = entry is null ? ProjectList.Find(legacyEntries, directory) : null;
        entry ??= legacyEntry;
        if (entry is null)
        {
            Say($"Datgly is not installed in {directory}. Nothing was changed.", $"Datgly no está instalado en {directory}. No se cambió nada.");
            return 0;
        }
        var others = entries.Where(e => e != entry).ToList();
        if (legacyEntry is not null) legacyEntries.Remove(legacyEntry);

        if (!Directory.Exists(directory))
        {
            SaveLists(others, legacyEntries, legacyEntry is not null);
            Say($"{directory} no longer exists; removed it from the list. Its MCP entry may remain in Claude Code's configuration.",
                $"{directory} ya no existe; lo quité de la lista. Su servidor MCP puede seguir en la configuración de Claude Code.");
            return 0;
        }

        // 1. The MCP server.
        if (entry.Mcp == "file")
        {
            if (RemoveMcpJson(entry, directory))
                Say($"Removed the MCP server 'datgly' from {Path.Combine(directory, ".mcp.json")}",
                    $"Quité el servidor MCP 'datgly' de {Path.Combine(directory, ".mcp.json")}");
        }
        else
        {
            if (!claude.IsAvailable)
                throw Failure("claude was not found in PATH, and it is needed to remove the MCP server. Nothing was changed.",
                    "No encontré claude en el PATH, y hace falta para quitar el servidor MCP. No se cambió nada.");
            foreach (var name in new[] { Settings.ServerName, Settings.LegacyServerName })
            {
                var command = ClaudeCli.LocalMcpCommand(claude, directory, name);
                if (!(name == Settings.ServerName ? Settings.IsDatglyCommand(command) : Settings.IsLegacyExe(command))) continue;
                // Folders of one repository share the local scope: hand it to another installed one, if any.
                var sibling = name == Settings.ServerName
                    ? others.FirstOrDefault(o => entry.GitRoot is not null && o.Mcp != "file"
                        && PathComparison.Same(o.GitRoot, entry.GitRoot) && Directory.Exists(o.Path))
                    : null;
                if (sibling is not null)
                {
                    claude.Run(sibling.Path, "mcp", "remove", name, "-s", "local");
                    var r = claude.Run(sibling.Path, "mcp", "add", "--transport", "stdio", name, "-s", "local", "--", command!, "serve", "--project", sibling.Path);
                    if (r.ExitCode != 0) Warn($"claude mcp add failed for {sibling.Path}: {r.Message}", $"falló claude mcp add para {sibling.Path}: {r.Message}");
                    else Say($"The MCP server 'datgly' now points to {sibling.Path}, in the same repository",
                        $"El servidor MCP 'datgly' ahora apunta a {sibling.Path}, en el mismo repositorio");
                    continue;
                }
                var removed = claude.Run(directory, "mcp", "remove", name, "-s", "local");
                if (removed.ExitCode != 0)
                    throw Failure($"claude mcp remove failed: {removed.Message} Nothing was changed.",
                        $"Falló claude mcp remove: {removed.Message} No se cambió nada.");
                Say($"Removed the MCP server '{name}'", $"Quité el servidor MCP '{name}'");
            }
        }

        var problem = false;

        // 2. Hooks.
        var settingsPath = Path.Combine(directory, ".claude", "settings.local.json");
        if (TrackedFiles.Restore(entry.Settings, settingsPath))
            Say(entry.Settings.Existed ? $"Restored {settingsPath}" : $"Deleted {settingsPath}",
                entry.Settings.Existed ? $"Restauré {settingsPath}" : $"Borré {settingsPath}");
        else if (File.Exists(settingsPath))
        {
            try
            {
                var settings = Settings.Read(settingsPath);
                var changed = Settings.RemoveHooks(settings, Settings.IsOurHook);
                changed |= Settings.RemoveHooks(settings, Settings.IsLegacyHook);
                changed |= Settings.RemoveMcpJsonApproval(settings);
                if (changed)
                {
                    if (!entry.Settings.Existed && settings.Count == 0) File.Delete(settingsPath);
                    else File.WriteAllBytes(settingsPath, Settings.ToBytes(settings));
                    Say($"Removed the hooks from {settingsPath}", $"Quité los hooks de {settingsPath}");
                }
            }
            catch (InstallException ex)
            {
                Warn($"{ex.Message} Remove the Datgly hooks by hand.", $"{ex.Message} Quita los hooks de Datgly a mano.");
                problem = true;
            }
        }
        var claudeDir = Path.GetDirectoryName(settingsPath)!;
        if (entry.CreatedClaudeDir && Directory.Exists(claudeDir) && !Directory.EnumerateFileSystemEntries(claudeDir).Any())
            Directory.Delete(claudeDir);

        // 3. git exclude. Lines another installed project of the same repository needs stay.
        if (entry.Exclude is { } exclude)
        {
            var sharing = others.Where(o => o.Exclude is not null && PathComparison.Same(o.Exclude.Path, exclude.Path)).ToList();
            var needed = sharing.SelectMany(o => o.Exclude!.Lines).ToHashSet(StringComparer.Ordinal);
            var remove = exclude.Added.Where(l => !needed.Contains(l)).ToList();
            foreach (var line in exclude.Added.Where(needed.Contains))
            {
                var heir = sharing.First(o => o.Exclude!.Lines.Contains(line));
                heir.Exclude!.Added = heir.Exclude.Added.Append(line).Distinct(StringComparer.Ordinal).ToList();
                heir.Exclude.Restorable = false;
            }
            var kept = exclude.Added.Count - remove.Count;
            if (kept > 0 || !TrackedFiles.Restore(exclude, exclude.Path))
                ExcludeLines.Remove(exclude.Path, remove);
            if (remove.Count > 0)
                Say($"Removed {string.Join(", ", remove)} from {exclude.Path}", $"Quité {string.Join(", ", remove)} de {exclude.Path}");
        }

        // The language setting is ours; the records are not. An .attempts folder left empty goes too.
        var attempts = Path.Combine(directory, ".attempts");
        var config = Path.Combine(attempts, "config.json");
        if (File.Exists(config)) File.Delete(config);
        if (Directory.Exists(attempts) && !Directory.EnumerateFileSystemEntries(attempts).Any())
            Directory.Delete(attempts);

        // 4. CLAUDE.local.md, and the block that an earlier version wrote in CLAUDE.md.
        var localPath = Path.Combine(directory, RuleText.LocalFile);
        if (TrackedFiles.Restore(entry.ClaudeLocal, localPath))
            Say(entry.ClaudeLocal!.Existed ? $"Restored {localPath}" : $"Deleted {localPath}",
                entry.ClaudeLocal!.Existed ? $"Restauré {localPath}" : $"Borré {localPath}");
        else if (RuleText.RemoveBlocks(localPath))
        {
            // Left with nothing, or with only the AGENTS.md import it was created with, a file install created goes.
            var rest = TrackedFiles.ReadText(localPath).Trim();
            if (entry.ClaudeLocal is { Existed: false } && (rest.Length == 0 || rest == RuleText.AgentsImport))
                File.Delete(localPath);
            Say($"Removed the usage rule from {localPath}", $"Quité la regla de uso de {localPath}");
        }
        if (RemoveLegacyRule(entry, directory))
            Say($"Removed the usage rule that an earlier version wrote in {Path.Combine(directory, "CLAUDE.md")}",
                $"Quité la regla de uso que una versión anterior escribió en {Path.Combine(directory, "CLAUDE.md")}");

        SaveLists(others, legacyEntries, legacyEntry is not null);
        Say("", "");
        Say($"Uninstalled from {directory}. Its records in .attempts were kept.",
            $"Desinstalado de {directory}. Sus registros en .attempts se conservaron.");
        return problem ? 1 : 0;
    }

    // ---------- update ----------

    /// <summary>Points every installed project at the .exe that runs this, then deletes unused old versions.</summary>
    public int Update(string currentExe, string version)
    {
        try
        {
            var entries = ProjectList.Read(paths.ProjectsFile);
            var exe = InstallBinary(currentExe, version);
            Say($"Datgly {version}: {exe}", $"Datgly {version}: {exe}");
            if (entries.Count == 0)
            {
                Say("No project has Datgly installed. Use datgly install --project <folder>.",
                    "Ningún proyecto tiene Datgly instalado. Usa datgly install --project <carpeta>.");
                return 0;
            }
            var ok = true;
            foreach (var entry in entries)
            {
                if (!Directory.Exists(entry.Path))
                {
                    Warn($"skipped {entry.Path}: the folder does not exist.", $"omití {entry.Path}: la carpeta no existe.");
                    continue;
                }
                // One project that cannot be updated must not stop the others.
                try { ok &= UpdateProject(entry, exe); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InstallException or JsonException)
                {
                    Warn($"could not update {entry.Path}: {ex.Message}", $"no pude actualizar {entry.Path}: {ex.Message}");
                    ok = false;
                }
            }
            ProjectList.Save(paths.ProjectsFile, entries);
            DeleteOldVersions(exe, entries);
            Say("Open a new Claude Code session to load it.", "Abre una sesión nueva de Claude Code para cargarla.");
            return ok ? 0 : 1;
        }
        catch (InstallException ex)
        {
            output.WriteLine(ex.Message);
            return 1;
        }
    }

    private bool UpdateProject(ProjectEntry entry, string exe)
    {
        var directory = entry.Path;
        var ok = true;
        var settingsPath = Path.Combine(directory, ".claude", "settings.local.json");
        if (File.Exists(settingsPath))
        {
            // A text replacement, so the rest of the file keeps its format.
            var latin = TrackedFiles.Latin1;
            var text = latin.GetString(File.ReadAllBytes(settingsPath));
            var jsonExe = latin.GetString(TrackedFiles.Utf8.GetBytes(JsonEscape(exe)));
            // Only commands whose file name is exactly datgly.exe or datgly change.
            var count = 0;
            text = CommandValue().Replace(text, m =>
            {
                string? command;
                try { command = JsonSerializer.Deserialize<string>(TrackedFiles.Utf8.GetString(latin.GetBytes(m.Groups[2].Value))); }
                catch (JsonException) { return m.Value; }
                if (!Settings.IsDatglyCommand(command)) return m.Value;
                count++;
                return m.Groups[1].Value + "\"" + jsonExe + "\"";
            });
            TrackedFiles.WriteOurs(entry.Settings, settingsPath, latin.GetBytes(text));
            Say($"Updated {count} hook command(s) in {settingsPath}", $"Actualicé {count} comando(s) de hooks en {settingsPath}");
            var settings = count < Settings.HookEvents.Length ? Settings.Read(settingsPath) : null;
            if (settings is not null && Settings.LacksOnlyNewHooks(settings))
            {
                Settings.AddOurHooks(settings, exe, directory);
                TrackedFiles.WriteOurs(entry.Settings, settingsPath, Settings.ToBytes(settings));
                Say($"Added the hooks that are new in this version to {settingsPath}", $"Agregué a {settingsPath} los hooks nuevos de esta versión");
            }
            else if (count < Settings.HookEvents.Length)
            {
                Warn($"expected {Settings.HookEvents.Length} hook commands ({string.Join(", ", Settings.HookEvents)}); run datgly install --project \"{directory}\".",
                    $"esperaba {Settings.HookEvents.Length} comandos de hooks ({string.Join(", ", Settings.HookEvents)}); corre datgly install --project \"{directory}\".");
                ok = false;
            }
        }
        else
        {
            Warn($"{settingsPath} does not exist; run datgly install --project \"{directory}\".",
                $"{settingsPath} no existe; corre datgly install --project \"{directory}\".");
            ok = false;
        }

        if (entry.Mcp == "file")
        {
            var mcpJsonPath = Path.Combine(directory, ".mcp.json");
            var mcp = Settings.Read(mcpJsonPath);
            Settings.SetMcpJsonServer(mcp, exe, directory);
            TrackedFiles.WriteOurs(entry.McpJson, mcpJsonPath, Settings.ToBytes(mcp));
            Say($"Updated the MCP server 'datgly' in {mcpJsonPath}", $"Actualicé el servidor MCP 'datgly' en {mcpJsonPath}");
            return ok;
        }
        if (claude.IsAvailable)
        {
            claude.Run(directory, "mcp", "remove", Settings.ServerName, "-s", "local");
            var r = claude.Run(directory, "mcp", "add", "--transport", "stdio", Settings.ServerName, "-s", "local", "--", exe, "serve", "--project", directory);
            if (r.ExitCode == 0)
            {
                Say($"Registered the MCP server 'datgly' (local scope) for {directory}", $"Registré el servidor MCP 'datgly' (alcance local) para {directory}");
                return ok;
            }
            Warn($"claude mcp add failed: {r.Message}", $"falló claude mcp add: {r.Message}");
        }
        else Warn("claude was not found in PATH.", "no encontré claude en el PATH.");
        Say($"Run these from {directory}:", $"Corre esto desde {directory}:");
        output.WriteLine("claude mcp remove datgly -s local");
        output.WriteLine($"claude mcp add --transport stdio datgly -s local -- \"{exe}\" serve --project \"{directory}\"");
        return false;
    }

    private static string JsonEscape(string value) => JsonSerializer.Serialize(value)[1..^1];

    /// <summary>A "command": "..." pair of a JSON file; group 2 is the string with its quotes.</summary>
    [GeneratedRegex(@"(""command""\s*:\s*)(""(?:[^""\\]|\\.)*"")")]
    private static partial Regex CommandValue();

    /// <summary>Deletes versions in bin that no project uses, keeping the running one and the newest other one.</summary>
    private void DeleteOldVersions(string exe, List<ProjectEntry> entries)
    {
        if (!Directory.Exists(paths.Bin)) return;
        var used = new HashSet<string>(PathComparison.Comparer) { Path.GetDirectoryName(exe)! };
        foreach (var entry in entries.Where(e => Directory.Exists(e.Path)))
        {
            foreach (var file in new[] { Path.Combine(entry.Path, ".claude", "settings.local.json"), Path.Combine(entry.Path, ".mcp.json") })
            {
                var text = File.Exists(file) ? File.ReadAllText(file) : "";
                foreach (Match m in CommandValue().Matches(text))
                {
                    var command = JsonSerializer.Deserialize<string>(m.Groups[2].Value);
                    if (Settings.IsDatglyCommand(command)) used.Add(Path.GetDirectoryName(command!)!);
                }
            }
        }
        var old = new DirectoryInfo(paths.Bin).GetDirectories()
            .Where(d => !used.Contains(d.FullName))
            .OrderByDescending(d => d.LastWriteTimeUtc)
            .Skip(1);
        foreach (var dir in old)
        {
            try
            {
                dir.Delete(recursive: true);
                Say($"Deleted the old version {dir.Name}", $"Borré la versión vieja {dir.Name}");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Say($"Kept the old version {dir.Name}: it is in use.", $"Conservé la versión vieja {dir.Name}: está en uso.");
            }
        }
    }

    // ---------- shared ----------

    /// <summary>
    /// Copies the running program to bin\&lt;version&gt;\datgly.exe (datgly on Linux), able to run, and returns that path. A different build with the
    /// same version (a local one, say) goes to bin\&lt;version&gt;-&lt;hash&gt;\, because the first one may be running.
    /// </summary>
    public string InstallBinary(string currentExe, string version)
    {
        var source = Path.GetFullPath(currentExe);
        var target = BinaryTarget(currentExe, version);
        if (PathComparison.Same(source, target)) return target;
        if (File.Exists(target)) return MakeExecutable(target);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var temp = target + ".tmp";
        File.Copy(source, temp, overwrite: true);
        File.Move(temp, target, overwrite: true);
        return MakeExecutable(target);
    }

    /// <summary>Where the copy goes. If a file is there already, it is this same program.</summary>
    private string BinaryTarget(string currentExe, string version)
    {
        var source = Path.GetFullPath(currentExe);
        if (!File.Exists(source))
            throw Failure($"Cannot find the running program at {source}.", $"No encuentro el programa en {source}.");
        var name = Regex.Replace(version, @"[^A-Za-z0-9._-]", "_");
        var target = Path.Combine(paths.Bin, name, Settings.ExeName);
        if (PathComparison.Same(source, target)) return target;
        if (File.Exists(target) && !SameBytes(source, target))
            target = Path.Combine(paths.Bin, name + "-" + Hash(source)[..8], Settings.ExeName);
        return target;
    }

    /// <summary>On Linux the copy must keep the permission to run, whatever the downloaded file had.</summary>
    private static string MakeExecutable(string path)
    {
        if (!OperatingSystem.IsWindows())
        {
            const UnixFileMode run = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute
                | UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute;
            var mode = File.GetUnixFileMode(path);
            if ((mode & run) != run) File.SetUnixFileMode(path, mode | run);
        }
        return path;
    }

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    private static bool SameBytes(string a, string b) =>
        new FileInfo(a).Length == new FileInfo(b).Length && Hash(a) == Hash(b);

    private JsonObject ReadOrFail(string path)
    {
        try { return Settings.Read(path); }
        catch (InstallException ex)
        {
            throw Failure($"{ex.Message} Nothing was changed.", $"{ex.Message} No se cambió nada.");
        }
    }

    private void SaveLists(List<ProjectEntry> entries, List<ProjectEntry> legacyEntries, bool legacyChanged)
    {
        ProjectList.Save(paths.ProjectsFile, entries);
        if (!legacyChanged) return;
        if (legacyEntries.Count > 0) ProjectList.Save(paths.LegacyProjectsFile, legacyEntries);
        else if (File.Exists(paths.LegacyProjectsFile)) File.Delete(paths.LegacyProjectsFile);
    }

    /// <summary>Takes the "datgly" server out of .mcp.json, or puts the file back as it was. Returns true if it did.</summary>
    private static bool RemoveMcpJson(ProjectEntry entry, string directory)
    {
        var path = Path.Combine(directory, ".mcp.json");
        if (TrackedFiles.Restore(entry.McpJson, path)) { entry.McpJson = null; return true; }
        if (!File.Exists(path)) return false;
        JsonObject mcp;
        try { mcp = Settings.Read(path); }
        catch (InstallException) { return false; }
        if (!Settings.RemoveMcpJsonServer(mcp)) return false;
        if (entry.McpJson is { Existed: false } && mcp.Count == 0) File.Delete(path);
        else File.WriteAllBytes(path, Settings.ToBytes(mcp));
        entry.McpJson = null;
        return true;
    }

    /// <summary>Takes out the block that early versions wrote in CLAUDE.md. Returns true if it did.</summary>
    private static bool RemoveLegacyRule(ProjectEntry entry, string directory)
    {
        var path = Path.Combine(directory, "CLAUDE.md");
        var record = entry.ClaudeMd;
        entry.ClaudeMd = null;
        if (TrackedFiles.Restore(record, path)) return true;
        if (!RuleText.RemoveBlocks(path)) return false;
        if (record is { Existed: false } && TrackedFiles.ReadText(path).Trim().Length == 0) File.Delete(path);
        return true;
    }

    public static string? ReadLanguage(string directory)
    {
        var path = Path.Combine(directory, ".attempts", "config.json");
        if (!File.Exists(path)) return null;
        try { return JsonNode.Parse(File.ReadAllText(path))?["language"]?.GetValue<string>(); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException) { return null; }
    }

    private static void WriteLanguage(string directory, string language)
    {
        var folder = Path.Combine(directory, ".attempts");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "config.json"), Settings.ToText(new JsonObject { ["language"] = language }), TrackedFiles.Utf8);
    }
}
