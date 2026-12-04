using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace MoodleTestGen.Print;

public readonly record struct DocxPdfFile(string InputPath, string OutputPath);

public readonly record struct DocxPdfBatch(IReadOnlyList<DocxPdfFile> Files);

public interface IDocxPdfConverter : IAsyncDisposable
{
    Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default);
}

public static class DocxPdfConversion
{
    public static async Task<IDocxPdfConverter> CreateDefaultAsync(
        string? libreOfficePath = null,
        CancellationToken cancellationToken = default)
    {
        var libreOfficeExecutable = libreOfficePath ?? "soffice";
        var resolvedLibreOffice = FindExecutable(
            executablePath: libreOfficeExecutable,
            pathExecutable: "soffice");
        cancellationToken.ThrowIfCancellationRequested();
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
                        fallbackLibreOffice = new LibreOfficePdfConverter(resolvedLibreOffice);
#pragma warning restore CA2000
                        var fallbackConverter = new FallbackPdfConverter(
                            primary: wordConverter,
                            fallback: fallbackLibreOffice);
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
            return new LibreOfficePdfConverter(resolvedLibreOffice);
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

    private static string? FindExecutable(string? executablePath, string pathExecutable)
    {
        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            if (File.Exists(executablePath))
            {
                return Path.GetFullPath(executablePath);
            }
        }
        var candidate = pathExecutable;
        if (OperatingSystem.IsMacOS() && pathExecutable == "soffice")
        {
            candidate = "/Applications/LibreOffice.app/Contents/MacOS/soffice";
        }
        var path = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var directory in path.Split(Path.PathSeparator))
        {
            var fullPath = Path.Combine(directory, candidate);
            if (File.Exists(fullPath))
            {
                return fullPath;
            }
        }
        return null;
    }

    private sealed class LibreOfficePdfConverter(string executablePath) : IDocxPdfConverter
    {
        public async Task ConvertAsync(DocxPdfBatch batch, CancellationToken cancellationToken = default)
        {
            if (batch.Files.Count == 0)
            {
                return;
            }

            foreach (var files in Chunk(batch))
            {
                var temporaryId = Guid.NewGuid().ToString("N");
                var temporaryDirectoryName = $"moodletestgen-print-{temporaryId}";
                var temporaryOutputDirectory = Path.Combine(
                    path1: Path.GetTempPath(),
                    path2: temporaryDirectoryName);
                Directory.CreateDirectory(temporaryOutputDirectory);
                foreach (var file in files)
                {
                    var outputPath = Path.GetFullPath(file.OutputPath);
                    var outputDirectory = Path.GetDirectoryName(outputPath)!;
                    Directory.CreateDirectory(outputDirectory);
                }
                var startInfo = new ProcessStartInfo
                {
                    FileName = executablePath,
                    UseShellExecute = false,
                    RedirectStandardError = true,
                    RedirectStandardOutput = true,
                };
                startInfo.ArgumentList.Add("--headless");
                startInfo.ArgumentList.Add("--convert-to");
                startInfo.ArgumentList.Add("pdf");
                startInfo.ArgumentList.Add("--outdir");
                startInfo.ArgumentList.Add(temporaryOutputDirectory);
                foreach (var file in files)
                {
                    startInfo.ArgumentList.Add(Path.GetFullPath(file.InputPath));
                }
                try
                {
                    using var process = Process.Start(startInfo)!;
                    var errorTask = process.StandardError.ReadToEndAsync(cancellationToken);
                    await process.StandardOutput.ReadToEndAsync(cancellationToken);
                    await process.WaitForExitAsync(cancellationToken);
                    if (process.ExitCode != 0)
                    {
                        var errorOutput = await errorTask;
                        throw new InvalidOperationException(
                            "LibreOffice PDF conversion failed.",
                            new Exception(errorOutput));
                    }
                    foreach (var file in files)
                    {
                        var inputFileName = Path.GetFileName(file.InputPath);
                        var producedFileName = Path.ChangeExtension(path: inputFileName, extension: ".pdf");
                        var producedPath = Path.Combine(
                            path1: temporaryOutputDirectory,
                            path2: producedFileName);
                        File.Move(sourceFileName: producedPath, destFileName: file.OutputPath, overwrite: true);
                    }
                }
                finally
                {
                    Directory.Delete(path: temporaryOutputDirectory, recursive: true);
                }
            }
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FallbackPdfConverter(
        IDocxPdfConverter primary,
        IDocxPdfConverter fallback) : IDocxPdfConverter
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
