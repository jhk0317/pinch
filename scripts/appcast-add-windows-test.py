#!/usr/bin/env python3
"""Checks scripts/appcast-add-windows.py on the 0.4.4 feed generate_appcast wrote (testdata/appcast/mac-only.xml).
testdata/appcast/with-windows.xml is the script's output for ARGS; Pinch.Core.Tests reads it as the Windows app.

    python3 scripts/appcast-add-windows-test.py
"""
import base64
import os
import shutil
import subprocess
import sys
import tempfile
import unittest
import xml.etree.ElementTree as ET

REPO = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPT = os.path.join(REPO, "scripts", "appcast-add-windows.py")
MAC_ONLY = os.path.join(REPO, "testdata", "appcast", "mac-only.xml")
WITH_WINDOWS = os.path.join(REPO, "testdata", "appcast", "with-windows.xml")
SPARKLE = "http://www.andymatuschak.org/xml-namespaces/sparkle"
URL = "https://github.com/jhk0317/pinch/releases/download/v0.4.4/Pinch-0.4.4-setup.exe"
SIGNATURE = base64.b64encode(bytes(range(64))).decode()
ARGS = ["0.4.4", URL, "41234567", SIGNATURE, "Sun, 06 Dec 2026 17:51:26 +0000"]


def read(path):
    with open(path, "rb") as f:
        return f.read()


class AddWindowsItem(unittest.TestCase):
    def setUp(self):
        self.dir = tempfile.mkdtemp()
        self.feed = os.path.join(self.dir, "appcast.xml")
        shutil.copyfile(MAC_ONLY, self.feed)

    def tearDown(self):
        shutil.rmtree(self.dir)

    def run_script(self, *args):
        return subprocess.run([sys.executable, SCRIPT, self.feed, *args], capture_output=True, text=True)

    def test_reproduces_the_checked_in_output(self):
        self.assertEqual(self.run_script(*ARGS).returncode, 0)
        self.assertEqual(read(self.feed), read(WITH_WINDOWS))

    def test_the_mac_item_is_first_and_unchanged(self):
        self.run_script(*ARGS)
        before, after = read(MAC_ONLY), read(self.feed)
        head = before[:before.rindex(b"\n", 0, before.index(b"</channel>")) + 1]
        self.assertTrue(after.startswith(head))
        self.assertTrue(after.endswith(before[len(head):]))
        self.assertLess(after.index(b"Pinch-0.4.4.dmg"), after.index(b'sparkle:os="windows"'))

    def test_namespaces_and_the_windows_item(self):
        self.run_script(*ARGS)
        text = read(self.feed).decode("utf-8")
        self.assertIn(f'<rss xmlns:sparkle="{SPARKLE}" version="2.0">', text)
        self.assertEqual(text.count("xmlns:"), 1)
        items = ET.fromstring(text.encode("utf-8")).findall("channel/item")
        self.assertEqual(len(items), 2)
        mac, windows = items
        self.assertIsNone(mac.find("enclosure").get(f"{{{SPARKLE}}}os"))
        self.assertEqual(mac.findtext(f"{{{SPARKLE}}}version"), "0.4.4")
        enclosure = windows.find("enclosure")
        self.assertEqual(enclosure.get(f"{{{SPARKLE}}}os"), "windows")
        self.assertEqual(enclosure.get(f"{{{SPARKLE}}}edSignature"), SIGNATURE)
        self.assertEqual(enclosure.get("url"), URL)
        self.assertEqual(enclosure.get("length"), "41234567")
        self.assertEqual(enclosure.get("type"), "application/octet-stream")
        self.assertEqual(windows.findtext(f"{{{SPARKLE}}}version"), "0.4.4")
        self.assertEqual(windows.findtext(f"{{{SPARKLE}}}shortVersionString"), "0.4.4")
        self.assertEqual(windows.findtext("pubDate"), ARGS[4])

    def refuses(self, *args):
        result = self.run_script(*args)
        self.assertNotEqual(result.returncode, 0, result.stdout)
        self.assertEqual(read(self.feed), read(MAC_ONLY))

    def test_refuses_what_windows_would_pass_over(self):
        self.refuses("0.4.4", URL.replace("https:", "http:"), *ARGS[2:])
        self.refuses("not a version", *ARGS[1:])
        self.refuses(*ARGS[:2], "0", *ARGS[3:])
        self.refuses(*ARGS[:3], base64.b64encode(bytes(63)).decode(), ARGS[4])
        self.refuses(*ARGS[:3], "not base64!", ARGS[4])
        self.refuses(*ARGS[:4], " ")

    def test_refuses_a_second_windows_item(self):
        shutil.copyfile(WITH_WINDOWS, self.feed)
        result = self.run_script(*ARGS)
        self.assertNotEqual(result.returncode, 0)
        self.assertEqual(read(self.feed), read(WITH_WINDOWS))

    def test_refuses_a_feed_that_isnt_one(self):
        with open(self.feed, "wb") as f:
            f.write(b"<html><body>Not Found</body></html>\n")
        self.assertNotEqual(self.run_script(*ARGS).returncode, 0)


if __name__ == "__main__":
    unittest.main()
