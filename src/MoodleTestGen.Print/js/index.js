import { createReport } from "docx-templates";
import fs from "node:fs";
import crypto from "node:crypto";
import path from "node:path";
import { parseArgs } from "node:util";
import { normalizeDocxOoxml } from "./normalize-ooxml.js";

function printHelp(stream) {
    stream.write(
        [
            "Usage: docx-conversion -i <path> -o <path>",
            "",
            "Options:",
            "  -i, --input <path>   Path to the input DOCX template (required)",
            "  -o, --output <path>  Path to save the output DOCX file (required)",
            "  -h, --help           Show help",
            "",
        ].join("\n"),
    );
}

function parseCliArgs(args) {
    let values;
    try {
        ({ values } = parseArgs({
            args,
            options: {
                input: {
                    type: "string",
                    short: "i",
                },
                output: {
                    type: "string",
                    short: "o",
                },
                help: {
                    type: "boolean",
                    short: "h",
                    default: false,
                },
            },
            strict: true,
            allowPositionals: false,
        }));
    } catch (error) {
        console.error(error.message);
        printHelp(process.stderr);
        process.exit(1);
    }

    if (values.help) {
        printHelp(process.stdout);
        process.exit(0);
    }

    if (!values.input) {
        console.error("Missing required option: --input (-i)");
        printHelp(process.stderr);
        process.exit(1);
    }

    if (!values.output) {
        console.error("Missing required option: --output (-o)");
        printHelp(process.stderr);
        process.exit(1);
    }

    return {
        input: values.input,
        output: values.output,
    };
}

/**
 * Writes the file by renaming a fully written temporary file over the destination.
 * Unlike writing in place, this replaces a symlink at the destination instead of following
 * and truncating its target, and never leaves a half-written destination behind.
 */
function writeFileReplacing(destination, contents) {
    const temporary = path.join(
        path.dirname(destination),
        `.${path.basename(destination)}.${crypto.randomBytes(8).toString("hex")}.tmp`,
    );
    const descriptor = fs.openSync(temporary, "wx");
    try {
        try {
            fs.writeSync(descriptor, contents);
            fs.fsyncSync(descriptor);
        } finally {
            fs.closeSync(descriptor);
        }
        fs.renameSync(temporary, destination);
    } catch (error) {
        fs.rmSync(temporary, { force: true });
        throw error;
    }
}

async function readStdinUtf8() {
    process.stdin.setEncoding("utf8");
    let data = "";
    for await (const chunk of process.stdin) {
        data += chunk;
    }
    return data;
}

async function main() {
    const argv = parseCliArgs(process.argv.slice(2));
    const inputData = await readStdinUtf8();

    let renderData;
    try {
        renderData = JSON.parse(inputData);
    } catch (error) {
        console.error("Error: Invalid JSON provided from standard input.");
        console.error(error.message);
        process.exit(1);
    }

    try {
        const inputPath = path.resolve(process.cwd(), argv.input);
        const outputPath = path.resolve(process.cwd(), argv.output);

        const template = fs.readFileSync(inputPath);

        const report = await createReport({
            template,
            data: renderData,
            cmdDelimiter: ["{", "}"],
            noSandbox: true,
        });
        const normalizedReport = normalizeDocxOoxml(report);
        writeFileReplacing(outputPath, normalizedReport);
    } catch (error) {
        console.error("An error occurred during document generation:");
        console.error(error);
        process.exit(1);
    }
}

main().catch((error) => {
    console.error("An error occurred during document generation:");
    console.error(error);
    process.exit(1);
});
