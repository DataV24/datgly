using System.Diagnostics;
using System.Text;

namespace AttemptMemory.Core;

public sealed record GitResult(int ExitCode, string Output, string Error)
{
    public bool Ok => ExitCode == 0;
}

/// <summary>Runs git with an argument list (no shell), optional stdin, a time limit and cancellation.</summary>
public sealed class GitRunner(string workingDirectory, TimeSpan? timeout = null)
{
    private readonly TimeSpan _timeout = timeout ?? TimeSpan.FromSeconds(60);

    public string WorkingDirectory { get; } = workingDirectory;

    public GitResult Run(IEnumerable<string> args, string? input = null, CancellationToken cancellation = default)
    {
        var info = new ProcessStartInfo("git")
        {
            WorkingDirectory = WorkingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        // Never wait for a password or an editor: fail instead.
        info.Environment["GIT_TERMINAL_PROMPT"] = "0";
        info.Environment["GCM_INTERACTIVE"] = "never";
        foreach (var a in args)
            info.ArgumentList.Add(a);

        Process? process;
        try
        {
            process = Process.Start(info);
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            return new GitResult(-1, "", $"git could not start: {ex.Message}");
        }
        if (process is null)
            return new GitResult(-1, "", "git could not start");

        using (process)
        {
            var stdout = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
            var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
            try
            {
                if (input is not null)
                {
                    var bytes = new UTF8Encoding(false).GetBytes(input);
                    process.StandardInput.BaseStream.Write(bytes);
                }
                process.StandardInput.Close();
            }
            catch (IOException)
            {
                // git exited before reading stdin; its exit code tells the story.
            }

            using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
            timeoutSource.CancelAfter(_timeout);
            try
            {
                process.WaitForExitAsync(timeoutSource.Token).GetAwaiter().GetResult();
            }
            catch (OperationCanceledException)
            {
                try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                var reason = cancellation.IsCancellationRequested ? "cancelled" : $"timed out after {_timeout.TotalSeconds:0}s";
                return new GitResult(-1, "", $"git {string.Join(' ', info.ArgumentList)} {reason}");
            }

            return new GitResult(process.ExitCode, stdout.GetAwaiter().GetResult(), stderr.GetAwaiter().GetResult());
        }
    }

    public GitResult Run(params string[] args) => Run((IEnumerable<string>)args);

    /// <summary>Runs git and throws with git's message if it fails.</summary>
    public string RunOrThrow(IEnumerable<string> args, string? input = null, CancellationToken cancellation = default)
    {
        var list = args.ToList();
        var result = Run(list, input, cancellation);
        if (!result.Ok)
            throw new GitException($"git {list.FirstOrDefault()} failed: {FirstLine(result.Error)}");
        return result.Output;
    }

    public static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        return string.IsNullOrEmpty(line) ? "no details" : line;
    }
}

public sealed class GitException(string message) : Exception(message);
