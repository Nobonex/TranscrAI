"""Verify exported FigCraft geometry and build review sheets, without changing it."""
import json
import os
import subprocess
import tempfile
from pathlib import Path

from build_directions import CLI

ROOT = Path(__file__).resolve().parent


def main():
    manifest = json.loads((ROOT / "screens.manifest.json").read_text(encoding="utf-8"))
    work = Path(tempfile.mkdtemp(prefix="transcrai-review-",
                                dir=Path(os.environ["LOCALAPPDATA"]) / "Temp" / "opencode"))
    native_path = work / "document.json"
    subprocess.run([str(CLI), "convert", str(ROOT / "transcrai-leesblad.figcraft"),
                    str(native_path), "--no-system-fonts"], check=True,
                   capture_output=True, text=True, encoding="utf-8")
    native = json.loads(native_path.read_text(encoding="utf-8"))
    results = [json.loads(line) for line in (ROOT / "screens.results.jsonl").read_text(encoding="utf-8").splitlines()]
    contexts = [r["result"] for r in results if r["command"] == "inspect.designContext"]
    if any(c.get("truncated") for c in contexts):
        raise SystemExit("Design context is truncated; split the requested scope before verifying.")
    context = {"nodes":[n for c in contexts for n in c["nodes"]]}
    roots = {n["id"]: n for n in context["nodes"]}
    geometry = []
    navigation = []
    for frame in manifest["frames"]:
        root = native["nodes"][str(frame["id"])]
        children = [native["nodes"][str(i)] for i in root.get("children", [])]
        menu = next((n for n in children if n["name"] == "Hoofdmenu"), None)
        if not menu:
            navigation.append({"screen":frame["screen"], "reason":"Missing global menu"})
            continue
        labels = [native["nodes"][str(i)]["name"] for i in menu.get("children", [])
                  if native["nodes"][str(i)]["name"].startswith("Menu ")]
        if labels != ["Menu Sessies", "Menu Nieuwe opname", "Menu Instellingen"]:
            navigation.append({"screen":frame["screen"], "reason":"Inconsistent menu", "labels":labels})
        header = next((n for n in children if n["name"] == "Navigatie"), None)
        def check_header(node):
            if node["name"] == "Thema wisselen":
                return
            if node.get("interactions"):
                navigation.append({"screen":frame["screen"], "reason":"Unexpected header action", "node":node["name"]})
            for child in node.get("children", []):
                check_header(native["nodes"][str(child)])
        if header:
            check_header(header)
        else:
            navigation.append({"screen":frame["screen"], "reason":"Missing header"})

    def walk(node, path):
        bounds = node.get("derived", {}).get("absoluteBounds")
        n = native["nodes"].get(str(node["id"]), {})
        for child in node.get("children", []):
            c = child.get("derived", {}).get("absoluteBounds")
            if bounds and c:
                horizontal = c["x"] < bounds["x"]-3 or c["x"]+c["width"] > bounds["x"]+bounds["width"]+3
                vertical = c["y"] < bounds["y"]-3 or c["y"]+c["height"] > bounds["y"]+bounds["height"]+3
                if horizontal or (vertical and n.get("overflow") not in ("vertical", "both")):
                    geometry.append({"path": path+"/"+child["name"],
                                     "horizontal": horizontal, "vertical": vertical,
                                     "parent": bounds, "child": c})
            walk(child, path+"/"+child["name"])
    for frame in manifest["frames"]:
        walk(roots[frame["id"]], frame["theme"]+"/"+frame["screen"])
    intentional_scroll, unresolved = [], []
    for r in results:
        if r["command"] != "design.audit":
            continue
        for finding in r["result"].get("findings", []):
            n = native["nodes"].get(str(finding["node"]), {})
            if finding["rule"] == "layout.clipped" and n.get("overflow") in ("vertical", "both"):
                intentional_scroll.append(finding)
            else:
                unresolved.append(finding)
    unchecked = [u for r in results if r["command"] == "design.audit"
                 for u in r["result"].get("unchecked", [])]
    missing = next(r["result"]["families"] for r in results if r["command"] == "text.missingFonts")
    broken = []
    clicks = 0
    def check_action(action, source):
        dest = action.get("dest")
        if dest and str(dest) not in native["nodes"]:
            broken.append({"source": source, "dest": dest})
        for block in action.get("blocks", []):
            for child in block.get("actions", []):
                check_action(child, source)
    for n in native["nodes"].values():
        for interaction in n.get("interactions", []):
            clicks += 1
            for action in interaction.get("actions", [interaction.get("action", {})]):
                check_action(action, n["id"])
        if n.get("type") == "page":
            for flow in n.get("flows", []):
                start = native["nodes"].get(str(flow["start"]))
                if not start or start.get("parent") != n["id"]:
                    broken.append({"flow":flow["name"], "page":n["id"], "start":flow["start"],
                                   "reason":"Flow start is not a frame of its page"})
    subprocess.run(["powershell", "-NoProfile", "-File", str(ROOT / "review_sheets.ps1"),
                    "-OutputDirectory", str(work)], check=True, capture_output=True,
                   text=True, encoding="utf-8")
    sheets = json.loads((work / "sheets.json").read_text(encoding="utf-8-sig"))
    report = {
        "screens": len(manifest["frames"]),
        "missing_fonts": missing,
        "geometry_findings": geometry,
        "navigation_findings": navigation,
        "unresolved_audit_findings": unresolved,
        "intentional_scroll_notes": intentional_scroll,
        "unchecked_audit_rules": unchecked,
        "prototype_interactions": clicks,
        "broken_prototype_targets": broken,
        "review_sheets": sheets,
        "native_copy": str(native_path),
        "limitations": [
            "Predetermined prototype states; no recording, authentication, AI, export or free-form text editing.",
            "Geometry/font/audit checks are not a screen-reader or native Windows keyboard test.",
            "Compact layouts cover four core screens at 1024x768; not every state or arbitrary width.",
        ],
    }
    (ROOT / "verification.json").write_text(json.dumps(report, ensure_ascii=False, indent=2), encoding="utf-8")
    print(json.dumps({
        "screens": report["screens"], "missing_fonts": missing,
        "geometry_findings": len(geometry), "navigation_findings": len(navigation),
        "unresolved_audit_findings": len(unresolved),
        "intentional_scroll_notes": len(intentional_scroll), "unchecked_rules": unchecked,
        "prototype_interactions": clicks, "broken_targets": broken, "review_sheets": sheets,
    }, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
