using System.Diagnostics;
using System.ComponentModel;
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
            return Path.Combine(path1: overrideDirectory, path2: "index.js");
        }

        var bytes = EmbeddedResourceCache.ReadResource(
            assembly: typeof(DocxTemplateRenderer).Assembly,
            resourceName: ResourceName);
        return EmbeddedResourceCache.EnsureFile(
            bytes: bytes,
            fileNamePrefix: "docx-conversion",
            extension: ".cjs");
    }

    /// <param name="timeout">The Node.js process time limit; the default value means 10 minutes.</param>
    public static async Task RenderAsync<TModel>(
        string templatePath,
        string outputPath,
        TModel model,
        TimeSpan timeout = default,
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
        ProcessOutput output;
        try
        {
            output = await ProcessRunner.RunAsync(
                startInfo: startInfo,
                writeInputAsync: (stdin, token) => JsonSerializer.SerializeAsync(
                    utf8Json: stdin,
                    value: model,
                    cancellationToken: token),
                timeout: ProcessRunner.ResolveTimeout(timeout),
                cancellationToken: cancellationToken);
        }
        catch (Win32Exception exception)
        {
            throw new InvalidOperationException(
                "Node.js 20 or newer must be installed and available on PATH to render DOCX templates.",
                exception);
        }
        if (output.ExitCode != 0)
        {
            throw new InvalidOperationException("DOCX template rendering failed.", new Exception(output.StandardError));
        }
    }
}

public static class PrintTemplates
{
    public static string GetSampleTemplatePath()
    {
        const string resourceName = "MoodleTestGen.Print.SamplePrintExam.docx";
        var bytes = EmbeddedResourceCache.ReadResource(
            assembly: typeof(PrintTemplates).Assembly,
            resourceName: resourceName);
        return EmbeddedResourceCache.EnsureFile(
            bytes: bytes,
            fileNamePrefix: "sample-print-exam",
            extension: ".docx",
            subdirectory: "templates");
    }
}
