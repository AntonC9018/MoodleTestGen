using System.Diagnostics;
using System.ComponentModel;
using System.Security.Cryptography;
using System.Text.Json;

namespace MoodleTestGen.Print;

/// <summary>Renders a JSON model into a DOCX template using the bundled Node.js tool.</summary>
public static class DocxTemplateRenderer
{
    private const string ResourceName = "MoodleTestGen.Print.docx-conversion.cjs";
    private const string OverrideDirectory = "DOCX_CONVERSION_IMPL_DIR";

    public static string GetBundlePath()
    {
        var overrideDirectory = Environment.GetEnvironmentVariable(OverrideDirectory);
        if (!string.IsNullOrWhiteSpace(overrideDirectory))
        {
            return Path.Combine(overrideDirectory, "index.js");
        }

        var assembly = typeof(DocxTemplateRenderer).Assembly;
        using var resource = assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException("Embedded DOCX conversion bundle was not found.");
        using var memory = new MemoryStream();
        resource.CopyTo(memory);
        var bytes = memory.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var fileName = $"docx-conversion-{hash[..16]}.cjs";
        var destinationDirectory = SelectCacheDirectory();
        var destination = ExtractBundle(
            bytes: bytes,
            fileName: fileName,
            destinationDirectory: destinationDirectory);
        return destination;
    }

    private static string ExtractBundle(byte[] bytes, string fileName, string destinationDirectory)
    {
        try
        {
            return ExtractBundleToDirectory(
                bytes: bytes,
                fileName: fileName,
                destinationDirectory: destinationDirectory);
        }
        catch (UnauthorizedAccessException)
        {
            var fallbackDirectory = Path.Combine(Path.GetTempPath(), "MoodleTestGen", "Print");
            return ExtractBundleToDirectory(
                bytes: bytes,
                fileName: fileName,
                destinationDirectory: fallbackDirectory);
        }
        catch (IOException)
        {
            var fallbackDirectory = Path.Combine(Path.GetTempPath(), "MoodleTestGen", "Print");
            return ExtractBundleToDirectory(
                bytes: bytes,
                fileName: fileName,
                destinationDirectory: fallbackDirectory);
        }
    }

    private static string ExtractBundleToDirectory(byte[] bytes, string fileName, string destinationDirectory)
    {
        Directory.CreateDirectory(destinationDirectory);
        var destination = Path.Combine(path1: destinationDirectory, path2: fileName);
        if (File.Exists(destination))
        {
            return destination;
        }

        var temporaryFileName = $".{fileName}.{Guid.NewGuid():N}.tmp";
        var temporary = Path.Combine(path1: destinationDirectory, path2: temporaryFileName);
        try
        {
            File.WriteAllBytes(temporary, bytes);
            try
            {
                File.Move(sourceFileName: temporary, destFileName: destination, overwrite: false);
            }
            catch (IOException) when (File.Exists(destination))
            {
                // Another process completed extraction first.
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
        return destination;
    }

    internal static string SelectCacheDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (string.IsNullOrEmpty(localAppData))
            {
                var tempPath = Path.GetTempPath();
                return Path.Combine(path1: tempPath, path2: Path.Combine("MoodleTestGen", "Print"));
            }
            return Path.Combine(path1: localAppData, path2: Path.Combine("MoodleTestGen", "Print", "cache"));
        }

        if (OperatingSystem.IsMacOS())
        {
            var userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(path1: userProfile, path2: Path.Combine("Library", "Caches", "MoodleTestGen", "Print"));
        }

        var xdgCache = Environment.GetEnvironmentVariable("XDG_CACHE_HOME");
        if (!string.IsNullOrWhiteSpace(xdgCache))
        {
            return Path.Combine(xdgCache, "MoodleTestGen", "Print");
        }
        var fallbackTempPath = Path.GetTempPath();
        return Path.Combine(path1: fallbackTempPath, path2: Path.Combine("MoodleTestGen", "Print"));
    }

    public static async Task RenderAsync<TModel>(
        string templatePath,
        string outputPath,
        TModel model,
        CancellationToken cancellationToken = default)
    {
        var scriptPath = GetBundlePath();
        var startInfo = new ProcessStartInfo
        {
            FileName = "node",
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        startInfo.ArgumentList.Add(scriptPath);
        startInfo.ArgumentList.Add("-i");
        var fullTemplatePath = Path.GetFullPath(templatePath);
        startInfo.ArgumentList.Add(fullTemplatePath);
        startInfo.ArgumentList.Add("-o");
        var fullOutputPath = Path.GetFullPath(outputPath);
        startInfo.ArgumentList.Add(fullOutputPath);
        using var process = new Process
        {
            StartInfo = startInfo
        };
        try
        {
            process.Start();
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                "Node.js 18.3 or later must be installed and available on PATH to render DOCX templates.",
                exception);
        }
        var stdoutTask = process.StandardOutput.ReadToEndAsync(cancellationToken);
        var stderrTask = process.StandardError.ReadToEndAsync(cancellationToken);
        await JsonSerializer.SerializeAsync(
            utf8Json: process.StandardInput.BaseStream,
            value: model,
            cancellationToken: cancellationToken);
        await process.StandardInput.BaseStream.FlushAsync(cancellationToken);
        process.StandardInput.Close();
        await process.WaitForExitAsync(cancellationToken);
        var stderr = await stderrTask;
        _ = await stdoutTask;
        if (process.ExitCode != 0)
        {
            throw new InvalidOperationException("DOCX template rendering failed.", new Exception(stderr));
        }
    }
}

public static class PrintTemplates
{
    public static string GetSampleTemplatePath()
    {
        const string resourceName = "MoodleTestGen.Print.SamplePrintExam.docx";
        using var resource = typeof(PrintTemplates).Assembly.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException("Embedded sample print template was not found.");
        var directory = Path.Combine(Path.GetTempPath(), "MoodleTestGen", "Print", "templates");
        Directory.CreateDirectory(directory);
        var content = new MemoryStream();
        resource.CopyTo(content);
        var bytes = content.ToArray();
        var hash = Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
        var fileName = $"sample-print-exam-{hash[..16]}.docx";
        var path = Path.Combine(path1: directory, path2: fileName);
        if (File.Exists(path))
        {
            return path;
        }
        var temporaryName = $".{fileName}.{Guid.NewGuid():N}.tmp";
        var temporaryPath = Path.Combine(path1: directory, path2: temporaryName);
        try
        {
            File.WriteAllBytes(temporaryPath, bytes);
            try
            {
                File.Move(sourceFileName: temporaryPath, destFileName: path, overwrite: false);
            }
            catch (IOException) when (File.Exists(path))
            {
                // Another process extracted the same embedded template.
            }
        }
        finally
        {
            if (File.Exists(temporaryPath))
            {
                File.Delete(temporaryPath);
            }
        }
        return path;
    }
}
