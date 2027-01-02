#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Installable packages: the service with its own .NET runtime and the built interface (T-701).

    python3 scripts/package.py                      # Linux and Windows, in artifacts/
    python3 scripts/package.py linux-x64 --smoke    # build the Linux one and start it

Building needs the .NET SDK, Node and pnpm; running a package needs none of them.
Standard library only.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import queue
import re
import shutil
import socket
import subprocess
import sys
import tarfile
import tempfile
import threading
import time
import urllib.request
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
from typing import NamedTuple

ROOT = Path(__file__).resolve().parent.parent
SERVICE = ROOT / "service/src/Service"
SYSTEMS = {"linux-x64": "linux", "win-x64": "windows"}
DOCUMENTS = ("LICENSE", "NOTICE", "docs/MANUAL.md", "docs/PRIMERA_CONEXION.md",
             "docs/PRIMERA_CONEXION_SKODA.md", "docs/SOLO_LECTURA.md", "docs/VERIFICACION.md",
             "docs/DATOS.md", "docs/DECISIONES.md", "docs/ESCRITURAS.md")
STANDARD_LICENCES = ("MIT", "Apache-2.0")
EXECUTABLES = {"obd-carscan", "createdump", "instalar.sh"}


class Component(NamedTuple):
    title: str
    licence: str
    copyright: str
    text: str


def version() -> str:
    props = (ROOT / "service/Directory.Build.props").read_text(encoding="utf-8")
    return re.search(r"<Version>([^<]+)</Version>", props).group(1)


def tool(name: str) -> str:
    path = shutil.which(name)
    if path is None:
        sys.exit(f"'{name}' is not on the PATH.")
    return path


def run(*command: str, cwd: Path = ROOT) -> None:
    print("+", " ".join(command), flush=True)
    subprocess.run(command, cwd=cwd, check=True)


def build_interface() -> None:
    pnpm = tool("pnpm")
    run(pnpm, "install", "--frozen-lockfile", cwd=ROOT / "frontend")
    run(pnpm, "build", cwd=ROOT / "frontend")


def publish(rid: str, app: Path) -> None:
    run(tool("dotnet"), "publish", str(SERVICE), "--configuration", "Release", "--runtime", rid,
        "--self-contained", "true", "--output", str(app),
        "-p:DebugType=None", "-p:DebugSymbols=false", "-p:OpenApiGenerateDocuments=false")


def read(path: Path) -> str:
    return path.read_text(encoding="utf-8-sig", errors="replace")


def assets() -> dict:
    """What NuGet restored for the last publish."""
    return json.loads(read(SERVICE / "obj/project.assets.json"))


def package_folder(restored: dict, relative: str) -> Path:
    return next(folder for root in restored["packageFolders"] if (folder := Path(root) / relative).is_dir())


def nuget_components(rid: str) -> list[Component]:
    """The NuGet packages that put files in the application."""
    restored = assets()
    components = []
    for key, library in sorted(restored["targets"][f"net10.0/{rid}"].items(), key=lambda item: item[0].lower()):
        deployed = [f for kind in ("runtime", "native") for f in library.get(kind, {}) if not f.endswith("/_._")]
        if library.get("type") != "package" or not deployed:
            continue
        folder = package_folder(restored, restored["libraries"][key]["path"])
        metadata = ET.parse(next(folder.glob("*.nuspec"))).getroot().find("{*}metadata")
        declared = metadata.find("{*}license")
        text = "\n".join(read(f) for f in sorted(folder.glob("LICENSE*")) if f.is_file())
        if declared is None:
            licence = metadata.findtext("{*}licenseUrl", "unknown")
        elif declared.get("type") == "file":
            licence = "see below"
            text = read(folder / declared.text)
        else:
            licence = declared.text
        owner = metadata.findtext("{*}copyright") or metadata.findtext("{*}authors") or ""
        components.append(Component(key.replace("/", " "), licence, owner, text))
    return components


def npm_components() -> list[Component]:
    """What the built interface bundles."""
    listed = subprocess.run([tool("pnpm"), "licenses", "list", "--prod", "--json"], cwd=ROOT / "frontend",
                            check=True, capture_output=True, encoding="utf-8").stdout
    components = []
    for licence, packages in json.loads(listed).items():
        for package in packages:
            folder = Path(package["paths"][0])
            text = "\n".join(read(f) for f in sorted(folder.glob("LICEN*")) if f.is_file())
            title = f"{package['name']} {', '.join(package['versions'])}"
            components.append(Component(title, licence, package.get("author", ""), text))
    return sorted(components, key=lambda c: c.title)


def runtime_notices(rid: str) -> list[tuple[str, str]]:
    """The licence and third-party notices that come inside the .NET runtime packs."""
    restored = assets()
    notices = []
    for dependency in restored["project"]["frameworks"]["net10.0"].get("downloadDependencies", []):
        name = dependency["name"]
        if not name.endswith(f".Runtime.{rid}"):
            continue
        number = dependency["version"].strip("[]").split(",")[0]
        folder = package_folder(restored, f"{name.lower()}/{number}")
        files = sorted(f for f in folder.iterdir() if re.match(r"(?i)(license|third.?party.?notices)", f.name))
        if not files:
            sys.exit(f"No licence inside {folder}.")
        notices += [(f"{name} {number}: {f.name}", read(f)) for f in files]
    if not notices:
        sys.exit(f"No runtime pack found for {rid}.")
    return notices


def licences(rid: str) -> str:
    components = nuget_components(rid) + npm_components()
    missing = [c.title for c in components if not c.text and c.licence not in STANDARD_LICENCES]
    if missing:
        sys.exit(f"No licence text for: {', '.join(missing)}")
    parts = [
        "Componentes de terceros de este paquete\n=======================================",
        "El programa se distribuye bajo GPL-3.0-or-later (LICENSE). NOTICE cita EdiabasLib y la interfaz.",
    ]
    for component in components:
        head = f"{component.title}\n  Licencia: {component.licence}"
        if component.copyright:
            head += f"\n  {component.copyright}"
        parts.append(f"{head}\n\n{component.text.strip()}" if component.text else head)
    for licence in STANDARD_LICENCES:
        if any(c.licence == licence for c in components):
            standard = read(ROOT / f"packaging/licenses/{licence}.txt")
            parts.append(f"Texto de la licencia {licence}\n------------------------------\n\n{standard.strip()}")
    parts += [f"{title}\n{'-' * len(title)}\n\n{text.strip()}" for title, text in runtime_notices(rid)]
    return "\n\n\n".join(parts) + "\n"


def tar_permissions(info: tarfile.TarInfo) -> tarfile.TarInfo:
    info.uid = info.gid = 0
    info.uname = info.gname = ""
    info.mode = 0o755 if info.isdir() or Path(info.name).name in EXECUTABLES else 0o644
    return info


def archive(folder: Path, rid: str) -> Path:
    if rid.startswith("win"):
        target = folder.parent / f"{folder.name}.zip"
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED) as bundle:
            for path in sorted(folder.rglob("*")):
                if path.is_file():
                    bundle.write(path, path.relative_to(folder.parent))
    else:
        target = folder.parent / f"{folder.name}.tar.gz"
        with tarfile.open(target, "w:gz") as bundle:
            bundle.add(folder, arcname=folder.name, filter=tar_permissions)
    return target


def package(rid: str, output: Path) -> Path:
    folder = output / f"obd-carscan-{version()}-{rid}"
    shutil.rmtree(folder, ignore_errors=True)
    publish(rid, folder / "app")
    shutil.copytree(ROOT / "packaging" / SYSTEMS[rid], folder, dirs_exist_ok=True)
    for document in DOCUMENTS:
        shutil.copyfile(ROOT / document, folder / Path(document).name)
    (folder / "LICENCIAS-DE-TERCEROS.txt").write_text(licences(rid), encoding="utf-8")
    return folder


def wait_for_address(process: subprocess.Popen, seconds: float) -> str:
    lines: queue.Queue = queue.Queue()

    def forward() -> None:
        for line in process.stdout:
            lines.put(line)
        lines.put(None)

    threading.Thread(target=forward, daemon=True).start()
    seen: list[str] = []
    deadline = time.monotonic() + seconds
    while True:
        try:
            line = lines.get(timeout=max(0.0, deadline - time.monotonic()))
        except queue.Empty:
            sys.exit("The service did not start:\n" + "".join(seen))
        if line is None:
            sys.exit("The service ended:\n" + "".join(seen))
        seen.append(line)
        if match := re.search(r"http://\S+#k=\S+", line):
            return match.group(0)


def smoke(app: Path, rid: str) -> None:
    """Starts the packaged program in an empty folder and asks it for the interface and its state."""
    config = json.loads(read(app / "obd-carscan.runtimeconfig.json"))
    if "includedFrameworks" not in config["runtimeOptions"]:
        sys.exit("The package does not carry its own .NET.")
    executable = app.resolve() / ("obd-carscan.exe" if rid.startswith("win") else "obd-carscan")
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    local = urllib.request.build_opener(urllib.request.ProxyHandler({}))

    def fetch(url: str, headers: dict[str, str] | None = None) -> str:
        with local.open(urllib.request.Request(url, headers=headers or {}), timeout=30) as response:
            return response.read().decode("utf-8")

    with tempfile.TemporaryDirectory(ignore_cleanup_errors=True) as data:
        process = subprocess.Popen(
            [str(executable), "--simulate", "--no-browser", "--port", str(port), "--data", data],
            cwd=data, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, encoding="utf-8", errors="replace")
        try:
            base, key = wait_for_address(process, 60).split("#k=")
            script = re.search(r'src="/(assets/[^"]+\.js)"', fetch(base))
            if script is None:
                sys.exit("The interface is not in the package.")
            fetch(base + script.group(1))
            state = json.loads(fetch(base + "api/session", {"X-Session-Key": key}))
            if state["version"] != version():
                sys.exit(f"The program says it is version {state['version']}, not {version()}.")
            if state["readOnly"] is not True:
                sys.exit("The packaged program does not say that it is read-only.")
        finally:
            process.terminate()
            process.wait(timeout=30)
    print(f"Smoke test of {rid}: the packaged program serves the interface and its API.")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("targets", nargs="*", help=f"{', '.join(SYSTEMS)} (default: all)")
    parser.add_argument("--smoke", action="store_true", help="start the package for this system and check it")
    parser.add_argument("--output", type=Path, default=ROOT / "artifacts")
    parser.add_argument("--skip-interface", action="store_true", help="use the interface already built in wwwroot")
    options = parser.parse_args()
    targets = options.targets or list(SYSTEMS)
    if unknown := [t for t in targets if t not in SYSTEMS]:
        parser.error(f"unknown target: {', '.join(unknown)}")

    if not options.skip_interface:
        build_interface()
    output = options.output.resolve()
    output.mkdir(parents=True, exist_ok=True)
    host = "win-x64" if sys.platform == "win32" else "linux-x64"
    sums = []
    for rid in targets:
        folder = package(rid, output)
        if options.smoke and rid == host:
            smoke(folder / "app", rid)
        bundle = archive(folder, rid)
        sums.append(f"{hashlib.sha256(bundle.read_bytes()).hexdigest()}  {bundle.name}\n")
        print(f"{bundle} ({bundle.stat().st_size / 1e6:.1f} MB)")
    (output / "SHA256SUMS").write_text("".join(sums), encoding="utf-8")


if __name__ == "__main__":
    main()
