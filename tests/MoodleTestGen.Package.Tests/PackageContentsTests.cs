using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text;
using SourceGeneration.Testing.LocalNuGet;

namespace MoodleTestGen.Package.Tests;

public sealed class PackageContentsTests
{
    [Fact]
    public async Task PackagesHaveTheRightMetadata()
    {
        await VerifyAsync(async (packages, repositoryRoot) =>
        {
            var commit = await GetHeadCommitAsync(repositoryRoot);
            // A release has one tag for all packages.
            var versions = packages.Values
                .Select(package => package.Version)
                .Distinct();
            var version = Assert.Single(versions);

            foreach (var expected in ReleasedPackages.All)
            {
                var package = packages[expected.Id];
                Assert.Equal($"{expected.Id}.{version}.nupkg", Path.GetFileName(package.Path));
                Assert.Equal(expected.License, package.LicenseExpression);
                Assert.Equal("https://github.com/AntonC9018/MoodleTestGen", package.RepositoryUrl);
                Assert.Equal(commit, package.RepositoryCommit);

                Assert.Equal("README.md", package.Readme);
                Assert.False(string.IsNullOrWhiteSpace(ReadText(package, "README.md")));
                Assert.Contains($"lib/net10.0/{expected.Id}.dll", package.Entries);

                var dependencies = package.Dependencies.Select(dependency => dependency.Id);
                Assert.Equal(
                    expected.Dependencies.Order(StringComparer.Ordinal),
                    dependencies.Order(StringComparer.Ordinal));
                Assert.All(
                    package.Dependencies.Where(dependency => packages.ContainsKey(dependency.Id)),
                    dependency => Assert.Equal(version, dependency.VersionRange));
            }
        });
    }

    [Fact]
    public async Task PrintPackageHasItsNoticesAndNoLooseJavaScript()
    {
        await VerifyAsync((packages, repositoryRoot) =>
        {
            var package = packages[ReleasedPackages.PrintId];
            var projectDirectory = Path.Combine(repositoryRoot, "src", ReleasedPackages.PrintId);

            Assert.DoesNotContain(package.Entries, IsJavaScript);

            // CI checks that the files in the repository are up to date with the bundle.
            foreach (var name in new[] { "THIRD-PARTY-NOTICES.txt", "PROVENANCE.md" })
            {
                Assert.Equal(
                    File.ReadAllBytes(Path.Combine(projectDirectory, name)),
                    package.ReadEntry(name));
            }

            var notices = ReadText(package, "THIRD-PARTY-NOTICES.txt");
            Assert.StartsWith("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION", notices);
            Assert.Contains("Package Index:", notices);
            Assert.Contains("Embedded Zlib Notice", notices);
            // The packages that offer a choice between MIT and GPL are used under MIT.
            Assert.DoesNotContain("GNU GENERAL PUBLIC LICENSE", notices);

            Assert.Contains(
                $"- **Combined NuGet license expression:** `{package.LicenseExpression}`",
                ReadText(package, "PROVENANCE.md"));

            // The consumer test checks the other embedded resource, the JavaScript bundle.
            var template = File.ReadAllBytes(
                Path.Combine(projectDirectory, "Templates", "SamplePrintExam.docx"));
            var assembly = package.ReadEntry($"lib/net10.0/{ReleasedPackages.PrintId}.dll");
            Assert.True(
                assembly.AsSpan().IndexOf(template) >= 0,
                "The assembly does not embed the sample template of the repository.");

            return Task.CompletedTask;
        });
    }

    private static async Task VerifyAsync(
        Func<IReadOnlyDictionary<string, NuGetPackageFile>, string, Task> verify,
        [CallerMemberName] string testName = "")
    {
        var tester = await LocalNuGetPackageTester.CreateAsync();
        await tester.AssertAsync(new PackageConsumptionTestBuilder(testName)
            .AddReleasedPackages()
            .AddEmptyConsumer("Contents", consumer => verify(consumer.Packages, tester.RepositoryRoot))
            .Build());
    }

    private static bool IsJavaScript(string entry)
    {
        var directories = entry.Split('/')[..^1];
        return directories.Any(directory => directory.ToLowerInvariant() is "js" or "node_modules")
            || Path.GetExtension(entry).ToLowerInvariant() is ".js" or ".cjs" or ".mjs";
    }

    private static string ReadText(NuGetPackageFile package, string entry)
    {
        return Encoding.UTF8.GetString(package.ReadEntry(entry));
    }

    private static async Task<string> GetHeadCommitAsync(string repositoryRoot)
    {
        var startInfo = new ProcessStartInfo(fileName: "git", arguments: ["rev-parse", "HEAD"])
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
        };
        using var git = Process.Start(startInfo)!;
        var output = await git.StandardOutput.ReadToEndAsync();
        await git.WaitForExitAsync();
        Assert.Equal(expected: 0, actual: git.ExitCode);
        return output.Trim();
    }
}
