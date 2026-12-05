"""Reproduce the editable anchor designs with the installed FigCraft CLI.

Only design nodes, variables and screenshot exports are generated; no app UI code.
"""
import json
import math
import subprocess
from pathlib import Path

ROOT = Path(__file__).resolve().parent
CLI = Path(r"C:\Program Files\ArtCraft\FigCraft\figcraft-cli.exe")
COMMANDS = []
TOKENS = {}
CURRENT = ""
FRAMES = {}


def cmd(command, **params):
    index = len(COMMANDS)
    COMMANDS.append({"command": command, "params": params})
    return {"$step": index}


def color(token):
    return {"$var": TOKENS[CURRENT][token]}


def frame(name, w, h=None, children=None, fill=None, layout=None, **props):
    p = {"fill": color(fill) if fill else "none", "clip": False}
    if layout:
        p.update(layout=layout, gap=16, crossAlign="min")
    p.update(props)
    n = {"type": "frame", "name": name, "width": w, "props": p}
    if h is None:
        p["sizingV"] = "hug"
    else:
        n["height"] = h
    if children is not None:
        n["children"] = children
    return n


def text(value, w, size=16, tone="ink", font=None, weight=400, **props):
    font = font or FONTS[CURRENT][1]
    return {"type": "text", "name": value.split("\n")[0][:65], "text": value, "width": w,
            "props": {"fontFamily": font, "fontWeight": weight, "fontSize": size,
                      "fill": color(tone), "lineHeight": "150%", "textAutoResize": "height",
                      **props}}


def title(value, w, size=32, tone="ink"):
    return text(value, w, size, tone, FONTS[CURRENT][0], 600, lineHeight="125%")


def row(name, w, children, h=None, **props):
    return frame(name, w, h, children, layout="horizontal", crossAlign="center", **props)


def col(name, w, children, h=None, **props):
    return frame(name, w, h, children, layout="vertical", **props)


def dot(tone="accent", size=8):
    return {"type": "ellipse", "name": "Actieve opname", "width": size, "height": size,
            "props": {"fill": color(tone)}}


def badge(label, w, fill="tint", tone="accent"):
    return row(label, w, [dot(tone), text(label, w-44, 14, tone, weight=600)],
               h=32, padding=[4, 12, 4, 12], gap=8, fill=fill, cornerRadius=4)


def button(label, w, primary=False):
    return row(label, w, [text(label, w-32, 16, "onAction" if primary else "ink",
                              weight=600, textAlign="center")],
               h=48, padding=[12, 16, 12, 16], fill="action" if primary else "surface",
               cornerRadius=6, stroke=color("action" if primary else "line"), strokeWeight=1)


def bars(w, h=32, tone="accent"):
    nodes = []
    count = int(w // 8)
    for i in range(count):
        bh = 4 + round((0.3 + abs(math.sin(i * 0.79) * math.cos(i * 0.17))) * (h-8))
        bh = min(h, bh)
        nodes.append({"type": "rectangle", "name": f"Audio-amplitude {i+1}",
                      "x": i*8, "y": (h-bh)/2, "width": 4, "height": bh,
                      "props": {"fill": color(tone), "cornerRadius": 2}})
    return frame("Eigen audiogolf", w, h, nodes)


def source(label, device, w, compact=False):
    return col(label, w, [
        row(label+" status", w, [dot(), text(label, w-24, 16, weight=600)], gap=8),
        text(device, w, 14, "muted"),
        bars(w, 24 if compact else 40),
    ], gap=8)


PASSAGES = [
    ("22:36", "Microfoon",
     "We hebben nu achttien interviews afgerond. Er staan er nog zes gepland voor volgende week."),
    ("23:02", "Systeemgeluid",
     "Laten we de terugkerende onderwerpen eerst naast elkaar zetten. Dan zien we waar de onboarding vastloopt."),
    ("23:41", "Microfoon",
     "Afgesproken. Ik werk de belangrijkste bevindingen uit en neem de verbeterpunten mee naar het volgende overleg."),
]
LIVE = "Voor de eerste versie richten we ons op de stappen waar deelnemers het vaakst afhaken."


def passage(time, channel, content, w, size=20):
    return col(f"Transcript {time}", w, [
        row("Tijd en bron", w, [text(time, 64, 14, "muted"),
                              text(channel, w-80, 14, "muted")], gap=16),
        text(content, w, size),
    ], gap=8)


def provisional(w, size=20):
    return col("Voorlopige transcriptie", w, [
        badge("Voorlopige tekst", 172),
        text(LIVE, w, size, "ink"),
    ], gap=12)


def shell_header(w=1440):
    return row("Vensterbalk", w, [title("TranscrAI", w-248, 20),
               text("Windows-app  /  Lokaal", 200, 14, "muted")],
               h=56, fill="surface", padding=[12, 24, 12, 24], gap=0)


FONTS = {
    "A": ("Nunito Sans", "Carlito"),
    "B": ("Montserrat", "Lato"),
    "C": ("Caladea", "Open Sans"),
    "D": ("Poppins", "BIZ UDPGothic"),
}
PALETTES = {
    "A": dict(bg="#F1F5FB", surface="#FFFFFF", ink="#172C46", muted="#52677D",
              accent="#235BD6", action="#235BD6", onAction="#FFFFFF",
              tint="#E7EFFD", line="#CAD7E7", dark="#172C46"),
    "B": dict(bg="#10262D", surface="#19353D", ink="#EDF6F7", muted="#B7CCD0",
              accent="#77D6DE", action="#F1C86B", onAction="#162B30",
              tint="#24474F", line="#4F727B", dark="#0C2026"),
    "C": dict(bg="#FAF7F9", surface="#FFFFFF", ink="#402535", muted="#735A67",
              accent="#972D5D", action="#972D5D", onAction="#FFFFFF",
              tint="#F3E5ED", line="#D8C6D0", dark="#402535"),
    "D": dict(bg="#EFF5F1", surface="#FFFFFF", ink="#1E4234", muted="#506D60",
              accent="#245940", action="#E6B756", onAction="#173A2D",
              tint="#DDECE2", line="#B7CDBF", dark="#1E4234"),
}


def direction_a():
    nav = col("Sessienavigatie", 224, [
        title("Werkruimte", 176, 20),
        button("Nieuwe opname", 176),
        text("Vandaag", 176, 14, "muted"),
        col("Actieve sessie", 176, [
            text("Productoverleg", 144, 16, weight=600),
            text("Opname loopt", 144, 14, "accent"),
        ], fill="tint", padding=16, gap=4, cornerRadius=6),
        text("Klantgesprek", 176, 16),
        text("Gisteren  /  Transcript", 176, 14, "muted"),
        text("Instellingen", 176, 16),
    ], h=808, padding=[24, 24, 24, 24], gap=24, fill="surface")
    transcript = col("Transcriptwerkvlak", 760, [
        row("Sessie en status", 696, [title("Productoverleg", 468, 32),
            badge("Opname loopt", 180)], gap=48),
        text("30 november 2026  /  Nederlands", 696, 16, "muted"),
        row("Lokale status", 696, [text("Live transcript", 416, 20, weight=600),
            text("Verwerkt op dit apparaat", 264, 14, "muted")], gap=16),
        *[passage(*p, 696, size=22) for p in PASSAGES],
        provisional(696, 22),
        text("Nieuwste tekst in beeld", 696, 14, "muted"),
    ], h=808, padding=32, gap=24, fill="surface")
    sources = col("Bronnenpaneel", 344, [
        title("Je audiobronnen", 296, 20),
        source("Microfoon", "Headsetmicrofoon", 296),
        source("Systeemgeluid", "Hoofdtelefoon", 296),
        col("Bewaarinstelling", 296, [
            text("Audio lokaal bewaren: uit", 296, 16, weight=600),
            text("Alleen tijdelijk voor transcriptie.\nNa afronden wordt de audio verwijderd.", 296, 16, "muted"),
        ], gap=12),
        text("Er wordt niets naar OpenAI verstuurd.", 296, 16, "muted"),
    ], h=808, padding=24, gap=40, fill="surface")
    footer = row("Vaste opnamebediening", 1440, [
        badge("Opname loopt", 180), title("24:18", 160, 32),
        text("Stoppen rondt eerst je transcript af.", 396, 16, "muted"),
        button("Pauzeren", 160), button("Stoppen en afronden", 240, True)
    ], h=80, padding=[16, 24, 16, 24], gap=24, fill="surface")
    return col("A - Werkbank", 1440, [
        shell_header(),
        row("Werkbank", 1440, [nav, transcript, sources], h=808, gap=24),
        footer,
    ], h=960, gap=8, fill="bg")


def direction_b():
    deck = col("Opnameregie", 416, [
        title("Productoverleg", 352, 32),
        text("30 november 2026", 352, 16, "muted"),
        badge("Opname loopt", 180),
        title("24:18", 352, 48),
        text("Nederlands  /  Lokaal model", 352, 16, "muted"),
        source("Microfoon", "Headsetmicrofoon", 352),
        source("Systeemgeluid", "Hoofdtelefoon", 352),
        button("Pauzeren", 352),
        button("Stoppen en afronden", 352, True),
        text("Audio bewaren: uit\nTijdelijke opname tot transcript gereed is.", 352, 16, "muted"),
    ], h=856, fill="dark", padding=32, gap=24)
    transcript = col("Leesmonitor", 944, [
        row("Transcriptmonitor", 864, [
            title("Gesprek in tekst", 584, 32),
            text("Alleen op dit apparaat", 264, 16, "accent"),
        ], gap=16),
        text("Microfoon en systeemgeluid worden samen vastgelegd.", 864, 16, "muted"),
        *[passage(*p, 808, size=24) for p in PASSAGES],
        col("Binnenkomende tekst", 864, [
            row("Live tekstlabel", 800, [dot(), text("Voorlopige tekst", 776, 16, "accent")], gap=8),
            text(LIVE, 800, 24),
        ], fill="surface", padding=32, gap=16),
        text("Stoppen verstuurt geen tekst naar OpenAI.", 864, 16, "muted"),
    ], h=856, padding=[32, 40, 32, 40], gap=32)
    return col("B - Regie", 1440, [
        shell_header(),
        row("Regietafel", 1440, [deck, transcript], h=856, gap=40),
        row("Voetstatus", 1440, [text("Opname  /  Productoverleg", 696, 14, "muted"),
            text("Transcript wordt lokaal opgeslagen", 648, 14, "muted", textAlign="right")],
            h=48, padding=[12, 32, 12, 32], gap=32),
    ], h=960, fill="bg", gap=0)


def direction_c():
    header = row("Leesbladnavigatie", 1440, [
        title("TranscrAI", 240, 24),
        text("Sessies   /   Productoverleg", 552, 16, "muted"),
        badge("Opname loopt", 180),
        title("24:18", 104, 24),
        button("Pauzeren", 176),
    ], h=88, padding=[20, 32, 20, 32], gap=24)
    margin = col("Bladmarge", 232, [
        text("Nederlands", 200, 16, weight=600),
        text("Lokale transcriptie", 200, 16, "muted"),
        source("Microfoon", "Headsetmicrofoon", 200, True),
        source("Systeemgeluid", "Hoofdtelefoon", 200, True),
        text("Audio bewaren: uit", 200, 16, weight=600),
        text("Je audio blijft tijdelijk op dit apparaat.", 200, 16, "muted"),
    ], padding=[8, 16, 8, 16], gap=32)
    reading = col("Manuscript", 904, [
        title("Productoverleg", 840, 40),
        text("30 november 2026   /   Live transcript", 840, 16, "muted"),
        *[col("Passage "+p[0], 840, [
            text(p[0]+"  /  "+p[1], 840, 14, "muted"),
            text(p[2], 840, 24, font="Caladea", lineHeight="150%"),
        ], gap=8) for p in PASSAGES],
        provisional(840, 24),
    ], h=696, padding=[0, 32, 0, 32], gap=24)
    footer = row("Leesbladbediening", 1168, [
        col("Privacy bij afronden", 672, [
            text("Op dit apparaat. Niet in de cloud.", 672, 16, weight=600),
            text("Na stoppen kun je de tekst controleren.", 672, 16, "muted"),
        ], gap=4),
        button("Stoppen en afronden", 272, True),
        text("24:18", 128, 20, "muted", textAlign="right")
    ], h=96, padding=[24, 0, 24, 0], gap=48)
    return col("C - Leesblad", 1440, [
        header,
        frame("Leesruimte", 1440, 744, [
            row("Blad en marge", 1168, [margin, reading], h=696, gap=32, x=136, y=32),
        ]),
        frame("Voetruimte", 1440, 128, [{**footer, "x":136, "y":16}]),
    ], h=960, fill="bg", gap=0)


def direction_d():
    stage = row("Fasen", 1376, [
        col("Huidige fase", 432, [
            text("Nu", 432, 14, "accent", weight=600),
            title("Opnemen", 432, 24),
        ], gap=0),
        col("Volgende fase", 432, [
            text("Na afronden", 432, 14, "muted"),
            title("Tekst controleren", 432, 24, "muted"),
        ], gap=0),
        col("Laatste fase", 432, [
            text("Daarna", 432, 14, "muted"),
            title("Document maken", 432, 24, "muted"),
        ], gap=0),
    ], gap=40)
    source_strip = row("Bronstrook", 1376, [
        source("Microfoon", "Headsetmicrofoon", 360, True),
        source("Systeemgeluid", "Hoofdtelefoon", 360, True),
        col("Opnamekeuzes", 560, [
            text("Nederlands   /   Lokaal model", 560, 16, weight=600),
            text("Audio bewaren: uit. Alleen tijdelijk voor transcriptie.", 560, 16, "muted"),
        ], gap=12)
    ], gap=48, h=128, padding=[16,0,16,0])
    transcript = col("Doorlopende tekst", 1376, [
        row("Sessiekop", 1312, [title("Productoverleg", 952, 32),
            badge("Opname loopt", 180), title("24:18", 132, 32)], gap=24),
        text("30 november 2026  /  Live transcript", 1312, 16, "muted"),
        row("Eerste passage", 1312, [text("22:36\nMicrofoon", 184, 14, "muted"),
            text(PASSAGES[0][2], 1080, 20)], gap=48),
        row("Tweede passage", 1312, [text("23:02\nSysteemgeluid", 184, 14, "muted"),
            text(PASSAGES[1][2], 1080, 20)], gap=48),
        row("Derde passage", 1312, [text("23:41\nMicrofoon", 184, 14, "muted"),
            text(PASSAGES[2][2], 1080, 20)], gap=48),
        row("Voorlopige passage", 1312, [
            text("Nu\nVoorlopige tekst", 184, 14, "accent", weight=600),
            text(LIVE, 1080, 20),
        ], gap=48),
    ], h=512, padding=32, fill="surface", gap=16, cornerRadius=12)
    transport = row("Voortgangsbediening", 1376, [
        col("Lokale status", 864, [
            text("Je gesprek blijft op dit apparaat.", 864, 16, weight=600),
            text("Stop de opname om je transcript te controleren.", 864, 16, "muted"),
        ], gap=4),
        button("Pauzeren", 184), button("Stoppen en afronden", 280, True),
    ], h=80, gap=24)
    return col("D - Traject", 1440, [
        shell_header(),
        col("Werkstations", 1440, [
            stage, transcript, source_strip, transport
        ], h=904, padding=[24, 32, 24, 32], gap=24)
    ], h=960, fill="bg", gap=0)


BUILDERS = {"A":direction_a, "B":direction_b, "C":direction_c, "D":direction_d}


def main():
    global CURRENT
    cmd("file.new", name="TranscrAI - vier ontwerprichtingen")
    for letter, name in [("A","Werkbank"),("B","Regie"),("C","Leesblad"),("D","Traject")]:
        CURRENT = letter
        page = cmd("page.add", name=f"Richting {letter} - {name}")
        cmd("variable.createCollection", name=f"Dir {letter}", modes=["Default"])
        TOKENS[letter] = {}
        for token, value in PALETTES[letter].items():
            TOKENS[letter][token] = cmd("variable.create", collection=f"Dir {letter}",
                                      name=f"color/{token}", type="color", value=value)
        tree = BUILDERS[letter]()
        FRAMES[letter] = cmd("node.create", **tree)
        cmd("node.get", id=FRAMES[letter])
        cmd("file.export", ids=[FRAMES[letter]], format="png", scale=1,
            path=str(ROOT / f"richting-{letter.lower()}.png"))
        cmd("page.setBackground", color="#C9CFD5")
        if letter == "A":
            cmd("page.setOpening", id=page)
    cmd("text.missingFonts")
    cmd("design.audit", scope="document", preset="accessibility")
    cmd("page.select", index=1)
    cmd("view.zoomFit")
    target = ROOT / "transcrai-richtingen.figcraft"
    if target.exists():
        raise SystemExit("Bestaand FigCraft-bestand niet automatisch overschrijven.")
    script = ROOT / "directions.commands.json"
    script.write_text(json.dumps(COMMANDS,ensure_ascii=False,indent=2),encoding="utf-8")
    result = subprocess.run([str(CLI),"run",str(script),"--no-system-fonts",
                             "--out",str(target),"--strict"],
                            capture_output=True,text=True,encoding="utf-8")
    (ROOT / "directions.results.jsonl").write_text(result.stdout,encoding="utf-8")
    if result.stderr:
        print(result.stderr)
    for line in result.stdout.splitlines():
        row_data = json.loads(line)
        if not row_data.get("ok") or row_data["command"] in (
                "file.export","text.missingFonts","design.audit"):
            print(line)
    if result.returncode:
        raise SystemExit(result.returncode)
    for letter, ref in FRAMES.items():
        entry = json.loads(result.stdout.splitlines()[ref["$step"]])
        print(letter, entry["result"]["id"])


if __name__ == "__main__":
    main()
