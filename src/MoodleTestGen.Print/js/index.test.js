import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import fs from "node:fs";
import os from "node:os";
import path from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import PizZip from "pizzip";
import { countMalformedTextElements } from "./normalize-ooxml.js";

const JS_DIR = path.dirname(fileURLToPath(import.meta.url));
const ENTRY_SCRIPT = path.join(JS_DIR, "index.js");

function createSyntheticDocxBuffer() {
    const zip = new PizZip();
    zip.file(
        "[Content_Types].xml",
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            + '<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">'
            + '<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>'
            + '<Default Extension="xml" ContentType="application/xml"/>'
            + '<Override PartName="/word/document.xml" ContentType="application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml"/>'
            + "</Types>",
    );
    zip.file(
        "_rels/.rels",
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            + '<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">'
            + '<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="word/document.xml"/>'
            + "</Relationships>",
    );
    zip.file(
        "word/document.xml",
        '<?xml version="1.0" encoding="UTF-8" standalone="yes"?>'
            + '<w:document xmlns:w="http://schemas.openxmlformats.org/wordprocessingml/2006/main">'
            + "<w:body>"
            + "<w:p><w:r><w:t>{title}</w:t></w:r></w:p>"
            + '<w:p><w:r><w:rPr><w:b/></w:rPr><w:t>{rich}</w:t></w:r></w:p>'
            + "</w:body>"
            + "</w:document>",
    );
    return zip.generate({ type: "nodebuffer" });
}

function runCli(args, stdinText = "") {
    return spawnSync(process.execPath, [ENTRY_SCRIPT, ...args], {
        input: stdinText,
        encoding: "utf8",
    });
}

test("prints help and exits 0 on --help and -h", () => {
    for (const flag of ["--help", "-h"]) {
        const result = runCli([flag]);
        assert.equal(result.status, 0);
        assert.match(result.stdout, /--input/);
        assert.match(result.stdout, /--output/);
    }
});

test("exits non-zero when required options are missing or unknown", () => {
    const missingOutput = runCli(["-i", "in.docx"]);
    assert.equal(missingOutput.status, 1);
    assert.match(missingOutput.stderr, /--output/);

    const missingInput = runCli(["-o", "out.docx"]);
    assert.equal(missingInput.status, 1);
    assert.match(missingInput.stderr, /--input/);

    const unknownOption = runCli(["-i", "in.docx", "-o", "out.docx", "--bogus"]);
    assert.equal(unknownOption.status, 1);
});

test("exits non-zero on invalid JSON stdin", () => {
    const result = runCli(["-i", "in.docx", "-o", "out.docx"], "{not-json");
    assert.equal(result.status, 1);
    assert.match(result.stderr, /Invalid JSON/);
});

test("renders template and normalizes embedded OOXML runs", (t) => {
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "moodletestgen-js-test-"));
    t.after(() => fs.rmSync(tempDir, { recursive: true, force: true }));

    const templatePath = path.join(tempDir, "template.docx");
    const outputPath = path.join(tempDir, "output.docx");
    fs.writeFileSync(templatePath, createSyntheticDocxBuffer());

    const payload = JSON.stringify({
        title: "Sample Quiz",
        rich: '||<w:r><w:rPr><w:i/></w:rPr><w:t>Formatted</w:t></w:r>||',
    });

    const result = runCli(["-i", templatePath, "-o", outputPath], payload);
    assert.equal(result.status, 0, result.stderr);

    const outputZip = new PizZip(fs.readFileSync(outputPath));
    const documentXml = outputZip.file("word/document.xml").asText();
    assert.equal(countMalformedTextElements(documentXml), 0);
    assert.match(documentXml, /Sample Quiz/);
    assert.match(documentXml, /Formatted/);
    assert.match(documentXml, /<w:b\/>/);
    assert.match(documentXml, /<w:i\/>/);
});

test("replaces a symlink at the output path instead of writing through it", (t) => {
    if (process.platform === "win32") {
        t.skip("symlinks need privileges on Windows");
        return;
    }
    const tempDir = fs.mkdtempSync(path.join(os.tmpdir(), "moodletestgen-js-test-"));
    t.after(() => fs.rmSync(tempDir, { recursive: true, force: true }));

    const templatePath = path.join(tempDir, "template.docx");
    const victimPath = path.join(tempDir, "victim.txt");
    const outputPath = path.join(tempDir, "output.docx");
    fs.writeFileSync(templatePath, createSyntheticDocxBuffer());
    fs.writeFileSync(victimPath, "precious");
    fs.symlinkSync(victimPath, outputPath);

    const result = runCli(["-i", templatePath, "-o", outputPath], JSON.stringify({ title: "T", rich: "R" }));
    assert.equal(result.status, 0, result.stderr);

    assert.equal(fs.readFileSync(victimPath, "utf8"), "precious");
    assert.equal(fs.lstatSync(outputPath).isSymbolicLink(), false);
    assert.match(new PizZip(fs.readFileSync(outputPath)).file("word/document.xml").asText(), /T/);
    assert.deepEqual(fs.readdirSync(tempDir).sort(), ["output.docx", "template.docx", "victim.txt"]);
});
