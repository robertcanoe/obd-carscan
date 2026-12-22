# SPDX-License-Identifier: GPL-3.0-or-later
"""Tests for check_repo.py:  python3 -m unittest discover -s scripts

Chassis numbers are assembled at run time so that this file passes the check.
"""

import base64
import subprocess
import tempfile
import unittest
from pathlib import Path

import check_repo

FAKE_VIN = "WBA" + "ABCD1234" + "XY" + "9876"


class CheckRepoTest(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        subprocess.run(["git", "init", "-q"], cwd=self.root, check=True)

    def add(self, name, content):
        path = self.root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_bytes(content if isinstance(content, bytes) else content.encode())
        subprocess.run(["git", "add", "-f", name], cwd=self.root, check=True)

    def problems(self):
        return check_repo.check(self.root)

    def test_clean_tree(self):
        self.add("src/app.py", "print('hello')\n")
        self.assertEqual(self.problems(), [])

    def test_base64_source(self):
        code = "import asyncio\n\nfrom fastapi import FastAPI\n\napp = FastAPI()\n" * 4
        self.add("main.py", base64.b64encode(code.encode()))
        self.assertTrue(any("base64" in p for p in self.problems()))

    def test_long_single_line_code_is_not_base64(self):
        self.add("data.json", '{"items": [' + ", ".join(["1"] * 100) + "]}")
        self.assertEqual(self.problems(), [])

    def test_bmw_files_and_databases(self):
        for name in ("Ecu/x.prg", "Ecu/D_MOTOR.GRP", "bmw.sqlite", "bmw.sqlite.gz"):
            self.add(name, b"x")
        self.assertEqual(len(self.problems()), 4)

    def test_roadmap_by_path_and_by_content(self):
        self.add("docs/ROADMAP.md", "anything")
        self.add("copy.md", check_repo.ROADMAP_TITLE + "\n")
        self.assertEqual(len(self.problems()), 2)

    def test_vin_as_text(self):
        self.add("notes.txt", f"chassis {FAKE_VIN}.\n")
        self.assertTrue(any("chassis number (as text)" in p for p in self.problems()))

    def test_vin_as_hex_bytes(self):
        spaced = " ".join(f"{b:02X}" for b in FAKE_VIN.encode())
        arrays = ", ".join(f"0x{b:02x}" for b in FAKE_VIN.encode())
        compact = FAKE_VIN.encode().hex()
        for i, text in enumerate((spaced, arrays, compact)):
            self.add(f"trace{i}.log.txt", f"62 10 10: {text}\n")
        self.assertEqual(sum("hex bytes" in p for p in self.problems()), 3)

    def test_placeholder_vin_is_allowed(self):
        # Real chassis numbers never use I, O or Q, so the test data may.
        self.add("fixture.cs", 'const string Vin = "VINDEPRUEBA000001";\n')
        self.assertEqual(self.problems(), [])


if __name__ == "__main__":
    unittest.main()
