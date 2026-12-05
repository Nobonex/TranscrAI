"""Coherent workspace/navigation and document review, following user feedback.

Runs after fixture construction, so every existing state gets the same navigation.
"""
import copy


def reflow(u, node, width):
    node["width"] = width
    if node.get("name") == "Eigen audiogolf":
        node["children"] = u.b.bars(width, node["height"])["children"]
        return
    children = node.get("children", [])
    padding = node.get("props", {}).get("padding", 0)
    pad = padding*2 if isinstance(padding, (float, int)) else padding[1]+padding[3]
    inner = width-pad
    if node.get("props", {}).get("layout") == "horizontal" and children:
        gap = node["props"].get("gap", 16)
        fixed = sum(c.get("width", 0) for c in children if c.get("width", 0) <= 44)
        total = sum(c.get("width", 0) for c in children if c.get("width", 0) > 44)
        ratio = min(1, (inner-gap*(len(children)-1)-fixed)/total) if total else 1
        for child in children:
            w = child.get("width", 0)
            reflow(u, child, w if w <= 44 else round(w*ratio, 2))
    else:
        for child in children:
            reflow(u, child, min(child.get("width", inner), inner))


def density(node):
    props = node.get("props", {})
    if node.get("type") == "text" and props.get("fontFamily") == "Caladea":
        if props.get("fontSize") == 40:
            props["fontSize"] = 32
        elif props.get("fontSize") == 24 and props.get("fontWeight", 400) == 400:
            props["fontSize"] = 20
    if props.get("layout") == "vertical" and props.get("gap", 0) >= 24:
        props["gap"] = 16
    for child in node.get("children", []):
        density(child)


def scale(node, factor):
    for key in ("width", "height", "x", "y"):
        if key in node:
            node[key] *= factor
    for key in ("fontSize", "strokeWeight", "cornerRadius", "gap", "x", "y"):
        if key in node.get("props", {}) and isinstance(node["props"][key], (int, float)):
            node["props"][key] *= factor
    if "padding" in node.get("props", {}):
        padding = node["props"]["padding"]
        node["props"]["padding"] = ([p*factor for p in padding] if isinstance(padding, list) else padding*factor)
    for child in node.get("children", []):
        scale(child, factor)


def location(key):
    if key.startswith(("instellingen", "accounts", "account-", "model-")) or key == "model":
        return "Instellingen", "Instellingen / "+(
            "Transcriptiemodel" if key.startswith("model") else
            "OpenAI" if "account" in key or "login" in key or "api" in key else "Algemeen")
    if key.startswith(("voorbereiden", "opname", "bron-", "bronverlies", "broninformatie")) or key in ("apparaten", "schijf-vol"):
        return "Nieuwe opname", "Nieuwe opname"+("" if key.startswith("voorbereiden") else " / Productoverleg")
    if key.startswith("sessies") or key == "verwijderen":
        return "Sessies", "Sessies"+(" / Verwijderen" if key == "verwijderen" else "")
    if key.startswith("herstel"):
        return "Sessies", "Sessies / Teamoverleg / Herstellen"
    if key.startswith("transcript-verzenden"):
        return "Sessies", "Sessies / Productoverleg / Document maken / Transcript bekijken"
    if key.startswith("transcript"):
        return "Sessies", "Sessies / Productoverleg / Transcript"
    if key.startswith(("concept", "visualisatie", "actie-", "document-zoom")):
        return "Sessies", "Sessies / Productoverleg / "+("Documenten" if key == "concepten" else "Document")
    if key.startswith("export"):
        return "Sessies", "Sessies / Productoverleg / Export"
    leaf = ("ChatGPT koppelen" if key.startswith("login") else
            "API-sleutel" if key.startswith("api") else
            "Model kiezen" if key.startswith("modellen") else
            "OpenAI koppelen" if key == "koppelingen" else
            "Genereren" if key.startswith("gener") else
            "Gebruikslimiet" if key == "limiet" else "")
    return "Sessies", "Sessies / Productoverleg / Document maken"+(" / "+leaf if leaf else "")


def frame(u, key, title, content, footer=None, context=None, wide=False):
    active, breadcrumb = location(key)
    header = u.row("Navigatie", 1440, [
        u.heading("TranscrAI", 200, 24),
        u.row("Paginapad", 1100, [u.txt(breadcrumb, 1100, 14, "muted")], h=44),
        u.theme(),
    ], h=64, gap=24, padding=[10, 24, 10, 24])
    menu = []
    recording = key.startswith("opname") or key in ("bronverlies", "bron-herkiezen", "sessies-opname")
    for label, dest in (("Sessies", "sessies-opname" if recording else "sessies"),
                        ("Nieuwe opname", key if key.startswith("opname") or key in ("bronverlies", "bron-herkiezen") else "opname" if recording else "model" if key == "sessies-leeg" else "voorbereiden"),
                        ("Instellingen", "instellingen")):
        item = u.row("Menu "+label, 192, [u.txt(label, 168, weight=600)],
                     h=44, padding=[10,12,10,12], gap=0,
                     fill="tint" if label == active else None, cornerRadius=4)
        item["_link"] = dest
        menu.append(item)
    rail = u.col("Hoofdmenu", 224, menu, h=896, fill="surface",
                 padding=[24,16,24,16], gap=8, x=0, y=64)
    if not key.startswith("opname") and key not in ("bronverlies", "bron-herkiezen"):
        ongoing = u.col("Actieve opname", 192, [
            u.txt("Opname actief", 160, 14, "accent", weight=600),
            u.txt("Productoverleg", 160, 14),
            u.link("Opname openen", "opname", 160),
        ], gap=8, padding=16, fill="tint", cornerRadius=4,
           absolute=True, x=16, y=728)
        ongoing["_bindVisibility"] = "recordingActive"
        rail["children"].append(ongoing)
    width = 1104 if wide else 840
    reading = u.col("Leesruimte", width, [u.heading(title, width, 32), *content],
                    h=736, gap=16, x=280, y=96, clip=True, overflow="vertical")
    bottom = u.row("Acties", 1104, footer or [], h=64, gap=12,
                   mainAlign="max", x=280, y=864)
    nodes = [
        header, rail,
        u.b.frame("Scheiding menu en inhoud", 1, 960, fill="line", x=223, y=0),
        u.b.frame("Scheiding vensterbalk", 1440, 1, fill="line", x=0, y=63),
        reading, bottom,
    ]
    if context:
        nodes.append(u.col("Bladmarge", 232, context, gap=16, padding=16,
                           fill="surface", x=1152, y=152))
    return u.b.frame(title, 1440, 960, nodes, fill="bg", clip=True)


def generic(u, key, old):
    reading = copy.deepcopy(u.find(old, "Leesruimte"))
    margin = copy.deepcopy(u.find(old, "Bladmarge"))
    footer = copy.deepcopy(u.find(old, "Acties"))
    content = reading["children"]
    title = content[0].get("text", old["name"])
    if key == "concepten":
        title = "Documenten"
    context = []
    if margin:
        for child in margin.get("children", []):
            if "_link" not in child:  # no second, page-dependent navigation menu
                density(child)
                context.append(child)
        if context:
            context.insert(0, u.heading("Deze sessie", 200, 20))
    for node in content[1:]:
        density(node)
    new = frame(u, key, title, content[1:], footer["children"], context)
    # Contextual document history has one stable entry point in the content toolbar.
    if key.startswith("transcript") and not key.startswith(("transcript-afronden", "transcript-verzenden")):
        u.find(new, "Leesruimte")["children"].insert(1, u.row("Sessiewerkbalk", 840, [
            u.row("Transcript geselecteerd", 160, [u.txt("Transcript", 160, weight=600)], h=44),
            u.link("Documenten", "concepten", 160),
        ], gap=16, h=44))
    return new


def recording(u, key, old):
    manuscript = copy.deepcopy(u.find(old, "Manuscript"))
    source = copy.deepcopy(u.find(old, "Bladmarge"))
    status = copy.deepcopy(u.find(old, "Opname loopt"))
    duration = copy.deepcopy(u.find(old, "24:18"))
    pause = copy.deepcopy(u.find(old, "Pauzeren"))
    stop = copy.deepcopy(u.find(old, "Stoppen en afronden"))
    content = manuscript["children"]
    for node in content:
        density(node)
    source["children"].insert(0, u.heading("Opnamebronnen", 200, 20))
    result = frame(u, key, "Productoverleg", content[1:], [pause, stop], source["children"])
    u.find(result, "Leesruimte")["children"][0] = u.row("Opnametitel", 840, [
        u.heading("Productoverleg", 520, 32), status, duration,
    ], gap=16)
    return result


def session_table(u, key, entries):
    def line(title, date, duration, status, dest, first=False):
        node = u.row("Sessie "+title, 1104, [
            u.txt(title, 432, 16, weight=600),
            u.txt(date, 224, 14, "muted"),
            u.txt(duration, 112, 14, "muted"),
            u.txt(status, 264, 14, "accent"),
        ], h=52, gap=24, padding=[8,0,8,0],
           fill="tint" if first else None)
        node["_link"] = dest
        return node
    header = u.row("Kolomnamen", 1104, [
        u.txt("Opname", 432, 14, "muted"), u.txt("Datum", 224, 14, "muted"),
        u.txt("Duur", 112, 14, "muted"), u.txt("Status", 264, 14, "muted"),
    ], gap=24, h=32)
    controls = u.row("Sessies zoeken en opnemen", 1104, [
        u.field("Zoeken", "Zoek op titel", 840),
        u.action("Nieuwe opname", 240, True, "voorbereiden"),
    ], gap=24)
    rows = u.col("Opnamelijst", 1104, [header, *[
        line(*entry, first=i == 0) for i, entry in enumerate(entries)
    ]], gap=0)
    return frame(u, key, "Sessies", [controls, rows], wide=True)


def document_setup(u, key, old):
    is_api = key.startswith("document-api")
    account = u.find(old, "Veld API-sleutel" if is_api else "Veld Account")
    linked = account is not None
    lang_node = u.find(old, "Veld Uitvoertaal")
    language = lang_node["_instance"]["properties"]["Value"] if lang_node else "Nederlands"
    workflow = "gesprek" if "gesprek" in key else "samenvatting" if "samenvatting" in key else "notulen"
    base = "document-api" if is_api else "document-chatgpt" if linked else "document"
    destinations = [
        base,
        "document-api-gesprek" if is_api else "document-gesprek" if linked else "document-gesprek-ongekoppeld",
        "document-api-samenvatting" if is_api else "document-samenvatting" if linked else "document-samenvatting-ongekoppeld",
    ]
    workflows = []
    old_preview = u.find(old, "Te versturen transcript bekijken")
    preview_dest = old_preview["_link"] if old_preview else (
        "transcript-verzenden-api" if is_api else
        "transcript-verzenden" if linked else "transcript-verzenden-ongekoppeld")
    for i, (name, detail, kind) in enumerate((
        ("Vergadernotulen", "Onderwerpen, besluiten en acties", "notulen"),
        ("Gespreksverslag", "Onderwerpen, bevindingen en afspraken", "gesprek"),
        ("Samenvatting met actiepunten", "Kernpunten en opvolging", "samenvatting"),
    )):
        choice = u.option(name, detail, workflow == kind, destinations[i], w=624)
        choice["props"]["padding"] = 12
        workflows.append(choice)
    left = u.col("Documentinhoud", 624, [
        u.heading("Workflow", 624, 24),
        u.col("Workflow kiezen", 624, workflows, gap=8),
        u.field("Uitvoertaal", language, 624, "document-api-taal" if is_api else "document-taal"),
        u.link("Transcript bekijken", preview_dest, 624),
    ], gap=20)
    tabs = []
    for label, api, dest in (
        ("ChatGPT-abonnement", False, "document-chatgpt" if linked else "document"),
        ("API-sleutel", True, "document-api" if linked else "document-api-ongekoppeld"),
    ):
        tab = u.row("Verbinding "+label, 192, [u.txt(label, 176, 14,
                    "accent" if api == is_api else "muted", weight=600)],
                    h=44, padding=8, gap=0, fill="tint" if api == is_api else None, cornerRadius=4)
        tab["_link"] = dest
        tabs.append(tab)
    provider = [u.heading("AI voor dit document", 400, 24),
                u.row("Koppeling kiezen", 400, tabs, gap=16)]
    if linked and not is_api:
        provider += [
            u.txt("ChatGPT gekoppeld", 400, 14, "success", weight=600),
            u.field("ChatGPT-account", "Werkaccount / ChatGPT Plus", 400),
            u.field("Model uit dit ChatGPT-account", "GPT-5.1", 400, "modellen"),
            u.link("Ander ChatGPT-account", "login", 400),
        ]
    elif linked:
        provider += [
            u.txt("API-sleutel gekoppeld", 400, 14, "success", weight=600),
            u.field("API-verbinding", "Werkproject / •••• 7F2A", 400),
            u.field("Model via deze API-sleutel", "GPT-5.1", 400, "modellen-api"),
            u.txt("Afrekening via OpenAI Platform", 400, 14, "muted"),
            u.link("Andere API-sleutel", "api", 400),
        ]
    else:
        provider += [
            u.txt("Nog geen API-sleutel" if is_api else "Niet aangemeld bij ChatGPT",
                  400, tone="muted"),
        ]
    right = u.col("Actieve AI-koppeling", 448, provider, gap=16, padding=24,
                  fill="surface", stroke=u.b.color("line"), strokeWeight=1, cornerRadius=6)
    old_generate = u.find(old, "Concept genereren")
    dest = old_generate["_link"] if old_generate else "genereren-api" if is_api else "genereren"
    old_footer = u.find(old, "Acties")
    back = old_footer["children"][0].get("_link", "transcript") if old_footer else "transcript"
    footer = [u.action("Terug naar transcript", 248, to=back),
              u.action("Concept genereren" if linked else
                       "API-sleutel toevoegen" if is_api else "Aanmelden met ChatGPT",
                       272, True, dest if linked else "api" if is_api else "login")]
    return frame(u, key, "Document maken", [
        u.txt("Productoverleg / Transcript van 10:58", 1104, 14, "muted"),
        u.row("Documentformulier", 1104, [left, right], gap=32, crossAlign="min"),
    ], footer, wide=True)


def paper(u, kind, selected=False, invalid=False, removed=False):
    english = kind == "engels"
    labels = {
        "notulen": ("Vergadernotulen", "Voortgang", "Besluiten", "Actiepunten"),
        "gesprek": ("Gespreksverslag", "Aanleiding", "Bevindingen", "Afspraken"),
        "samenvatting": ("Samenvatting", "Kernpunten", "Aandachtspunten", "Opvolging"),
        "engels": ("Meeting notes", "Progress", "Decisions", "Action items"),
    }[kind]
    def pt(value, size=14, bold=False, w=400):
        return u.txt(value, w, size, "paperInk", serif=True, weight=600 if bold else 400)
    body = [
        pt("Productoverleg", 24, True),
        u.txt(labels[0]+" / 30 november 2026", 400, 12, "paperMuted"),
        pt(labels[1], 16, True),
        pt("Eighteen interviews have been completed. Six more are scheduled for next week."
           if english else "Achttien interviews zijn afgerond. Voor volgende week staan nog zes interviews gepland."),
        pt(labels[2], 16, True),
        pt("Compare recurring themes to identify where onboarding gets stuck."
           if english else "Terugkerende thema’s vergelijken om knelpunten in de onboarding vast te stellen."),
    ]
    if not removed:
        chart = u.col("Grafiek: interviewplanning", 400, [
            pt("Interview planning" if english else "Interviewplanning", 16, True, 380),
            u.row("Grafiek afgerond", 380, [
                pt("Completed" if english else "Afgerond", 12, w=100),
                u.b.frame("Afgerond 18", 216, 16, fill="paperAccent"), pt("18", 12, w=32),
            ], gap=16),
            u.row("Grafiek gepland", 380, [
                pt("Scheduled" if english else "Gepland", 12, w=100),
                u.b.frame("Gepland", 96 if invalid else 72, 16, fill="paperSecondary"),
                pt("8" if invalid else "6", 12, w=32),
            ], gap=16),
        ], padding=10, gap=8, stroke=u.b.color("accent" if selected else "paperLine"),
                         strokeWeight=2 if selected else 1, cornerRadius=0)
        chart["_link"] = "visualisatie"
        body.append(chart)
    body += [
        pt(labels[3], 16, True),
        pt("Summarise the main findings before the next meeting." if english else
           "Belangrijkste bevindingen uitwerken voor het volgende overleg."),
        u.txt("1", 400, 12, "paperMuted", textAlign="center"),
    ]
    return u.col("Volledige documentpagina", 464, body, h=656, gap=12, padding=32,
                 fill="paper", stroke=u.b.color("paperLine"), strokeWeight=1)


def document_review(u, key, old):
    kind = "gesprek" if "gesprek" in key else "samenvatting" if "samenvatting" in key else "engels" if "engels" in key else "notulen"
    selected = key.startswith("visualisatie")
    invalid = "ongeldig" in key
    removed = "zonder-grafiek" in key
    editing = key.endswith("-bewerken") or key == "concept-bewerken"
    checked = key.endswith("-gecontroleerd")
    enlarged = key.startswith("document-zoom")
    # A full print-layout page in its context, not a loose chart-review route.
    printed = paper(u, kind, selected, invalid, removed)
    if enlarged:
        scale(printed, 1.5)
    zoom = u.row("Zoom document", 200, [u.txt(
        "Leesgrootte" if enlarged else "Pagina passend", 176, 14)],
        h=36, padding=[6,12,6,12], gap=0, fill="surface",
        stroke=u.b.color("line"), strokeWeight=1, cornerRadius=4)
    zoom["_link"] = "concept" if enlarged else "document-zoom"
    preview = u.col("Documentvoorbeeld", 840, [
        u.row("Voorbeeldwerkbalk", 840, [
            u.txt("Pagina 1 van 1", 624, 14, "muted"),
            zoom,
        ], h=36, gap=16),
        u.row("Pagina centreren", 840, [printed], mainAlign="center", gap=0),
    ], gap=8)
    if selected:
        inspector = [
            u.heading("Interviewplanning", 200, 20),
            u.txt("Grafiek in het document", 200, 14, "muted"),
            u.txt("Afgerond    18\nGepland      "+("8" if invalid else "6"), 200, weight=600),
            u.txt("Bron 22:36 / Microfoon", 200, 14, "muted"),
            u.txt("“We hebben nu achttien interviews afgerond. Er staan er nog zes gepland voor volgende week.”",
                  200, 14),
            u.action("Grafiek verwijderen", 200, to="concept-zonder-grafiek"),
            u.link("Selectie sluiten", "concept"),
        ]
        if invalid:
            inspector.insert(2, u.note("Waarde wijkt af", "8 in grafiek; 6 in bron.", "danger", w=200))
        buttons = [u.action("Nieuw concept", 240, True, "document-chatgpt")] if invalid else [
            u.action("Tekst bewerken", to="concept-bewerken"),
            u.action("Concept gecontroleerd", 272, True, "concept-gecontroleerd")]
    else:
        inspector = [
            u.heading("Document", 200, 20),
            u.txt("Gecontroleerd" if checked else "Concept", 200, 14, "success" if checked else "muted", weight=600),
            u.txt("Transcript van 10:58", 200, 14, "muted"),
            u.link("Transcript openen", "transcript"),
            u.link("Documenten", "concepten"),
        ]
        buttons = copy.deepcopy(u.find(old, "Acties")["children"])
    if enlarged:
        inspector = [u.heading("Leesweergave", 200, 20)]
        buttons = [u.action("Terug naar document", 264, to="concept")]
    if "verouderd" in key:
        inspector.insert(1, u.note("Transcript gewijzigd", "Concept gebruikt tekst van 10:58.", w=200))
    result = frame(u, key, "Productoverleg", [preview], buttons, inspector)
    # Title + the preview fill a 740 px scroll viewport without bisecting the page.
    main = u.find(result, "Leesruimte")
    main["height"] = 760
    main["props"]["gap"] = 12
    main["children"][0] = u.heading("Productoverleg", 840, 32)
    if editing:
        editor = copy.deepcopy(u.find(old, "Leesruimte"))
        editor["children"] = editor["children"][1:]
        density(editor)
        reflow(u, editor, 608)
        editor["height"] = 660
        editor["props"].update(x=0, y=0, gap=12, overflow="vertical")
        # Container auto layout owns the editor position.
        editor["props"].pop("x", None)
        editor["props"].pop("y", None)
        result = frame(u, key, "Document bewerken", [
            u.row("Bewerken met documentvoorbeeld", 1104, [editor, printed],
                  gap=32, crossAlign="min"),
        ], copy.deepcopy(u.find(old, "Acties")["children"]), wide=True)
    return result


def revise(u, screens, mode):
    updated = {}
    for key, old in screens.items():
        if u.find(old, "Manuscript"):
            updated[key] = recording(u, key, old)
        elif key.startswith("document") and u.find(old, "Veld Uitvoertaal"):
            updated[key] = document_setup(u, key, old)
        elif key.startswith(("concept", "visualisatie")) and key != "concepten":
            updated[key] = document_review(u, key, old)
        else:
            updated[key] = generic(u, key, old)

    entries = [
        ("Productoverleg", "Vandaag, 10:30", "24:18", "Transcript", "transcript"),
        ("Teamoverleg", "27 nov, 09:00", "08:42", "Herstellen", "herstel"),
    ]
    names = ["Projectoverleg", "Intakegesprek", "Sprintreview", "Klantgesprek",
             "Weekstart", "Onderzoeksoverleg", "Ontwerpsessie", "Retrospective"]
    for i, name in enumerate(names):
        dest = "sessie-"+str(i+1)
        entries.append((name, f"{26-i} nov, 10:00", f"{18+i}:24", "Transcript", dest))
        # Each list row opens its own matching session fixture, not Productoverleg.
        updated[dest] = frame(u, "transcript", name, [
            u.txt(f"{26-i} november 2026 / Nederlands", 840, 14, "muted"),
            u.txt("00:12 / Microfoon", 840, 14, "muted"),
            u.txt("We hebben de voortgang besproken en de belangrijkste vervolgstappen vastgelegd.",
                  840, 20, serif=True),
        ], [u.action("Terug naar sessies", to="sessies")])
        path = u.find(updated[dest], "Paginapad")["children"][0]
        path["text"] = "Sessies / "+name+" / Transcript"
    updated["sessies"] = session_table(u, "sessies", entries)
    updated["sessies-opname"] = session_table(u, "sessies-opname", [
        ("Productoverleg", "Vandaag, 10:30", "24:18", "Opname loopt", "opname"),
        *entries[1:],
    ])
    updated["sessies-na-verwijderen"] = session_table(u, "sessies-na-verwijderen", entries[1:])
    updated["sessies-herstel-verwijderd"] = session_table(u, "sessies-herstel-verwijderd", [
        entries[0], ("Teamoverleg", "27 nov, 09:00", "08:42", "Onvolledig transcript", "herstel-transcript"), *entries[2:]
    ])
    # Initial API selection is a separate, visibly unlinked route.
    api_unlinked = copy.deepcopy(screens["document"])
    updated["document-api-ongekoppeld"] = document_setup(u, "document-api-ongekoppeld", api_unlinked)
    for kind in ("gesprek", "samenvatting", "engels"):
        updated["visualisatie-"+kind] = document_review(u, "visualisatie-"+kind, screens["visualisatie"])
        updated["document-zoom-"+kind] = document_review(u, "document-zoom-"+kind, screens["concept-"+kind])
    updated["document-zoom"] = document_review(u, "document-zoom", screens["concept"])
    for kind in ("notulen", "gesprek", "samenvatting", "engels"):
        suffix = "" if kind == "notulen" else "-"+kind
        key = "document-zoom-zonder-grafiek"+suffix
        updated[key] = document_review(u, key, screens["concept-zonder-grafiek"+suffix])

    updated["accounts"] = frame(u, "accounts", "OpenAI-koppelingen", [
        u.row("ChatGPT-account", 840, [
            u.col("Account", 560, [u.heading("ChatGPT-abonnement", 560, 24),
                                  u.txt("Werkaccount / ChatGPT Plus", 560, 14, "muted")], gap=4),
            u.action("Account beheren", 240, to="account-chatgpt"),
        ], gap=40),
        u.row("API-verbinding", 840, [
            u.col("Sleutel", 560, [u.heading("OpenAI API", 560, 24),
                                  u.txt("Werkproject / •••• 7F2A", 560, 14, "muted")], gap=4),
            u.action("Sleutel beheren", 240, to="account-api"),
        ], gap=40),
    ], [u.action("Terug naar instellingen", 264, to="instellingen")])
    updated["account-chatgpt"] = frame(u, "account-chatgpt", "ChatGPT-account", [
        u.field("Account", "Werkaccount / ChatGPT Plus"),
        u.txt("Gekoppeld", 840, 14, "success"),
    ], [u.action("Terug", to="accounts"),
        u.action("Opnieuw aanmelden", 264, True, "instellingen-login")])
    updated["account-api"] = frame(u, "account-api", "API-sleutel", [
        u.field("API-verbinding", "Werkproject / •••• 7F2A"),
    ], [u.action("Terug", to="accounts"),
        u.action("Sleutel vervangen", 264, True, "instellingen-api")])
    setting_links = {
        "koppelingen":"accounts", "login-browser":"instellingen-login-browser",
        "document-chatgpt":"accounts", "api-controle":"instellingen-api-controle",
        "api":"instellingen-api",
    }
    for key, source in (
        ("instellingen-login", "login"), ("instellingen-login-browser", "login-browser"),
        ("instellingen-login-klaar", "login-klaar"), ("instellingen-api", "api"),
        ("instellingen-api-controle", "api-controle"),
    ):
        updated[key] = generic(u, key, u.transform(screens[source], destinations=setting_links))
    control = u.find(updated["instellingen"], "Veld OpenAI-koppelingen")
    if control:
        control["_link"] = "accounts"
    return updated


def compact(u, tree):
    tree = copy.deepcopy(tree)
    tree["width"], tree["height"] = 1024, 768
    header = u.find(tree, "Navigatie")
    header["width"] = 1024
    header["children"][0]["width"] = 176
    header["children"][1]["width"] = 724
    header["children"][1]["children"][0]["width"] = 724
    header["props"].update(gap=24, padding=[10,16,10,16])
    sidebar = u.find(tree, "Hoofdmenu")
    sidebar["width"], sidebar["height"] = 200, 704
    sidebar["props"]["padding"] = [24,12,24,12]
    for item in sidebar["children"]:
        reflow(u, item, 176)
        if item.get("name") == "Actieve opname":
            item["props"].update(x=12, y=544)
    u.find(tree, "Scheiding menu en inhoud")["props"]["x"] = 199
    u.find(tree, "Scheiding menu en inhoud")["height"] = 768
    u.find(tree, "Scheiding vensterbalk")["width"] = 1024
    main = u.find(tree, "Leesruimte")
    main["props"].update(x=232, y=96, gap=12)
    main["height"] = 568
    # Forms stack without shrinking type or chopping controls in half.
    form = u.find(tree, "Documentformulier")
    if form:
        form["props"].update(layout="vertical", gap=24)
    reflow(u, main, 760)
    footer = u.find(tree, "Acties")
    footer["props"].update(x=232, y=680)
    reflow(u, footer, 760)
    margin = u.find(tree, "Bladmarge")
    if margin:
        tree["children"].remove(margin)
    tree["children"].append(u.b.frame("Scrollpositie", 4, 568, [
        u.b.frame("Scrollgreep", 4, 224, fill="muted")
    ], fill="tint", x=1000, y=96, cornerRadius=2))
    return tree
