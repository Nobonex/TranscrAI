import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { existsSync } from 'node:fs';
import { join } from 'node:path';
import { chromium } from 'playwright-core';

const origin = 'https://notities.transcrai.invalid';
let browser;
let page;
let sheet;
let number = 0;
const errors = [];
const external = [];

before(async () => {
    const executablePath = [process.env.CHROME_PATH, 'C:/Program Files/Google/Chrome/Application/chrome.exe',
        'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe', '/usr/bin/chromium',
        '/usr/bin/google-chrome'].find(path => path && existsSync(path));
    browser = await chromium.launch({ executablePath });
    page = await browser.newPage({ viewport: { width: 850, height: 630 } });
    page.setDefaultTimeout(6000);
    await page.context().route('**/*', route => {
        const url = new URL(route.request().url());
        if (url.origin === origin && /^\/[\w.-]+\.(js|css|html|ttf)$/.test(url.pathname))
            return route.fulfill({ path: join('obj', url.pathname) });
        external.push(url.href);
        return route.abort();
    });
    page.on('pageerror', error => errors.push(error.message));
    await page.addInitScript(() => {
        window.messages = [];
        window.chrome.webview = { postMessage: message => window.messages.push(JSON.parse(JSON.stringify(message))) };
    });
    await page.goto(`${origin}/index.html`);
    assert.equal(await page.evaluate(() => typeof window.transcrai.open), 'function');
    sheet = page.locator('.tiptap');
});

after(async () => {
    await browser?.close();
    assert.deepEqual(errors, [], 'Uncaught editor exceptions');
    assert.deepEqual(external, [], 'Unexpected requests outside the local bundle');
});

async function open(data = {}) {
    const key = String(++number);
    const result = await page.evaluate(note => {
        window.messages = [];
        return window.transcrai.open(note);
    }, { text: '', dark: false, readOnly: false, ...data, key });
    assert.equal(result, true);
    assert.equal(await sheet.count(), 1);
    return key;
}

const snapshot = () => page.evaluate(key => window.transcrai.snapshot(key, -1), String(number));
const action = name => page.locator(`button[data-action="${name}"]:visible`).click();
// Let both the browser and the editor process selectionchange. The native
// button should use the settled caret, not just its transient DOM position.
const settleSelection = () => page.evaluate(() => new Promise(resolve =>
    requestAnimationFrame(() => requestAnimationFrame(resolve))));
const preview = () => page.waitForFunction(() => {
    const image = document.querySelector('.diagram img');
    return image && !image.hidden && image.complete && image.naturalWidth > 0;
});

test('LegacyTextIsLiteral', async () => {
    const text = '# Titel\n\n**letterlijk** & <b>woord</b>\n  behoud 📝';
    await open({ text });
    assert.equal((await snapshot()).text, text);
    assert.equal(await sheet.locator('h1, strong, b').count(), 0);
    assert.deepEqual(await page.evaluate(() => messages), []);
});

test('FormattingRoundTrip', async () => {
    const key = await open();
    await sheet.click();
    await page.locator('#style').selectOption('2');
    await page.keyboard.type('Afspraak');
    await page.keyboard.press('Enter');
    await action('bold');
    await page.keyboard.type('Lokaal');
    await action('bold');
    await page.keyboard.type(' schrijven');
    await page.keyboard.press('Enter');
    await action('taskList');
    await page.keyboard.type('Tekst controleren');
    await sheet.locator('input').check();
    const saved = await snapshot();
    assert.match(saved.markdown, /^## Afspraak\s+\*\*Lokaal\*\* schrijven\s+- \[x\] Tekst controleren/);
    assert.ok(saved.version > 0);
    assert.equal(await sheet.locator('strong').innerText(), 'Lokaal');
    assert.equal(await sheet.locator('h2').innerText(), 'Afspraak');
    assert.ok(await page.evaluate(id => messages.every(m => m.kind === 'changed' && m.key === id), key));
    assert.deepEqual(await page.evaluate(([id, version]) => window.transcrai.snapshot(id, version), [key, saved.version]),
        { version: saved.version });
    await open(saved);
    assert.equal((await snapshot()).document, saved.document);
    assert.ok(await sheet.locator('input').isChecked());
    await open({ markdown: saved.markdown });
    assert.equal(await sheet.locator('strong').innerText(), 'Lokaal');
    assert.ok(await sheet.locator('input').isChecked());
});

test('KeyboardAndHistory', async () => {
    await open({ text: 'Start' });
    await sheet.click();
    await page.keyboard.press('End');
    await page.keyboard.press('Control+i');
    await page.keyboard.type(' einde');
    assert.equal(await sheet.locator('em').textContent(), ' einde');
    await page.keyboard.press('Control+z');
    assert.equal((await snapshot()).text, 'Start');
    await page.keyboard.press('Control+Shift+z');
    assert.equal((await snapshot()).text, 'Start einde');
    await page.keyboard.press('Control+s');
    await page.keyboard.press('Control+n');
    assert.deepEqual(await page.evaluate(() => messages.slice(-2).map(m => m.kind)), ['save', 'new']);
    await open({ text: 'Andere pagina' });
    await sheet.click();
    await page.keyboard.press('Control+z');
    assert.equal((await snapshot()).text, 'Andere pagina');
});

test('FloatingMenuShortcutPreservesNote', async () => {
    const key = await open({ text: 'Plaats de cursor hier.' });
    await sheet.click();
    await page.keyboard.press('Home');
    await page.keyboard.press('Shift+Control+ArrowRight');
    const selection = () => page.evaluate(() => getSelection().toString());
    const selected = await selection();
    assert.equal(selected.trim(), 'Plaats');
    const before = await snapshot();
    await page.keyboard.down('Control');
    await page.keyboard.down('Shift');
    await page.keyboard.down('d');
    await page.keyboard.down('d');
    await page.keyboard.up('d');
    await page.keyboard.up('Shift');
    await page.keyboard.up('Control');
    assert.deepEqual(await page.evaluate(() => messages), [{ kind: 'floatingMenu', key }]);
    assert.equal(await selection(), selected);
    assert.deepEqual(await snapshot(), before);
});

test('EmptyMarkdownAndPageSwitch', async () => {
    const key = await open({ markdown: '' });
    await sheet.click();
    await page.keyboard.type('Eerste tekst');
    assert.equal((await snapshot()).markdown, 'Eerste tekst');
    await action('diagram');
    await page.locator('textarea').fill('flowchart LR\n  A --> B');
    const saved = await snapshot();
    assert.ok(saved.markdown.includes('A --> B'));
    assert.ok(await page.evaluate(id => window.transcrai.close(id), key));
    const other = await open({ text: 'Nieuwe tekst' });
    const stale = await page.evaluate(id => {
        const api = window.transcrai;
        return [api.close(id), api.snapshot(id, -1), api.configure(id, true, true), api.beginDictation(id)];
    }, key);
    assert.deepEqual(stale, [false, null, false, false]);
    assert.equal((await snapshot()).text, 'Nieuwe tekst');
    assert.ok(await page.evaluate(id => window.transcrai.focus(id), other));
    assert.equal(await sheet.locator('figure').count(), 0);
    await open(saved);
    await preview();
    assert.equal((await snapshot()).document, saved.document);
});

test('UnsupportedDocumentRecoversMarkdownWithoutWriting', async () => {
    for (const document of ['{', '{"type":"doc","content":[]}', '{"type":"doc","content":[{"type":"futureBlock"}]}']) {
        const key = await open({ document, markdown: '**Bewaard**', text: 'Bewaard' });
        assert.equal(await sheet.locator('strong').innerText(), 'Bewaard');
        assert.deepEqual(await page.evaluate(id => window.transcrai.snapshot(id, 0), key), { version: 0 });
        assert.deepEqual(await page.evaluate(() => messages), []);
    }
    await open({ document: '{', text: 'Letterlijk <script> en **tekst**' });
    assert.equal((await snapshot()).text, 'Letterlijk <script> en **tekst**');
    assert.equal(await sheet.locator('script, strong').count(), 0);
});

test('PasteMarkdownWithDiagrams', async () => {
    await open();
    await sheet.click();
    const text = '## Besluiten\r\n\r\n```mermaid\r\nflowchart LR\r\n A --> B\r\n```\r\n\r\n' +
        '**Volgende stap**\r\n\r\n~~~MERMAID\r\nsequenceDiagram\r\n    A->>B: Klaar\r\n~~~';
    await sheet.evaluate((el, text) => {
        const clipboardData = new DataTransfer();
        clipboardData.setData('text/plain', text);
        el.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }));
    }, text);
    await page.waitForFunction(() => [...document.querySelectorAll('.diagram img')].filter(
        image => !image.hidden && image.complete && image.naturalWidth > 0).length === 2);
    assert.equal(await sheet.locator('h2').innerText(), 'Besluiten');
    assert.equal(await sheet.locator('strong').innerText(), 'Volgende stap');
    const saved = await snapshot();
    assert.equal((saved.markdown.match(/```mermaid/g) || []).length, 2);
    await open({ markdown: saved.markdown });
    assert.equal(await sheet.locator('textarea').nth(1).inputValue(), 'sequenceDiagram\n    A->>B: Klaar');
});

test('TypeMermaidFenceAndContinueWriting', async () => {
    await open();
    await sheet.click();
    await page.keyboard.type('Vooraf');
    await page.keyboard.press('Enter');
    await page.keyboard.type('```mermaid');
    await page.keyboard.press('Enter');
    const source = sheet.locator('textarea');
    await source.waitFor();
    await page.keyboard.type('flowchart LR');
    await page.keyboard.press('Enter');
    await page.keyboard.type('  Start --> Eind');
    await page.keyboard.press('Control+Enter');
    await page.keyboard.type('Na afloop');
    await preview();
    assert.equal(await source.inputValue(), 'flowchart LR\n  Start --> Eind');
    const saved = await snapshot();
    assert.match(saved.markdown, /^Vooraf\s+```mermaid\nflowchart LR\n  Start --> Eind\n```\s+Na afloop$/);
    await open({ markdown: saved.markdown });
    assert.deepEqual(await sheet.locator('p').allInnerTexts(), ['Vooraf', 'Na afloop']);
    await preview();
    await open();
    await sheet.click();
    await page.keyboard.type('```js');
    await page.keyboard.press('Enter');
    await page.keyboard.type('```mermaid');
    await page.keyboard.press('Enter');
    assert.equal(await sheet.locator('.diagram').count(), 0);
    assert.equal(await sheet.locator('pre code').textContent(), '```mermaid\n');
});

test('PasteLongFencedDiagram', async () => {
    await open();
    await sheet.click();
    const source = 'flowchart TD\n  A["a ``` b"] --> B';
    await sheet.evaluate((el, text) => {
        const clipboardData = new DataTransfer();
        clipboardData.setData('text/plain', text);
        el.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }));
    }, '````mermaid\n' + source + '\n````');
    assert.equal(await sheet.locator('.diagram').count(), 1);
    assert.equal(await sheet.locator('textarea').inputValue(), source);
    assert.equal((await snapshot()).markdown, '````mermaid\n' + source + '\n````');
});

test('CopyBetweenPagesPreservesDiagramsAndFormatting', async () => {
    const source = 'flowchart LR\n  A[Agenda] --> B[Besluit]';
    const markdown = `## Overleg\n\n\`\`\`mermaid\n${source}\n\`\`\`\n\n**Planning**`;
    await open({ markdown });
    await sheet.locator('h2').click();
    await page.keyboard.press('Control+a');
    const data = await sheet.evaluate(el => {
        const clipboardData = new DataTransfer();
        el.dispatchEvent(new ClipboardEvent('copy', { clipboardData, bubbles: true, cancelable: true }));
        return { html: clipboardData.getData('text/html'), text: clipboardData.getData('text/plain') };
    });
    assert.ok(data.html.includes('data-mermaid'));
    await open();
    await sheet.click();
    await sheet.evaluate((el, { text, html }) => {
        const clipboardData = new DataTransfer();
        clipboardData.setData('text/plain', text);
        clipboardData.setData('text/html', html);
        el.dispatchEvent(new ClipboardEvent('paste', { clipboardData, bubbles: true, cancelable: true }));
    }, data);
    assert.equal((await snapshot()).markdown, markdown);
    assert.equal(await sheet.locator('textarea').inputValue(), source);
    await preview();
});

test('ContinueBetweenDiagramsKeepsBothSources', async () => {
    const first = '```mermaid\nflowchart LR\n  A --> B\n```';
    const second = '```mermaid\nflowchart LR\n  B --> C\n```';
    await open({ markdown: first + '\n\n' + second });
    await sheet.locator('.edit').first().click();
    await sheet.locator('textarea').first().press('Control+Enter');
    await page.keyboard.type('Tussenstap');
    assert.equal((await snapshot()).markdown, `${first}\n\nTussenstap\n\n${second}`);
    assert.equal(await sheet.locator('.diagram').count(), 2);
});

test('ContinueAfterDiagramOnlyPage', async () => {
    const markdown = '```mermaid\nflowchart LR\n  Voorstel --> Besluit\n```';
    await open({ markdown });
    await preview();
    const bounds = await sheet.locator('.diagram').boundingBox();
    await page.mouse.click(bounds.x + 40, bounds.y + bounds.height + 40);
    await page.keyboard.type('Aanvulling');
    const saved = await snapshot();
    assert.equal(saved.markdown, markdown + '\n\nAanvulling');
    await open(saved);
    await preview();
    assert.equal(await sheet.locator('p').innerText(), 'Aanvulling');
});

test('MarkdownFormattingWithCodeFences', async () => {
    const source = 'flowchart TD\n  A["a ``` b"] --> B';
    const code = 'const fence = "```";\n```\nlet count = 42;';
    const markdown = `<u>Onderstreept</u>\n\n\`\`\`\`mermaid\n${source}\n\`\`\`\`\n\n\`\`\`\`js\n${code}\n\`\`\`\``;
    await open({ markdown });
    const saved = await snapshot();
    await open({ markdown: saved.markdown });
    assert.equal(await sheet.locator('u').textContent(), 'Onderstreept');
    assert.equal(await sheet.locator('textarea').inputValue(), source);
    assert.equal(await sheet.locator('pre code').count(), 1);
    assert.equal(await sheet.locator('pre code').textContent(), code);
});

test('DiagramPreviewAndEdit', async () => {
    await open();
    await action('diagram');
    const source = page.locator('[aria-label="Mermaid-bron"]');
    await source.waitFor();
    await preview();
    const initial = await page.locator('.diagram img').getAttribute('src');
    const diagram = 'sequenceDiagram\n  Noor->>Sam: Besluit?';
    await source.fill(diagram);
    await page.waitForFunction(old => document.querySelector('.diagram img').src !== old, initial);
    await preview();
    await source.press('Control+Enter');
    assert.ok(await source.isHidden());
    await page.keyboard.type('Conclusie');
    const saved = await snapshot();
    assert.ok(saved.markdown.includes('```mermaid\n' + diagram + '\n```'));
    assert.ok(saved.text.includes('Noor->>Sam') && saved.text.includes('Conclusie'));
    await open({ markdown: saved.markdown });
    await preview();
    await page.locator('.edit').click();
    assert.equal(await source.inputValue(), diagram);
    await page.locator('.remove').click();
    assert.equal(await sheet.locator('.diagram').count(), 0);
    assert.equal((await snapshot()).text.trim(), 'Conclusie');
    await page.keyboard.press('Control+z');
    await preview();
    assert.equal(await source.inputValue(), diagram);
});

test('DiagramErrorRecovery', async () => {
    const bad = '```mermaid\nflowchart LR\n  A[Open\n```';
    await open({ markdown: bad });
    await page.getByText('op regel 2', { exact: false }).waitFor();
    assert.ok((await snapshot()).markdown.includes('A[Open'));
    await page.locator('.edit').click();
    await page.locator('textarea').fill('flowchart LR\n  A[Open] --> B[Sluit]');
    await preview();
    assert.equal(await page.locator('[role=status]').innerText(), '');
    const saved = await snapshot();
    await open(saved);
    await preview();
    assert.equal((await snapshot()).markdown, saved.markdown);
});

test('FormattedDictationAndTime', async () => {
    const key = await open({ markdown: '**Start 📝, nu**' });
    await sheet.locator('strong').click({ position: { x: 1, y: 8 } });
    for (let i = 0; i < 7; i++) await page.keyboard.press('ArrowRight');
    await page.waitForFunction(() => document.getSelection().anchorOffset === 8);
    assert.ok(await page.evaluate(id => {
        const notes = window.transcrai;
        return notes.beginDictation(id) && notes.configure(id, true, false) &&
            notes.insert(id, 'het eerste', false) && notes.insert(id, 'deel', false);
    }, key));
    assert.equal(await sheet.locator('strong').textContent(), 'Start 📝 het eerste deel, nu');
    assert.equal(await sheet.getAttribute('contenteditable'), 'false');
    assert.ok(await page.evaluate(id => window.transcrai.configure(id, false, false), key));
    await sheet.locator('strong').click();
    await page.keyboard.press('End');
    await page.waitForFunction(() => document.getSelection().anchorOffset === 'Start 📝 het eerste deel, nu'.length);
    assert.ok(await page.evaluate(id => window.transcrai.insert(id, '[00:01:02]', true), key));
    assert.equal((await snapshot()).text, 'Start 📝 het eerste deel, nu [00:01:02] ');
    await open();
    assert.equal(await page.evaluate(id => window.transcrai.insert(id, 'oud', false), key), false);
    assert.equal(await page.evaluate(id => window.transcrai.snapshot(id, -1), key), null);
    assert.equal((await snapshot()).text, '');
});

test('InsertMeetingTime', async () => {
    const key = await open({ text: 'Besluit\r\n• vrijdag' });
    await sheet.locator('p').first().click();
    await page.keyboard.press('Home');
    await settleSelection();
    assert.deepEqual(await page.evaluate(() => [document.getSelection().anchorNode.textContent,
        document.getSelection().anchorOffset]), ['Besluit', 0]);
    assert.ok(await page.evaluate(id => window.transcrai.insert(id, '[00:01:34]', true), key));
    assert.equal((await snapshot()).text, '[00:01:34] Besluit\n• vrijdag');
    await page.keyboard.type('Nieuw ');
    assert.equal((await snapshot()).text, '[00:01:34] Nieuw Besluit\n• vrijdag');
});

test('HomeRespectsWrappedLinesAndControlHome', async () => {
    const text = 'Regel '.repeat(39) + 'einde';
    await open({ text: text + '\nVolgende' });
    const line = sheet.locator('p').first();
    const bounds = await line.boundingBox();
    await line.click({ position: { x: 32, y: bounds.height - 8 } });
    await page.keyboard.press('Home');
    await page.keyboard.type('Begin ');
    const wrapped = (await snapshot()).text;
    assert.ok(wrapped.indexOf('Begin ') > 0 && wrapped.indexOf('Begin ') < text.length);
    assert.equal(wrapped.replace('Begin ', ''), text + '\nVolgende');
    await sheet.locator('p').last().click();
    await page.keyboard.press('Shift+Home');
    assert.equal(await page.evaluate(() => document.getSelection().toString()), 'Volgende');
    await page.keyboard.press('Control+Home');
    await settleSelection();
    await page.keyboard.type('Boven ');
    assert.equal((await snapshot()).text, 'Boven ' + wrapped);
});

test('DictationAtUnicodeCaret', async () => {
    const key = await open({ text: '📞einde' });
    await sheet.locator('p').evaluate((p, id) => {
        document.getSelection().collapse(p.firstChild, 1);
        const notes = window.transcrai;
        notes.beginDictation(id);
        for (const word of ['bel', 'vrijdag', '.']) notes.insert(id, word, false);
    }, key);
    assert.equal((await snapshot()).text, '📞 bel vrijdag. einde');
});

test('DictationRespectsLineBreaksAndPunctuation', async () => {
    const key = await open({ text: '(eerste)\r\nVoor, na.\r\n' });
    await sheet.evaluate((el, id) => {
        const paragraphs = el.querySelectorAll('p');
        const notes = window.transcrai;
        for (const [pos, offset, text] of [[0, 1, 'de'], [1, 4, 'en tijdens'], [2, 0, 'volgende']]) {
            document.getSelection().collapse(paragraphs[pos].firstChild, offset);
            notes.beginDictation(id);
            notes.insert(id, text, false);
        }
    }, key);
    assert.equal((await snapshot()).text, '(de eerste)\nVoor en tijdens, na.\nvolgende');
});

test('OfflineUntrustedContent', async () => {
    const markdown = '<script>window.injected=true</script>\n\n![Remote](https://external.invalid/pixel)\n\n' +
        '[Open](javascript:alert)\n\n<img src="https://external.invalid/img" onerror="window.injected=true">' +
        '\n\n```mermaid\nflowchart LR\n  A --> B\n  click A "https://external.invalid/"\n```';
    await open({ markdown });
    await preview();
    assert.equal(await sheet.locator('script, iframe, svg:not(.diagram .remove svg), img:not(.preview img), a[href^="javascript:"]').count(), 0);
    assert.equal(await page.evaluate(() => window.injected), undefined);
    assert.ok((await snapshot()).text.includes('https://external.invalid/pixel'));
    assert.ok((await snapshot()).text.includes('<script>window.injected=true</script>'));
    assert.deepEqual(external, []);
});

test('LinkAndTableEditing', async () => {
    await open({ text: 'Documentatie' });
    await sheet.click();
    await page.keyboard.press('Control+a');
    await page.keyboard.press('Control+k');
    await page.locator('#url').fill('https://example.org/');
    await page.locator('#url').press('Enter');
    assert.equal(await sheet.locator('a').getAttribute('href'), 'https://example.org/');
    await sheet.locator('a').click({ modifiers: ['Control'] });
    assert.equal(await page.evaluate(() => messages.at(-1).href), 'https://example.org/');
    await page.keyboard.press('End');
    await page.keyboard.press('Enter');
    await page.locator('#more').click();
    await action('insertTable');
    await sheet.locator('th').first().click();
    await page.keyboard.type('Status');
    await page.locator('#more').click();
    await action('addRowAfter');
    assert.equal(await sheet.locator('tr').count(), 4);
    const saved = await snapshot();
    assert.match(saved.markdown, /\|\s*Status/);
    await open(saved);
    assert.equal(await sheet.locator('tr').count(), 4);
    assert.equal(await sheet.locator('th').first().innerText(), 'Status');
});

test('NarrowEditorAndTheme', async () => {
    const key = await open({ markdown: 'Een heel lang woord: ' + 'x'.repeat(240) +
        '\n\n```mermaid\nflowchart LR\n A[Afspraak] --> B[Besluit]\n```' });
    await preview();
    // The background visible through the rounded toolbar corners must match the Windows surface.
    const background = () => page.locator('body').evaluate(el => getComputedStyle(el).backgroundColor);
    assert.equal(await background(), 'rgb(255, 255, 255)');
    const old = await page.locator('.diagram img').getAttribute('src');
    assert.ok(await page.evaluate(id => window.transcrai.configure(id, false, true), key));
    await page.waitForFunction(url => document.querySelector('.diagram img').src !== url, old);
    await preview();
    assert.equal(await background(), 'rgb(30, 29, 32)');
    for (const width of [300, 314, 376, 496, 603, 806]) {
        await page.setViewportSize({ width, height: 400 });
        const overflow = await page.evaluate(() => ['toolbar', 'sheet'].map(id => {
            const el = document.getElementById(id);
            return el.scrollWidth - el.clientWidth;
        }));
        assert.deepEqual(overflow, [0, 0], `Overflow at ${width}`);
        assert.ok(await page.locator('[data-action=diagram]').isVisible());
    }
});
