"""Adds new interface text from the .axaml views to Localization/en.json, keeping every existing number.
Run after adding labels; then translate the new numbers in the other language files (missing ones show in English)."""
import glob, html, json, re, sys
root = sys.argv[1] if len(sys.argv) > 1 else "src/RaceForge.Studio"
path = f"{root}/Localization/en.json"
en = json.load(open(path, encoding="utf-8"))
known = set(en.values())
attrs = r'\b(Text|Content|Header|Watermark|ToolTip\.Tip|PlaceholderText|Title)="([^"{][^"]*)"'
added = 0
for view in sorted(glob.glob(f"{root}/**/*.axaml", recursive=True)):
    for match in re.finditer(attrs, open(view, encoding="utf-8").read()):
        text = html.unescape(match.group(2))
        if re.search("[A-Za-z]{2}", text) and text not in known:
            en[str(max(map(int, en)) + 1)] = text
            known.add(text)
            added += 1
json.dump(en, open(path, "w", encoding="utf-8"), ensure_ascii=False, indent=0)
print(f"{added} new string(s); {len(en)} in all")
