"""Writes docs/translations.md: every UI string and ghost line side by side (EN, JA, zh-Hant, zh-Hans),
so a native speaker can review them. Run: python3 tools/export-translations.py"""
import json, re, pathlib

root = pathlib.Path(__file__).resolve().parent.parent
cs = (root / "src/MaiFigure/Strings.cs").read_text(encoding="utf-8")
S = r'"((?:[^"\\]|\\.)*)"'

def unesc(s):
    s = re.sub(r"\\u([0-9A-Fa-f]{4})", lambda m: chr(int(m.group(1), 16)), s)
    s = s.replace('\\"', '"').replace("\\n", "<br>").replace("\\\\", "\\")
    return s.replace("|", "\\|")

def jload(p):
    return json.loads(re.sub(r"^\s*//.*$", "", p.read_text(encoding="utf-8"), flags=re.M))

out = ["# MaiFigure translations for review", "",
       "Columns: **EN** English · **JA** Japanese · **zh-TW** Traditional Chinese (`zh-Hant`) · **zh-CN** Simplified Chinese (`zh-Hans`).",
       "Source files: UI strings in `src/MaiFigure/Strings.cs`; the ghost's lines in `assets/defaults/lines*.json`.",
       "Mark anything that sounds wrong and send it back; fixes go into those files.", ""]

out += ["## 1. App interface (settings window, tray menu, bubbles)", "", "| # | EN | JA | zh-TW | zh-CN |", "|---|---|---|---|---|"]
table = cs[cs.index("Table = new()"):]
rows = re.findall(r'\[' + S + r'\] = new\[\]\s*\{\s*' + S + r',\s*' + S + r',\s*' + S + r',?\s*\}', table, re.S)
for i, r in enumerate(rows, 1):
    out.append(f"| {i} | " + " | ".join(unesc(x) for x in r) + " |")

out += ["", "## 2. Built-in reminders (name, then lines)", "", "| EN | JA | zh-TW | zh-CN |", "|---|---|---|---|"]
for block in re.findall(r'\["\w+"\] = new\[\]\s*\{(.*?)\n        \},', cs[cs.index("DefaultReminders"):cs.index("LocalizeReminders")], re.S):
    variants = re.findall(r'\(' + S + r', new\[\] \{(.*?)\}\)', block, re.S)
    out.append("| " + " | ".join(f"**{unesc(n)}**" for n, _ in variants) + " |")
    lines = [re.findall(S, l) for _, l in variants]
    for j in range(max(map(len, lines))):
        out.append("| " + " | ".join(unesc(l[j]) if j < len(l) else "" for l in lines) + " |")

langs = [jload(root / f"assets/defaults/{f}") for f in ["lines.json", "lines.ja.json", "lines.zh-Hant.json", "lines.zh-Hans.json"]]
out += ["", "## 3. What the ghost says", "", "| When | EN | JA | zh-TW | zh-CN |", "|---|---|---|---|---|"]
for key, val in langs[0].items():
    if isinstance(val, list) and val and isinstance(val[0], str):
        for j in range(len(val)):
            out.append(f"| {key} {j+1} | " + " | ".join(unesc(l[key][j]) if j < len(l.get(key, [])) else "" for l in langs) + " |")
for a, game in enumerate(langs[0].get("games", [])):
    for j in range(len(game["lines"])):
        out.append(f"| game: {game['game']} | " + " | ".join(unesc(l["games"][a]["lines"][j]) for l in langs) + " |")
for a, app in enumerate(langs[0]["apps"]):
    tag = "app: " + ", ".join(app["match"][:2])
    for j in range(len(app["lines"])):
        out.append(f"| {tag} | " + " | ".join(unesc(l["apps"][a]["lines"][j]) for l in langs) + " |")

(root / "docs/translations.md").write_text("\n".join(out) + "\n", encoding="utf-8")
print(len(rows), "UI strings")
