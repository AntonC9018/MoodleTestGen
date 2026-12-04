import assert from "node:assert/strict";
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";

const SCRIPT_DIR = path.dirname(fileURLToPath(import.meta.url));
const JS_DIR = path.resolve(SCRIPT_DIR, "..");
const PROJECT_DIR = path.resolve(JS_DIR, "..");

const BUNDLE_REL_PATH = "dist/docx-conversion.cjs";
const BUNDLE_LOGICAL_NAME = "MoodleTestGen.Print.docx-conversion.cjs";
const BUILD_COMMAND =
    "esbuild index.js --bundle --platform=node --format=cjs --target=node20 --minify --outfile=dist/docx-conversion.cjs";

const DUAL_LICENSE_ELECTIONS = new Map([
    ["(MIT OR GPL-3.0-or-later)", "MIT"],
    ["(MIT OR GPL-3.0)", "MIT"],
]);

const ALLOWED_SINGLE_LICENSES = new Set([
    "MIT",
    "ISC",
    "(MIT AND Zlib)",
]);

function normalizeText(text) {
    return text
        .replace(/\r\n/g, "\n")
        .split("\n")
        .map((line) => line.trimEnd())
        .join("\n")
        .trim();
}

function sha256File(filePath) {
    const content = fs.readFileSync(filePath);
    return {
        bytes: content.length,
        sha256: crypto.createHash("sha256").update(content).digest("hex"),
    };
}

function electLicense(declaredLicense, packageName) {
    assert.ok(
        typeof declaredLicense === "string" && declaredLicense.length > 0,
        `Package ${packageName} is missing a license declaration.`,
    );

    if (DUAL_LICENSE_ELECTIONS.has(declaredLicense)) {
        return DUAL_LICENSE_ELECTIONS.get(declaredLicense);
    }

    assert.ok(
        ALLOWED_SINGLE_LICENSES.has(declaredLicense),
        `Package ${packageName} has unsupported license '${declaredLicense}'. Update license election rules and NuGet PackageLicenseExpression before bundling.`,
    );
    return declaredLicense;
}

function findLicenseFile(packageDir) {
    const candidates = fs
        .readdirSync(packageDir)
        .filter((name) => /^(licen[cs]e|copying|notice)(\..*)?$/i.test(name))
        .sort((a, b) => a.localeCompare(b, "en"));

    return candidates.length > 0 ? path.join(packageDir, candidates[0]) : null;
}

function extractMitFromDualLicense(rawText, packageName) {
    const normalized = normalizeText(rawText);
    const gplBoundary = normalized.search(/\n(?:#\s*)?GPL version 3\b/i);
    assert.ok(
        gplBoundary !== -1,
        `Expected dual MIT/GPL boundary in ${packageName} license file.`,
    );

    const mitOnly = normalized.slice(0, gplBoundary).trim();
    assert.match(mitOnly, /Permission is hereby granted, free of charge/);
    assert.doesNotMatch(mitOnly, /GNU GENERAL PUBLIC LICENSE/);
    return mitOnly;
}

function extractLicenseFromReadme(packageDir, packageName) {
    const readmeName = fs
        .readdirSync(packageDir)
        .find((name) => /^readme(\..*)?$/i.test(name));
    assert.ok(readmeName, `Package ${packageName} has neither LICENSE nor README.`);

    const readme = normalizeText(fs.readFileSync(path.join(packageDir, readmeName), "utf8"));
    const match = readme.match(/(?:^|\n)##\s+License\s*\n+([\s\S]*?)(?=\n##\s+|$)/i);
    assert.ok(match, `Could not locate License section in ${packageName}/${readmeName}.`);

    const licenseText = match[1].trim();
    assert.match(licenseText, /Permission is hereby granted, free of charge/);
    return licenseText;
}

function extractPakoZlibNotice(packageDir, packageName) {
    const deflatePath = path.join(packageDir, "lib", "zlib", "deflate.js");
    assert.ok(
        fs.existsSync(deflatePath),
        `Expected Zlib source file at ${deflatePath} for ${packageName}.`,
    );

    const lines = normalizeText(fs.readFileSync(deflatePath, "utf8")).split("\n");
    const commentLines = [];
    for (const line of lines) {
        if (line === "'use strict';" || line.length === 0) {
            if (commentLines.length > 0) {
                break;
            }
            continue;
        }
        if (!line.startsWith("//")) {
            break;
        }
        commentLines.push(line.replace(/^\/\/ ?/, ""));
    }

    const notice = commentLines.join("\n").trim();
    assert.match(notice, /Jean-loup Gailly and Mark Adler/);
    assert.match(notice, /3\. This notice may not be removed or altered/);
    return notice;
}

function readPackageLicenseText(packageDir, packageName, declaredLicense, electedLicense) {
    const licenseFile = findLicenseFile(packageDir);
    let primaryText;

    if (licenseFile !== null) {
        const raw = fs.readFileSync(licenseFile, "utf8");
        if (DUAL_LICENSE_ELECTIONS.has(declaredLicense)) {
            primaryText = extractMitFromDualLicense(raw, packageName);
        } else {
            primaryText = normalizeText(raw);
        }
    } else {
        primaryText = extractLicenseFromReadme(packageDir, packageName);
    }

    assert.ok(
        primaryText.length > 0,
        `Extracted empty license text for ${packageName}.`,
    );

    if (electedLicense === "(MIT AND Zlib)") {
        const zlibNotice = extractPakoZlibNotice(packageDir, packageName);
        return `${primaryText}\n\n--- Embedded Zlib Notice (lib/zlib/*) ---\n\n${zlibNotice}`;
    }

    return primaryText;
}

function loadBundledPackages(lockfile) {
    const packages = [];
    for (const [lockPath, meta] of Object.entries(lockfile.packages)) {
        if (!lockPath || meta.dev) {
            continue;
        }

        const packageDir = path.join(JS_DIR, lockPath);
        assert.ok(
            fs.existsSync(packageDir),
            `Missing installed package directory '${lockPath}'. Run 'npm ci' first.`,
        );

        const pkgJson = JSON.parse(
            fs.readFileSync(path.join(packageDir, "package.json"), "utf8"),
        );
        const name = pkgJson.name;
        const version = meta.version ?? pkgJson.version;
        const declaredLicense = meta.license ?? pkgJson.license;
        const electedLicense = electLicense(declaredLicense, `${name}@${version}`);
        const licenseText = readPackageLicenseText(
            packageDir,
            `${name}@${version}`,
            declaredLicense,
            electedLicense,
        );

        packages.push({
            lockPath,
            name,
            version,
            declaredLicense,
            electedLicense,
            resolved: meta.resolved ?? "",
            integrity: meta.integrity ?? "",
            licenseText,
        });
    }

    packages.sort((a, b) =>
        a.name.localeCompare(b.name, "en")
        || a.version.localeCompare(b.version, "en")
        || a.lockPath.localeCompare(b.lockPath, "en"),
    );

    assert.ok(packages.length > 0, "Expected at least one production dependency.");
    return packages;
}

function formatThirdPartyNotices(packages) {
    const lines = [
        "THIRD-PARTY SOFTWARE NOTICES AND INFORMATION",
        "============================================",
        "",
        "MoodleTestGen.Print embeds the bundled Node.js script 'docx-conversion.cjs',",
        "which incorporates the third-party npm packages listed below.",
        "",
        "Dual-licensed packages 'jszip' (MIT OR GPL-3.0-or-later) and 'pizzip'",
        "(MIT OR GPL-3.0) are used and redistributed strictly under the MIT License.",
        "Packages under '(MIT AND Zlib)' ('pako') retain both the MIT License and",
        "the required upstream Zlib copyright and permission notice.",
        "",
        "Package Index:",
    ];

    for (const pkg of packages) {
        const electionNote = pkg.declaredLicense !== pkg.electedLicense
            ? ` (elected ${pkg.electedLicense} from ${pkg.declaredLicense})`
            : "";
        lines.push(`- ${pkg.name}@${pkg.version}: ${pkg.electedLicense}${electionNote}`);
    }

    lines.push("");

    for (const pkg of packages) {
        lines.push("--------------------------------------------------------------------------------");
        lines.push(`Package: ${pkg.name}@${pkg.version}`);
        lines.push(`Lockfile Path: ${pkg.lockPath}`);
        lines.push(`Declared License: ${pkg.declaredLicense}`);
        lines.push(`Elected License: ${pkg.electedLicense}`);
        if (pkg.resolved) {
            lines.push(`Resolved: ${pkg.resolved}`);
        }
        if (pkg.integrity) {
            lines.push(`Integrity: ${pkg.integrity}`);
        }
        lines.push("");
        lines.push(pkg.licenseText);
        lines.push("");
    }

    return `${lines.join("\n").trimEnd()}\n`;
}

function formatProvenance(lockfile, packages, bundleStats) {
    const esbuildMeta = lockfile.packages["node_modules/esbuild"];
    assert.ok(esbuildMeta?.version, "Missing esbuild version in package-lock.json.");

    const rootMeta = lockfile.packages[""];
    const sourceFiles = [
        "index.js",
        "normalize-ooxml.js",
        "package.json",
        "package-lock.json",
        "scripts/notices.mjs",
    ];

    const lines = [
        "# JavaScript Bundle Provenance",
        "",
        "This document records the build inputs, bundler version, and resolved npm dependency",
        "tree embedded inside `MoodleTestGen.Print` (`MoodleTestGen.Print.docx-conversion.cjs`).",
        "",
        "## Build Configuration",
        "",
        `- **Package:** \`${rootMeta?.name ?? "moodletestgen-print-docx"}\``,
        `- **Bundler:** \`esbuild@${esbuildMeta.version}\``,
        "- **Entry point:** `js/index.js`",
        `- **Output artifact:** \`js/${BUNDLE_REL_PATH}\``,
        `- **Embedded resource LogicalName:** \`${BUNDLE_LOGICAL_NAME}\``,
        `- **Output size (bytes):** \`${bundleStats.bytes}\``,
        `- **Output SHA-256:** \`${bundleStats.sha256}\``,
        "- **Combined NuGet license expression:** `MIT AND ISC AND Zlib`",
        "",
        "Build command (executed inside `src/MoodleTestGen.Print/js/`):",
        "",
        "```sh",
        BUILD_COMMAND,
        "```",
        "",
        "## Source Inputs",
        "",
        "| File | Size (bytes) | SHA-256 |",
        "| --- | ---: | --- |",
    ];

    for (const relPath of sourceFiles) {
        const stats = sha256File(path.join(JS_DIR, relPath));
        lines.push(`| \`js/${relPath}\` | ${stats.bytes} | \`${stats.sha256}\` |`);
    }

    lines.push(
        "",
        "## License Elections",
        "",
        "- `jszip` (`MIT OR GPL-3.0-or-later`): **MIT** elected.",
        "- `pizzip` (`MIT OR GPL-3.0`): **MIT** elected.",
        "- `pako` (`MIT AND Zlib`): both MIT and Zlib notices retained.",
        "",
        "## Bundled Third-Party Packages",
        "",
        "| Package | Version | Declared License | Elected License | Integrity |",
        "| --- | --- | --- | --- | --- |",
    );

    for (const pkg of packages) {
        lines.push(
            `| \`${pkg.name}\` | \`${pkg.version}\` | \`${pkg.declaredLicense}\` | \`${pkg.electedLicense}\` | \`${pkg.integrity}\` |`,
        );
    }

    lines.push(
        "",
        "## Regeneration",
        "",
        "Run inside `src/MoodleTestGen.Print/js/`:",
        "",
        "```sh",
        "npm ci && npm run bundle",
        "```",
        "",
    );

    return lines.join("\n");
}

function main() {
    const lockfilePath = path.join(JS_DIR, "package-lock.json");
    const bundlePath = path.join(JS_DIR, BUNDLE_REL_PATH);

    assert.ok(fs.existsSync(lockfilePath), `Missing lockfile at ${lockfilePath}.`);
    assert.ok(
        fs.existsSync(bundlePath),
        `Missing bundle at ${bundlePath}. Run 'npm run bundle:js' first.`,
    );

    const lockfile = JSON.parse(fs.readFileSync(lockfilePath, "utf8"));
    const packages = loadBundledPackages(lockfile);
    const bundleStats = sha256File(bundlePath);

    const noticesPath = path.join(PROJECT_DIR, "THIRD-PARTY-NOTICES.txt");
    const provenancePath = path.join(PROJECT_DIR, "PROVENANCE.md");

    fs.writeFileSync(noticesPath, formatThirdPartyNotices(packages), "utf8");
    fs.writeFileSync(provenancePath, formatProvenance(lockfile, packages, bundleStats), "utf8");
}

main();
