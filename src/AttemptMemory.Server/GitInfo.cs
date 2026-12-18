using System.Diagnostics;
using AttemptMemory.Core;

namespace AttemptMemory.Server;

/// <summary>Commit and author come from git, never from the agent. If git fails: null and "unknown".</summary>
public static class GitInfo
{
    public static SourceInfo Read(string projectRoot) =>
        new(Run(projectRoot, "rev-parse", "--short", "HEAD"), Run(projectRoot, "config", "user.name") ?? "unknown");

    private static string? Run(string workingDirectory, params string[] args)
    {
        try
        {
            var info = new ProcessStartInfo("git")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                RedirectStandardInput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            foreach (var a in args)
                info.ArgumentList.Add(a);

            using var process = Process.Start(info);
            if (process is null)
                return null;
            process.StandardInput.Close();
            var stderr = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEnd().Trim();
            if (!process.WaitForExit(5000))
            {
                process.Kill(entireProcessTree: true);
                return null;
            }
            _ = stderr.Result;
            return process.ExitCode == 0 && output.Length > 0 ? output : null;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            return null;
        }
    }
}
