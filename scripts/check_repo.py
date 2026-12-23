#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Repository hygiene checks run by CI (and by hand before pushing).

Fails when a tracked file
  * is source code stored as base64 instead of code,
  * is a BMW diagnosis file or a database (.prg, .grp, .sqlite...),
  * is the local roadmap document, or
  * contains a BMW chassis number (VIN), as text or as hex bytes.

Standard library only:  python3 scripts/check_repo.py [root]
"""

from __future__ import annotations

import base64
import binascii
import re
import subprocess
import sys
from pathlib import Path

FORBIDDEN_SUFFIXES = (
    ".prg", ".grp", ".sqlite", ".sqlite3", ".sqlite.gz", ".db",
    ".trc", ".trace", ".pcap", ".pcapng",
)

FORBIDDEN_PATHS = {"docs/ROADMAP.md"}

# Title of the local roadmap, split so that this file does not match itself.
ROADMAP_TITLE = "# Hoja de ruta: BMW " + "Diagnostic WebApp"

SOURCE_SUFFIXES = {
    ".py", ".ts", ".tsx", ".js", ".jsx", ".mjs", ".cjs", ".cs", ".csproj",
    ".slnx", ".props", ".css", ".html", ".json", ".yml", ".yaml", ".toml",
    ".sh", ".md", ".sql",
}

# BMW, BMW M, BMW i, Alpina-built and US/China BMW manufacturer codes, plus Mini.
_WMI = r"(?:WBA|WBS|WBX|WBY|4US|5UX|5UM|5YM|LBV|X4X|WMW)"
_VIN_CHAR = r"[A-HJ-NPR-Z0-9]"
VIN_RE = re.compile(
    rf"(?<![A-Za-z0-9]){_WMI}{_VIN_CHAR}{{10}}[0-9]{{4}}(?![A-Za-z0-9])"
)
VIN_BYTES_RE = re.compile(VIN_RE.pattern.replace("A-Za-z0-9", "A-Z0-9").encode())

# Runs of hex bytes such as "57 42 41 ..." or "0x57, 0x42, ..." or "574241...".
HEX_SEPARATED_RE = re.compile(r"(?:(?:0x)?[0-9A-Fa-f]{2}[\s,;:\-]+){16,}(?:0x)?[0-9A-Fa-f]{2}")
HEX_COMPACT_RE = re.compile(r"(?<![0-9A-Za-z])(?:[0-9A-Fa-f]{2}){17,}(?![0-9A-Za-z])")

BASE64_RE = re.compile(r"^[A-Za-z0-9+/\r\n]+={0,2}$")


def tracked_files(root: Path) -> list[str]:
    out = subprocess.run(
        ["git", "ls-files", "-z"], cwd=root, check=True, capture_output=True
    ).stdout
    return [p for p in out.decode("utf-8", "surrogateescape").split("\0") if p]


def is_base64_source(path: str, data: bytes) -> bool:
    if Path(path).suffix.lower() not in SOURCE_SUFFIXES:
        return False
    text = data.decode("utf-8", "replace").strip()
    if len(text) < 80 or len(text.splitlines()) > 3 or not BASE64_RE.match(text):
        return False
    try:
        decoded = base64.b64decode("".join(text.split()), validate=True)
    except (binascii.Error, ValueError):
        return False
    try:
        plain = decoded.decode("utf-8")
    except UnicodeDecodeError:
        return False
    printable = sum(c.isprintable() or c in "\r\n\t" for c in plain)
    return printable > 0.95 * max(1, len(plain))


def hex_runs(text: str):
    for match in HEX_SEPARATED_RE.finditer(text):
        yield bytes(int(t[-2:], 16) for t in re.split(r"[\s,;:\-]+", match.group()) if t)
    for match in HEX_COMPACT_RE.finditer(text):
        run = match.group()
        yield bytes.fromhex(run[: len(run) // 2 * 2])


def find_vin(path: str, data: bytes) -> str | None:
    if VIN_RE.search(path):
        return "in the file name"
    if VIN_BYTES_RE.search(data):
        return "as text"
    text = data.decode("latin-1")
    if any(VIN_BYTES_RE.search(run) for run in hex_runs(text)):
        return "as hex bytes"
    return None


def check(root: Path) -> list[str]:
    problems: list[str] = []
    for path in tracked_files(root):
        lower = path.lower()
        if path in FORBIDDEN_PATHS:
            problems.append(f"{path}: this document must stay local")
            continue
        if lower.endswith(FORBIDDEN_SUFFIXES):
            problems.append(f"{path}: BMW files, databases and traces do not belong here")
            continue
        file = root / path
        if not file.is_file():
            continue
        data = file.read_bytes()
        if ROADMAP_TITLE.encode("utf-8") in data:
            problems.append(f"{path}: contains the local roadmap document")
        if is_base64_source(path, data):
            problems.append(f"{path}: source file stored as base64")
        where = find_vin(path, data)
        if where:
            problems.append(f"{path}: contains a chassis number ({where})")
    return problems


def main() -> int:
    root = Path(sys.argv[1] if len(sys.argv) > 1 else ".").resolve()
    problems = check(root)
    for problem in problems:
        print(f"ERROR {problem}")
    if not problems:
        print("Repository checks passed.")
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main())
