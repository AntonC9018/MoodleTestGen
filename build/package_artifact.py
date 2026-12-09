"""Smoke-test the release nupkgs in a clean consumer, then record their bytes and CI provenance."""

import hashlib
import json
import os
from pathlib import Path
import re
import shutil
import stat
import struct
import subprocess
import sys
import tempfile
import xml.etree.ElementTree as ET
from zipfile import ZipFile

REPOSITORY_FULL_NAME = "AntonC9018/MoodleTestGen"
REPOSITORY_URL = "https://github.com/AntonC9018/MoodleTestGen"
PROPS_PATH = "Directory.Build.props"
PRINT_PACKAGE_ID = "MoodleTestGen.Print"
PRINT_BUNDLE_RESOURCE = "MoodleTestGen.Print.docx-conversion.cjs"
PRINT_TEMPLATE_RESOURCE = "MoodleTestGen.Print.SamplePrintExam.docx"
PRINT_EMBEDDED_RESOURCES = (PRINT_BUNDLE_RESOURCE, PRINT_TEMPLATE_RESOURCE)
PRINT_SOURCE_INPUTS = (
    "js/index.js",
    "js/normalize-ooxml.js",
    "js/package.json",
    "js/package-lock.json",
    "js/scripts/notices.mjs",
)
PACKAGES = (
    ("MoodleTestGen.Abstractions", "src/MoodleTestGen.Abstractions/MoodleTestGen.Abstractions.csproj"),
    ("MoodleTestGen", "src/MoodleTestGen/MoodleTestGen.csproj"),
    ("MoodleTestGen.Print", "src/MoodleTestGen.Print/MoodleTestGen.Print.csproj"),
    ("MoodleTestGen.Moodle", "src/MoodleTestGen.Moodle/MoodleTestGen.Moodle.csproj"),
    ("MoodleTestGen.Cli", "src/MoodleTestGen.Cli/MoodleTestGen.Cli.csproj"),
)
EXPECTED_LICENSES = {
    "MoodleTestGen.Abstractions": "MIT",
    "MoodleTestGen": "MIT",
    "MoodleTestGen.Print": "MIT AND ISC AND Zlib",
    "MoodleTestGen.Moodle": "MIT",
    "MoodleTestGen.Cli": "MIT",
}
EXPECTED_DEPENDENCIES = {
    "MoodleTestGen.Abstractions": frozenset({"Anton.Utilities.Wrappers"}),
    "MoodleTestGen": frozenset({
        "MoodleTestGen.Abstractions",
        "Anton.Utilities.RichText.Html",
    }),
    "MoodleTestGen.Print": frozenset({
        "MoodleTestGen.Abstractions",
        "MoodleTestGen",
        "Anton.Utilities.Wrappers",
        "Anton.Utilities.RichText.Docx",
        "Microsoft.Extensions.Logging.Abstractions",
    }),
    "MoodleTestGen.Moodle": frozenset({
        "MoodleTestGen.Abstractions",
        "MoodleTestGen",
        "Anton.Utilities",
        "Anton.Utilities.Wrappers",
        "Microsoft.Playwright",
    }),
    "MoodleTestGen.Cli": frozenset({
        "MoodleTestGen",
        "MoodleTestGen.Print",
        "MoodleTestGen.Moodle",
        "CommandDotNet",
        "Microsoft.Extensions.Configuration.Binder",
        "Microsoft.Extensions.Configuration.EnvironmentVariables",
        "Microsoft.Extensions.Configuration.Json",
        "Microsoft.Extensions.Configuration.UserSecrets",
    }),
}
SCRIPT_PATH = Path(__file__)
RESOLVED_SCRIPT_PATH = SCRIPT_PATH.resolve()
ROOT = RESOLVED_SCRIPT_PATH.parent.parent


def require(condition, message):
    if not condition:
        raise ValueError(message)


def source_release_version(props_xml):
    project = ET.fromstring(props_xml)
    versions = project.findall("./PropertyGroup/VersionPrefix")
    require(len(versions) == 1 and versions[0].text, "Expected one explicit VersionPrefix in Directory.Build.props")
    return versions[0].text.strip()


def source_package_version(props_xml, project_xml):
    prefix = source_release_version(props_xml)
    project = ET.fromstring(project_xml)
    explicit_versions = project.findall("./PropertyGroup/Version")
    require(len(explicit_versions) == 0, "Use VersionPrefix in Directory.Build.props and optional VersionSuffix per package")
    suffixes = project.findall("./PropertyGroup/VersionSuffix")
    require(len(suffixes) <= 1, "Expected at most one VersionSuffix per package")
    if suffixes and suffixes[0].text and suffixes[0].text.strip():
        return f"{prefix}-{suffixes[0].text.strip()}"
    return prefix


def required_package_files(package_id):
    files = {f"lib/net10.0/{package_id}.dll", "README.md"}
    if package_id == PRINT_PACKAGE_ID:
        files |= {"THIRD-PARTY-NOTICES.txt", "PROVENANCE.md"}
    return files


def parse_print_provenance(provenance_text):
    require(bool(provenance_text.strip()), "PROVENANCE.md must not be empty")

    def extract(pattern, label):
        match = re.search(pattern, provenance_text, re.MULTILINE)
        require(match is not None, f"Missing {label} in PROVENANCE.md")
        return match.group(1)

    logical_name = extract(
        r"^- \*\*Embedded resource LogicalName:\*\* `([^`]+)`$",
        "embedded resource LogicalName",
    )
    require(
        logical_name == PRINT_BUNDLE_RESOURCE,
        f"Unexpected LogicalName in PROVENANCE.md: {logical_name}",
    )

    bundle_bytes = int(extract(r"^- \*\*Output size \(bytes\):\*\* `([0-9]+)`$", "output size"))
    require(bundle_bytes > 0, "PROVENANCE.md output size must be positive")

    bundle_sha256 = extract(r"^- \*\*Output SHA-256:\*\* `([0-9a-f]{64})`$", "output SHA-256")

    license_expression = extract(
        r"^- \*\*Combined NuGet license expression:\*\* `([^`]+)`$",
        "combined NuGet license expression",
    )
    require(
        license_expression == EXPECTED_LICENSES[PRINT_PACKAGE_ID],
        f"Unexpected license expression in PROVENANCE.md: {license_expression}",
    )

    source_inputs = {}
    for match in re.finditer(
        r"^\| `(js/[^`]+)` \| ([0-9]+) \| `([0-9a-f]{64})` \|$",
        provenance_text,
        re.MULTILINE,
    ):
        source_inputs[match.group(1)] = (int(match.group(2)), match.group(3))
    require(
        set(PRINT_SOURCE_INPUTS) <= set(source_inputs),
        f"PROVENANCE.md missing source input entries: {sorted(set(PRINT_SOURCE_INPUTS) - set(source_inputs))}",
    )

    return {
        "logical_name": logical_name,
        "bundle_bytes": bundle_bytes,
        "bundle_sha256": bundle_sha256,
        "license_expression": license_expression,
        "source_inputs": source_inputs,
    }


def validate_print_notices(notices_text):
    require(bool(notices_text.strip()), "THIRD-PARTY-NOTICES.txt must not be empty")
    require(
        notices_text.startswith("THIRD-PARTY SOFTWARE NOTICES AND INFORMATION"),
        "THIRD-PARTY-NOTICES.txt missing expected header",
    )
    require("Package Index:" in notices_text, "THIRD-PARTY-NOTICES.txt missing Package Index")
    require("Embedded Zlib Notice" in notices_text, "THIRD-PARTY-NOTICES.txt missing Zlib notice")
    require(
        "GNU GENERAL PUBLIC LICENSE" not in notices_text,
        "THIRD-PARTY-NOTICES.txt must not include GPL license text for MIT-elected packages",
    )


def _validate_print_package_contents(package, entry_names, dll_bytes):
    for entry in entry_names:
        parts = [part.lower() for part in entry.replace("\\", "/").split("/")]
        require(
            "node_modules" not in parts and "js" not in parts,
            f"{PRINT_PACKAGE_ID} must not pack JS source or node_modules entry: {entry}",
        )
        lower = entry.lower()
        require(
            not lower.endswith((".js", ".cjs", ".mjs")),
            f"{PRINT_PACKAGE_ID} must not pack standalone JS file: {entry}",
        )

    notices_text = package.read("THIRD-PARTY-NOTICES.txt").decode("utf-8")
    validate_print_notices(notices_text)
    provenance_text = package.read("PROVENANCE.md").decode("utf-8")
    provenance = parse_print_provenance(provenance_text)

    for resource_name in PRINT_EMBEDDED_RESOURCES:
        require(
            resource_name.encode("utf-8") in dll_bytes,
            f"{PRINT_PACKAGE_ID}.dll missing embedded resource {resource_name}",
        )
    return provenance


def package_metadata(path, expected_package_id, expected_versions=None):
    with ZipFile(path) as package:
        entries = package.namelist()
        specs = [name for name in entries if name.endswith(".nuspec")]
        require(len(specs) == 1, "Expected exactly one nuspec")
        spec = ET.fromstring(package.read(specs[0]))
        namespace = spec.tag.split("}")[0].lstrip("{")
        ns = {"n": namespace}
        metadata = spec.find("n:metadata", ns)
        require(metadata is not None, "Missing nuspec metadata")
        package_id = metadata.findtext("n:id", namespaces=ns)
        version = metadata.findtext("n:version", namespaces=ns)
        license_element = metadata.find("n:license", ns)
        require(
            license_element is not None and license_element.get("type") == "expression",
            f"Missing SPDX license expression in {expected_package_id}",
        )
        license_expression = (license_element.text or "").strip()
        readme = (metadata.findtext("n:readme", namespaces=ns) or "").strip()
        repository = metadata.find("n:repository", ns)
        repository_url = repository.get("url") if repository is not None else None
        commit = repository.get("commit") if repository is not None else None
        dependencies = {
            dep.get("id"): dep.get("version")
            for dep in metadata.findall(".//n:dependency", ns)
            if dep.get("id")
        }
        entry_names = set(entries)
        required = required_package_files(expected_package_id)
        require(required <= entry_names, f"Missing required package files in {path.name}: {required - entry_names}")
        require(len(package.read("README.md").strip()) > 0, f"README.md is empty in {path.name}")
        if expected_package_id == PRINT_PACKAGE_ID:
            dll_bytes = package.read(f"lib/net10.0/{PRINT_PACKAGE_ID}.dll")
            _validate_print_package_contents(package, entry_names, dll_bytes)

    require(package_id == expected_package_id, f"Unexpected package identity: {package_id}")
    require(bool(version and version.strip()), f"Missing package version in {expected_package_id}")
    expected_license = EXPECTED_LICENSES[expected_package_id]
    require(
        license_expression == expected_license,
        f"Unexpected license for {expected_package_id}: expected '{expected_license}', found '{license_expression}'",
    )
    require(readme == "README.md", f"Unexpected readme metadata in {expected_package_id}: {readme}")
    normalized_url = repository_url[:-4] if repository_url and repository_url.endswith(".git") else repository_url
    require(
        normalized_url == REPOSITORY_URL,
        f"Unexpected repository url in {expected_package_id}: expected '{REPOSITORY_URL}', found '{repository_url}'",
    )
    require("Anton.CodingRules" not in dependencies, f"{expected_package_id} must not export Anton.CodingRules")
    expected_deps = EXPECTED_DEPENDENCIES[expected_package_id]
    require(
        set(dependencies) == expected_deps,
        f"Unexpected dependencies for {expected_package_id}: expected {sorted(expected_deps)}, found {dependencies}",
    )
    if expected_versions is not None:
        for dep_id, dep_version in dependencies.items():
            if dep_id in expected_versions:
                require(
                    dep_version == expected_versions[dep_id],
                    f"Unexpected {dep_id} dependency version in {expected_package_id}: "
                    f"expected {expected_versions[dep_id]}, found {dep_version}",
                )
    return version, commit


def verify_print_package_provenance(package_path, root=ROOT):
    print_dir = root / "src" / "MoodleTestGen.Print"
    repo_notices = (print_dir / "THIRD-PARTY-NOTICES.txt").read_bytes()
    repo_provenance = (print_dir / "PROVENANCE.md").read_bytes()
    bundle_bytes = (print_dir / "js" / "dist" / "docx-conversion.cjs").read_bytes()
    template_bytes = (print_dir / "Templates" / "SamplePrintExam.docx").read_bytes()

    with ZipFile(package_path) as package:
        packed_notices = package.read("THIRD-PARTY-NOTICES.txt")
        packed_provenance = package.read("PROVENANCE.md")
        dll_bytes = package.read(f"lib/net10.0/{PRINT_PACKAGE_ID}.dll")

    require(
        packed_notices == repo_notices,
        "Packed THIRD-PARTY-NOTICES.txt differs from src/MoodleTestGen.Print/THIRD-PARTY-NOTICES.txt",
    )
    require(
        packed_provenance == repo_provenance,
        "Packed PROVENANCE.md differs from src/MoodleTestGen.Print/PROVENANCE.md",
    )

    provenance = parse_print_provenance(packed_provenance.decode("utf-8"))
    actual_bundle_sha256 = hashlib.sha256(bundle_bytes).hexdigest()
    require(
        provenance["bundle_bytes"] == len(bundle_bytes),
        f"PROVENANCE.md bundle size ({provenance['bundle_bytes']}) differs from dist/docx-conversion.cjs ({len(bundle_bytes)})",
    )
    require(
        provenance["bundle_sha256"] == actual_bundle_sha256,
        f"PROVENANCE.md bundle SHA-256 ({provenance['bundle_sha256']}) differs from dist/docx-conversion.cjs ({actual_bundle_sha256})",
    )

    for rel_path in PRINT_SOURCE_INPUTS:
        source_bytes = (print_dir / rel_path).read_bytes()
        expected_size, expected_sha = provenance["source_inputs"][rel_path]
        actual_sha = hashlib.sha256(source_bytes).hexdigest()
        require(
            expected_size == len(source_bytes) and expected_sha == actual_sha,
            f"PROVENANCE.md source input mismatch for {rel_path}; regenerate with 'npm run bundle'",
        )

    framed_bundle = struct.pack("<I", len(bundle_bytes)) + bundle_bytes
    require(
        framed_bundle in dll_bytes,
        f"{PRINT_PACKAGE_ID}.dll does not embed the exact dist/docx-conversion.cjs bytes",
    )
    framed_template = struct.pack("<I", len(template_bytes)) + template_bytes
    require(
        framed_template in dll_bytes,
        f"{PRINT_PACKAGE_ID}.dll does not embed the exact Templates/SamplePrintExam.docx bytes",
    )
    return actual_bundle_sha256


def _create_blocked_npm_stubs(directory):
    stub_dir = directory / "shadow-bin"
    stub_dir.mkdir()
    script = "#!/bin/sh\necho 'ERROR: npm/npx must not be invoked when consuming packed MoodleTestGen packages!' >&2\nexit 99\n"
    for name in ("npm", "npx"):
        stub = stub_dir / name
        stub.write_text(script, encoding="utf-8")
        stub.chmod(stub.stat().st_mode | stat.S_IXUSR | stat.S_IXGRP | stat.S_IXOTH)
    return stub_dir


def build_consumer_nuget_config(feed):
    config = ET.Element("configuration")
    sources = ET.SubElement(config, "packageSources")
    ET.SubElement(sources, "clear")
    ET.SubElement(sources, "add", key="tested-packages", value=str(feed))
    ET.SubElement(sources, "add", key="nuget.org", value="https://api.nuget.org/v3/index.json")

    mapping = ET.SubElement(config, "packageSourceMapping")
    tested_source = ET.SubElement(mapping, "packageSource", key="tested-packages")
    for package_id, _ in PACKAGES:
        ET.SubElement(tested_source, "package", pattern=package_id)
    nuget_source = ET.SubElement(mapping, "packageSource", key="nuget.org")
    ET.SubElement(nuget_source, "package", pattern="*")
    return config


def smoke_test(packages_by_id, versions_by_id, expected_bundle_sha256):
    with tempfile.TemporaryDirectory(prefix="moodletestgen-package-") as directory:
        consumer = Path(directory)
        feed = consumer / "feed"
        feed.mkdir()
        for package in packages_by_id.values():
            shutil.copy2(package, feed)
        shutil.copy2(ROOT / "global.json", consumer)

        shadow_bin = _create_blocked_npm_stubs(consumer)

        package_references = "\n".join(
            f'    <PackageReference Include="{package_id}" Version="{versions_by_id[package_id]}" />'
            for package_id, _ in PACKAGES
        )
        csproj = f"""<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
  </PropertyGroup>
  <ItemGroup>
{package_references}
  </ItemGroup>
</Project>
"""
        (consumer / "Consumer.csproj").write_text(csproj, encoding="utf-8")

        program = """using System.IO.Compression;
using System.Security.Cryptography;
using System.Xml.Linq;
using MoodleTestGen;
using MoodleTestGen.Cli;
using MoodleTestGen.Moodle;
using MoodleTestGen.Print;
using static Anton.Utilities.RichText.RichTextFactory;

static string ExtractDocxText(string docxPath)
{
    using var archive = ZipFile.OpenRead(docxPath);
    var entry = archive.GetEntry("word/document.xml")
        ?? throw new InvalidOperationException($"Missing word/document.xml in {docxPath}");
    using var stream = entry.Open();
    var document = XDocument.Load(stream);
    return string.Concat(document.Descendants()
        .Where(element => element.Name.LocalName == "t")
        .Select(element => element.Value));
}

static void ConfigureSmokeQuiz(QuizBuilder quiz)
{
    quiz.Languages(Language.En);
    quiz.QuestionSet("Arithmetic", set =>
    {
        set.MultiChoice(question =>
        {
            question.Name("addition");
            question.Grade(2);
            question.Question(text => text.Text("What is 2 + 2?"));
            question.Answer(answer =>
            {
                answer.Text("4");
                answer.Correct();
            });
            question.Answer(answer =>
            {
                answer.Text("5");
                answer.Wrong();
            });
        });
        set.Essay(question =>
        {
            question.Name("explain");
            question.Grade(3);
            question.Question(text =>
                text.RichText(Create($"Explain {Bold("addition")} using {Code("2 + 2")}")));
        });
    });
}

// 1. Verify MoodleTestGen.Print embedded resources and bundle SHA-256 directly from loaded assembly.
var printAssembly = typeof(DocxTemplateRenderer).Assembly;
var resourceNames = printAssembly.GetManifestResourceNames().ToHashSet(StringComparer.Ordinal);
foreach (var expectedResource in new[]
{
    "MoodleTestGen.Print.docx-conversion.cjs",
    "MoodleTestGen.Print.SamplePrintExam.docx",
})
{
    if (!resourceNames.Contains(expectedResource))
    {
        throw new InvalidOperationException($"Missing embedded manifest resource: {expectedResource}");
    }
}

using (var bundleStream = printAssembly.GetManifestResourceStream("MoodleTestGen.Print.docx-conversion.cjs")
    ?? throw new InvalidOperationException("Could not open embedded docx-conversion.cjs stream."))
{
    var actualHash = Convert.ToHexStringLower(SHA256.HashData(bundleStream));
    var expectedHash = Environment.GetEnvironmentVariable("EXPECTED_PRINT_BUNDLE_SHA256");
    if (!string.Equals(actualHash, expectedHash, StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Embedded bundle SHA-256 mismatch: expected {expectedHash}, got {actualHash}");
    }
}

// 2. Exercise MoodleTestGen + MoodleTestGen.Abstractions authoring and Moodle XML export.
var builder = new QuizBuilder();
ConfigureSmokeQuiz(builder);
var quiz = builder.Build("smoke-quiz");
var moodleXml = quiz.ToMoodleXml(Language.En);
var xmlDocument = XDocument.Parse(moodleXml);
if (xmlDocument.Root?.Name.LocalName != "quiz"
    || !moodleXml.Contains("What is 2 + 2?", StringComparison.Ordinal)
    || !moodleXml.Contains("multichoice", StringComparison.Ordinal))
{
    throw new InvalidOperationException("Moodle XML export check failed.");
}

// 3. Exercise MoodleTestGen.Print bundled Node DOCX rendering with zero node_modules and npm blocked.
var workDir = Path.Combine(Path.GetTempPath(), $"moodletestgen-consumer-work-{Guid.NewGuid():N}");
Directory.CreateDirectory(workDir);
try
{
    var pipelineDir = Path.Combine(workDir, "pipeline-out");
    var options = new PrintExamOptions
    {
        TemplatePath = PrintTemplates.GetSampleTemplatePath(),
        Duration = TimeSpan.FromMinutes(45),
        Language = Language.En,
    };
    var pipeline = new PrintExamPipeline<DefaultPrintExamModel>(options, DefaultPrintExamModelMapper.Map);
    var generated = await pipeline.PrintAsync(quiz, pipelineDir);
    if (generated.Count != 1 || !File.Exists(generated[0].InputPath))
    {
        throw new InvalidOperationException("PrintExamPipeline did not produce the expected DOCX file.");
    }
    var pipelineDocxText = ExtractDocxText(generated[0].InputPath);
    if (!pipelineDocxText.Contains("smoke-quiz", StringComparison.Ordinal)
        || !pipelineDocxText.Contains("What is 2 + 2?", StringComparison.Ordinal)
        || !pipelineDocxText.Contains("Explain addition using 2 + 2", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"Unexpected rendered DOCX text: {pipelineDocxText}");
    }

    // 4. Exercise MoodleTestGen.Moodle pure planning.
    var courseId = new MoodleCourseId(2);
    var request = new MoodleApplyRequest
    {
        Quiz = quiz,
        Language = Language.En,
        CourseId = courseId,
        QuizTitle = MoodleApplyRequest.DefaultQuizTitle(quiz, Language.En),
    };
    var snapshot = new PreflightSnapshot(
        Course: new MoodleCourse(courseId, new MoodleContextId(10)),
        Categories: [],
        Questions: [],
        Quizzes: [],
        Sections: []);
    var plan = ApplyPlanner.Plan(request, snapshot);
    var report = ApplyPlanReport.Render(plan);
    if (!plan.IsReady || plan.ImportCount != 2 || plan.ReuseCount != 0 || !report.Contains("smoke-quiz", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"ApplyPlanner check failed:\\n{report}");
    }

    // 5. Exercise MoodleTestGen.Cli commands: list, xml, and print.
    async Task<int> RunCliAsync(params string[] cliArgs)
    {
        var app = MoodleTestGenApp.CreateBuilder(
            args: cliArgs,
            driverAssembly: typeof(Program).Assembly,
            contentRoot: workDir);
        app.AddQuiz("smoke", ConfigureSmokeQuiz)
            .ConfigureMoodle(m =>
            {
                m.CourseId = 2;
            });
        return await app.RunAsync();
    }

    var listWriter = new StringWriter();
    var originalOut = Console.Out;
    int listExitCode;
    try
    {
        Console.SetOut(listWriter);
        listExitCode = await RunCliAsync("list");
    }
    finally
    {
        Console.SetOut(originalOut);
    }
    var listOutput = listWriter.ToString();
    if (listExitCode != 0
        || !listOutput.Contains("smoke:", StringComparison.Ordinal)
        || !listOutput.Contains("languages en", StringComparison.Ordinal)
        || !listOutput.Contains("questions 2", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"CLI 'list' command output verification failed (exit {listExitCode}):\\n{listOutput}");
    }

    var cliXmlDir = Path.Combine(workDir, "cli-xml");
    if (await RunCliAsync("xml", "smoke", "--language", "en", "--output", cliXmlDir) != 0)
    {
        throw new InvalidOperationException("CLI 'xml' command failed.");
    }
    var cliXmlPath = Path.Combine(cliXmlDir, "smoke-en.xml");
    if (!File.Exists(cliXmlPath) || !File.ReadAllText(cliXmlPath).Contains("What is 2 + 2?", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("CLI 'xml' output verification failed.");
    }

    var cliPrintDir = Path.Combine(workDir, "cli-print");
    if (await RunCliAsync("print", "smoke", "--language", "en", "--output", cliPrintDir) != 0)
    {
        throw new InvalidOperationException("CLI 'print' command failed.");
    }
    var cliDocxPath = Path.Combine(cliPrintDir, "smoke-en-variant-1.docx");
    if (!File.Exists(cliDocxPath))
    {
        throw new InvalidOperationException("CLI 'print' did not produce smoke-en-variant-1.docx.");
    }
    var cliDocxText = ExtractDocxText(cliDocxPath);
    if (!cliDocxText.Contains("What is 2 + 2?", StringComparison.Ordinal))
    {
        throw new InvalidOperationException($"CLI 'print' DOCX text verification failed: {cliDocxText}");
    }

    Console.WriteLine("OK:ALL_PACKAGES_VERIFIED");
}
finally
{
    Directory.Delete(workDir, recursive: true);
}
"""
        (consumer / "Program.cs").write_text(program, encoding="utf-8")

        config = build_consumer_nuget_config(feed)
        ET.ElementTree(config).write(consumer / "NuGet.Config", encoding="utf-8")

        env = dict(os.environ)
        env.pop("DOCX_CONVERSION_IMPL_DIR", None)
        env["NUGET_PACKAGES"] = str(consumer / "packages")
        env["XDG_CACHE_HOME"] = str(consumer / "xdg-cache")
        env["EXPECTED_PRINT_BUNDLE_SHA256"] = expected_bundle_sha256
        env["PATH"] = f"{shadow_bin}{os.pathsep}{env.get('PATH', '')}"

        result = subprocess.run(
            ["dotnet", "run", "--project", "Consumer.csproj", "-c", "Release"],
            cwd=consumer,
            env=env,
            text=True,
            capture_output=True,
        )
        require(result.returncode == 0, f"Clean consumer failed:\n{result.stdout}\n{result.stderr}")
        require("OK:ALL_PACKAGES_VERIFIED" in result.stdout, f"Unexpected consumer output: {result.stdout}")
        node_modules = [path for path in consumer.rglob("node_modules")]
        require(not node_modules, f"Clean consumer unexpectedly created node_modules: {node_modules}")


def main():
    directory = Path(sys.argv[1]).resolve()
    props_xml = (ROOT / PROPS_PATH).read_text(encoding="utf-8")
    release_version = source_release_version(props_xml)

    expected_versions = {}
    expected_files = {}
    for package_id, csproj_rel in PACKAGES:
        project_xml = (ROOT / csproj_rel).read_text(encoding="utf-8")
        version = source_package_version(props_xml, project_xml)
        expected_versions[package_id] = version
        expected_files[package_id] = f"{package_id}.{version}.nupkg"

    actual_packages = sorted(directory.glob("*.nupkg"))
    actual_names = {p.name for p in actual_packages}
    require(
        actual_names == set(expected_files.values()),
        f"Expected nupkgs {sorted(expected_files.values())}, found {sorted(actual_names)}",
    )

    commit = os.environ.get("GITHUB_SHA")
    if not commit:
        commit = subprocess.check_output(["git", "rev-parse", "HEAD"], cwd=ROOT, text=True).strip()

    packages_by_id = {}
    manifest_packages = []
    for package_id, _ in PACKAGES:
        package = directory / expected_files[package_id]
        version, repository_commit = package_metadata(package, package_id, expected_versions=expected_versions)
        require(version == expected_versions[package_id], f"Package version differs from source for {package_id}")
        require(repository_commit == commit, f"Package repository commit differs from tested source for {package_id}")
        packages_by_id[package_id] = package
        digest = hashlib.sha256(package.read_bytes()).hexdigest()
        manifest_packages.append({
            "package_id": package_id,
            "version": version,
            "file": package.name,
            "sha256": digest,
        })

    bundle_sha256 = verify_print_package_provenance(packages_by_id[PRINT_PACKAGE_ID], ROOT)
    smoke_test(packages_by_id, expected_versions, bundle_sha256)

    manifest = {
        "schema": 1,
        "repository": os.environ.get("GITHUB_REPOSITORY", REPOSITORY_FULL_NAME),
        "commit": commit,
        "run_id": int(os.environ.get("GITHUB_RUN_ID", "0")),
        "run_attempt": int(os.environ.get("GITHUB_RUN_ATTEMPT", "1")),
        "release_version": release_version,
        "packages": manifest_packages,
    }
    (directory / "manifest.json").write_text(json.dumps(manifest, indent=2) + "\n", encoding="utf-8")
    summary = ", ".join(f"{p['file']} ({p['sha256'][:12]})" for p in manifest_packages)
    print(f"Tested {summary} at {commit}")


if __name__ == "__main__":
    main()
