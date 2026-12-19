using System.Text;
using System.Text.RegularExpressions;
using SourceGeneration.Testing.LocalNuGet;

namespace MoodleTestGen.Package.Tests;

public sealed partial class PackageConsumerTests
{
    private static readonly string[] PackageIds =
    [
        "MoodleTestGen.Abstractions",
        "MoodleTestGen",
        "MoodleTestGen.Print",
        "MoodleTestGen.Moodle",
        "MoodleTestGen.Cli",
    ];

    [Fact]
    public async Task PackagesWorkInCleanConsumer()
    {
        var tester = await LocalNuGetPackageTester.CreateAsync();
        var builder = new PackageConsumptionTestBuilder(nameof(PackagesWorkInCleanConsumer))
            .AllowNuGetOrg()
            .AddProjectConsumer(
                "tests/MoodleTestGen.Package.Tests/Consumer",
                consumer => consumer
                    .BlockCommands("npm", "npx")
                    .Verify(RunConsumerAsync));
        foreach (var id in PackageIds)
        {
            builder.AddPackage($"src/{id}/{id}.csproj");
        }

        await tester.AssertAsync(builder.Build());
    }

    private static async Task RunConsumerAsync(PackageConsumer consumer)
    {
        var provenance = consumer.Packages["MoodleTestGen.Print"].ReadEntry("PROVENANCE.md");
        var bundleHash = BundleHashRegex()
            .Match(Encoding.UTF8.GetString(provenance))
            .Groups["hash"]
            .Value;
        Assert.NotEmpty(bundleHash);

        var run = await consumer.RunDotNetAsync(
            ["run", "-c", "Release", "--", bundleHash],
            environment: new Dictionary<string, string?>
            {
                // Without these, the consumer could use files of an earlier run or a local checkout.
                ["XDG_CACHE_HOME"] = consumer.GetPath("xdg-cache"),
                ["DOCX_CONVERSION_IMPL_DIR"] = null,
            });

        Assert.Contains(
            expectedSubstring: "OK:ALL_PACKAGES_VERIFIED",
            actualString: run.StandardOutput);
        Assert.Empty(Directory.EnumerateDirectories(
            path: consumer.Directory,
            searchPattern: "node_modules",
            SearchOption.AllDirectories));
    }

    [GeneratedRegex(@"^- \*\*Output SHA-256:\*\* `(?<hash>[0-9a-f]{64})`\r?$", RegexOptions.Multiline)]
    private static partial Regex BundleHashRegex();
}
