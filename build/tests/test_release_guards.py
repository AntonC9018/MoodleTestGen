import copy
import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import struct
import subprocess
import sys
import tempfile
import unittest
from unittest.mock import patch
from zipfile import ZipFile

BUILD_DIRECTORY = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(BUILD_DIRECTORY))
import prepare_release
from package_artifact import (
    EXPECTED_DEPENDENCIES,
    EXPECTED_LICENSES,
    PACKAGES,
    PRINT_BUNDLE_RESOURCE,
    PRINT_PACKAGE_ID,
    PRINT_SOURCE_INPUTS,
    PRINT_TEMPLATE_RESOURCE,
    PROPS_PATH,
    REPOSITORY_FULL_NAME,
    REPOSITORY_URL,
    build_consumer_nuget_config,
    package_metadata,
    parse_print_provenance,
    required_package_files,
    source_package_version,
    source_release_version,
    validate_print_notices,
    verify_print_package_provenance,
)
from prepare_release import ARTIFACT_PREFIX, select_artifact, valid_run, verify_archive


SAMPLE_NOTICES = """THIRD-PARTY SOFTWARE NOTICES AND INFORMATION
============================================

Package Index:
- pako@2.2.0: (MIT AND Zlib)

--- Embedded Zlib Notice (lib/zlib/*) ---
(C) 1995-2013 Jean-loup Gailly and Mark Adler
"""


def make_provenance(bundle_bytes=b"console.log('ok');", source_contents=None, license_expression="MIT AND ISC AND Zlib"):
    if source_contents is None:
        source_contents = {rel: f"content for {rel}".encode("utf-8") for rel in PRINT_SOURCE_INPUTS}
    bundle_sha = hashlib.sha256(bundle_bytes).hexdigest()
    rows = "\n".join(
        f"| `{rel}` | {len(source_contents[rel])} | `{hashlib.sha256(source_contents[rel]).hexdigest()}` |"
        for rel in PRINT_SOURCE_INPUTS
    )
    return (
        "# JavaScript Bundle Provenance\n\n"
        f"- **Embedded resource LogicalName:** `{PRINT_BUNDLE_RESOURCE}`\n"
        f"- **Output size (bytes):** `{len(bundle_bytes)}`\n"
        f"- **Output SHA-256:** `{bundle_sha}`\n"
        f"- **Combined NuGet license expression:** `{license_expression}`\n\n"
        "## Source Inputs\n\n"
        "| File | Size (bytes) | SHA-256 |\n"
        "| --- | ---: | --- |\n"
        f"{rows}\n"
    )


def make_print_dll(bundle_bytes=b"console.log('ok');", template_bytes=b"PK\x03\x04template"):
    return (
        b"MZ-fixture"
        + PRINT_BUNDLE_RESOURCE.encode("utf-8")
        + b"\x00"
        + PRINT_TEMPLATE_RESOURCE.encode("utf-8")
        + b"\x00"
        + struct.pack("<I", len(bundle_bytes))
        + bundle_bytes
        + struct.pack("<I", len(template_bytes))
        + template_bytes
    )


class ReleaseGuardTests(unittest.TestCase):
    def setUp(self):
        self.commit = "a" * 40
        self.repository = {"id": 123, "full_name": REPOSITORY_FULL_NAME}
        self.run = {
            "id": 789,
            "run_attempt": 2,
            "workflow_id": 456,
            "path": ".github/workflows/ci.yml",
            "event": "push",
            "head_branch": "main",
            "head_sha": self.commit,
            "status": "completed",
            "conclusion": "success",
            "repository": {"id": 123},
            "head_repository": {"id": 123},
        }
        self.expected_versions = {
            package_id: "0.1.0"
            for package_id, _ in PACKAGES
        }
        self.packages = {
            package_id: f"tested bytes for {package_id}".encode()
            for package_id, _ in PACKAGES
        }
        self.manifest = {
            "schema": 1,
            "repository": self.repository["full_name"],
            "commit": self.commit,
            "run_id": 789,
            "run_attempt": 2,
            "release_version": "0.1.0",
            "packages": [
                {
                    "package_id": package_id,
                    "version": self.expected_versions[package_id],
                    "file": f"{package_id}.{self.expected_versions[package_id]}.nupkg",
                    "sha256": hashlib.sha256(self.packages[package_id]).hexdigest(),
                }
                for package_id, _ in PACKAGES
            ],
        }
        self.artifact = {
            "id": 101,
            "name": f"{ARTIFACT_PREFIX}-{self.commit}-attempt-2",
            "expired": False,
            "digest": "sha256:" + "b" * 64,
            "workflow_run": {
                "id": 789,
                "repository_id": 123,
                "head_repository_id": 123,
                "head_branch": "main",
                "head_sha": self.commit,
            },
        }

    def archive(self, manifest=None, packages=None, extra=None):
        output = BytesIO()
        selected_manifest = manifest or self.manifest
        selected_packages = self.packages if packages is None else packages
        with ZipFile(output, "w") as archive:
            archive.writestr("manifest.json", json.dumps(selected_manifest))
            for package_id, _ in PACKAGES:
                filename = f"{package_id}.{self.expected_versions[package_id]}.nupkg"
                archive.writestr(filename, selected_packages[package_id])
            if extra:
                archive.writestr(extra, "unexpected")
        data = output.getvalue()
        artifact = copy.deepcopy(self.artifact)
        artifact["digest"] = "sha256:" + hashlib.sha256(data).hexdigest()
        return data, artifact

    def verify(self, data, artifact):
        return verify_archive(
            data,
            artifact,
            self.repository,
            self.run,
            self.commit,
            "0.1.0",
            self.expected_versions,
        )

    def test_only_exact_successful_main_push_workflow_is_accepted(self):
        self.assertTrue(valid_run(self.run, self.repository, 456, self.commit))
        mutations = {
            "workflow_id": 999,
            "path": ".github/workflows/other.yml",
            "event": "pull_request",
            "head_branch": "feature",
            "head_sha": "c" * 40,
            "status": "in_progress",
            "conclusion": "failure",
            "repository": {"id": 999},
            "head_repository": {"id": 999},
        }
        for key, value in mutations.items():
            with self.subTest(key=key):
                self.assertFalse(valid_run(dict(self.run, **{key: value}), self.repository, 456, self.commit))

    def test_artifact_must_match_successful_run_attempt_and_provenance(self):
        self.assertEqual(self.artifact, select_artifact([self.artifact], self.run, self.repository, self.commit))
        for key, value in {
            "id": 999,
            "repository_id": 999,
            "head_repository_id": 999,
            "head_branch": "feature",
            "head_sha": "c" * 40,
        }.items():
            with self.subTest(key=key):
                artifact = copy.deepcopy(self.artifact)
                artifact["workflow_run"][key] = value
                with self.assertRaises(ValueError):
                    select_artifact([artifact], self.run, self.repository, self.commit)
        for changes in [{"expired": True}, {"digest": None}, {"name": "attempt-1"}]:
            with self.subTest(changes=changes), self.assertRaises((ValueError, TypeError)):
                select_artifact([dict(self.artifact, **changes)], self.run, self.repository, self.commit)
        with self.assertRaises(ValueError):
            select_artifact([self.artifact, self.artifact], self.run, self.repository, self.commit)

    def test_verified_archive_returns_exact_package_bytes(self):
        data, artifact = self.archive()
        verified = self.verify(data, artifact)
        expected = [
            (
                package_id,
                f"{package_id}.{self.expected_versions[package_id]}.nupkg",
                self.packages[package_id],
            )
            for package_id, _ in PACKAGES
        ]
        self.assertEqual(expected, verified)

    def test_archive_digest_mismatch_is_fatal(self):
        data, artifact = self.archive()
        artifact["digest"] = "sha256:" + "0" * 64
        with self.assertRaisesRegex(ValueError, "archive SHA-256"):
            self.verify(data, artifact)

    def test_manifest_provenance_and_version_mismatches_are_fatal(self):
        top_mutations = {
            "schema": 2,
            "repository": "attacker/fork",
            "commit": "c" * 40,
            "run_id": 999,
            "run_attempt": 1,
            "release_version": "0.2.0",
        }
        for key, value in top_mutations.items():
            with self.subTest(key=key):
                manifest = copy.deepcopy(self.manifest)
                manifest[key] = value
                data, artifact = self.archive(manifest)
                with self.assertRaises(ValueError):
                    self.verify(data, artifact)

        for key, value in {"package_id": "Other.Package", "version": "0.2.0", "file": "../injected.nupkg"}.items():
            with self.subTest(entry_key=key):
                manifest = copy.deepcopy(self.manifest)
                manifest["packages"][0][key] = value
                data, artifact = self.archive(manifest)
                with self.assertRaises(ValueError):
                    self.verify(data, artifact)

    def test_changed_package_bytes_are_rejected_even_with_valid_archive_digest(self):
        tampered = dict(self.packages)
        tampered[PRINT_PACKAGE_ID] = b"tampered"
        data, artifact = self.archive(packages=tampered)
        with self.assertRaisesRegex(ValueError, "nupkg SHA-256"):
            self.verify(data, artifact)

    def test_unexpected_entries_and_path_traversal_are_rejected(self):
        for name in ["extra.nupkg", "../script.py"]:
            data, artifact = self.archive(extra=name)
            with self.subTest(name=name), self.assertRaises(ValueError):
                self.verify(data, artifact)

    def test_source_version_parsing(self):
        props = "<Project><PropertyGroup><VersionPrefix>0.1.0</VersionPrefix></PropertyGroup></Project>"
        self.assertEqual("0.1.0", source_release_version(props))
        self.assertEqual("0.1.0", source_package_version(props, "<Project><PropertyGroup /></Project>"))
        self.assertEqual(
            "0.1.0-preview.1",
            source_package_version(props, "<Project><PropertyGroup><VersionSuffix>preview.1</VersionSuffix></PropertyGroup></Project>"),
        )
        with self.assertRaisesRegex(ValueError, "VersionPrefix"):
            source_package_version(props, "<Project><PropertyGroup><Version>0.1.0</Version></PropertyGroup></Project>")

    def _build_fixture_nupkg(
        self,
        package_id,
        version,
        *,
        dependencies=None,
        dependency_versions=None,
        license_expression=None,
        repository_url=REPOSITORY_URL,
        files=None,
        omit_files=(),
        file_contents=None,
    ):
        dep_ids = EXPECTED_DEPENDENCIES[package_id] if dependencies is None else dependencies
        dep_items = []
        for dep_id in sorted(dep_ids):
            if dependency_versions and dep_id in dependency_versions:
                dep_version = dependency_versions[dep_id]
            elif dep_id in self.expected_versions:
                dep_version = self.expected_versions[dep_id]
            else:
                dep_version = "1.0.0"
            dep_items.append(f'<dependency id="{dep_id}" version="{dep_version}" />')
        deps_xml = (
            f'<dependencies><group targetFramework="net10.0">{"".join(dep_items)}</group></dependencies>'
            if dep_items
            else '<dependencies><group targetFramework="net10.0" /></dependencies>'
        )
        package_files = set(required_package_files(package_id)) if files is None else set(files)
        package_files -= set(omit_files)
        selected_license = EXPECTED_LICENSES[package_id] if license_expression is None else license_expression
        contents = {
            "README.md": f"# {package_id}\n".encode("utf-8"),
            "THIRD-PARTY-NOTICES.txt": SAMPLE_NOTICES.encode("utf-8"),
            "PROVENANCE.md": make_provenance().encode("utf-8"),
            f"lib/net10.0/{PRINT_PACKAGE_ID}.dll": make_print_dll(),
        }
        if file_contents:
            contents.update(file_contents)

        stream = BytesIO()
        with ZipFile(stream, "w") as package:
            spec_xml = f'''
<package xmlns="http://schemas.microsoft.com/packaging/2013/05/nuspec.xsd">
  <metadata>
    <id>{package_id}</id>
    <version>{version}</version>
    <license type="expression">{selected_license}</license>
    <readme>README.md</readme>
    <repository type="git" url="{repository_url}" commit="{self.commit}" />
    {deps_xml}
  </metadata>
</package>'''
            package.writestr(f"{package_id}.nuspec", spec_xml)
            for entry in sorted(package_files):
                package.writestr(entry, contents.get(entry, b"fixture"))
        return stream.getvalue()

    def invoke_release(self, tag="v0.1.0", ancestor=True, runs=None, event_commit=None, draft=False):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            event = root / "event.json"
            event.write_text(json.dumps({"action": "published", "release": {"draft": draft, "tag_name": tag}}))
            self.repository["default_branch"] = "main"

            for idx, (package_id, _) in enumerate(PACKAGES):
                nupkg = self._build_fixture_nupkg(package_id, self.expected_versions[package_id])
                self.packages[package_id] = nupkg
                self.manifest["packages"][idx]["sha256"] = hashlib.sha256(nupkg).hexdigest()
            data, artifact = self.archive()

            def fake_api(endpoint, paginated=False):
                if endpoint.endswith("MoodleTestGen"):
                    return self.repository
                if endpoint.endswith("/actions/workflows/ci.yml"):
                    return {"id": 456, "path": ".github/workflows/ci.yml"}
                if "/runs?" in endpoint:
                    return [{"workflow_runs": [self.run] if runs is None else runs}]
                if endpoint.endswith("/actions/runs/789"):
                    return self.run
                if "/artifacts?" in endpoint:
                    return [{"artifacts": [artifact]}]
                self.fail(f"Unexpected API endpoint: {endpoint}")

            def fake_git(*arguments):
                if arguments[0] == "rev-parse":
                    if arguments == ("rev-parse", "--verify", f"refs/tags/{tag}^{{commit}}"):
                        return self.commit
                    return "f" * 40
                if arguments[0] == "show":
                    spec = arguments[1]
                    if spec == f"{self.commit}:{PROPS_PATH}":
                        return "<Project><PropertyGroup><VersionPrefix>0.1.0</VersionPrefix></PropertyGroup></Project>"
                    return "<Project><PropertyGroup /></Project>"
                self.fail(f"Unexpected git call: {arguments}")

            error = None if ancestor else subprocess.CalledProcessError(1, "git merge-base")
            env = {
                "GITHUB_EVENT_PATH": str(event),
                "GITHUB_EVENT_NAME": "release",
                "GITHUB_REPOSITORY": self.repository["full_name"],
                "GITHUB_SHA": self.commit if event_commit is None else event_commit,
            }
            output = root / "publish"
            with patch.dict(os.environ, env), patch.object(sys, "argv", ["prepare_release.py", str(output)]), \
                    patch.object(prepare_release, "api", side_effect=fake_api), \
                    patch.object(prepare_release, "git", side_effect=fake_git), \
                    patch.object(prepare_release.subprocess, "check_output", return_value=data), \
                    patch.object(prepare_release.subprocess, "run", side_effect=error) as ancestry:
                prepare_release.main()
                ancestry.assert_called_once_with(
                    ["git", "merge-base", "--is-ancestor", self.commit, "origin/main"], check=True
                )
                for package_id, _ in PACKAGES:
                    filename = f"{package_id}.{self.expected_versions[package_id]}.nupkg"
                    self.assertEqual(self.packages[package_id], (output / filename).read_bytes())

    def test_release_can_use_an_older_reachable_main_commit(self):
        self.invoke_release()

    def test_release_rejects_draft_release(self):
        with self.assertRaisesRegex(ValueError, "draft"):
            self.invoke_release(draft=True)

    def test_release_rejects_non_main_commit(self):
        with self.assertRaises(subprocess.CalledProcessError):
            self.invoke_release(ancestor=False)

    def test_release_rejects_tag_moved_after_publication(self):
        with self.assertRaisesRegex(ValueError, "tag moved"):
            self.invoke_release(event_commit="c" * 40)

    def test_release_rejects_source_tag_version_mismatch(self):
        with self.assertRaisesRegex(ValueError, "tag does not match"):
            self.invoke_release(tag="v0.2.0")

    def test_release_rejects_missing_successful_push_ci(self):
        with self.assertRaisesRegex(ValueError, "No successful main push"):
            self.invoke_release(runs=[])

    def test_package_metadata_validates_all_five_packages_and_rejects_drift(self):
        with tempfile.TemporaryDirectory() as temporary:
            root = Path(temporary)
            for package_id, _ in PACKAGES:
                path = root / f"{package_id}.nupkg"
                path.write_bytes(self._build_fixture_nupkg(package_id, self.expected_versions[package_id]))
                version, commit = package_metadata(path, package_id, expected_versions=self.expected_versions)
                self.assertEqual(self.expected_versions[package_id], version)
                self.assertEqual(self.commit, commit)

            coding_rules = root / "leaks-coding-rules.nupkg"
            coding_rules.write_bytes(
                self._build_fixture_nupkg(
                    "MoodleTestGen.Abstractions",
                    "0.1.0",
                    dependencies={"Anton.Utilities.Wrappers", "Anton.CodingRules"},
                    dependency_versions={"Anton.CodingRules": "0.2.0"},
                )
            )
            with self.assertRaisesRegex(ValueError, "Anton.CodingRules"):
                package_metadata(coding_rules, "MoodleTestGen.Abstractions")

            wrong_license = root / "wrong-print-license.nupkg"
            wrong_license.write_bytes(
                self._build_fixture_nupkg(PRINT_PACKAGE_ID, "0.1.0", license_expression="MIT")
            )
            with self.assertRaisesRegex(ValueError, "Unexpected license"):
                package_metadata(wrong_license, PRINT_PACKAGE_ID)

            wrong_repo = root / "wrong-repo.nupkg"
            wrong_repo.write_bytes(
                self._build_fixture_nupkg("MoodleTestGen", "0.1.0", repository_url="https://github.com/attacker/fork")
            )
            with self.assertRaisesRegex(ValueError, "Unexpected repository url"):
                package_metadata(wrong_repo, "MoodleTestGen")

            wrong_deps = root / "wrong-cli-deps.nupkg"
            wrong_deps.write_bytes(
                self._build_fixture_nupkg("MoodleTestGen.Cli", "0.1.0", dependencies={"MoodleTestGen"})
            )
            with self.assertRaisesRegex(ValueError, "Unexpected dependencies"):
                package_metadata(wrong_deps, "MoodleTestGen.Cli")

            stale_dep_version = root / "stale-dep-version.nupkg"
            stale_dep_version.write_bytes(
                self._build_fixture_nupkg(
                    "MoodleTestGen",
                    "0.1.0",
                    dependency_versions={"MoodleTestGen.Abstractions": "0.0.9"},
                )
            )
            with self.assertRaisesRegex(ValueError, "dependency version"):
                package_metadata(
                    stale_dep_version,
                    "MoodleTestGen",
                    expected_versions=self.expected_versions,
                )

            empty_readme = root / "empty-readme.nupkg"
            empty_readme.write_bytes(
                self._build_fixture_nupkg("MoodleTestGen", "0.1.0", file_contents={"README.md": b"   \n"})
            )
            with self.assertRaisesRegex(ValueError, "README.md is empty"):
                package_metadata(empty_readme, "MoodleTestGen")

            for omitted in ("THIRD-PARTY-NOTICES.txt", "PROVENANCE.md", "README.md"):
                missing_file = root / f"print-missing-{omitted}.nupkg"
                missing_file.write_bytes(
                    self._build_fixture_nupkg(PRINT_PACKAGE_ID, "0.1.0", omit_files=(omitted,))
                )
                with self.subTest(omitted=omitted), self.assertRaisesRegex(ValueError, "Missing required package files"):
                    package_metadata(missing_file, PRINT_PACKAGE_ID)

            for bloat in ("js/index.js", "content/node_modules/pako/index.js", "tools/docx-conversion.cjs"):
                bloated = root / f"print-bloat-{Path(bloat).name}.nupkg"
                bloated.write_bytes(
                    self._build_fixture_nupkg(
                        PRINT_PACKAGE_ID,
                        "0.1.0",
                        files=required_package_files(PRINT_PACKAGE_ID) | {bloat},
                    )
                )
                with self.subTest(bloat=bloat), self.assertRaisesRegex(ValueError, "must not pack"):
                    package_metadata(bloated, PRINT_PACKAGE_ID)

            missing_resource = root / "print-missing-resource.nupkg"
            missing_resource.write_bytes(
                self._build_fixture_nupkg(
                    PRINT_PACKAGE_ID,
                    "0.1.0",
                    file_contents={f"lib/net10.0/{PRINT_PACKAGE_ID}.dll": b"MZ-no-resources"},
                )
            )
            with self.assertRaisesRegex(ValueError, "missing embedded resource"):
                package_metadata(missing_resource, PRINT_PACKAGE_ID)

    def test_print_notices_and_provenance_validation(self):
        with self.assertRaisesRegex(ValueError, "GPL"):
            validate_print_notices(SAMPLE_NOTICES + "\nGNU GENERAL PUBLIC LICENSE\n")

        with self.assertRaisesRegex(ValueError, "license expression"):
            parse_print_provenance(make_provenance(license_expression="MIT"))

        with tempfile.TemporaryDirectory() as temporary:
            repo_root = Path(temporary)
            print_dir = repo_root / "src" / "MoodleTestGen.Print"
            (print_dir / "js" / "dist").mkdir(parents=True)
            (print_dir / "js" / "scripts").mkdir(parents=True)
            (print_dir / "Templates").mkdir(parents=True)

            source_contents = {rel: f"source-{rel}".encode("utf-8") for rel in PRINT_SOURCE_INPUTS}
            for rel, data in source_contents.items():
                (print_dir / rel).write_bytes(data)

            bundle_bytes = b"console.log('bundled');"
            template_bytes = b"PK\x03\x04sample-template"
            (print_dir / "js" / "dist" / "docx-conversion.cjs").write_bytes(bundle_bytes)
            (print_dir / "Templates" / "SamplePrintExam.docx").write_bytes(template_bytes)

            provenance_text = make_provenance(bundle_bytes=bundle_bytes, source_contents=source_contents)
            (print_dir / "PROVENANCE.md").write_text(provenance_text, encoding="utf-8")
            (print_dir / "THIRD-PARTY-NOTICES.txt").write_text(SAMPLE_NOTICES, encoding="utf-8")

            good_pkg = repo_root / "good.nupkg"
            good_pkg.write_bytes(
                self._build_fixture_nupkg(
                    PRINT_PACKAGE_ID,
                    "0.1.0",
                    file_contents={
                        "PROVENANCE.md": provenance_text.encode("utf-8"),
                        "THIRD-PARTY-NOTICES.txt": SAMPLE_NOTICES.encode("utf-8"),
                        f"lib/net10.0/{PRINT_PACKAGE_ID}.dll": make_print_dll(bundle_bytes, template_bytes),
                    },
                )
            )
            self.assertEqual(
                hashlib.sha256(bundle_bytes).hexdigest(),
                verify_print_package_provenance(good_pkg, repo_root),
            )

            stale_dll_pkg = repo_root / "stale-dll.nupkg"
            stale_dll_pkg.write_bytes(
                self._build_fixture_nupkg(
                    PRINT_PACKAGE_ID,
                    "0.1.0",
                    file_contents={
                        "PROVENANCE.md": provenance_text.encode("utf-8"),
                        "THIRD-PARTY-NOTICES.txt": SAMPLE_NOTICES.encode("utf-8"),
                        f"lib/net10.0/{PRINT_PACKAGE_ID}.dll": make_print_dll(b"older-bundle", template_bytes),
                    },
                )
            )
            with self.assertRaisesRegex(ValueError, "exact dist/docx-conversion.cjs"):
                verify_print_package_provenance(stale_dll_pkg, repo_root)

            drifted_notices_pkg = repo_root / "drifted-notices.nupkg"
            drifted_notices_pkg.write_bytes(
                self._build_fixture_nupkg(
                    PRINT_PACKAGE_ID,
                    "0.1.0",
                    file_contents={
                        "PROVENANCE.md": provenance_text.encode("utf-8"),
                        "THIRD-PARTY-NOTICES.txt": (SAMPLE_NOTICES + "\nextra\n").encode("utf-8"),
                        f"lib/net10.0/{PRINT_PACKAGE_ID}.dll": make_print_dll(bundle_bytes, template_bytes),
                    },
                )
            )
            with self.assertRaisesRegex(ValueError, "Packed THIRD-PARTY-NOTICES.txt differs"):
                verify_print_package_provenance(drifted_notices_pkg, repo_root)

    def test_consumer_nuget_config_maps_tested_packages_exclusively_to_local_feed(self):
        config = build_consumer_nuget_config(Path("/tmp/tested-feed"))
        sources = {
            elem.get("key"): elem.get("value")
            for elem in config.findall("./packageSources/add")
        }
        self.assertEqual(
            {"tested-packages": "/tmp/tested-feed", "nuget.org": "https://api.nuget.org/v3/index.json"},
            sources,
        )
        mapping = {
            source.get("key"): [pkg.get("pattern") for pkg in source.findall("./package")]
            for source in config.findall("./packageSourceMapping/packageSource")
        }
        expected_ids = [package_id for package_id, _ in PACKAGES]
        self.assertEqual({"tested-packages": expected_ids, "nuget.org": ["*"]}, mapping)


if __name__ == "__main__":
    unittest.main()
