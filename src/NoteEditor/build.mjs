import { build } from 'esbuild';
import { copyFile, mkdir, readFile, readdir, writeFile } from 'node:fs/promises';
import { join } from 'node:path';

const output = 'obj';
const fonts = process.argv[2] || '../TranscrAI/Resources/Fonts';
await mkdir(output, { recursive: true });

// Two self-contained local bundles. Mermaid is only loaded by the worker when
// a diagram is visible. No package manager, CDN or localhost server at runtime.
await build({
    entryPoints: ['editor.js', 'diagrams.js'],
    outdir: output,
    format: 'iife',
    bundle: true,
    minify: true,
    legalComments: 'inline',
    target: 'chrome120'
});
for (const name of ['index.html', 'editor.css'])
    await copyFile(name, join(output, name));
for (const name of ['OpenSans-Regular.ttf', 'OpenSans-Semibold.ttf', 'Caladea-Bold.ttf'])
    await copyFile(join(fonts, name), join(output, name));

const { packages } = JSON.parse(await readFile('package-lock.json', 'utf8'));
const licenses = new Map();
for (const [dir, info] of Object.entries(packages)) {
    if (!dir || info.dev) continue;
    const files = await readdir(dir);
    if (!files.some(file => /^licen[cs]e\b/i.test(file))) throw new Error(`Missing license: ${dir}`);
    for (const name of files.filter(file => /^(?:licen[cs]e|notice|third_party_notices)\b/i.test(file))) {
        const text = (await readFile(join(dir, name), 'utf8')).trim();
        if (!licenses.has(text)) licenses.set(text, []);
        licenses.get(text).push(`${dir.split('node_modules/').at(-1)} ${info.version}`);
    }
}
await writeFile(join(output, 'NOTICES.txt'),
    Array.from(licenses, ([text, names]) => `${names.join('\n')}\n\n${text}\n`).join('\n\n'));
