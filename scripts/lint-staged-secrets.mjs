import { spawnSync } from "node:child_process";

function git(args, { input, allowNoMatch = false } = {}) {
    const result = spawnSync("git", args, { input, maxBuffer: 16 * 1024 * 1024 });
    if (result.error || (result.status !== 0 && !(allowNoMatch && result.status === 1))) {
        throw new Error(`Git-controle mislukt (${args[0]}): ${result.error?.message ?? result.stderr.toString().trim()}`);
    }
    return result.stdout;
}

function stagedText(bytes) {
    // Windows-tools kunnen tekst met een UTF-16 BOM opslaan.
    if (bytes[0] === 0xff && bytes[1] === 0xfe) {
        return new TextDecoder("utf-16le").decode(bytes);
    }
    if (bytes[0] === 0xfe && bytes[1] === 0xff) {
        return new TextDecoder("utf-16be").decode(bytes);
    }
    return bytes.includes(0) ? null : bytes.toString("utf8");
}

const paths = git(["diff", "--cached", "--name-only", "--diff-filter=AMT", "--no-renames", "-z"]);
if (paths.length === 0) {
    process.exit(0);
}

const ignored = git(["check-ignore", "--no-index", "--stdin", "-z"], {
    input: paths,
    allowNoMatch: true,
});
if (ignored.length !== 0) {
    console.error("Haal deze genegeerde bestanden uit de commit:");
    for (const file of ignored.toString("utf8").split("\0").slice(0, -1)) {
        console.error(`  ${JSON.stringify(file)}`);
    }
    process.exit(1);
}

// Secretlint debug-uitvoer kan de onbewerkte invoer tonen.
delete process.env.DEBUG;
const { createEngine } = await import("@secretlint/node");
const engine = await createEngine({
    cwd: process.cwd(),
    configFilePath: ".secretlintrc.json",
    formatter: "stylish",
    color: false,
    maskSecrets: true,
});

for (const file of paths.toString("utf8").split("\0").slice(0, -1)) {
    const content = stagedText(git(["cat-file", "blob", `:${file}`]));
    if (content === null) {
        continue;
    }

    const result = await engine.executeOnContent({ content, filePath: file });
    if (result.output.trim()) {
        console.error(result.output);
    }
    if (!result.ok) {
        process.exitCode = 1;
    }
}
