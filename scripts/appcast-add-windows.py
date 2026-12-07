#!/usr/bin/env python3
"""Adds the Windows installer's <item> to the feed generate_appcast wrote (Windows spec §5.8).

    scripts/appcast-add-windows.py FEED VERSION URL LENGTH SIGNATURE PUBDATE

The item goes in as text right before </channel>, after the macOS item, so everything generate_appcast wrote stays
byte for byte as it was (the Mac's Sparkle reads it; it skips an enclosure with sparkle:os="windows"). The feed's own
signature (the sparkle-signatures comment after </rss>) is then stale: scripts/appcast.sh signs the feed again with
sign_update. Refuses anything Pinch for Windows would pass over (UpdateFeed.PickWindowsItem): a version it can't
compare, a download that isn't https, a signature that isn't 64 bytes of base64, a feed that already has a Windows
item. Python 3 standard library only.
"""
import base64
import binascii
import os
import re
import sys
import tempfile
import xml.etree.ElementTree as ET
from xml.sax.saxutils import escape, quoteattr

SPARKLE = "http://www.andymatuschak.org/xml-namespaces/sparkle"
VERSION = re.compile(r"^[0-9][0-9A-Za-z.+-]{0,31}$")


def fail(message):
    print(f"appcast-add-windows: {message}", file=sys.stderr)
    sys.exit(1)


def windows_item(indent, step, version, url, length, signature, pub_date):
    inner = indent + step
    return (
        f"{indent}<item>\n"
        f"{inner}<title>{escape(version)}</title>\n"
        f"{inner}<pubDate>{escape(pub_date)}</pubDate>\n"
        f"{inner}<sparkle:version>{escape(version)}</sparkle:version>\n"
        f"{inner}<sparkle:shortVersionString>{escape(version)}</sparkle:shortVersionString>\n"
        f"{inner}<enclosure url={quoteattr(url)} length=\"{length}\" type=\"application/octet-stream\""
        f" sparkle:os=\"windows\" sparkle:edSignature={quoteattr(signature)}/>\n"
        f"{indent}</item>\n"
    )


def add(feed, version, url, length, signature, pub_date):
    """The feed with the Windows item added; the text before it is the original's, unchanged."""
    if not VERSION.match(version):
        fail(f"not a version: {version!r}")
    if not url.startswith("https://") or any(c.isspace() for c in url):
        fail(f"the download must be an https URL: {url!r}")
    if not length.isdigit() or int(length) <= 0:
        fail(f"not a length: {length!r}")
    try:
        if len(base64.b64decode(signature, validate=True)) != 64:
            raise ValueError
    except (binascii.Error, ValueError):
        fail("the signature is not 64 bytes of base64 (sign_update's sparkle:edSignature)")
    if not pub_date.strip():
        fail("no pubDate")

    if feed.count("</channel>") != 1:
        fail("the feed has no single </channel>")
    if 'sparkle:os="windows"' in feed:
        fail("the feed already has a Windows item")
    # Parsed only to check it's a Sparkle feed with an item; the output is built from the text.
    try:
        root = ET.fromstring(feed.encode("utf-8"))
    except ET.ParseError as error:
        fail(f"not XML: {error}")
    if root.tag != "rss" or root.find("channel/item/enclosure") is None:
        fail("not a Sparkle feed with an item")

    close = feed.index("</channel>")
    line_start = feed.rfind("\n", 0, close) + 1
    indent = feed[line_start:close]
    if indent.strip():
        fail("</channel> doesn't start its line")
    last_item = feed.rfind("<item>", 0, close)
    item_line = feed.rfind("\n", 0, last_item) + 1
    item_indent = feed[item_line:last_item]
    if item_indent.strip() or not item_indent.startswith(indent) or len(item_indent) == len(indent):
        item_indent = indent + "    "
    step = item_indent[len(indent):]
    item = windows_item(item_indent, step, version, url, length, signature, pub_date)
    return feed[:line_start] + item + feed[line_start:]


def check(original, result, version, url):
    """What the release relies on, checked on the written text."""
    root = ET.fromstring(result.encode("utf-8"))
    items = root.findall("channel/item")
    windows = [i for i in items if any(e.get(f"{{{SPARKLE}}}os") == "windows" for e in i.findall("enclosure"))]
    if len(windows) != 1 or items[-1] is not windows[0]:
        fail("the Windows item is not the one last item")
    if items[0] is windows[0]:
        fail("the macOS item is not first")
    enclosure = windows[0].find("enclosure")
    if (windows[0].findtext(f"{{{SPARKLE}}}version") != version or enclosure.get("url") != url
            or not enclosure.get(f"{{{SPARKLE}}}edSignature")):
        fail("the Windows item didn't come out as written")
    head = original[:original.index("</channel>")]
    head = head[:head.rfind("\n") + 1]
    if not result.startswith(head):
        fail("the text before the Windows item changed")


def main(argv):
    if len(argv) != 7:
        print(__doc__.strip().splitlines()[2].strip(), file=sys.stderr)
        sys.exit(2)
    path, version, url, length, signature, pub_date = argv[1:]
    with open(path, "r", encoding="utf-8", newline="") as f:
        original = f.read()
    result = add(original, version, url, length, signature, pub_date)
    check(original, result, version, url)
    directory = os.path.dirname(os.path.abspath(path))
    fd, temp = tempfile.mkstemp(dir=directory, prefix=".appcast-")
    try:
        with os.fdopen(fd, "w", encoding="utf-8", newline="") as f:
            f.write(result)
        os.replace(temp, path)
    except BaseException:
        os.unlink(temp)
        raise


if __name__ == "__main__":
    main(sys.argv)
