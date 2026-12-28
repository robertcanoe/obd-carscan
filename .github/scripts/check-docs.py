#!/usr/bin/env python3
"""Comprueba que en la documentación no hay enlaces ni imágenes rotos dentro del repositorio, ni capturas que
no use nadie. No sale a internet: de las direcciones externas solo mira las que apuntan a este repositorio.
"""
import re
import subprocess
import sys
import unicodedata
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
REPOSITORY = "https://github.com/robertcanoe/obd-carscan/blob/main/"
IMAGES = ROOT / "docs/capturas"


def anchor(heading):
    """Ancla que GitHub le pone a un título: minúsculas, sin puntuación y con guiones."""
    text = re.sub(r"\[([^\]]*)\]\([^)]*\)", r"\1", heading).strip().lower()
    kept = [c for c in text if c in "-_ " or unicodedata.category(c)[0] in "LN" or unicodedata.category(c) == "Mn"]
    return "".join(kept).replace(" ", "-")


def without_blocks(text):
    return re.sub(r"^( *)```.*?^\1```", "", text, flags=re.DOTALL | re.MULTILINE)


def without_code(text):
    return re.sub(r"`[^`\n]*`", "", without_blocks(text))


listed = subprocess.run(["git", "ls-files", "-z", "--cached", "--others", "--exclude-standard", "*.md"],
                        cwd=ROOT, check=True, capture_output=True, encoding="utf-8").stdout
pages = sorted(ROOT / name for name in listed.split("\0") if name and "/vendor/" not in name and (ROOT / name).exists())
anchors = {
    page: {anchor(h) for h in re.findall(r"^#{1,6} (.+)$", without_blocks(page.read_text(encoding="utf-8")), re.MULTILINE)}
    for page in pages
}
problems, used = [], set()

for page in pages:
    text = without_code(page.read_text(encoding="utf-8"))
    targets = re.findall(r"\]\(([^)\s]+)\)", text) + re.findall(r'(?:src|srcset|href)="([^"]+)"', text)
    for target in targets:
        base = page.parent
        if target.startswith(REPOSITORY):
            base, target = ROOT, target.removeprefix(REPOSITORY)
        elif re.match(r"[a-z]+:", target):
            continue
        name, _, fragment = target.partition("#")
        file = (base / name).resolve() if name else page
        if not file.exists():
            problems.append(f"{page.relative_to(ROOT)}: no existe {target}")
        elif fragment and fragment not in anchors.get(file, {fragment}):
            problems.append(f"{page.relative_to(ROOT)}: no hay ningún apartado #{fragment} en {file.name}")
        used.add(file)

problems += [f"{image.relative_to(ROOT)}: no la usa ninguna página" for image in sorted(IMAGES.iterdir()) if image not in used]
for problem in problems:
    print(f"::error::{problem}")
if problems:
    sys.exit(1)
print(f"{len(pages)} páginas, {len(used)} destinos: ningún enlace ni imagen rotos")
