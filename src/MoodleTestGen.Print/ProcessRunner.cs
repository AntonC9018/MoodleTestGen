using System.Diagnostics;

namespace MoodleTestGen.Print;

internal readonly record struct ProcessOutput(int ExitCode, string StandardOutput, string StandardError);

internal static class ProcessRunner
{
    /// <summary>
    /// Runs the process to completion, capturing its output.
    /// If anything fails or the run is cancelled, the whole process tree is killed
    /// and awaited before the exception propagates, so callers can safely clean up files it uses.
    /// </summary>
    /// <param name="writeInputAsync">
    /// When set, the process stdin is redirected and this callback writes to it; stdin is closed afterwards.
    /// </param>
    public static async Task<ProcessOutput> RunAsync(
        ProcessStartInfo startInfo,
        Func<Stream, CancellationToken, Task>? writeInputAsync,
        CancellationToken cancellationToken)
    {
        Debug.Assert(startInfo.RedirectStandardOutput);
        Debug.Assert(startInfo.RedirectStandardError);
        Debug.Assert(startInfo.RedirectStandardInput == (writeInputAsync is not null));
        using var process = new Process
        {
            StartInfo = startInfo,
        };
        process.Start();
        // The reads are not cancellable: killing the tree closes the pipes and completes them.
        var standardOutputTask = process.StandardOutput.ReadToEndAsync(CancellationToken.None);
        var standardErrorTask = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            if (writeInputAsync is not null)
            {
                await writeInputAsync(process.StandardInput.BaseStream, cancellationToken);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(cancellationToken);
            return new ProcessOutput(
                ExitCode: process.ExitCode,
                StandardOutput: await standardOutputTask,
                StandardError: await standardErrorTask);
        }
        catch
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
            await process.WaitForExitAsync(CancellationToken.None);
            throw;
        }
    }
}
