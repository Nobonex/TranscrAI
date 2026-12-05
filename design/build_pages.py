"""Extend the approved FigCraft anchor; design automation, not application code.

The canonical file is updated atomically after a successful CLI run. A byte-for-
byte backup stays outside the repo. Refuse to overwrite unrecognised designer edits.
"""
import copy
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import sys
from pathlib import Path

import build_directions as b
from build_leesblad import result_ref, revised_c, find
from revise_workspace import revise as revise_workspace, compact as compact_workspace

ROOT = Path(__file__).resolve().parent
TARGET = ROOT / "transcrai-leesblad.figcraft"
MANIFEST = ROOT / "screens.manifest.json"
PREVIEWS = ROOT / "screens"
FRAMES = {}
TREES = {}
LINKS = {}
COMPONENTS = {}
INSTANCES = {}
STYLES = {}
MODE = "Light"


def command(command_id, **params):
    return b.cmd(command_id, **params)


def txt(value, w=840, size=16, tone="ink", serif=False, weight=400, **props):
    return b.text(value, w, size, tone, "Caladea" if serif else "Open Sans",
                  weight, **props)


def heading(value, w=840, size=40):
    return b.title(value, w, size)


def col(name, w, children, h=None, **props):
    return b.col(name, w, children, h, **props)


def row(name, w, children, h=None, **props):
    align = props.pop("crossAlign", "center")
    result = b.row(name, w, children, h, **props)
    result["props"]["crossAlign"] = align
    return result


def action(label, w=240, primary=False, to=None, key=None, state="Default"):
    name = key or label
    result = b.frame(name, w, 48, [])
    result["_instance"] = {
        "component": ("Primary" if primary else "Secondary", state),
        "properties": {"Label": label},
    }
    if to:
        result["_link"] = to
    return result


def field(label, value, w=840, to=None, secret=False):
    control = b.frame("Veld " + label, w, 48, [])
    control["_instance"] = {
        "component": ("Select" if to else "Field", "Default"),
        "properties": {"Value": value},
    }
    if to:
        control["_link"] = to
    return col(label, w, [txt(label, w, weight=600), control], gap=8)


def link(label, to, w=200):
    n = row(label, w, [txt(label, w, tone="accent", weight=600)],
            h=44, gap=0)
    n["_link"] = to
    return n


def note(title, content="", tone="accent", w=840):
    children = [txt(title, w-32, tone=tone, weight=600)]
    if content:
        children.append(txt(content, w-32))
    return col(title, w, children, gap=8, padding=16,
               fill="dangerTint" if tone == "danger" else "tint", cornerRadius=4)


def option(label, detail, selected, to=None, w=840, independent=False):
    circle = {
        "type": "ellipse", "name": "Geselecteerd" if selected else "Niet geselecteerd",
        "width": 20, "height": 20, "props": {
            "fill": b.color("accent") if selected else "none",
            "stroke": b.color("accent" if selected else "line"), "strokeWeight": 2,
        },
    }
    if independent:
        circle = b.frame("Aangevinkt" if selected else "Niet aangevinkt", 20, 20, [
            {"type":"vector", "name":"Vinkje", "path":"M4 10 L8 14 L16 5",
             "width":12, "height":9, "x":4, "y":5,
             "props":{"fill":"none", "stroke":b.color("onAction"), "strokeWeight":2,
                      "strokeCap":"round", "strokeJoin":"round"}}
        ] if selected else [], fill="action" if selected else None, cornerRadius=3,
                         stroke=b.color("action" if selected else "line"), strokeWeight=1)
    n = row(label, w, [
        circle,
        col("Keuze", w-68, [txt(label, w-68, weight=600),
                            txt(detail, w-68, size=14, tone="muted")] if detail
            else [txt(label, w-68, weight=600)], gap=4),
    ], gap=16, padding=16, fill="tint" if selected else None, cornerRadius=4)
    if to:
        n["_link"] = to
    return n


def toggle(label, enabled, to, w=840):
    control = b.frame("Schakelaar", 44, 24, [{
        "type": "ellipse", "name": "Stand", "x": 23 if enabled else 3, "y": 3,
        "width": 18, "height": 18, "props": {"fill": b.color("surface")},
    }], fill="accent" if enabled else "muted", cornerRadius=12)
    result = row(label, w, [
        txt(label, w-136, weight=600), txt("Aan" if enabled else "Uit", 52, tone="muted"),
        control,
    ], h=48, gap=20)
    result["_link"] = to
    return result


def progress(label, detail, to=None):
    bar = b.frame("Voortgang zonder percentage", 840, 4, [
        b.frame("Activiteit", 128, 4, fill="accent", x=0, y=0)
    ], fill="tint")
    return col(label, 840, [txt(label, size=24, serif=True),
                            txt(detail, tone="muted"), bar], gap=24)


def theme():
    icon = copy.deepcopy(find(revised_c(MODE), "Thema wisselen"))
    icon["_instance"] = {
        "component": ("Theme", "Moon" if MODE == "Light" else "Sun"),
        "properties": {},
    }
    icon["children"] = []
    icon["_link"] = "@theme"
    return icon


def shell(key, title, content, nav=None, footer=None, context="Sessies",
          status=None, width=1440):
    compact = width < 1440
    main_w = 720 if compact else 840
    main_x = 240 if compact else 432
    nav_x = 32 if compact else 152
    nav_w = 168 if compact else 200
    route_w = width-240-44-64-48
    header = row("Navigatie", width, [
        heading("TranscrAI", 240, 24),
        link(context, "sessies", route_w),
        theme(),
    ], h=88, padding=[20, 32, 20, 32], gap=24)
    content = [heading(title, main_w), *content]
    reading = col("Leesruimte", main_w, content, h=680, gap=24,
                  x=main_x, y=128, clip=True, overflow="vertical")
    n = nav or [
        link("Sessies", "sessies", nav_w),
        link("Nieuwe opname", "voorbereiden", nav_w),
        link("Instellingen", "instellingen", nav_w),
    ]
    margin = col("Bladmarge", nav_w, n, x=nav_x, y=240, gap=16)
    bottom = row("Acties", main_w, footer or [], h=64,
                 gap=16, x=main_x, y=848, mainAlign="max")
    screen = b.frame(title, width, 960, [header, reading, margin, bottom],
                     fill="bg", clip=True)
    if status:
        # Current status, not persistent advice or a marketing footer.
        reading["children"].insert(1, txt(status, main_w, 14, "muted"))
    return screen


def session_item(title, when, status, dest):
    result = row(title, 840, [
        col("Sessie", 440, [txt(title, 440, 24, serif=True),
                            txt(when, 440, 14, "muted")], gap=4),
        txt(status, 320, tone="accent"),
    ], gap=32, h=112)
    result["_link"] = dest
    return result


def sessions(empty=False):
    if empty:
        return shell("sessies-leeg", "Sessies", [
            txt("Nog geen sessies", size=24, serif=True, tone="muted"),
        ], nav=[link("Nieuwe opname", "model"), link("Instellingen", "instellingen")],
                     footer=[action("Nieuwe opname", primary=True, to="model")])
    return shell("sessies", "Sessies", [
        session_item("Productoverleg", "Vandaag, 10:30  /  24:18", "Transcript", "transcript"),
        session_item("Teamoverleg", "27 november, 09:00", "Opname herstellen", "herstel"),
        link("Productoverleg verwijderen", "verwijderen", 400),
    ], footer=[action("Nieuwe opname", primary=True, to="voorbereiden")])


def model(state="instellen"):
    common = [
        txt("Whisper small", size=24, serif=True),
        txt("Nederlands en Engels  /  466 MB", tone="muted"),
        field("Modelmap", r"C:\Users\Gebruiker\AppData\Local\TranscrAI\Models"),
    ]
    additions, footer = [], []
    if state == "instellen":
        footer = [action("Terug", to="sessies-leeg"), action("Model downloaden", primary=True, to="model-download")]
    elif state == "download":
        additions = [progress("Model downloaden", "186 MB van 466 MB")]
        footer = [action("Download annuleren", to="model")]
    elif state == "check":
        additions = [progress("Download controleren", "Bestandscontrole")]
    elif state == "load":
        additions = [progress("Model laden", "Whisper small")]
    elif state == "ready":
        additions = [note("Model gereed", tone="success")]
        footer = [action("Opname voorbereiden", primary=True, to="voorbereiden")]
    elif state == "error":
        additions = [note("Download onderbroken", "Controleer je verbinding en probeer opnieuw.", "danger")]
        footer = [action("Terug", to="instellingen"), action("Opnieuw downloaden", primary=True, to="model-download")]
    elif state == "space":
        additions = [note("Onvoldoende schijfruimte", "466 MB nodig; 120 MB beschikbaar. Kies een andere map.", "danger")]
        footer = [action("Andere modelmap", primary=True, to="model")]
    return shell("model", "Transcriptiemodel", common+additions, footer=footer)


def prepare(saved=False, english=False, denied=False, mic_only=False):
    rows = [
        row("Opnamegegevens", 840, [
            field("Titel", "Productoverleg", 480),
            field("Taal", "Engels" if english else "Nederlands", 336,
                  to="voorbereiden" if english else "voorbereiden-engels"),
        ], gap=24),
        option("Microfoon", "Headsetmicrofoon", True, "apparaten", independent=True),
        b.bars(840, 24) if not denied else note(
            "Microfoontoegang ontbreekt", "Sta toegang toe in de Windows-instellingen.", "danger"),
        option("Systeemgeluid", "Hoofdtelefoon" if not mic_only else "Uit",
               not mic_only, "voorbereiden" if mic_only else "voorbereiden-microfoon", independent=True),
        b.bars(840, 24) if not mic_only else txt("Systeemgeluid uit", tone="muted", size=14),
        toggle("Audio bewaren", saved,
               "voorbereiden" if saved else "voorbereiden-bewaren"),
    ]
    if denied:
        footer = [action("Windows-instellingen", primary=True, to="voorbereiden")]
    else:
        footer = [action("Broninformatie", to="broninformatie"),
                  action("Opname starten", primary=True,
                         to="opname-audio" if saved else ("opname-engels" if english else "opname-microfoon" if mic_only else "opname"))]
    return shell("prepare", "Nieuwe opname", rows, footer=footer)


def live(state="normal", saved=False, english=False):
    tree = revised_c(MODE)
    tree["name"] = "Live opname" if state == "normal" else state
    tree.pop("x", None)
    nav = find(tree, "Leesbladnavigatie")
    nav["children"][-1] = theme()
    nav["children"][1]["_link"] = "sessies-opname"
    pause = find(tree, "Pauzeren")
    pause["_link"] = "opname-pauze" if state not in ("pause", "source") else "opname"
    stop = find(tree, "Stoppen en afronden")
    stop["_link"] = "transcript-afronden-audio" if saved else "transcript-afronden"
    find(tree, "Audio bewaren: uit")["text"] = "Audio bewaren: aan" if saved else "Audio bewaren: uit"
    find(tree, "Nederlands")["text"] = "Engels" if english else "Nederlands"
    if english:
        passages = [
            "We have completed eighteen interviews, with six more scheduled for next week.",
            "Let's compare the recurring themes first. That will show where onboarding gets stuck.",
            "Agreed. I'll summarise the main findings and take the improvements to our next meeting.",
        ]
        for i, original in enumerate(b.PASSAGES):
            find(tree, original[2][:65])["text"] = passages[i]
        find(tree, b.LIVE[:65])["text"] = "For the first version, we will focus on the steps where participants most often drop out."
    if state in ("pause", "source", "recovered-pause", "recovered-both-pause"):
        find(tree, "Opname loopt")["children"][1]["text"] = "Gepauzeerd"
        pause["children"][0]["text"] = "Hervatten"
        for name in ("Microfoon", "Systeemgeluid"):
            find(tree, name)["children"][-1] = txt("Gepauzeerd", 200, 14, "muted")
    if state == "delay":
        find(tree, "Manuscript")["children"].insert(2, note(
            "Transcriptie loopt 18 seconden achter", w=840))
    if state == "reading":
        find(tree, "Manuscript")["children"][-1] = link("Naar nieuwste tekst", "opname", 320)
    if state.startswith("recovered"):
        find(tree, "Manuscript")["children"][-1] = note(
            "24:18 – 24:36  Opname onderbroken",
            "Beide bronnen opnieuw gekoppeld." if "both" in state else "Verder met alleen microfoon.", w=840)
        if "both" not in state:
            find(tree, "Systeemgeluid")["children"] = [txt("Systeemgeluid: uit", 200, weight=600)]
    return tree


TRANSCRIPT_TEXT = [
    "We hebben nu achttien interviews afgerond. Er staan er nog zes gepland voor volgende week.",
    "Laten we de terugkerende onderwerpen eerst naast elkaar zetten. Dan zien we waar de onboarding vastloopt.",
    "Afgesproken. Ik werk de belangrijkste bevindingen uit en neem de verbeterpunten mee naar het volgende overleg.",
]


def transcript(state="saved", audio=False):
    if state == "finishing":
        return shell("finish", "Productoverleg", [
            progress("Transcript afronden", "Laatste audiofragmenten verwerken"),
        ], nav=[txt("24:18", 200, 24, serif=True)])
    editing = state == "editing"
    rows = [
        field("Sessietitel", "Productoverleg") if editing else txt("30 november 2026  /  Nederlands", tone="muted")
    ]
    for (time, source, _), content in zip(b.PASSAGES, TRANSCRIPT_TEXT):
        body = col("Bewerkbare passage", 840, [txt(content, 808, 24, serif=True)],
                   fill="surface", padding=16, stroke=b.color("line"), strokeWeight=1, cornerRadius=4) if editing else txt(content, size=24, serif=True)
        rows.append(col("Fragment "+time, 840, [txt(time+"  /  "+source, size=14, tone="muted"), body], gap=8))
    if audio:
        rows.append(row("Terugluisteren", 840, [
            action("Afspelen", 144, to="transcript-audio-pauze"),
            txt("00:00  /  24:18", 220, tone="muted"),
            b.frame("Afspeelpositie", 400, 4, [
                b.frame("Positie", 24, 4, fill="accent")
            ], fill="line"),
        ], gap=24))
    if state == "save-error":
        rows.insert(0, note("Opslaan mislukt", "De doelmap is niet beschrijfbaar. Je tekst blijft hier beschikbaar.", "danger"))
    return shell("transcript", "Productoverleg", rows,
                 nav=[txt("Niet opgeslagen" if editing or state == "save-error" else "Opgeslagen", 200, tone="danger" if state == "save-error" else "muted"),
                      link("Sessies", "sessies"),
                      link("Concepten", "concept"),
                      link("Terugluisteren", "transcript-audio")] if audio else [
                          txt("Niet opgeslagen" if editing or state == "save-error" else "Opgeslagen", 200, tone="muted"),
                          link("Sessies", "sessies"), link("Concepten", "concept")],
                 footer=([action("Annuleren", to="transcript"), action("Opslaan", primary=True, to="transcript")]
                         if editing else [action("Tekst bewerken", to="transcript-bewerken"),
                              action("Opnieuw opslaan", primary=True, to="transcript") if state == "save-error"
                              else action("Document maken", primary=True, to="document")]))


def workflow(route=None, kind="notulen", preview=False):
    available = route is not None
    base_key = "document-api" if route == "api" else "document-chatgpt" if route else "document"
    kind_keys = {
        "notulen": base_key,
        "gesprek": "document-api-gesprek" if route == "api" else "document-gesprek" if route else "document-gesprek-ongekoppeld",
        "samenvatting": "document-api-samenvatting" if route == "api" else "document-samenvatting" if route else "document-samenvatting-ongekoppeld",
    }
    choices = [
        option("Vergadernotulen", "Onderwerpen, besluiten en acties", kind == "notulen",
               kind_keys["notulen"]),
        option("Gespreksverslag", "Onderwerpen, bevindingen en afspraken", kind == "gesprek",
               kind_keys["gesprek"]),
        option("Samenvatting met actiepunten", "Kernpunten en opvolging", kind == "samenvatting",
               kind_keys["samenvatting"]),
    ]
    choices += [
        row("Generatiekeuzes", 840, [
            field("Uitvoertaal", "Nederlands", 320, "document-api-taal" if route == "api" else "document-taal"),
            field("Betaalroute", "ChatGPT-abonnement" if route == "chatgpt" else "OpenAI API" if route == "api" else "Nog niet gekoppeld",
                  496, "koppelingen"),
        ], gap=24),
    ]
    if available:
        choices += [row("Koppeling en model", 840, [
            field("Account" if route == "chatgpt" else "API-sleutel",
                  "Werkaccount" if route == "chatgpt" else "•••• 7F2A", 320),
            field("Model", "GPT-5.1", 496, "modellen-api" if route == "api" else "modellen"),
        ], gap=24)]
    else:
        choices += [link("OpenAI koppelen", "koppelingen", 400)]
    choices += [link("Te versturen transcript bekijken", "transcript-verzenden-api" if route == "api" else "transcript-verzenden" if available else "transcript-verzenden-ongekoppeld", 480)]
    return shell("document", "Document maken", choices,
                 nav=[txt("Productoverleg", 200, 20, serif=True),
                      txt("Transcript van 10:58", 200, 14, "muted"),
                      link("Transcript", "transcript")],
                 footer=[action("Terug", to="transcript"),
                         action("Concept genereren", primary=True,
                                to=("genereren-api" if route == "api" else "genereren")+
                                   ("-"+kind if kind != "notulen" else "") if available else "koppelingen")])


def connections():
    return shell("connect", "OpenAI koppelen", [
        option("ChatGPT-abonnement", "Gebruik je ChatGPT-plan", False, "login"),
        option("Eigen API-sleutel", "Apart afgerekend via OpenAI Platform", False, "api"),
    ], footer=[action("Terug", to="document")])


def concept(state="draft"):
    checked = state == "checked"
    rows = [
        field("Titel", "Productoverleg") if state == "editing" else txt("Vergadernotulen  /  30 november 2026", tone="muted"),
    ]
    rows += [
        heading("Voortgang", size=24),
        txt("Achttien interviews zijn afgerond. Voor volgende week staan nog zes interviews gepland.",
            size=24, serif=True),
        heading("Besluiten", size=24),
        txt("Terugkerende thema’s vergelijken om knelpunten in de onboarding vast te stellen.",
            size=24, serif=True),
        heading("Actiepunten", size=24),
        row("Actie", 840, [
            txt("Belangrijkste bevindingen uitwerken", 440, size=20, serif=True),
            txt("Niet toegewezen", 200, 14, "muted"),
            link("Bewerken", "actie-bewerken", 152),
        ], gap=24),
        link("Actiepunt toevoegen", "actie-bewerken", 360),
        link("Grafiek: interviewplanning", "visualisatie", 480),
    ]
    if state == "editing":
        rows = [
            col("Tekstveld "+n["name"], 840, [
                {**n, "width":808}
            ], padding=16, fill="surface", stroke=b.color("line"), strokeWeight=1, cornerRadius=4)
            if n.get("type") == "text" and n["props"].get("fontFamily") == "Caladea"
            else n for n in rows
        ]
    result = shell("concept", "Productoverleg", rows,
                 nav=[txt("Gecontroleerd" if checked else "Concept", 200, tone="success" if checked else "muted"),
                      txt("Vergadernotulen", 200, 14, "muted"),
                      link("Transcript", "transcript"),
                      link("Andere concepten", "concepten")],
                 footer=[action("Tekst bewerken", to="concept-bewerken"),
                         action("Exporteren" if checked else "Concept gecontroleerd", primary=True,
                                to="export" if checked else "concept-gecontroleerd")])
    if state == "editing":
        find(result, "Leesruimte")["props"]["gap"] = 20
        result["children"].append(b.frame("Scrollpositie", 4, 680, [
            b.frame("Scrollgreep", 4, 520, fill="muted")
        ], fill="tint", x=1284, y=128, cornerRadius=2))
    if state == "outdated":
        find(result, "Bladmarge")["children"] = [
            note("Transcript gewijzigd", "Concept gebruikt tekst van 10:58.", w=200),
            link("Nieuw concept", "document-chatgpt"),
            link("Transcript", "transcript"),
        ]
    return result


def visualization(invalid=False, removed=False):
    rows = []
    if invalid:
        rows.append(note("Broncontrole mislukt", "Grafiekwaarde 8 wijkt af van bronwaarde 6. Verwijder de grafiek of maak een nieuw concept.", "danger"))
    else:
        rows.append(txt("Aantal interviews", size=24, serif=True))
    if not removed:
        rows += [
            row("Afgerond", 840, [txt("Afgerond", 168), b.frame("18 interviews", 504, 24, fill="accent"), txt("18", 80)], gap=24),
            row("Gepland", 840, [txt("Gepland", 168), b.frame("Geplande interviews", 224 if invalid else 168, 24, fill="line"), txt("8" if invalid else "6", 80)], gap=24),
            txt("Bron 22:36  /  Microfoon", size=14, tone="muted"),
            txt("“We hebben nu achttien interviews afgerond. Er staan er nog zes gepland voor volgende week.”", size=24, serif=True),
        ]
    return shell("visual", "Interviewplanning", rows,
                 footer=[action("Grafiek verwijderen", to="concept-zonder-grafiek"),
                         action("Nieuw concept", primary=True, to="document-chatgpt") if invalid
                         else action("Terug naar concept", primary=True, to="concept")])


def export(state="choose"):
    if state == "choose":
        return shell("export", "Exporteren", [
            field("Bestandsnaam", "Productoverleg"),
            field("Doelmap", r"C:\Users\Gebruiker\Documents\TranscrAI", to="export-map"),
            option("Word (.docx)", "", True, "export-pdf", independent=True),
            option("PDF", "", True, "export-word", independent=True),
        ], nav=[txt("Gecontroleerd concept", 200, tone="success"),
                txt("Productoverleg", 200, 20, serif=True)],
                     footer=[action("Terug", to="concept-gecontroleerd"),
                             action("Word en PDF exporteren", 288, True, "export-bezig")])
    if state == "working":
        return shell("exporting", "Exporteren", [
            progress("Bestanden maken", "Productoverleg.docx en Productoverleg.pdf")
        ])
    partial = state == "partial"
    denied = state == "denied"
    title = "Export gedeeltelijk gelukt" if partial else "Export mislukt" if denied else "Export voltooid"
    rows = [
        row("Word-resultaat", 840, [
            txt("Productoverleg.docx", 440, size=24, serif=True),
            txt("Niet opgeslagen" if denied else "Opgeslagen", 368, tone="danger" if denied else "success"),
        ], gap=32),
        row("PDF-resultaat", 840, [
            txt("Productoverleg.pdf", 440, size=24, serif=True),
            txt("Mislukt" if partial or denied else "Opgeslagen", 368, tone="danger" if partial or denied else "success"),
        ], gap=32),
    ]
    if partial:
        rows.append(note("PDF kon niet worden opgeslagen", "Het doelbestand is geopend. Sluit het bestand of kies een andere map.", "danger"))
    if denied:
        rows.append(note("Map niet beschrijfbaar", "Kies een andere doelmap. Het gecontroleerde concept is bewaard.", "danger"))
    if not denied:
        rows.append(link("Word-bestand openen", "export-gedeeltelijk" if partial else "export-klaar", 400))
    if not partial and not denied:
        rows += [link("PDF-bestand openen", "export-klaar", 400),
                 link("Map openen", "export-klaar", 400)]
    return shell("export-result", title, rows,
                 footer=([action("Andere locatie", to="export-pdf-herstel-map"),
                          action("Alleen PDF opnieuw", primary=True, to="export-pdf-bezig")] if partial else
                         [action("Andere locatie", primary=True, to="export-map")] if denied else
                         [action("Naar sessies", to="sessies"), action("Naar concept", primary=True, to="concept-gecontroleerd")]))


def simple(title, rows, buttons=None, nav=None):
    return shell(title, title, rows, footer=buttons, nav=nav)


def transform(tree, text_replacements=None, destinations=None):
    tree = copy.deepcopy(tree)
    def visit(node):
        if node.get("type") == "text":
            value = node.get("text", "")
            for old, new in (text_replacements or {}).items():
                value = value.replace(old, new)
            node["text"] = value
        if "_link" in node:
            node["_link"] = (destinations or {}).get(node["_link"], node["_link"])
        for child in node.get("children", []):
            visit(child)
    visit(tree)
    return tree


def build_screens():
    """Same semantic screen/state inventory in both modes."""
    screens = {
        "sessies-leeg": sessions(True),
        "sessies": sessions(),
        "verwijderen": simple("Sessie verwijderen?", [
            txt("Productoverleg", size=24, serif=True),
            txt("Het transcript en de documentconcepten worden verwijderd. Geëxporteerde bestanden blijven staan."),
        ], [action("Annuleren", to="sessies"), action("Sessie verwijderen", primary=True, to="sessies-na-verwijderen")]),
    }
    for state in ("instellen", "download", "check", "load", "ready", "error", "space"):
        screens["model" if state == "instellen" else "model-"+state] = model(state)
    screens.update({
        "voorbereiden": prepare(), "voorbereiden-bewaren": prepare(saved=True),
        "voorbereiden-engels": prepare(english=True),
        "voorbereiden-geen-toegang": prepare(denied=True),
        "voorbereiden-microfoon": prepare(mic_only=True),
        "apparaten": simple("Audiobronnen", [
            field("Microfoon", "Headsetmicrofoon"), b.bars(840, 24),
            field("Systeemgeluid", "Hoofdtelefoon"), b.bars(840, 24),
        ], [action("Annuleren", to="voorbereiden"), action("Bronnen gebruiken", primary=True, to="voorbereiden")]),
        "broninformatie": simple("Voor je opneemt", [
            heading("Systeemgeluid", size=24),
            txt("Neemt alle audio op het gekozen uitvoerapparaat op, niet alleen één app."),
            txt("Gebruik een hoofdtelefoon om dubbele opname via je microfoon te beperken."),
            heading("Toestemming", size=24),
            txt("Je bent verantwoordelijk voor toestemming van de deelnemers om dit gesprek op te nemen."),
        ], [action("Terug naar opname", primary=True, to="voorbereiden")]),
        "opname": live(), "opname-audio": live(saved=True),
        "opname-engels": live(english=True), "opname-pauze": live("pause"),
        "opname-vertraging": live("delay"), "opname-teruglezen": live("reading"),
        "opname-hervat": live("recovered"),
        "bronverlies": simple("Opname gepauzeerd", [
            note("Systeemgeluid weggevallen", "Hoofdtelefoon is niet meer beschikbaar.", "danger"),
            txt("24:18  /  Alle bronnen gepauzeerd", tone="muted"),
            field("Systeemgeluid", "Kies een uitvoerapparaat", to="bron-herkiezen"),
        ], [action("Alleen microfoon", to="opname-hervat"),
            action("Bron opnieuw kiezen", 288, True, "bron-herkiezen")]),
        "bron-herkiezen": simple("Systeemgeluid kiezen", [
            option("Hoofdtelefoon", "USB-audio", True),
            option("Luidsprekers", "Realtek Audio", False),
        ], [action("Annuleren", to="bronverlies"), action("Met deze bron hervatten", 288, True, "opname-hervat-bronnen")]),
        "sessies-opname": simple("Sessies", [
            session_item("Productoverleg", "Vandaag, 10:30", "Opname loopt", "opname"),
        ], [action("Terug naar opname", primary=True, to="opname")]),
        "opname-sluiten": simple("Opname stoppen?", [
            txt("Productoverleg  /  24:18", size=24, serif=True),
        ], [action("Doorgaan met opnemen", 288, to="opname"),
            action("Stoppen en opslaan", 272, True, "transcript-afronden")]),
        "schijf-vol": simple("Opname gestopt", [
            note("Schijf vol", "Transcript tot 23:41 opgeslagen. Het laatste audiofragment kon niet worden weggeschreven.", "danger"),
        ], [action("Opgeslagen transcript", 288, True, "transcript")]),
        "transcript-afronden": transcript("finishing"),
        "transcript-afronden-audio": transcript("finishing", audio=True),
        "transcript": transcript(),
        "transcript-bewerken": transcript("editing"),
        "transcript-audio": transcript(audio=True),
        "transcript-audio-pauze": transcript(audio=True),
        "transcript-opslagfout": transcript("save-error"),
        "herstel": simple("Opname herstellen", [
            note("Transcript niet afgerond", "Drie opgeslagen audiofragmenten beschikbaar voor herstel."),
            txt("Teamoverleg  /  27 november", size=24, serif=True),
            txt("Herstelbestanden  /  42 MB", tone="muted"),
            txt("Opname onderbroken na 08:42. Ontbrekende fragmenten kunnen niet worden teruggehaald."),
        ], [action("Tijdelijke audio verwijderen", 320, to="herstel-verwijderen"),
            action("Transcriptie opnieuw", 288, True, "herstel-bezig")]),
        "herstel-verwijderen": simple("Herstelaudio verwijderen?", [
            txt("Teamoverleg  /  42 MB", size=24, serif=True),
            txt("Zonder deze bestanden kun je de mislukte transcriptie niet opnieuw uitvoeren."),
        ], [action("Annuleren", to="herstel"), action("Audio verwijderen", primary=True, to="sessies-herstel-verwijderd")]),
        "document": workflow(), "document-chatgpt": workflow("chatgpt"),
        "document-api": workflow("api"), "document-gesprek": workflow("chatgpt", "gesprek"),
        "document-samenvatting": workflow("chatgpt", "samenvatting"),
        "document-taal": simple("Uitvoertaal", [
            option("Nederlands", "", True, "document-chatgpt"),
            option("Engels", "", False, "document-engels"),
        ], [action("Terug", to="document-chatgpt")]),
        "document-engels": workflow("chatgpt"),
        "modellen": simple("Model kiezen", [
            option("GPT-5.1", "", True, "document-chatgpt"),
        ], [action("Terug", to="document-chatgpt")]),
        "transcript-verzenden": simple("Te versturen transcript", [
            txt("Productoverleg  /  Transcript van 10:58", tone="muted"),
            *[txt(t, size=24, serif=True) for t in TRANSCRIPT_TEXT],
        ], [action("Terug naar document", primary=True, to="document-chatgpt")]),
        "koppelingen": connections(),
        "login": simple("ChatGPT koppelen", [
            txt("Aanmelden met je ChatGPT-account", size=24, serif=True),
        ], [action("Terug", to="koppelingen"), action("Aanmelden in browser", primary=True, to="login-browser")]),
        "login-browser": simple("Aanmelden bij ChatGPT", [
            progress("Wachten op aanmelding", "Rond de aanmelding af in je browser."),
        ], [action("Annuleren", to="koppelingen"), action("Browser opnieuw openen", to="login-browser")]),
        "login-klaar": simple("ChatGPT gekoppeld", [
            txt("Werkaccount", size=24, serif=True),
            txt("Betaalroute  /  ChatGPT-abonnement", tone="muted"),
            link("Gebruik beheren", "@usage", 400),
        ], [action("Terug naar document", primary=True, to="document-chatgpt")]),
        "login-geen-toestemming": simple("Aanmelding niet bruikbaar", [
            note("Geen toestemming voor abonnementsgebruik", "Je bent aangemeld, maar dit account mag geen documenten genereren via het ChatGPT-plan.", "danger"),
        ], [action("Andere betaalroute", to="koppelingen"), action("Opnieuw aanmelden", primary=True, to="login")]),
        "login-mislukt": simple("Aanmelden mislukt", [
            note("Aanmelding niet voltooid", "Probeer opnieuw of kies een andere betaalroute.", "danger"),
        ], [action("Terug", to="koppelingen"), action("Opnieuw aanmelden", primary=True, to="login")]),
        "login-verlopen": simple("Opnieuw aanmelden", [
            note("ChatGPT-toegang verlopen", "Meld je opnieuw aan om verder te gaan.", "danger"),
        ], [action("Annuleren", to="document"), action("Aanmelden in browser", primary=True, to="login-browser")]),
        "api": simple("API-sleutel koppelen", [
            field("OpenAI API-sleutel", "••••••••••••••••••••"),
            txt("Aanvragen worden apart via OpenAI Platform afgerekend.", tone="muted"),
        ], [action("Terug", to="koppelingen"), action("Sleutel controleren", primary=True, to="api-controle")]),
        "api-controle": simple("API-sleutel controleren", [
            progress("Toegang controleren", "Beschikbare modellen en aanvraagtoegang controleren"),
        ], [action("Annuleren", to="api")]),
        "api-ongeldig": simple("API-sleutel geweigerd", [
            note("Geen toegang", "Controleer de sleutel en de projectrechten in OpenAI Platform.", "danger"),
            field("OpenAI API-sleutel", "••••••••••••••••••••"),
        ], [action("Terug", to="koppelingen"), action("Opnieuw controleren", primary=True, to="api-controle")]),
        "limiet": simple("Gebruikslimiet bereikt", [
            note("ChatGPT-planlimiet bereikt", "Beheer je gebruik of kies bewust een andere betaalroute.", "danger"),
            link("ChatGPT-gebruik beheren", "@usage", 480),
        ], [action("Terug", to="document-chatgpt"), action("API-route kiezen", primary=True, to="document-api")]),
        "genereren": simple("Document genereren", [
            progress("Concept opbouwen", "Vergadernotulen  /  Productoverleg"),
        ], [action("Annuleren", to="generatie-annuleren")]),
        "generatie-annuleren": simple("Generatie annuleren?", [
            txt("Al gemaakte providerkosten kunnen niet worden teruggedraaid."),
        ], [action("Doorgaan", to="genereren"), action("Generatie annuleren", primary=True, to="document-chatgpt")]),
        "generatie-mislukt": simple("Generatie onderbroken", [
            note("Verbinding verbroken", "Geen volledig concept ontvangen. Je transcript en eerdere concepten zijn bewaard.", "danger"),
        ], [action("Terug", to="document-chatgpt"), action("Nieuwe aanvraag starten", 288, True, "genereren")]),
        "generatie-ongeldig": simple("Concept niet bruikbaar", [
            note("Documentcontrole mislukt", "Het antwoord bevat ongeldige onderdelen. Dit concept kan niet worden geëxporteerd.", "danger"),
        ], [action("Terug", to="document-chatgpt"), action("Nieuw concept aanvragen", 288, True, "genereren")]),
        "generatie-geweigerd": simple("Aanvraag geweigerd", [
            note("Geen document gegenereerd", "Pas de inhoud of workflow aan voordat je een nieuwe aanvraag doet.", "danger"),
        ], [action("Naar transcript", to="transcript-bewerken"), action("Workflow wijzigen", primary=True, to="document-chatgpt")]),
        "concept": concept(), "concept-bewerken": concept("editing"),
        "concept-gecontroleerd": concept("checked"), "concept-verouderd": concept("outdated"),
        "concepten": simple("Documentconcepten", [
            session_item("Vergadernotulen", "Vandaag, 11:06", "Gecontroleerd", "concept-gecontroleerd"),
            session_item("Vergadernotulen", "Vandaag, 10:59", "Handmatig aangepast", "concept"),
        ], [action("Nieuw concept", primary=True, to="document-chatgpt")]),
        "actie-bewerken": simple("Actiepunt", [
            field("Actie", "Belangrijkste bevindingen uitwerken"),
            row("Toewijzing", 840, [field("Verantwoordelijke", "", 408),
                                  field("Deadline", "", 408)], gap=24),
        ], [action("Actie verwijderen", to="concept"), action("Opslaan", primary=True, to="concept")]),
        "visualisatie": visualization(), "visualisatie-ongeldig": visualization(True),
        "concept-zonder-grafiek": concept(),
        "export": export(), "export-bezig": export("working"),
        "export-gedeeltelijk": export("partial"), "export-klaar": export("complete"),
        "export-geen-toegang": export("denied"),
        "export-pdf-bezig": simple("PDF opnieuw exporteren", [
            progress("PDF maken", "Productoverleg.pdf"),
            txt("Word-bestand is al opgeslagen.", tone="muted"),
        ]),
        "export-overschrijven": simple("Bestanden bestaan al", [
            txt("Productoverleg.docx\nProductoverleg.pdf", size=24, serif=True),
            txt("Wil je deze bestanden vervangen?"),
        ], [action("Andere naam", to="export"), action("Bestanden vervangen", 288, True, "export-bezig")]),
        "export-map": simple("Doelmap kiezen", [
            field("Doelmap", r"C:\Users\Gebruiker\Documents"),
        ], [action("Annuleren", to="export"), action("Deze map gebruiken", primary=True, to="export")]),
        "export-word": export(), "export-pdf": export(),
        "instellingen": simple("Instellingen", [
            field("Weergave", "Licht" if MODE == "Light" else "Donker", to="@theme"),
            field("Transcriptiemodel", "Whisper small", to="model-ready"),
            field("OpenAI-koppelingen", "ChatGPT-abonnement en API-sleutel", to="koppelingen"),
        ], [action("Terug naar sessies", to="sessies")]),
    })
    screens.update({
        "document-gesprek-ongekoppeld": workflow(None, "gesprek"),
        "document-samenvatting-ongekoppeld": workflow(None, "samenvatting"),
        "document-api-gesprek": workflow("api", "gesprek"),
        "document-api-samenvatting": workflow("api", "samenvatting"),
        "document-api-engels": workflow("api"),
        "document-api-taal": simple("Uitvoertaal", [
            option("Nederlands", "", True, "document-api"),
            option("Engels", "", False, "document-api-engels"),
        ], [action("Terug", to="document-api")]),
        "modellen-api": simple("Model kiezen", [
            option("GPT-5.1", "", True, "document-api"),
        ], [action("Terug", to="document-api")]),
        "genereren-api": simple("Document genereren", [
            progress("Concept opbouwen", "Vergadernotulen  /  Productoverleg"),
        ], [action("Annuleren", to="generatie-annuleren-api")]),
        "generatie-annuleren-api": simple("Generatie annuleren?", [
            txt("Al gemaakte providerkosten kunnen niet worden teruggedraaid."),
        ], [action("Doorgaan", to="genereren-api"), action("Generatie annuleren", primary=True, to="document-api")]),
        "opname-audio-pauze": live("pause", saved=True),
        "opname-engels-pauze": live("pause", english=True),
        "opname-microfoon": live(),
        "opname-microfoon-pauze": live("pause"),
        "transcript-opgeslagen": transcript(),
    })
    find(screens["document-api-engels"], "Veld Uitvoertaal")["_instance"]["properties"]["Value"] = "Engels"
    for suffix in ("api", "ongekoppeld"):
        page = copy.deepcopy(screens["transcript-verzenden"])
        find(page, "Terug naar document")["_link"] = "document-api" if suffix == "api" else "document"
        screens["transcript-verzenden-"+suffix] = page
    for live_key, pause_key in (
        ("opname-audio", "opname-audio-pauze"),
        ("opname-engels", "opname-engels-pauze"),
        ("opname-microfoon", "opname-microfoon-pauze"),
    ):
        find(screens[live_key], "Pauzeren")["_link"] = pause_key
        find(screens[pause_key], "Pauzeren")["_link"] = live_key
    for key in ("opname-microfoon", "opname-microfoon-pauze"):
        find(screens[key], "Systeemgeluid")["children"] = [txt("Systeemgeluid: uit", 200, weight=600)]
    saved = find(screens["transcript-opgeslagen"], "Bladmarge")
    saved["children"].insert(0, note("Audio verwijderd", "Terugluisteren is niet meer beschikbaar.", w=200))
    for key in ("document", "document-gesprek-ongekoppeld", "document-samenvatting-ongekoppeld"):
        find(screens[key], "Acties")["children"][-1] = action("OpenAI koppelen", primary=True, to="koppelingen")
    # State-specific deltas; no fake simulator controls in the product UI.
    find(screens["transcript-audio-pauze"], "Afspelen")["_instance"]["properties"]["Label"] = "Pauzeren"
    find(screens["transcript-audio-pauze"], "Afspelen")["_link"] = "transcript-audio"
    find(screens["transcript-audio-pauze"], "00:00  /  24:18")["text"] = "00:12  /  24:18"
    find(screens["document-engels"], "Veld Uitvoertaal")["_instance"]["properties"]["Value"] = "Engels"
    no_graph = find(screens["concept-zonder-grafiek"], "Leesruimte")
    no_graph["children"] = [c for c in no_graph["children"] if c.get("name") != "Grafiek: interviewplanning"]
    find(screens["concept-bewerken"], "Acties")["children"] = [
        action("Annuleren", to="concept"), action("Wijzigingen opslaan", primary=True, to="concept")]
    for key, deselect in (("export-word", "PDF"), ("export-pdf", "Word (.docx)")):
        old = find(screens[key], deselect)
        replacement = option(deselect, "", False, "export", independent=True)
        old.clear()
        old.update(replacement)
        footer = find(screens[key], "Acties")
        label = "Word exporteren" if key == "export-word" else "PDF exporteren"
        kind = "word" if key == "export-word" else "pdf"
        footer["children"][-1] = action(label, 288, True, f"export-{kind}-alleen-bezig")
        screens[f"export-{kind}-alleen-bezig"] = simple("Exporteren", [
            progress("Bestand maken", "Productoverleg."+("docx" if kind == "word" else "pdf")),
        ])
        screens[f"export-{kind}-alleen-klaar"] = simple("Export voltooid", [
            txt("Productoverleg."+("docx" if kind == "word" else "pdf"), size=24, serif=True),
            txt("Opgeslagen", tone="success"),
            link("Bestand openen", f"export-{kind}-alleen-klaar", 400),
            link("Map openen", f"export-{kind}-alleen-klaar", 400),
        ], [action("Naar concept", primary=True, to="concept-gecontroleerd")])
    screens["export-pdf-herstel-map"] = simple("PDF-doelmap kiezen", [
        txt("Word is al opgeslagen.", tone="muted"),
        field("Doelmap voor PDF", r"C:\Users\Gebruiker\Documents"),
    ], [action("Annuleren", to="export-gedeeltelijk"),
        action("Alleen PDF opnieuw", primary=True, to="export-pdf-bezig")])
    screens["sessies-na-verwijderen"] = simple("Sessies", [
        session_item("Teamoverleg", "27 november, 09:00", "Opname herstellen", "herstel"),
    ], [action("Nieuwe opname", primary=True, to="voorbereiden")])
    screens["sessies-herstel-verwijderd"] = simple("Sessies", [
        session_item("Productoverleg", "Vandaag, 10:30  /  24:18", "Transcript", "transcript"),
        session_item("Teamoverleg", "27 november, 09:00", "Onvolledig transcript", "herstel-transcript"),
    ], [action("Nieuwe opname", primary=True, to="voorbereiden")])
    screens["herstel-bezig"] = simple("Teamoverleg", [
        progress("Transcript herstellen", "Opgeslagen audiofragmenten verwerken"),
    ])
    screens["herstel-transcript"] = simple("Teamoverleg", [
        note("Onvolledig transcript", "Opname onderbroken na 08:42. Ontbrekende fragmenten blijven leeg."),
        txt("27 november 2026  /  Nederlands", tone="muted"),
        txt("08:12  /  Microfoon", size=14, tone="muted"),
        txt("We bespreken de planning en verdelen de openstaande taken.", size=24, serif=True),
        txt("08:42  /  Opname onderbroken", size=14, tone="danger"),
    ], [action("Naar sessies", primary=True, to="sessies-herstel-verwijderd")])

    english = {
        "Nederlands": "Engels",
        TRANSCRIPT_TEXT[0]: "We have completed eighteen interviews, with six more scheduled for next week.",
        TRANSCRIPT_TEXT[1]: "Let's compare the recurring themes first. That will show where onboarding gets stuck.",
        TRANSCRIPT_TEXT[2]: "Agreed. I'll summarise the main findings and take the improvements to our next meeting.",
    }
    screens["transcript-engels"] = transform(screens["transcript"], english,
        {"transcript-bewerken":"transcript-engels-bewerken", "document":"document-engels"})
    screens["transcript-engels-bewerken"] = transform(screens["transcript-bewerken"], english,
        {"transcript":"transcript-engels"})
    screens["transcript-microfoon"] = transform(screens["transcript"],
        {"Systeemgeluid":"Microfoon"},
        {"transcript-bewerken":"transcript-microfoon-bewerken"})
    screens["transcript-microfoon-bewerken"] = transform(screens["transcript-bewerken"],
        {"Systeemgeluid":"Microfoon"}, {"transcript":"transcript-microfoon"})
    for kind in ("engels", "microfoon"):
        screens["transcript-afronden-"+kind] = transcript("finishing")
        find(screens["opname-"+kind], "Stoppen en afronden")["_link"] = "transcript-afronden-"+kind
        find(screens["opname-"+kind+"-pauze"], "Stoppen en afronden")["_link"] = "transcript-afronden-"+kind
    screens["opname-hervat-pauze"] = live("recovered-pause")
    screens["opname-hervat-bronnen"] = live("recovered-both")
    screens["opname-hervat-bronnen-pauze"] = live("recovered-both-pause")
    for key, pause in (("opname-hervat", "opname-hervat-pauze"),
                       ("opname-hervat-bronnen", "opname-hervat-bronnen-pauze")):
        find(screens[key], "Pauzeren")["_link"] = pause
        find(screens[pause], "Pauzeren")["_link"] = key
        for state in (key, pause):
            find(screens[state], "Stoppen en afronden")["_link"] = "transcript-afronden-hervat"
    screens["transcript-afronden-hervat"] = transcript("finishing")
    screens["transcript-hervat"] = transcript()
    find(screens["transcript-hervat"], "Leesruimte")["children"].append(
        note("24:18 – 24:36  Opname onderbroken"))

    # Distinct output examples for each demonstrated workflow, not a notulen fallback.
    output_copy = {
        "gesprek": {
            "Vergadernotulen":"Gespreksverslag", "Voortgang":"Aanleiding",
            "Besluiten":"Bevindingen", "Actiepunten":"Afspraken",
        },
        "samenvatting": {
            "Vergadernotulen":"Samenvatting met actiepunten", "Voortgang":"Kernpunten",
            "Besluiten":"Aandachtspunten", "Actiepunten":"Opvolging",
        },
        "engels": {
            "Vergadernotulen":"Meeting notes", "Voortgang":"Progress",
            "Besluiten":"Decisions", "Actiepunten":"Action items",
            "Achttien interviews zijn afgerond. Voor volgende week staan nog zes interviews gepland.":
                "Eighteen interviews have been completed. Six more interviews are scheduled for next week.",
            "Terugkerende thema’s vergelijken om knelpunten in de onboarding vast te stellen.":
                "Compare recurring themes to identify where onboarding gets stuck.",
            "Belangrijkste bevindingen uitwerken":"Summarise the main findings",
        },
    }
    for kind, replacements in output_copy.items():
        mapping = {
            "concept":"concept-"+kind, "concept-bewerken":"concept-"+kind+"-bewerken",
            "concept-gecontroleerd":"concept-"+kind+"-gecontroleerd",
        }
        for source in ("concept", "concept-bewerken", "concept-gecontroleerd"):
            screens[mapping[source]] = transform(screens[source], replacements, mapping)
        name = replacements["Vergadernotulen"]
        for prefix, destination in (("genereren", "document-chatgpt"), ("genereren-api", "document-api")):
            if kind == "engels" and prefix.endswith("api"):
                destination = "document-api-engels"
            elif kind == "engels":
                destination = "document-engels"
            elif kind == "gesprek":
                destination = "document-api-gesprek" if prefix.endswith("api") else "document-gesprek"
            else:
                destination = "document-api-samenvatting" if prefix.endswith("api") else "document-samenvatting"
            screens[prefix+"-"+kind] = simple("Document genereren", [
                progress("Concept opbouwen", name+"  /  Productoverleg"),
            ], [action("Annuleren", to=prefix+"-"+kind+"-annuleren")])
            screens[prefix+"-"+kind+"-annuleren"] = simple("Generatie annuleren?", [
                txt("Al gemaakte providerkosten kunnen niet worden teruggedraaid."),
            ], [action("Doorgaan", to=prefix+"-"+kind),
                action("Generatie annuleren", primary=True, to=destination)])
    find(screens["document-engels"], "Concept genereren")["_link"] = "genereren-engels"
    find(screens["document-api-engels"], "Concept genereren")["_link"] = "genereren-api-engels"
    screens["document-transcript-engels"] = transform(screens["document-engels"], destinations={
        "transcript-verzenden":"transcript-verzenden-engels", "transcript":"transcript-engels"
    })
    find(screens["transcript-engels"], "Document maken")["_link"] = "document-transcript-engels"
    screens["transcript-verzenden-engels"] = transform(screens["transcript-verzenden"], english,
        {"document-chatgpt":"document-transcript-engels"})
    for kind in ("notulen", "gesprek", "samenvatting", "engels"):
        suffix = "" if kind == "notulen" else "-"+kind
        key = "concept-zonder-grafiek"+suffix
        for state_suffix in ("", "-gecontroleerd", "-bewerken"):
            source = "concept"+suffix+state_suffix
            new_key = key+state_suffix
            tree = transform(screens[source], destinations={
                "concept-gecontroleerd": key+"-gecontroleerd",
                "concept"+suffix+"-gecontroleerd": key+"-gecontroleerd",
                "concept-bewerken": key+"-bewerken",
                "concept"+suffix+"-bewerken": key+"-bewerken",
                "concept": key, "concept"+suffix: key,
            })
            reading = find(tree, "Leesruimte")
            reading["children"] = [c for c in reading["children"] if c.get("name") != "Grafiek: interviewplanning"]
            screens[new_key] = tree
    return screens


def make_components():
    page = command("page.add", name="Componenten")
    command("variable.createCollection", name="Prototype", modes=["Default"])
    command("variable.create", collection="Prototype", name="workflow", type="string", value="notulen")
    command("variable.create", collection="Prototype", name="diagramRemoved", type="boolean", value=False)
    command("variable.create", collection="Prototype", name="connection", type="string", value="chatgpt")
    command("variable.create", collection="Prototype", name="recordingActive", type="boolean", value=False)
    command("variable.create", collection="Prototype", name="activeRecording", type="string", value="opname")
    # Explicit, theme-aware state tokens rather than opacity over low-contrast text.
    extra = {
        "danger": ("#9B2736", "#FFA3B0"), "dangerTint": ("#FBEAEE", "#432A33"),
        "success": ("#216343", "#A6D8BC"),
        "actionHover": ("#80234E", "#F0B4CF"),
        "actionPressed": ("#681B40", "#D98DB2"),
        "disabledBg": ("#E5DAE0", "#3A3038"),
        "disabledInk": ("#6F5964", "#B6A1AE"),
        "paper": ("#FFFFFF", "#FFFFFF"), "paperInk": ("#2C2630", "#2C2630"),
        "paperMuted": ("#666066", "#666066"), "paperLine": ("#C7BEC5", "#C7BEC5"),
        "paperAccent": ("#7C3657", "#7C3657"), "paperSecondary": ("#B396A6", "#B396A6"),
    }
    for token, (light, dark) in extra.items():
        b.TOKENS["C"][token] = command(
            "variable.create", collection="Leesblad", name="color/"+token,
            type="color", values={"Light": light, "Dark": dark})
    for font, sizes in (("Caladea", [20, 24, 32, 40]), ("Open Sans", [14, 16, 20, 24])):
        for size in sizes:
            for weight in (400, 600):
                name = f"Type/{font}/{size}/{weight}"
                sample = txt("Leesblad", 288, size, serif=font == "Caladea",
                             weight=weight, lineHeight="125%" if font == "Caladea" and size >= 32 else "150%")
                sample.update(x=2200+(size % 3)*336, y=64+len(STYLES)*72)
                sample_ref = command("node.create", **sample)
                STYLES[(font, size, weight)] = command(
                    "style.create", type="text", name=name, **{"from": sample_ref})
    examples = []
    for i, kind in enumerate(("Primary", "Secondary")):
        variants = []
        for j, state in enumerate(("Default", "Hover", "Pressed", "Disabled", "Focus", "Loading")):
            node = b.button("Concept genereren", 288, kind == "Primary")
            node.update(name=f"Variant={kind}, State={state}", x=j*336, y=i*112)
            node["children"][0]["name"] = "Label"
            node["children"][0]["props"]["sizingH"] = "fill"
            if state == "Hover":
                node["props"]["fill"] = b.color("actionHover" if kind == "Primary" else "tint")
            elif state == "Pressed":
                node["props"]["fill"] = b.color("actionPressed" if kind == "Primary" else "tint")
            elif state == "Disabled":
                node["props"].update(fill=b.color("disabledBg"), stroke=b.color("disabledBg"))
                node["children"][0]["props"]["fill"] = b.color("disabledInk")
            elif state == "Focus":
                node["props"].update(stroke=b.color("ink"), strokeWeight=3)
            elif state == "Loading":
                node["children"][0]["text"] = "Bezig…"
            ref = command("node.create", **node)
            command("component.create", ids=[ref])
            command("component.addProperty", id=ref, name="Label", type="text",
                    layer=result_ref(ref, node, "Label"))
            COMPONENTS[(kind, state)] = ref
            variants.append(ref)
        command("component.combineVariants", ids=variants)
        examples.extend(variants)
    fields = []
    for i, variant in enumerate(("Field", "Select")):
        for j, state in enumerate(("Default", "Focus", "Error", "Disabled")):
            node = row(f"Variant={variant}, State={state}", 840, [
                txt("Voorbeeld", 808, sizingH="fill")
            ], h=48, padding=[12,16,12,16], fill="surface", stroke=b.color("line"),
                       strokeWeight=1, cornerRadius=4, gap=12)
            node["children"][0]["name"] = "Value"
            if variant == "Select":
                node["children"].append({
                    "type":"vector", "name":"Keuzelijst", "path":"M2 5 L8 11 L14 5",
                    "width":16, "height":8,
                    "props":{"fill":"none", "stroke":b.color("ink"), "strokeWeight":1.75,
                             "strokeCap":"round", "strokeJoin":"round"},
                })
            if state == "Focus":
                node["props"].update(stroke=b.color("ink"), strokeWeight=3)
            elif state == "Error":
                node["props"].update(stroke=b.color("danger"), strokeWeight=2)
            elif state == "Disabled":
                node["props"].update(fill=b.color("disabledBg"))
                node["children"][0]["props"]["fill"] = b.color("disabledInk")
            node.update(x=j*896, y=320+i*112)
            ref = command("node.create", **node)
            command("component.create", ids=[ref])
            command("component.addProperty", id=ref, name="Value", type="text",
                    layer=result_ref(ref, node, "Value"))
            COMPONENTS[(variant, state)] = ref
            fields.append(ref)
    command("component.combineVariants", ids=fields)
    for i, mode in enumerate(("Light", "Dark")):
        node = copy.deepcopy(find(revised_c(mode), "Thema wisselen"))
        node.update(name="Theme/"+("Moon" if mode == "Light" else "Sun"), x=0+i*96, y=512)
        ref = command("node.create", **node)
        command("component.create", ids=[ref])
        COMPONENTS[("Theme", "Moon" if mode == "Light" else "Sun")] = ref
    # Dark rendering of the same components, not another disconnected library.
    board = command("node.create", **b.frame("Componenten — Dark", 2080, 488, fill="bg", x=0, y=640))
    command("variable.setMode", ids=[board], collection="Leesblad", mode="Dark")
    for i, kind in enumerate(("Primary", "Secondary")):
        for j, state in enumerate(("Default", "Hover", "Pressed", "Disabled", "Focus", "Loading")):
            command("instance.create", component=COMPONENTS[(kind, state)], parent=board,
                    x=24+j*336, y=24+i*112)
    command("page.setBackground", color="#C9BDC5")
    command("file.export", ids=[board], format="png", scale=1, path=str(PREVIEWS / "componenten-dark.png"))
    return page


def clean(node):
    return {k: ([clean(c) for c in v] if k == "children" else v)
            for k, v in node.items() if not k.startswith("_")}


def compact(tree):
    """Explicit small desktop composition; keep type sizes, reflow content."""
    tree = copy.deepcopy(tree)
    tree["width"], tree["height"] = 1024, 768
    header = find(tree, "Navigatie")
    header["width"] = 1024
    header["children"][1]["width"] -= 416
    header["children"][1]["children"][0]["width"] -= 416
    margin = find(tree, "Bladmarge")
    margin["props"]["x"] = 32

    def fit(node, width):
        old_width = node.get("width", width)
        node["width"] = width
        if node.get("name") == "Eigen audiogolf":
            node["children"] = b.bars(width, node["height"])["children"]
            return
        layout = node.get("props", {}).get("layout")
        children = node.get("children", [])
        if not children:
            return
        padding = node.get("props", {}).get("padding", 0)
        horizontal_pad = padding * 2 if isinstance(padding, (float, int)) else padding[1] + padding[3]
        inner = width-horizontal_pad
        if layout == "horizontal":
            gap = node["props"].get("gap", 16)
            fixed = sum(c.get("width", 0) for c in children if c.get("width", 0) <= 44)
            total = sum(c.get("width", 0) for c in children if c.get("width", 0) > 44)
            available = inner-gap*(len(children)-1)
            ratio = min(1, (available-fixed)/total) if total else 1
            for child in children:
                child_width = child.get("width", 0)
                fit(child, child_width if child_width <= 44 else round(child_width*ratio, 2))
        else:
            for child in children:
                fit(child, min(child.get("width", inner), inner))
    reading = find(tree, "Leesruimte")
    reading["props"].update(x=240, y=112)
    reading["height"] = 512
    fit(reading, 720)
    reading["props"]["gap"] = 16
    bottom = find(tree, "Acties")
    bottom["props"].update(x=240, y=672)
    fit(bottom, 720)
    if "Document maken" == find(tree, "Leesruimte")["children"][0].get("text"):
        tree["children"].append(b.frame("Scrollpositie", 4, 512, [
            b.frame("Scrollgreep", 4, 400, fill="muted")
        ], fill="tint", x=972, y=112, cornerRadius=2))
    return tree


def mount(root, tree, path=""):
    ref = {"$step": root["$step"], "field": path+"id"} if path else root
    if "_bindVisibility" in tree:
        command("variable.bind", ids=[ref], field="visible", variable=tree["_bindVisibility"])
    if "overflow" in tree.get("props", {}):
        command("node.set", ids=[ref], overflow=tree["props"]["overflow"])
    if "_instance" in tree:
        data = tree["_instance"]
        inst = command("instance.create", component=COMPONENTS[data["component"]],
                       parent=ref, x=0, y=0)
        command("node.set", ids=[inst], width=tree["width"], height=tree["height"], name=tree["name"])
        if data["properties"]:
            command("instance.setProperties", ids=[inst], properties=data["properties"])
        INSTANCES[(MODE, CURRENT_KEY, tree["name"])] = inst
    if "_link" in tree:
        LINKS[(MODE, CURRENT_KEY, tree["name"])] = (ref, tree["_link"])
    if tree.get("type") == "text":
        p = tree["props"]
        style = STYLES.get((p.get("fontFamily"), p.get("fontSize"), p.get("fontWeight")))
        if style:
            command("style.apply", ids=[ref], style=style)
    for i, child in enumerate(tree.get("children", [])):
        mount(root, child, path+f"children/{i}/")


def connect(source, dest, trigger=None, animation=False):
    command("proto.interaction.add", id=source, trigger=trigger or {"type":"onClick"},
            action={"type":"navigate", "dest":dest},
            transition={"type":"dissolve" if animation else "instant"}, durationMs=120)


def wire():
    record_keys = sorted({key for mode, key in FRAMES if (
        key.startswith("opname") and key != "opname-sluiten") or key in ("bronverlies", "bron-herkiezen")})
    def active_destination(mode):
        return {"type":"conditional", "blocks":[
            *[{"expression":f'activeRecording == "{key}"',
               "actions":[{"type":"navigate", "dest":FRAMES[(mode, key)]}]} for key in record_keys],
            {"actions":[{"type":"navigate", "dest":FRAMES[(mode, "opname")]}]},
        ]}
    for (mode, key, name), (ref, dest) in LINKS.items():
        if dest == "@theme":
            connect(ref, FRAMES[("Dark" if mode == "Light" else "Light", key)])
        elif dest == "@usage":
            command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                    action={"type":"openUrl", "url":"https://chatgpt.com/settings/usage"})
        else:
            if (mode, dest) not in FRAMES:
                raise ValueError(f"Unknown link: {key}/{name} -> {dest}")
            if key in record_keys and dest in ("sessies-opname", "instellingen"):
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        actions=[{"type":"setVariable", "variable":"recordingActive", "value":True},
                                 {"type":"setVariable", "variable":"activeRecording", "value":key},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            elif dest in ("voorbereiden", "opname") and key not in record_keys:
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"conditional", "blocks":[
                            {"expression":"recordingActive", "actions":[active_destination(mode)]},
                            {"actions":([{"type":"setVariable", "variable":"recordingActive", "value":True},
                                         {"type":"setVariable", "variable":"activeRecording", "value":"opname"}]
                                        if dest == "opname" else [])+
                             [{"type":"navigate", "dest":FRAMES[(mode, dest)]}]},
                        ]})
            elif dest == "sessies":
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"conditional", "blocks":[
                            {"expression":"recordingActive", "actions":[
                                {"type":"navigate", "dest":FRAMES[(mode, "sessies-opname")]}]},
                            {"actions":[{"type":"navigate", "dest":FRAMES[(mode, dest)]}]},
                        ]})
            elif dest in record_keys:
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        actions=[{"type":"setVariable", "variable":"recordingActive", "value":True},
                                 {"type":"setVariable", "variable":"activeRecording", "value":dest},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            elif dest.startswith("transcript-afronden"):
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        actions=[{"type":"setVariable", "variable":"recordingActive", "value":False},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            elif dest == "document" and key.startswith("transcript"):
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"conditional", "blocks":[
                            {"expression":'connection == "chatgpt"', "actions":[
                                {"type":"navigate", "dest":FRAMES[(mode, "document-chatgpt")]}]},
                            {"expression":'connection == "api"', "actions":[
                                {"type":"navigate", "dest":FRAMES[(mode, "document-api")]}]},
                            {"actions":[{"type":"navigate", "dest":FRAMES[(mode, "document")]}]},
                        ]})
            elif key == "sessies-leeg" and dest == "model":
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        actions=[{"type":"setVariable", "variable":"connection", "value":"none"},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            elif key.startswith("document-zoom") and dest == "concept":
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"back"})
            # Shared graph/action/export views return to the selected workflow,
            # without multiplying identical export screens for each document kind.
            elif dest in ("concept", "concept-gecontroleerd", "concept-bewerken") and (
                key.startswith(("export", "visualisatie", "document-zoom")) or key in (
                    "visualisatie", "visualisatie-ongeldig", "actie-bewerken",
                    "concept-zonder-grafiek", "concept-zonder-grafiek-gecontroleerd"
                )
            ):
                suffix = dest.removeprefix("concept")
                blocks = [
                    {"expression":f'diagramRemoved && workflow == "{kind}"',
                     "actions":[{"type":"navigate", "dest":FRAMES[(mode, "concept-zonder-grafiek-"+kind+suffix)]}]}
                    for kind in ("gesprek", "samenvatting", "engels")
                ]
                blocks.append({"expression":"diagramRemoved", "actions":[
                    {"type":"navigate", "dest":FRAMES[(mode, "concept-zonder-grafiek"+suffix)]}
                ]})
                blocks += [
                    {"expression":f'workflow == "{kind}"',
                     "actions":[{"type":"navigate", "dest":FRAMES[(mode, "concept-"+kind+suffix)]}]}
                    for kind in ("gesprek", "samenvatting", "engels")
                ]
                blocks.append({"actions":[{"type":"navigate", "dest":FRAMES[(mode, dest)]}]})
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"conditional", "blocks":blocks})
            elif dest in ("visualisatie", "document-zoom"):
                blocks = []
                if dest == "document-zoom":
                    blocks = [
                        {"expression":f'diagramRemoved && workflow == "{kind}"',
                         "actions":[{"type":"navigate", "dest":FRAMES[(mode, "document-zoom-zonder-grafiek-"+kind)]}]}
                        for kind in ("gesprek", "samenvatting", "engels")
                    ]
                    blocks.append({"expression":"diagramRemoved", "actions":[
                        {"type":"navigate", "dest":FRAMES[(mode, "document-zoom-zonder-grafiek")]}]})
                blocks += [
                    {"expression":f'workflow == "{kind}"',
                     "actions":[{"type":"navigate", "dest":FRAMES[(mode, dest+"-"+kind)]}]}
                    for kind in ("gesprek", "samenvatting", "engels")
                ]
                blocks.append({"actions":[{"type":"navigate", "dest":FRAMES[(mode, dest)]}]})
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"conditional", "blocks":blocks})
            elif dest == "concept-zonder-grafiek":
                blocks = [
                    {"expression":f'workflow == "{kind}"',
                     "actions":[{"type":"navigate", "dest":FRAMES[(mode, "concept-zonder-grafiek-"+kind)]}]}
                    for kind in ("gesprek", "samenvatting", "engels")
                ]
                blocks.append({"actions":[{"type":"navigate", "dest":FRAMES[(mode, dest)]}]})
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"setVariable", "variable":"diagramRemoved", "value":True},
                        actions=[{"type":"setVariable", "variable":"diagramRemoved", "value":True},
                                 {"type":"conditional", "blocks":blocks}])
            elif dest.startswith("genereren") and "annuleren" not in dest:
                kind = next((k for k in ("gesprek", "samenvatting", "engels") if dest.endswith("-"+k)), "notulen")
                command("proto.interaction.add", id=ref, trigger={"type":"onClick"},
                        action={"type":"setVariable", "variable":"workflow", "value":kind},
                        actions=[{"type":"setVariable", "variable":"workflow", "value":kind},
                                 {"type":"setVariable", "variable":"diagramRemoved", "value":False},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            else:
                connect(ref, FRAMES[(mode, dest)])
    # Timed transitions are prototype fixtures, not real download/auth/AI activity.
    timed = {
        "model-download": ("model-check", 2400), "model-check": ("model-load", 1600),
        "model-load": ("model-ready", 1600),
        "transcript-afronden": ("transcript-opgeslagen", 1600),
        "transcript-opgeslagen": ("transcript", 3200),
        "transcript-afronden-audio": ("transcript-audio", 1600),
        "login-browser": ("login-klaar", 2400), "api-controle": ("document-api", 1600),
        "genereren": ("concept", 2400), "genereren-api": ("concept", 2400),
        "export-bezig": ("export-gedeeltelijk", 1800),
        "export-pdf-bezig": ("export-klaar", 1600),
        "export-word-alleen-bezig": ("export-word-alleen-klaar", 1600),
        "export-pdf-alleen-bezig": ("export-pdf-alleen-klaar", 1600),
        "herstel-bezig": ("herstel-transcript", 1600),
        "transcript-afronden-engels": ("transcript-engels", 1600),
        "transcript-afronden-microfoon": ("transcript-microfoon", 1600),
        "transcript-afronden-hervat": ("transcript-hervat", 1600),
        "instellingen-login-browser": ("instellingen-login-klaar", 2400),
        "instellingen-api-controle": ("accounts", 1600),
    }
    for kind in ("gesprek", "samenvatting", "engels"):
        for prefix in ("genereren", "genereren-api"):
            timed[prefix+"-"+kind] = ("concept-"+kind, 2400)
    for mode in ("Light", "Dark"):
        command("page.select", id=PAGES[mode])
        for key, (dest, ms) in timed.items():
            if key in ("login-browser", "api-controle"):
                command("proto.interaction.add", id=FRAMES[(mode, key)],
                        trigger={"type":"afterDelay", "ms":ms},
                        actions=[{"type":"setVariable", "variable":"connection",
                                  "value":"chatgpt" if key == "login-browser" else "api"},
                                 {"type":"navigate", "dest":FRAMES[(mode, dest)]}])
            else:
                connect(FRAMES[(mode, key)], FRAMES[(mode, dest)],
                        {"type":"afterDelay", "ms":ms}, animation=True)
        for key in ("sessies", "voorbereiden", "transcript", "document-chatgpt"):
            command("proto.flow.add", start=FRAMES[(mode, key+"-compact")], name=key+" — klein venster")
        # Error scenarios start at failures; no fake "simulate error" app buttons.
        for key, label in [
            ("sessies-leeg", "Eerste gebruik"), ("sessies", "Opnemen en document maken"),
            ("bronverlies", "Bronverlies herstellen"), ("export-gedeeltelijk", "Alleen PDF herstellen"),
            ("login-geen-toestemming", "ChatGPT-toestemming ontbreekt"),
            ("limiet", "Gebruikslimiet"), ("herstel", "Opnameherstel"),
            ("model-error", "Modeldownload mislukt"), ("model-space", "Modelopslag vol"),
            ("opname-vertraging", "Transcriptievertraging"),
            ("opname-teruglezen", "Transcript teruglezen"),
            ("opname-sluiten", "Sluiten tijdens opname"), ("schijf-vol", "Opnameschijf vol"),
            ("voorbereiden-geen-toegang", "Microfoontoegang"),
            ("transcript-opslagfout", "Transcriptopslag mislukt"),
            ("login-mislukt", "Aanmelding mislukt"), ("login-verlopen", "Toegang verlopen"),
            ("api-ongeldig", "API-sleutel geweigerd"),
            ("generatie-mislukt", "Generatie onderbroken"), ("generatie-ongeldig", "Ongeldig document"),
            ("generatie-geweigerd", "Aanvraag geweigerd"),
            ("visualisatie-ongeldig", "Grafiekbron ongeldig"),
            ("concept-verouderd", "Transcript gewijzigd"),
            ("export-overschrijven", "Bestaande bestanden"), ("export-geen-toegang", "Exportmap niet beschrijfbaar"),
        ]:
            command("page.select", id=PAGES[mode])
            command("proto.flow.add", start=FRAMES[(mode, key)], name=label)
        command("proto.settings", device="Custom size", width=1440, height=960, responsive=False)


def sha(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def main():
    global MODE, CURRENT_KEY, PAGES
    b.CURRENT = "C"
    b.COMMANDS.clear()
    b.TOKENS["C"] = {name:"color/"+name for name in b.PALETTES["C"]}
    PREVIEWS.mkdir(exist_ok=True)
    temp_root = Path(os.environ["LOCALAPPDATA"]) / "Temp" / "opencode"
    work = Path(tempfile.mkdtemp(prefix="transcrai-design-", dir=temp_root))
    old = json.loads(MANIFEST.read_text(encoding="utf-8")) if MANIFEST.exists() else {}
    current_hash = sha(TARGET)
    if old and current_hash != old["output_sha256"]:
        raise SystemExit("Het ontwerp is buiten dit script gewijzigd; niet overschreven.")
    baseline = Path(old["baseline"]) if old else work / "anchor.figcraft"
    if not baseline.exists():
        if old:
            # Reconstruct the approved anchor after a clone or temporary-file cleanup.
            baseline = work / "anchor.figcraft"
            anchor_commands = json.loads((ROOT / "leesblad.commands.json").read_text(encoding="utf-8"))
            for entry in anchor_commands:
                if entry["command"] == "file.export":
                    entry["params"]["path"] = str(work / Path(entry["params"]["path"]).name)
            anchor_script = work / "anchor.commands.json"
            anchor_script.write_text(json.dumps(anchor_commands, ensure_ascii=False), encoding="utf-8")
            anchor_run = subprocess.run(
                [str(b.CLI), "run", str(anchor_script), "--out", str(baseline),
                 "--strict", "--no-system-fonts"], capture_output=True, text=True, encoding="utf-8")
            if anchor_run.returncode:
                raise SystemExit(anchor_run.stderr or anchor_run.stdout)
        else:
            shutil.copy2(TARGET, baseline)
    shutil.copy2(TARGET, work / "before.figcraft")
    command("page.rename", id=2, name="Archief — stijlstudie C")
    make_components()
    PAGES = {}
    for mode in ("Light", "Dark"):
        MODE = mode
        PAGES[mode] = command("page.add", name="Schermen — "+("Licht" if mode == "Light" else "Donker"))
        command("page.setBackground", color="#777078")
        screens = revise_workspace(sys.modules[__name__], build_screens(), mode)
        for key in ("sessies", "voorbereiden", "transcript", "document-chatgpt"):
            screens[key+"-compact"] = compact_workspace(sys.modules[__name__], screens[key])
        for i, (key, tree) in enumerate(screens.items()):
            CURRENT_KEY = key
            tree.update(name=key, x=(i % 5)*1568, y=(i // 5)*1088)
            TREES[(mode, key)] = tree
            root = command("node.create", **clean(tree))
            FRAMES[(mode, key)] = root
            command("variable.setMode", ids=[root], collection="Leesblad", mode=mode)
            mount(root, tree)
            if key.endswith("-compact"):
                base_key = key.removesuffix("-compact")
                command("responsive.set", ids=[root], viewport="tablet", group=mode+"/"+base_key)
                command("responsive.set", ids=[FRAMES[(mode, base_key)]], viewport="desktop", group=mode+"/"+base_key)
                command("responsive.rule", id=root,
                        text="1024×768: marge naar de vensterrand, leeskolom 720 px, type blijft gelijk; inhoud scrolt, bediening blijft vast. Geen mobiel ontwerp.")
            command("annotation.add", id=root, text=(
                "Prototype met vaste voorbeeldgegevens; geen echte opname, login, AI-aanvraag of bestandsactie. "
                "Tabvolgorde: navigatie, inhoud van boven naar beneden, secundaire actie, primaire actie. "
                "Themaknop: toegankelijke actienaam "+("Donker thema" if mode == "Light" else "Licht thema")+
                "; tooltip bij hover/focus. Focus moet zichtbaar blijven; status niet alleen met kleur."
            ))
    wire()
    command("proto.evaluate", expression='workflow == "notulen"')
    command("proto.evaluate", expression='diagramRemoved && workflow == "gesprek"')
    for (mode, key), root in FRAMES.items():
        command("file.export", ids=[root], format="png", scale=1,
                path=str(PREVIEWS / f"{key}-{mode.lower()}.png"))
    command("page.select", id=PAGES["Light"])
    command("page.setOpening", id=PAGES["Light"])
    command("select.set", ids=[FRAMES[("Light", "sessies")]])
    command("view.zoomSelection")
    command("text.missingFonts")
    for root in FRAMES.values():
        command("design.audit", ids=[root], preset="accessibility", limit=10000)
    for mode in ("Light", "Dark"):
        command("page.select", id=PAGES[mode])
        command("inspect.designContext", scope="page", depth=32, maxNodes=20000)
    command("page.select", id=PAGES["Light"])
    command("component.list")
    script = ROOT / "screens.commands.json"
    script.write_text(json.dumps(b.COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8")
    output = work / "result.figcraft"
    run = subprocess.run([str(b.CLI), "run", str(script), "--in", str(baseline),
                          "--no-system-fonts", "--out", str(output), "--strict"],
                         capture_output=True, text=True, encoding="utf-8")
    results_file = ROOT / "screens.results.jsonl"
    results_file.write_text(run.stdout, encoding="utf-8")
    results = [json.loads(line) for line in run.stdout.splitlines()]
    errors = [r for r in results if not r.get("ok")]
    for r in results:
        if not r.get("ok") or r["command"] == "text.missingFonts":
            print(json.dumps(r, ensure_ascii=False))
    if run.returncode or errors:
        print(run.stderr)
        raise SystemExit(run.returncode or 1)
    if sha(TARGET) != current_hash:
        raise SystemExit("Het oorspronkelijke ontwerp is intussen gewijzigd; uitvoer alleen in "+str(output))
    shutil.copy2(output, TARGET)
    manifest = {
        "baseline": str(baseline), "output_sha256": sha(TARGET),
        "frames": [{
            "theme": mode, "screen": key,
            "id": results[root["$step"]]["result"]["id"],
            "preview": f"screens/{key}-{mode.lower()}.png",
        } for (mode, key), root in FRAMES.items()],
        "prototype_links": len(LINKS),
        "backup": str(work / "before.figcraft"),
    }
    MANIFEST.write_text(json.dumps(manifest, ensure_ascii=False, indent=2), encoding="utf-8")
    print(f"{len(FRAMES)} screens; {len(LINKS)} links. Saved {TARGET}")


if __name__ == "__main__":
    main()
