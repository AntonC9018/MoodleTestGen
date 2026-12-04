using System.Diagnostics;

namespace MoodleTestGen.Print;

internal readonly record struct ProcessOutput(int ExitCode, string StandardOutput, string StandardError);

internal static class ProcessRunner
{
    public static TimeSpan DefaultTimeout => TimeSpan.FromMinutes(10);

    /// <summary>Public APIs use the default value of <see cref="TimeSpan"/> to mean "use the default timeout".</summary>
    public static TimeSpan ResolveTimeout(TimeSpan timeout) => timeout == default ? DefaultTimeout : timeout;

    /// <summary>
    /// Runs the process to completion, capturing its output.
    /// If anything fails or the run is cancelled, the whole process tree is killed
    /// and awaited before the exception propagates, so callers can safely clean up files it uses.
    /// </summary>
    /// <param name="timeout">
    /// The maximum run time; when it expires the tree is killed and <see cref="TimeoutException"/> is thrown.
    /// </param>
    /// <param name="writeInputAsync">
    /// When set, the process stdin is redirected and this callback writes to it; stdin is closed afterwards.
    /// </param>
    public static async Task<ProcessOutput> RunAsync(
        ProcessStartInfo startInfo,
        Func<Stream, CancellationToken, Task>? writeInputAsync,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        Debug.Assert(timeout > TimeSpan.Zero);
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
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);
        var runToken = timeoutSource.Token;
        try
        {
            if (writeInputAsync is not null)
            {
                await writeInputAsync(process.StandardInput.BaseStream, runToken);
                process.StandardInput.Close();
            }
            await process.WaitForExitAsync(runToken);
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
            var timedOut = timeoutSource.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
            if (timedOut)
            {
                throw new TimeoutException("The process did not finish within the configured timeout.");
            }
            throw;
        }
    }
}
