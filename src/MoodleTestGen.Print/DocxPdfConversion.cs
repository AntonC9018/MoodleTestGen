using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace MoodleTestGen.Print;

public readonly record struct DocxPdfFile(string InputPath, string OutputPath);

public readonly record struct DocxPdfBatch(IReadOnlyList<DocxPdfFile> Files);

public interface IDocxPdfConverter : IAsyncDisposable
{
    Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default);
}

public static class DocxPdfConversion
{
    /// <param name="processTimeout">The time limit of each LibreOffice run; the default value means 10 minutes.</param>
    /// <param name="logger">Receives a warning when Word fails and LibreOffice is used as the fallback.</param>
    public static async Task<IDocxPdfConverter> CreateDefaultAsync(
        string? libreOfficePath = null,
        TimeSpan processTimeout = default,
        ILogger? logger = null,
        CancellationToken cancellationToken = default)
    {
        var resolvedLibreOffice = FindExecutable(
            executablePath: libreOfficePath,
            pathExecutable: "soffice");
        cancellationToken.ThrowIfCancellationRequested();
        logger ??= NullLogger.Instance;
        var timeout = ProcessRunner.ResolveTimeout(processTimeout);
        if (OperatingSystem.IsWindows())
        {
            var wordConverter = WordComPdfConverter.TryCreate();
            if (wordConverter is not null)
            {
                if (resolvedLibreOffice is not null)
                {
                    IDocxPdfConverter? fallbackLibreOffice = null;
                    try
                    {
                        // FallbackPdfConverter assumes ownership and disposes this converter.
#pragma warning disable CA2000
                        fallbackLibreOffice = new LibreOfficePdfConverter(executablePath: resolvedLibreOffice, timeout: timeout);
#pragma warning restore CA2000
                        var fallbackConverter = new FallbackPdfConverter(
                            primary: wordConverter,
                            fallback: fallbackLibreOffice,
                            logger: logger);
                        fallbackLibreOffice = null;
                        return fallbackConverter;
                    }
                    finally
                    {
                        if (fallbackLibreOffice is not null)
                        {
                            await fallbackLibreOffice.DisposeAsync();
                        }
                    }
                }
                return wordConverter;
            }
        }
        if (resolvedLibreOffice is not null)
        {
            return new LibreOfficePdfConverter(executablePath: resolvedLibreOffice, timeout: timeout);
        }
        throw new InvalidOperationException("LibreOffice (soffice) was not found on PATH.");
    }

    internal static IEnumerable<DocxPdfFile[]> Chunk(DocxPdfBatch batch)
    {
        if (batch.Files.Count == 0)
        {
            yield break;
        }
        for (var offset = 0; offset < batch.Files.Count; offset += 200)
        {
            var chunk = batch.Files
                .Skip(offset)
                .Take(200)
                .ToArray();
            yield return chunk;
        }
    }

    private const string MacOsLibreOfficeBundlePath = "/Applications/LibreOffice.app/Contents/MacOS/soffice";

    private static string? FindExecutable(string? executablePath, string pathExecutable)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            if (File.Exists(executablePath))
            {
                return Path.GetFullPath(executablePath);
            }
        }
        var fileNames = ExecutableFileNames(pathExecutable).ToArray();
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var fileName in fileNames)
            {
                var fullPath = Path.Combine(path1: directory, path2: fileName);
                if (File.Exists(fullPath))
                {
                    return fullPath;
                }
            }
        }
        var isMacOsLibreOffice = OperatingSystem.IsMacOS() && pathExecutable == "soffice";
        if (isMacOsLibreOffice)
        {
            if (File.Exists(MacOsLibreOfficeBundlePath))
            {
                return MacOsLibreOfficeBundlePath;
            }
        }
        return null;
    }

    private static IEnumerable<string> ExecutableFileNames(string name)
    {
        if (!OperatingSystem.IsWindows())
        {
            yield return name;
            yield break;
        }
        var extensions = (Environment.GetEnvironmentVariable("PATHEXT") ?? "")
            .Split(';', StringSplitOptions.RemoveEmptyEntries)
            .Prepend(".exe")
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in extensions)
        {
            yield return $"{name}{extension}";
        }
    }

    private sealed class LibreOfficePdfConverter(string executablePath, TimeSpan timeout) : IDocxPdfConverter
    {
        public async Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default)
        {
            if (batch.Files.Count == 0)
            {
                return;
            }

            foreach (var files in Chunk(batch))
            {
                await ConvertChunkAsync(files, cancellationToken);
            }
        }

        private async Task ConvertChunkAsync(DocxPdfFile[] files, CancellationToken cancellationToken)
        {
            // CreateTempSubdirectory creates the directory with mode 0700 on Unix.
            var stagingDirectory = Directory.CreateTempSubdirectory(prefix: "moodletestgen-print-").FullName;
            try
            {
                foreach (var file in files)
                {
                    var outputPath = Path.GetFullPath(file.OutputPath);
                    var outputDirectory = Path.GetDirectoryName(outputPath)!;
                    Directory.CreateDirectory(outputDirectory);
                }
                // Inputs are staged under unique names so equal base names cannot collide.
                var stagedInputs = new string[files.Length];
                for (var index = 0; index < files.Length; index++)
                {
                    var stagedFileName = $"{index}.docx";
                    var stagedPath = Path.Combine(path1: stagingDirectory, path2: stagedFileName);
                    File.Copy(sourceFileName: files[index].InputPath, destFileName: stagedPath);
                    stagedInputs[index] = stagedPath;
                }
                // A private profile per invocation, so concurrent runs do not share (and lock) the default one.
                var profileDirectory = Path.Combine(path1: stagingDirectory, path2: "lo-profile");
                var profileUri = new Uri(profileDirectory).AbsoluteUri;
                var startInfo = new ProcessStartInfo
                {
                    FileName = executablePath,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                };
                startInfo.ArgumentList.Add($"-env:UserInstallation={profileUri}");
                startInfo.ArgumentList.Add("--headless");
                startInfo.ArgumentList.Add("--convert-to");
                startInfo.ArgumentList.Add("pdf");
                startInfo.ArgumentList.Add("--outdir");
                startInfo.ArgumentList.Add(stagingDirectory);
                foreach (var stagedInput in stagedInputs)
                {
                    startInfo.ArgumentList.Add(stagedInput);
                }
                var result = await ProcessRunner.RunAsync(
                    startInfo: startInfo,
                    writeInputAsync: null,
                    timeout: timeout,
                    cancellationToken: cancellationToken);
                if (result.ExitCode != 0)
                {
                    throw new InvalidOperationException(
                        "LibreOffice PDF conversion failed.",
                        new Exception(result.StandardError));
                }
                for (var index = 0; index < files.Length; index++)
                {
                    var producedPath = Path.ChangeExtension(path: stagedInputs[index], extension: ".pdf");
                    var finalPath = Path.GetFullPath(files[index].OutputPath);
                    File.Move(sourceFileName: producedPath, destFileName: finalPath, overwrite: true);
                }
            }
            finally
            {
                Directory.Delete(path: stagingDirectory, recursive: true);
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    internal sealed class FallbackPdfConverter(
        IDocxPdfConverter primary,
        IDocxPdfConverter fallback,
        ILogger logger) : IDocxPdfConverter
    {
        public async Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default)
        {
            try
            {
                await primary.ConvertAsync(batch, cancellationToken);
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (Exception primaryException)
            {
                try
                {
                    await fallback.ConvertAsync(batch, cancellationToken);
                    logger.LogWarning(
                        exception: primaryException,
                        message: "The primary PDF converter failed; the fallback converter succeeded.");
                }
                catch (OperationCanceledException)
                {
                    throw;
                }
                catch (Exception fallbackException)
                {
                    throw new AggregateException(primaryException, fallbackException);
                }
            }
        }

        public async ValueTask DisposeAsync()
        {
            await primary.DisposeAsync();
            await fallback.DisposeAsync();
        }
    }

    [SupportedOSPlatform("windows")]
    private sealed class WordComPdfConverter(Type applicationType) : IDocxPdfConverter
    {
        public static WordComPdfConverter? TryCreate()
        {
            var applicationType = Type.GetTypeFromProgID("Word.Application");
            if (applicationType is null)
            {
                return null;
            }
            return new WordComPdfConverter(applicationType);
        }

        public Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default)
        {
            if (batch.Files.Count == 0)
            {
                return Task.CompletedTask;
            }
            foreach (var file in batch.Files)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var outputPath = Path.GetFullPath(file.OutputPath);
                var outputDirectory = Path.GetDirectoryName(outputPath)!;
                Directory.CreateDirectory(outputDirectory);
                dynamic word = Activator.CreateInstance(applicationType)!;
                try
                {
                    word.Visible = false;
                    var inputPath = Path.GetFullPath(file.InputPath);
                    dynamic document = word.Documents.Open(inputPath, ReadOnly: true);
                    try
                    {
                        document.ExportAsFixedFormat(Path.GetFullPath(file.OutputPath), 17);
                        document.Close(false);
                    }
                    finally
                    {
                        Marshal.FinalReleaseComObject(document);
                    }
                }
                finally
                {
                    word.Quit(false);
                    Marshal.FinalReleaseComObject(word);
                }
            }
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
