"""Static UI inventory; not a visual or live Revit test."""
from pathlib import Path
import re
root=Path(__file__).resolve().parents[2]
rows=[]
legacy=[]
for f in sorted((root/"src").rglob("*.cs")):
    p=f.relative_to(root).as_posix()
    c=f.read_text(encoding="utf-8-sig")
    if re.search(r"RegisterDockablePane\s*\(|GetDockablePane\s*\(|IDockablePaneProvider",c):
        legacy.append(p)
    windows=bool(re.search(r":\s*(?:System\.Windows\.Forms\.)?Form\b|new\s+(?:System\.Windows\.Forms\.)?Form\s*[{(]|:\s*(?:System\.Windows\.)?Window\b|new\s+(?:System\.Windows\.)?Window\s*[{(]|new\s+FluentDialog\s*\(",c))
    if windows:
        style=", ".join(sorted(set(re.findall(r"(?:FluentTheme|TkSkin|WindowLayout|UiFit)\.(?:Apply|Attach)|FluentDialog",c)))) or "manual review"
        rows.append((p,style))
report=["# UI source inventory","", "Source-level detection only; visual/DPI/host acceptance remains manual.","","| File | Theme entry point detected |","|---|---|"]
report.extend("| "+p+" | "+s+" |" for p,s in rows)
report.extend(["","Native pane registrations/providers: "+str(len(legacy)),*legacy])
out=root/"ui-audit.md"
out.write_text("\n".join(report)+"\n",encoding="utf-8")
print("Dialog source files:",len(rows),"; native pane references:",len(legacy))
if legacy: raise SystemExit("Native pane implementation remains")
