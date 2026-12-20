using SourceGeneration.Testing.LocalNuGet;

namespace MoodleTestGen.Package.Tests;

internal sealed record ReleasedPackage(
    string Id,
    string License,
    IReadOnlyList<string> Dependencies);

internal static class ReleasedPackages
{
    public const string PrintId = "MoodleTestGen.Print";

    public static IReadOnlyList<ReleasedPackage> All { get; } =
    [
        new(
            Id: "MoodleTestGen.Abstractions",
            License: "MIT",
            Dependencies: ["Anton.Utilities.Wrappers"]),
        new(
            Id: "MoodleTestGen",
            License: "MIT",
            Dependencies:
            [
                "MoodleTestGen.Abstractions",
                "Anton.Utilities.RichText.Html",
            ]),
        new(
            Id: PrintId,
            License: "MIT AND ISC AND Zlib",
            Dependencies:
            [
                "MoodleTestGen.Abstractions",
                "MoodleTestGen",
                "Anton.Utilities.Wrappers",
                "Anton.Utilities.RichText.Docx",
                "Microsoft.Extensions.Logging.Abstractions",
            ]),
        new(
            Id: "MoodleTestGen.Moodle",
            License: "MIT",
            Dependencies:
            [
                "MoodleTestGen.Abstractions",
                "MoodleTestGen",
                "Anton.Utilities",
                "Anton.Utilities.Wrappers",
                "Microsoft.Playwright",
            ]),
        new(
            Id: "MoodleTestGen.Cli",
            License: "MIT",
            Dependencies:
            [
                "MoodleTestGen",
                "MoodleTestGen.Print",
                "MoodleTestGen.Moodle",
                "CommandDotNet",
                "Microsoft.Extensions.Configuration.Binder",
                "Microsoft.Extensions.Configuration.EnvironmentVariables",
                "Microsoft.Extensions.Configuration.Json",
                "Microsoft.Extensions.Configuration.UserSecrets",
            ]),
    ];

    public static PackageConsumptionTestBuilder AddReleasedPackages(
        this PackageConsumptionTestBuilder builder)
    {
        foreach (var package in All)
        {
            builder.AddPackage($"src/{package.Id}/{package.Id}.csproj");
        }

        return builder;
    }
}
