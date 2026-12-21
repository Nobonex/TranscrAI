import { Editor, Extension } from '@tiptap/core';
import { StarterKit } from '@tiptap/starter-kit';
import { TaskItem, TaskList } from '@tiptap/extension-list';
import { TableKit } from '@tiptap/extension-table';
import { Markdown } from '@tiptap/markdown';
import { Selection, TextSelection } from '@tiptap/pm/state';
import { addDiagram, FencedCode, MermaidBlock, mermaidFence, updateDiagrams } from './mermaid-block.js';

const byId = id => document.getElementById(id);
const toolbar = byId('toolbar');
const style = byId('style');
const extra = byId('extra');
const link = byId('link');
const url = byId('url');
const more = byId('more');
let editor;
let key;
let version = 0;
let dictationPos;

function post(kind, data = {}) {
    window.chrome?.webview?.postMessage({ kind, key, ...data });
}

function webLink(value) {
    try { return ['http:', 'https:'].includes(new URL(value).protocol); }
    catch { return false; }
}

function plainDocument(text) {
    return { type: 'doc', content: text.split(/\r\n?|\n/).map(line =>
        ({ type: 'paragraph', content: line ? [{ type: 'text', text: line }] : [] })) };
}

// Treat external images as source text. Opening a page never downloads media.
const imageText = Extension.create({
    name: 'imageText',
    markdownTokenName: 'image',
    parseMarkdown: (token, helpers) => helpers.createTextNode(token.raw)
});

function parseMarkdown(value) {
    const doc = editor.markdown.parse(value);
    if (!doc.content?.length) return plainDocument(value);
    // Tiptap unwraps paragraphs containing only an image. Our image handler
    // intentionally emits inert text, which still needs a block container.
    function wrap(block) {
        if (!block.content || block.type === 'codeBlock') return;
        if (['doc', 'blockquote', 'listItem', 'taskItem', 'tableCell', 'tableHeader'].includes(block.type))
            block.content = block.content.map(child => child.type === 'text'
                ? { type: 'paragraph', content: [child] } : child);
        block.content.forEach(wrap);
    }
    wrap(doc);
    return doc;
}

function open(page) {
    editor?.destroy();
    editor = null;
    key = page.key;
    version = 0;
    dictationPos = undefined;
    link.hidden = true;
    menu(false);
    document.documentElement.classList.toggle('dark', page.dark);
    editor = new Editor({
        element: byId('sheet'),
        extensions: [
            StarterKit.configure({
                link: { openOnClick: false, autolink: false, isAllowedUri: webLink },
                codeBlock: false, trailingNode: false
            }),
            MermaidBlock, FencedCode, TaskList,
            TaskItem.configure({ nested: true, a11y: { checkboxLabel: node => `Taak: ${node.textContent}` } }),
            TableKit.configure({ table: { renderWrapper: true } }),
            imageText, Markdown.configure({ markedOptions: { gfm: true, breaks: true } })
        ],
        editorProps: {
            attributes: { role: 'textbox', 'aria-label': 'Notitietekst', 'aria-multiline': 'true', spellcheck: 'true' },
            handleKeyDown(view, event) {
                if (event.isComposing || event.shiftKey || event.altKey || event.metaKey || !view.editable) return false;
                const cursor = view.state.selection.$cursor;
                // Just after focus ProseMirror can mistake Home for a browser
                // selection reset. Commit an intentional move to the document
                // start; let Chromium handle Home on other visual lines.
                if (event.key === 'Home') {
                    const start = Selection.atStart(view.state.doc);
                    if (!(start instanceof TextSelection) ||
                        !(event.ctrlKey || (cursor?.sameParent(start.$from) && view.endOfTextblock('up')))) return false;
                    view.dispatch(view.state.tr.setSelection(start).scrollIntoView());
                    return true;
                }
                if (event.key !== 'Enter' || event.ctrlKey || cursor?.parent.type.name !== 'paragraph' ||
                    cursor.parentOffset !== cursor.parent.content.size || !mermaidFence.test(cursor.parent.textContent)) return false;
                return addDiagram(editor, { from: cursor.before(), to: cursor.after() });
            },
            handlePaste(view, event) {
                const text = event.clipboardData?.getData('text/plain');
                if (!text || !mermaidFence.test(text) || editor.isActive('codeBlock')) return false;
                return editor.commands.insertContent(parseMarkdown(text).content);
            }
        },
        injectCSS: false,
        editable: !page.readOnly,
        onUpdate() { post('changed', { version: ++version }); },
        onTransaction() { if (editor) updateToolbar(); }
    });
    // Disable Marked's raw HTML tokens. Only schema nodes can become DOM.
    editor.markdown.instance.use({ tokenizer: { html: () => undefined, tag: () => undefined } });
    // Older or damaged documents may contain unsupported nodes. The portable
    // source remains readable, and opening it never rewrites the saved page.
    function load(doc) {
        if (doc?.type !== 'doc' || !Array.isArray(doc.content)) return false;
        editor.chain().setMeta('addToHistory', false).setContent(doc, { emitUpdate: false, errorOnInvalidContent: true })
            .command(({ tr }) => { tr.setSelection(Selection.atStart(tr.doc)); return true; }).run();
        return true;
    }
    let loaded = false;
    if (page.document) {
        try { loaded = load(JSON.parse(page.document)); }
        catch { /* Fall back to the portable representation. */ }
    }
    if (!loaded && page.markdown != null) {
        try { loaded = load(parseMarkdown(page.markdown)); }
        catch { /* Preserve unrecognized Markdown as literal text. */ }
    }
    if (!loaded) load(plainDocument(page.markdown ?? page.text));
    byId('sheet').scrollTop = 0;
    configure(key, page.readOnly, page.dark);
    if (page.focus && !page.readOnly) editor.commands.focus('start');
    return true;
}

function configure(id, readOnly, dark) {
    if (key !== id || !editor) return false;
    const changedTheme = document.documentElement.classList.contains('dark') !== dark;
    document.documentElement.classList.toggle('dark', dark);
    if (editor.isEditable === readOnly) editor.setEditable(!readOnly, false);
    if (readOnly) {
        link.hidden = true;
        menu(false);
    }
    for (const control of toolbar.querySelectorAll('button,select')) control.disabled = readOnly;
    updateDiagrams(changedTheme);
    updateToolbar();
    return true;
}

function snapshot(id, previous) {
    if (key !== id || !editor) return null;
    if (version === previous) return { version };
    return {
        version, text: editor.getText({ blockSeparator: '\n' }),
        markdown: editor.getMarkdown(), document: JSON.stringify(editor.getJSON())
    };
}

// ProseMirror positions include block boundaries. Let the editor perform the
// insertion so surrounding marks, lists, diagrams and the history stay intact.
function caret() {
    // The host can request insertion before selectionchange has reached
    // ProseMirror, especially just after the user presses an arrow key.
    const selection = document.getSelection();
    if (selection.rangeCount) {
        const { endContainer, endOffset } = selection.getRangeAt(0);
        if (editor.view.dom.contains(endContainer)) {
            const pos = editor.view.posAtDOM(endContainer, endOffset);
            if (pos >= 0) return pos;
        }
    }
    return editor.state.selection.to;
}

function insert(id, text, timestamp) {
    if (key !== id || !editor || !text.trim()) return false;
    const { state, view } = editor;
    let pos = timestamp ? caret() : dictationPos ?? caret();
    const tr = state.tr;
    if (!tr.doc.resolve(pos).parent.inlineContent) {
        tr.insert(pos, state.schema.nodes.paragraph.create());
        pos++;
    }
    let $point = tr.doc.resolve(pos);
    // Both the DOM and ProseMirror count UTF-16 units. A transient selection
    // can land between the halves of a supplementary character.
    if (/[\uD800-\uDBFF]$/.test($point.nodeBefore?.text) && /^[\uDC00-\uDFFF]/.test($point.nodeAfter?.text))
        $point = tr.doc.resolve(++pos);
    const before = $point.nodeBefore?.text?.at(-1);
    const after = $point.nodeAfter?.text?.[0];
    let words = text.trim();
    if (before && !/[\s([{]/.test(before) && !/^[.,;:!?)\]}]/.test(words)) words = ' ' + words;
    const next = pos + words.length + (timestamp ? 1 : 0);
    if (timestamp || (after && !/[\s.,;:!?)\]}]/.test(after))) words += ' ';
    tr.insertText(words, pos, pos);
    view.dispatch(tr.setSelection(TextSelection.create(tr.doc, next)).scrollIntoView());
    if (timestamp) view.focus();
    else dictationPos = next;
    return true;
}

function menu(show) {
    extra.hidden = !show;
    more.setAttribute('aria-expanded', String(show));
}

function updateToolbar() {
    const level = editor.getAttributes('heading').level;
    style.value = String(level && level <= 3 ? level : 0);
    for (const button of toolbar.querySelectorAll('[data-action]')) {
        const name = button.dataset.action;
        if (editor.schema.nodes[name] || editor.schema.marks[name])
            button.setAttribute('aria-pressed', String(editor.isActive(name)));
    }
    byId('table-actions').hidden = !editor.isActive('table');
    toolbar.querySelector('[data-action=insertTable]').hidden = editor.isActive('table');
}

function editLink() {
    link.hidden = false;
    url.value = editor.getAttributes('link').href || '';
    byId('unlink').hidden = !editor.isActive('link');
    url.focus();
    url.select();
}

link.onsubmit = event => {
    event.preventDefault();
    if (!editor.isEditable || !webLink(url.value)) return;
    let chain = editor.chain().focus();
    if (editor.state.selection.empty && !editor.isActive('link'))
        chain = chain.insertContent({ type: 'text', text: url.value, marks: [{ type: 'link', attrs: { href: url.value } }] });
    else chain = chain.extendMarkRange('link').setLink({ href: url.value });
    chain.run();
    link.hidden = true;
};
byId('unlink').onclick = () => {
    editor.chain().focus().extendMarkRange('link').unsetLink().run();
    link.hidden = true;
};
byId('cancel').onclick = () => {
    link.hidden = true;
    editor.commands.focus();
};

const actions = {
    bold: 'toggleBold', italic: 'toggleItalic', underline: 'toggleUnderline', strike: 'toggleStrike',
    bulletList: 'toggleBulletList', orderedList: 'toggleOrderedList', taskList: 'toggleTaskList',
    blockquote: 'toggleBlockquote', code: 'toggleCode', codeBlock: 'toggleCodeBlock',
    horizontalRule: 'setHorizontalRule', undo: 'undo', redo: 'redo', insertTable: 'insertTable',
    addRowAfter: 'addRowAfter', addColumnAfter: 'addColumnAfter', deleteRow: 'deleteRow',
    deleteColumn: 'deleteColumn', deleteTable: 'deleteTable'
};
more.onclick = () => menu(extra.hidden);
toolbar.onmousedown = e => { if (e.target.closest('button')) e.preventDefault(); };
for (const button of toolbar.querySelectorAll('button')) {
    if (button.title) button.setAttribute('aria-label', button.title);
    const action = button.dataset.action;
    if (!action) continue;
    button.onclick = () => {
        if (!editor?.isEditable) return;
        menu(false);
        if (action === 'diagram') addDiagram(editor);
        else if (action === 'link') editLink();
        else if (action === 'plain') editor.chain().focus().unsetAllMarks().clearNodes().run();
        else editor.chain().focus()[actions[action]]().run();
    };
}
style.onchange = () => {
    const level = Number(style.value);
    const chain = editor.chain().focus();
    if (level) chain.setHeading({ level }).run();
    else chain.setParagraph().run();
};
document.addEventListener('pointerdown', event => {
    if (!toolbar.contains(event.target)) menu(false);
    if (!link.contains(event.target)) link.hidden = true;
});
document.addEventListener('click', event => {
    const anchor = event.target.closest('a');
    if (!anchor) return;
    event.preventDefault();
    if (event.isTrusted && event.ctrlKey && webLink(anchor.getAttribute('href'))) post('link', { href: anchor.href });
});
document.addEventListener('keydown', event => {
    if (event.key === 'Escape' && (!extra.hidden || !link.hidden)) {
        menu(false);
        byId('cancel').click();
    }
    if (!event.ctrlKey || event.altKey) return;
    if (event.shiftKey) {
        if (event.key.toLowerCase() === 'd') {
            event.preventDefault();
            if (!event.repeat) post('floatingMenu');
        }
        return;
    }
    switch (event.key.toLowerCase()) {
        case 's': event.preventDefault(); post('save'); break;
        case 'n': event.preventDefault(); post('new'); break;
        case 'k': event.preventDefault(); if (editor?.isEditable) editLink(); break;
    }
});
window.transcrai = {
    open, configure, snapshot, insert,
    close(id) {
        if (key !== id) return false;
        editor?.destroy();
        editor = key = undefined;
        return true;
    },
    focus(id) { return key === id && editor?.isEditable && editor.commands.focus(); },
    beginDictation(id) {
        if (key !== id || !editor?.isEditable) return false;
        dictationPos = caret();
        return true;
    }
};
