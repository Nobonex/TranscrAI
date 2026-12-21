import mermaid from 'mermaid';

// Mermaid 13 needs no DOM. The worker has no access to the editor, clipboard
// or WebView bridge. Its output will be displayed as an inert image.
self.onmessage = async ({ data: { source, dark } }) => {
    try {
        const ink = dark ? '#f5f1f4' : '#402535';
        const accent = dark ? '#e6a0c2' : '#972d5d';
        const fill = dark ? '#452f3e' : '#f3e5ed';
        const paper = dark ? '#151416' : '#faf7f9';
        const { svg } = await mermaid.render('diagram', source, {
            config: {
                securityLevel: 'strict', maxTextSize: 50000, maxEdges: 500,
                theme: 'base',
                themeVariables: {
                    darkMode: dark, background: paper, fontFamily: 'Segoe UI, sans-serif', fontSize: '15px',
                    primaryColor: fill, primaryTextColor: ink, primaryBorderColor: accent, nodeTextColor: ink,
                    textColor: ink, lineColor: dark ? '#beb5bd' : '#735a67', edgeLabelBackground: paper,
                    secondaryColor: paper, tertiaryColor: paper, actorTextColor: ink, signalTextColor: ink
                }
            }
        });
        self.postMessage({ svg });
    } catch (error) {
        const place = error.line ? ` op regel ${error.line}, kolom ${error.column}` : '';
        self.postMessage({ error: `Diagram niet leesbaar${place}. Controleer de Mermaid-bron.` });
    }
};
