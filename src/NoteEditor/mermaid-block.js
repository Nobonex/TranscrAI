import { Node } from '@tiptap/core';
import { CodeBlock } from '@tiptap/extension-code-block';
import { Selection } from '@tiptap/pm/state';

// One worker for the whole notebook. Coalesce pending edits per block, bound
// an expensive layout, and discard stale previews after edits or navigation.
let worker;
let running = false;
const pending = new Map();
const diagrams = new Set();
let focusNext = false;

function renderNext() {
    if (running || !pending.size) return;
    const [key, request] = pending.entries().next().value;
    pending.delete(key);
    running = true;
    const finish = result => {
        clearTimeout(timeout);
        running = false;
        request.done(result);
        renderNext();
    };
    const fail = () => {
        worker?.terminate();
        worker = undefined;
        finish({ error: 'Diagram kon niet worden getekend. Controleer de bron of vereenvoudig het diagram.' });
    };
    const timeout = setTimeout(fail, 8000);
    try {
        worker ??= new Worker('diagrams.js');
        worker.onmessage = event => finish(event.data);
        worker.onerror = fail;
        worker.postMessage({ source: request.source, dark: document.documentElement.classList.contains('dark') });
    } catch { fail(); }
}

export function updateDiagrams(changedTheme) {
    for (const diagram of diagrams) diagram(changedTheme);
}

export const mermaidFence = /^[ \t]*(?:`{3,}|~{3,})[ \t]*mermaid[ \t]*\r?$/im;

export function addDiagram(editor, range = editor.state.selection) {
    const selection = editor.state.selection;
    const source = editor.state.doc.textBetween(selection.from, selection.to, '\n').trim() ||
        'flowchart LR\n  A[Start] --> B[Einde]';
    focusNext = true;
    try {
        return editor.commands.insertContentAt(range, { type: 'mermaid', attrs: { source } });
    } finally { focusNext = false; }
}

function diagramView({ editor, node, getPos }) {
    const dom = document.querySelector('#diagram').content.firstElementChild.cloneNode(true);
    const input = dom.querySelector('textarea');
    const edit = dom.querySelector('.edit');
    const remove = dom.querySelector('.remove');
    const image = dom.querySelector('img');
    const status = dom.querySelector('[role=status]');
    let revision = 0;
    let url;
    let timer;
    input.value = node.attrs.source;

    function render() {
        const version = ++revision;
        const source = input.value;
        clearTimeout(timer);
        pending.delete(dom);
        const done = ({ svg, error }) => {
            if (version !== revision) return;
            if (url) URL.revokeObjectURL(url);
            image.hidden = !svg;
            status.textContent = error || '';
            if (svg) {
                const bounds = /\bviewBox="([^"]+)"/.exec(svg)?.[1].split(/\s+/).map(Number);
                if (bounds?.[2] > 0) image.width = Math.ceil(bounds[2]);
                url = URL.createObjectURL(new Blob([svg], { type: 'image/svg+xml' }));
                image.src = url;
            }
        };
        if (!source.trim()) return done({ error: 'De Mermaid-bron is leeg.' });
        if (source.length > 50000) return done({ error: 'Diagram te groot. Gebruik maximaal 50.000 tekens.' });
        timer = setTimeout(() => {
            pending.set(dom, { source, done });
            renderNext();
        }, input.hidden ? 0 : 240);
    }

    function configure(changedTheme) {
        input.readOnly = edit.disabled = remove.disabled = !editor.isEditable;
        if (changedTheme) render();
    }

    function toggleSource() {
        if (!editor.isEditable) return;
        input.hidden = !input.hidden;
        edit.textContent = input.hidden ? 'Bron bewerken' : 'Gereed';
        edit.setAttribute('aria-expanded', String(!input.hidden));
        if (!input.hidden) {
            input.focus();
            input.select();
        } else {
            const { state, view } = editor;
            const pos = getPos() + node.nodeSize;
            const tr = state.tr;
            // A node selection on a following diagram would replace it on
            // the next keystroke. Give the caret its own paragraph instead.
            if (!state.doc.resolve(pos).nodeAfter?.isTextblock)
                tr.insert(pos, state.schema.nodes.paragraph.create());
            view.dispatch(tr.setSelection(Selection.near(tr.doc.resolve(pos))).scrollIntoView());
            view.focus();
        }
    }

    input.onkeydown = event => {
        if ((event.ctrlKey && event.key === 'Enter') || event.key === 'Escape') {
            event.preventDefault();
            toggleSource();
        }
    };
    input.oninput = () => {
        if (!editor.isEditable) return;
        const tr = editor.state.tr.setNodeMarkup(getPos(), null, { source: input.value });
        editor.view.dispatch(tr);
    };
    edit.onclick = toggleSource;
    remove.onclick = () => {
        if (!editor.isEditable) return;
        const pos = getPos();
        editor.commands.deleteRange({ from: pos, to: pos + node.nodeSize });
        editor.view.focus();
    };
    image.onclick = () => image.classList.toggle('zoomed');
    diagrams.add(configure);
    configure(true);
    if (focusNext) requestAnimationFrame(() => { if (dom.isConnected) toggleSource(); });

    return {
        dom,
        stopEvent: () => true,
        ignoreMutation: () => true,
        update(next) {
            if (next.type !== node.type) return false;
            if (next.attrs.source !== node.attrs.source) {
                if (input.value !== next.attrs.source) input.value = next.attrs.source;
                render();
            }
            node = next;
            return true;
        },
        destroy() {
            revision++;
            clearTimeout(timer);
            pending.delete(dom);
            diagrams.delete(configure);
            if (url) URL.revokeObjectURL(url);
        }
    };
}

function fenced(source, language) {
    let length = 3;
    for (const match of source.matchAll(/`+/g))
        length = Math.max(length, match[0].length + 1);
    const fence = '`'.repeat(length);
    return `${fence}${language}\n${source}\n${fence}`;
}

export const MermaidBlock = Node.create({
    name: 'mermaid', group: 'block', atom: true, isolating: true,
    addAttributes: () => ({ source: { default: '', rendered: false } }),
    parseHTML: () => [{ tag: 'pre[data-mermaid]', getAttrs: el => ({ source: el.textContent }) }],
    renderHTML: ({ node }) => ['pre', { 'data-mermaid': '' }, ['code', {}, node.attrs.source]],
    renderText: ({ node }) => node.attrs.source,
    renderMarkdown: node => fenced(node.attrs.source, 'mermaid'),
    addNodeView: () => diagramView
});

export const FencedCode = CodeBlock.extend({
    renderMarkdown(node, helpers) {
        return fenced(helpers.renderChildren(node.content ?? []), node.attrs?.language || '');
    },
    parseMarkdown(token, helpers) {
        if (token.lang?.trim().toLowerCase() === 'mermaid')
            return helpers.createNode('mermaid', { source: token.text });
        return helpers.createNode('codeBlock', { language: token.lang || null },
            token.text ? [helpers.createTextNode(token.text)] : []);
    }
});
