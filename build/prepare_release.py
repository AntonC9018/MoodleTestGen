"""Accept only a reachable main commit's successful push-CI immutable artifact."""

import hashlib
from io import BytesIO
import json
import os
from pathlib import Path
import re
import subprocess
import sys
from urllib.parse import urlencode
from zipfile import ZipFile

from package_artifact import (
    PACKAGES,
    PROPS_PATH,
    REPOSITORY_FULL_NAME,
    package_metadata,
    require,
    source_package_version,
    source_release_version,
)

ARTIFACT_PREFIX = "moodletestgen-packages"
CI_PATH = ".github/workflows/ci.yml"
VERSION_PATTERN = r"(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?"


def git(*arguments):
    output = subprocess.check_output(["git", *arguments], text=True)
    return output.strip()


def api(endpoint, paginated=False):
    command = ["gh", "api", endpoint]
    if paginated:
        command.extend(["--paginate", "--slurp"])
    output = subprocess.check_output(command)
    return json.loads(output)


def valid_run(run, repository, workflow_id, commit):
    if run.get("workflow_id") != workflow_id:
        return False
    if run.get("path") != CI_PATH:
        return False
    if run.get("event") != "push":
        return False
    if run.get("head_branch") != "main":
        return False
    if run.get("head_sha") != commit:
        return False
    if run.get("status") != "completed":
        return False
    if run.get("conclusion") != "success":
        return False
    if run.get("repository", {}).get("id") != repository["id"]:
        return False
    if run.get("head_repository", {}).get("id") != repository["id"]:
        return False
    return True


def select_artifact(artifacts, run, repository, commit):
    expected_name = f"{ARTIFACT_PREFIX}-{commit}-attempt-{run['run_attempt']}"
    matches = [artifact for artifact in artifacts if artifact.get("name") == expected_name]
    require(len(matches) == 1, "Expected one artifact from the successful CI attempt")
    artifact = matches[0]
    require(not artifact.get("expired", True), "Tested artifact has expired; rerun main CI")
    provenance = artifact.get("workflow_run", {})
    expected_provenance = {
        "id": run["id"],
        "repository_id": repository["id"],
        "head_repository_id": repository["id"],
        "head_branch": "main",
        "head_sha": commit,
    }
    for key, expected in expected_provenance.items():
        require(provenance.get(key) == expected, f"Artifact {key} provenance mismatch")
    digest = artifact.get("digest")
    require(isinstance(digest, str), "Artifact has no immutable archive digest")
    require(re.fullmatch(r"sha256:[0-9a-f]{64}", digest) is not None, "Artifact has no valid immutable archive digest")
    return artifact


def verify_archive(data, artifact, repository, run, commit, release_version, expected_versions):
    digest = "sha256:" + hashlib.sha256(data).hexdigest()
    require(digest == artifact["digest"], "Downloaded archive SHA-256 mismatch")
    with ZipFile(BytesIO(data)) as archive:
        entries = archive.namelist()
        expected_files = {
            package_id: f"{package_id}.{expected_versions[package_id]}.nupkg"
            for package_id, _ in PACKAGES
        }
        expected_paths = {"manifest.json", *expected_files.values()}
        require(len(entries) == len(expected_paths), "Unexpected artifact entries")
        require(set(entries) == expected_paths, "Artifact contains unexpected paths")

        manifest = json.loads(archive.read("manifest.json"))
        expected_top = {
            "schema": 1,
            "repository": repository["full_name"],
            "commit": commit,
            "run_id": run["id"],
            "run_attempt": run["run_attempt"],
            "release_version": release_version,
        }
        for key, value in expected_top.items():
            require(manifest.get(key) == value, f"Manifest {key} mismatch")

        manifest_packages = manifest.get("packages")
        require(isinstance(manifest_packages, list), "Manifest packages must be a list")
        require(len(manifest_packages) == len(PACKAGES), "Manifest package count mismatch")

        verified = []
        for entry, (package_id, _) in zip(manifest_packages, PACKAGES, strict=True):
            require(isinstance(entry, dict), "Manifest package entry must be an object")
            expected_file = expected_files[package_id]
            expected_entry = {
                "package_id": package_id,
                "version": expected_versions[package_id],
                "file": expected_file,
            }
            for key, value in expected_entry.items():
                require(entry.get(key) == value, f"Manifest package {key} mismatch for {package_id}")
            package_bytes = archive.read(expected_file)
            package_digest = hashlib.sha256(package_bytes).hexdigest()
            require(package_digest == entry.get("sha256"), f"Tested nupkg SHA-256 mismatch for {package_id}")
            verified.append((package_id, expected_file, package_bytes))
    return verified


def main():
    event = json.loads(Path(os.environ["GITHUB_EVENT_PATH"]).read_text(encoding="utf-8"))
    release = event["release"]
    require(os.environ["GITHUB_EVENT_NAME"] == "release", "Publishing requires a published GitHub release")
    require(event["action"] == "published", "Publishing requires a published GitHub release")
    require(not release["draft"], "Cannot publish a draft")
    tag = release["tag_name"]
    require(re.fullmatch("v" + VERSION_PATTERN, tag) is not None, "Expected a v<release-version> tag")
    repository_name = os.environ["GITHUB_REPOSITORY"]
    require(repository_name == REPOSITORY_FULL_NAME, "Unexpected release repository")

    endpoint = f"repos/{repository_name}"
    repository = api(endpoint)
    require(repository["default_branch"] == "main", "Expected default branch main")

    tag_ref = f"refs/tags/{tag}^{{commit}}"
    commit = git("rev-parse", "--verify", tag_ref)
    require(commit == os.environ["GITHUB_SHA"], "Release tag moved from its published event commit")
    subprocess.run(["git", "merge-base", "--is-ancestor", commit, "origin/main"], check=True)

    props_xml = git("show", f"{commit}:{PROPS_PATH}")
    release_version = source_release_version(props_xml)
    require(tag == "v" + release_version, "Release tag does not match the source VersionPrefix")
    expected_versions = {
        package_id: source_package_version(props_xml, git("show", f"{commit}:{csproj_rel}"))
        for package_id, csproj_rel in PACKAGES
    }

    workflow = api(endpoint + "/actions/workflows/ci.yml")
    require(workflow["path"] == CI_PATH, "Unexpected CI workflow")
    query = urlencode({
        "head_sha": commit,
        "branch": "main",
        "event": "push",
        "status": "success",
        "per_page": 100,
    })
    pages = api(endpoint + "/actions/workflows/ci.yml/runs?" + query, paginated=True)
    runs = [
        run
        for page in pages
        for run in page["workflow_runs"]
        if valid_run(run, repository, workflow["id"], commit)
    ]
    require(runs, "No successful main push CI run for this exact release commit")
    run = max(runs, key=lambda item: item["id"])
    run = api(f"{endpoint}/actions/runs/{run['id']}")
    require(valid_run(run, repository, workflow["id"], commit), "Selected CI run is no longer successful")

    pages = api(f"{endpoint}/actions/runs/{run['id']}/artifacts?per_page=100", paginated=True)
    artifacts = [artifact for page in pages for artifact in page["artifacts"]]
    artifact = select_artifact(artifacts, run, repository, commit)
    data = subprocess.check_output(["gh", "api", f"{endpoint}/actions/artifacts/{artifact['id']}/zip"])
    verified = verify_archive(data, artifact, repository, run, commit, release_version, expected_versions)

    directory = Path(sys.argv[1])
    require(not directory.exists(), "Publish directory must be fresh")
    directory.mkdir(parents=True)
    for package_id, name, package_bytes in verified:
        path = directory / name
        path.write_bytes(package_bytes)
        package_version, package_commit = package_metadata(path, package_id, expected_versions=expected_versions)
        require(package_version == expected_versions[package_id], f"Nuspec version mismatch for {package_id}")
        require(package_commit == commit, f"Nuspec commit mismatch for {package_id}")

    print(f"Verified {tag} ({len(verified)} packages) at {commit}; CI run {run['id']} attempt {run['run_attempt']}; artifact {artifact['id']}")


if __name__ == "__main__":
    main()
