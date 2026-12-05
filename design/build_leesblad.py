"""Revised C anchor, with real Light/Dark FigCraft variable modes.

Reuses the original editable C layout. No application frontend is generated.
"""
import json
import subprocess
from pathlib import Path

import build_directions as base


ROOT = Path(__file__).resolve().parent
TARGET = ROOT / "transcrai-leesblad.figcraft"
COLLECTION = "Leesblad"
DARK = dict(
    bg="#211B21", surface="#2D242D", ink="#F3E7EE", muted="#C5AAB9",
    accent="#ECA2C3", action="#E6A0C2", onAction="#321F2A",
    tint="#452F3E", line="#927B88", dark="#181318",
)


def find(tree, name):
    if tree.get("name") == name:
        return tree
    for child in tree.get("children", []):
        found = find(child, name)
        if found is not None:
            return found
    return None


def result_ref(step, tree, name, path=""):
    """Resolve node.create's returned nested ids without assuming numeric ids."""
    if tree.get("name") == name:
        return {"$step": step["$step"], "field": path + "id"}
    for index, child in enumerate(tree.get("children", [])):
        found = result_ref(step, child, name, path + f"children/{index}/")
        if found is not None:
            return found
    return None


def revised_c(mode):
    tree = base.direction_c()
    tree["name"] = f"C — Leesblad / {mode}"
    tree["x"] = 0 if mode == "Light" else 1568
    margin = find(tree, "Bladmarge")
    margin["children"] = [
        child for child in margin["children"]
        if child["name"] not in (
            "Lokale transcriptie", "Je audio blijft tijdelijk op dit apparaat."
        )
    ]
    header = find(tree, "Leesbladnavigatie")
    # Reserve the far-right 44 px for the theme control without shifting transport.
    header["props"]["gap"] = 16
    header["props"]["padding"] = [20, 32, 20, 32]
    icon = {
        "type": "vector", "name": "Maan" if mode == "Light" else "Zon",
        "x": 10, "y": 10, "width": 24, "height": 24,
        "path": (
            "M20.2 15.4 A8.8 8.8 0 0 1 8.6 3.8 "
            "A8.8 8.8 0 1 0 20.2 15.4 Z"
            if mode == "Light" else
            "M16 12 A4 4 0 1 1 8 12 A4 4 0 1 1 16 12 Z "
            "M12 2 L12 4 M12 20 L12 22 M2 12 L4 12 M20 12 L22 12 "
            "M4.93 4.93 L6.34 6.34 M17.66 17.66 L19.07 19.07 "
            "M4.93 19.07 L6.34 17.66 M17.66 6.34 L19.07 4.93"
        ),
        "props": {
            "fill": "none", "stroke": base.color("ink"),
            "strokeWeight": 1.75, "strokeCap": "round", "strokeJoin": "round",
        },
    }
    theme_button = base.frame("Thema wisselen", 44, 44, [icon], cornerRadius=6)
    header["children"].append(theme_button)
    footer = find(tree, "Leesbladbediening")
    footer["children"] = [base.button("Stoppen en afronden", 272, True)]
    footer["props"]["mainAlign"] = "max"
    provisional = find(tree, "Voorlopige transcriptie")
    provisional["children"][-1]["props"]["fontFamily"] = "Caladea"
    return tree


def main():
    if TARGET.exists():
        raise SystemExit("Bestaand FigCraft-bestand niet automatisch overschrijven.")
    base.CURRENT = "C"
    base.COMMANDS.clear()
    base.cmd("file.new", name="TranscrAI — Leesblad, licht en donker")
    page = base.cmd("page.add", name="C — Leesblad, aangepast")
    base.cmd("variable.createCollection", name=COLLECTION, modes=["Light", "Dark"])
    base.TOKENS["C"] = {}
    light = {**base.PALETTES["C"], "line": "#9E7C8D"}
    for name in light:
        base.TOKENS["C"][name] = base.cmd(
            "variable.create", collection=COLLECTION, name=f"color/{name}",
            type="color", values={"Light": light[name], "Dark": DARK[name]}
        )
    frames, themes, trees = {}, {}, {}
    for mode in ("Light", "Dark"):
        trees[mode] = revised_c(mode)
        frames[mode] = base.cmd("node.create", **trees[mode])
        base.cmd("variable.setMode", ids=[frames[mode]], collection=COLLECTION, mode=mode)
        themes[mode] = result_ref(frames[mode], trees[mode], "Thema wisselen")
    for mode, other in (("Light", "Dark"), ("Dark", "Light")):
        base.cmd("proto.interaction.add", id=themes[mode], trigger={"type": "onClick"},
                 action={"type": "navigate", "dest": frames[other]},
                 transition={"type": "instant"})
        base.cmd("node.get", id=frames[mode])
        base.cmd("file.export", ids=[frames[mode]], format="png", scale=1,
                 path=str(ROOT / f"leesblad-{mode.lower()}.png"))
    base.cmd("proto.flow.add", start=frames["Light"], name="Leesblad — thema's")
    base.cmd("page.setOpening", id=page)
    base.cmd("page.setBackground", color="#777078")
    base.cmd("view.zoomFit")
    base.cmd("text.missingFonts")
    base.cmd("design.audit", scope="document", preset="accessibility")
    script = ROOT / "leesblad.commands.json"
    script.write_text(json.dumps(base.COMMANDS, ensure_ascii=False, indent=2), encoding="utf-8")
    result = subprocess.run(
        [str(base.CLI), "run", str(script), "--no-system-fonts",
         "--out", str(TARGET), "--strict"],
        capture_output=True, text=True, encoding="utf-8"
    )
    (ROOT / "leesblad.results.jsonl").write_text(result.stdout, encoding="utf-8")
    if result.stderr:
        print(result.stderr)
    lines = result.stdout.splitlines()
    for line in lines:
        item = json.loads(line)
        if not item.get("ok") or item["command"] in (
            "file.export", "text.missingFonts", "design.audit", "proto.interaction.add"
        ):
            print(line)
    if result.returncode:
        raise SystemExit(result.returncode)
    for mode, ref in frames.items():
        print(mode, json.loads(lines[ref["$step"]])["result"]["id"])
    print(TARGET)


if __name__ == "__main__":
    main()
