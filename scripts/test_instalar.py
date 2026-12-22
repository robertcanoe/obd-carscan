# SPDX-License-Identifier: GPL-3.0-or-later
"""Tests for packaging/linux/instalar.sh:  python3 -m unittest discover -s scripts

The script runs for real in a temporary home folder. The programs that would change the system (sudo, udevadm, usermod) or
describe it (id, getent, pgrep) are replaced by fakes that write down how they were called.
"""

import os
import shutil
import stat
import subprocess
import tempfile
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
LINUX = ROOT / "packaging/linux"
RESTART = "reinicia el ordenador antes de usar el cable"

FAKES = {
    # Runs what it is given, except for the rule, which goes to a folder of the test.
    "sudo": r'''
echo "sudo $*" >> "$LLAMADAS"
case "$1" in
    install) mkdir -p "$REGLAS"; cp "$4" "$REGLAS/" ;;
    *) "$@" ;;
esac''',
    "udevadm": r'''echo "udevadm $*" >> "$LLAMADAS"''',
    "usermod": r'''echo "usermod $*" >> "$LLAMADAS"''',
    "getent": r'''[ "$SIN_DIALOUT" = 1 ] && exit 2; echo "dialout:x:20:"''',
    # «id -nG user» is what the system has granted and «id -nG», what this session knows.
    "id": r'''
case "$*" in
    -u) echo "$UID_FALSO" ;;
    -un) echo prueba ;;
    -nG) echo "$GRUPOS_SESION" ;;
    "-nG prueba") echo "$GRUPOS_CONCEDIDOS" ;;
esac''',
    "pgrep": r'''[ -n "$PID_ABIERTO" ] && echo "$PID_ABIERTO"; exit 0''',
    # The rule of the machine that runs the tests must not matter.
    "cmp": r'''exec /usr/bin/cmp -s "$2" "$REGLAS/99-kdcan.rules"''',
}


@unittest.skipUnless(os.name == "posix" and shutil.which("bash"), "needs bash")
class InstallerTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        root = Path(tmp.name)
        self.home = root / "home"
        self.home.mkdir()
        self.package = root / "paquete"
        self.calls = root / "llamadas"
        self.rules = root / "reglas"
        self.make_package("uno")
        fakes = root / "bin"
        fakes.mkdir()
        for name, body in FAKES.items():
            self.executable(fakes / name, body)
        self.environment = {
            "HOME": str(self.home), "PATH": f"{fakes}:/usr/bin:/bin", "LLAMADAS": str(self.calls), "REGLAS": str(self.rules),
            "UID_FALSO": "1000", "GRUPOS_CONCEDIDOS": "prueba adm", "GRUPOS_SESION": "prueba adm", "PID_ABIERTO": "",
            "SIN_DIALOUT": "0",
        }
        self.program = self.home / ".local/lib/obd-carscan"
        self.data = self.home / ".local/share/obd-carscan"

    @staticmethod
    def executable(path, body):
        path.write_text(f"#!/bin/bash\n{body}\n", encoding="utf-8")
        path.chmod(path.stat().st_mode | stat.S_IXUSR)

    def make_package(self, content):
        app = self.package / "app"
        shutil.rmtree(app, ignore_errors=True)
        app.mkdir(parents=True)
        self.executable(app / "obd-carscan", f"echo {content}")
        (app / f"solo-{content}").touch()
        for name in ("instalar.sh", "99-kdcan.rules"):
            shutil.copy(LINUX / name, self.package)

    def run_installer(self, *arguments, **changes):
        self.calls.write_text("", encoding="utf-8")
        done = subprocess.run(["bash", str(self.package / "instalar.sh"), *arguments], env=self.environment | changes,
                              capture_output=True, encoding="utf-8", stdin=subprocess.DEVNULL, timeout=30)
        return done.returncode, done.stdout + done.stderr, self.calls.read_text(encoding="utf-8")

    def installed(self):
        return subprocess.run([str(self.home / ".local/bin/obd-carscan")], capture_output=True, encoding="utf-8").stdout.strip()

    def test_first_time_grants_the_permission_and_asks_for_a_restart(self):
        code, output, calls = self.run_installer()

        self.assertEqual(code, 0, output)
        self.assertEqual(self.installed(), "uno")
        self.assertIn("usermod -aG dialout prueba", calls)
        self.assertIn(RESTART, output)
        self.assertNotIn("Cierra la sesión", output)
        self.assertIn("Exec=", (self.home / ".local/share/applications/obd-carscan.desktop").read_text(encoding="utf-8"))

    def test_the_rule_also_reaches_a_cable_that_was_already_plugged_in(self):
        calls = self.run_installer()[2]

        self.assertTrue((self.rules / "99-kdcan.rules").exists())
        self.assertLess(calls.index("udevadm control --reload"), calls.index("udevadm trigger --action=add"))

    def test_with_the_permission_in_use_there_is_nothing_to_restart(self):
        code, output, calls = self.run_installer(GRUPOS_CONCEDIDOS="prueba dialout", GRUPOS_SESION="prueba dialout")

        self.assertEqual(code, 0, output)
        self.assertNotIn("usermod", calls)
        self.assertNotIn(RESTART, output)

    def test_a_permission_granted_after_the_session_started_still_needs_the_restart(self):
        output, calls = self.run_installer(GRUPOS_CONCEDIDOS="prueba dialout", GRUPOS_SESION="prueba")[1:]

        self.assertNotIn("usermod", calls)
        self.assertIn(RESTART, output)

    def test_updating_replaces_the_program_and_keeps_the_data(self):
        self.run_installer()
        self.data.mkdir(parents=True)
        (self.data / "obd-carscan.sqlite").write_text("mis datos", encoding="utf-8")
        self.make_package("dos")

        code, output, calls = self.run_installer(GRUPOS_CONCEDIDOS="prueba dialout", GRUPOS_SESION="prueba dialout")

        self.assertEqual(code, 0, output)
        self.assertEqual(self.installed(), "dos")
        self.assertFalse((self.program / "solo-uno").exists())
        self.assertFalse(Path(f"{self.program}.nuevo").exists())
        self.assertEqual((self.data / "obd-carscan.sqlite").read_text(encoding="utf-8"), "mis datos")
        self.assertEqual(calls, "", "Con la regla y el permiso ya puestos no hace falta la contraseña.")

    def test_a_copy_that_fails_leaves_the_installed_version_working(self):
        self.run_installer()
        self.make_package("dos")
        self.executable(self.package.parent / "bin/cp", "exit 1")

        self.assertNotEqual(self.run_installer()[0], 0)
        self.assertEqual(self.installed(), "uno")

    def test_it_refuses_to_update_or_remove_while_the_program_is_open(self):
        self.run_installer()
        self.make_package("dos")
        # A copy of bash that waits: the coreutils of recent Ubuntu versions are one program that needs its own name.
        shutil.copy(shutil.which("bash"), self.program / "abierto")
        running = subprocess.Popen([str(self.program / "abierto"), "-c", "read -r"], stdin=subprocess.PIPE)
        self.addCleanup(running.communicate)
        self.addCleanup(running.kill)

        for arguments in ([], ["--quitar"]):
            self.assertIsNone(running.poll(), "The fake program must still be open.")
            code, output, _ = self.run_installer(*arguments, PID_ABIERTO=str(running.pid))
            self.assertEqual(code, 1, output)
            self.assertIn("está abierto", output)
            self.assertEqual(self.installed(), "uno")

    def test_another_copy_that_is_open_does_not_matter(self):
        code, output, _ = self.run_installer(PID_ABIERTO=str(os.getpid()))
        self.assertEqual(code, 0, output)

    def test_removing_keeps_the_data(self):
        self.run_installer()
        self.data.mkdir(parents=True)
        (self.data / "obd-carscan.sqlite").touch()

        code, output, _ = self.run_installer("--quitar")

        self.assertEqual(code, 0, output)
        self.assertFalse(self.program.exists())
        self.assertFalse((self.home / ".local/bin/obd-carscan").is_symlink())
        self.assertTrue((self.data / "obd-carscan.sqlite").exists())

    def test_it_does_not_run_as_root_or_without_the_program(self):
        self.assertEqual(self.run_installer(UID_FALSO="0")[0], 1)
        shutil.rmtree(self.package / "app")
        code, output, _ = self.run_installer()
        self.assertEqual(code, 1)
        self.assertIn("No encuentro app/obd-carscan", output)

    def test_a_system_without_the_group_is_told_what_to_do(self):
        code, output, calls = self.run_installer(SIN_DIALOUT="1")
        self.assertEqual(code, 0, output)
        self.assertNotIn("usermod", calls)
        self.assertIn("no tiene el grupo dialout", output)


if __name__ == "__main__":
    unittest.main()
