"""Run via stdin in the credential-free validator. Never use evaluation data."""
import io
import time
from unittest.mock import patch

from PIL import Image
from pypdf import PdfWriter
from pypdf.actions import JavaScript
from pypdf.annotations import Link

from supervisor import confined, run


def pdf(pages=1, protection=None):
    writer = PdfWriter()
    for _ in range(pages):
        writer.add_blank_page(width=220, height=430)
    if protection == "encrypted":
        writer.encrypt("synthetic")
    if protection == "link":
        writer.add_annotation(0, Link(rect=(1, 2, 3, 4), url="https://example.invalid"))
    if protection == "action":
        writer.add_open_action(JavaScript("void(0)"))
    out = io.BytesIO()
    writer.write(out)
    return out.getvalue()


def image(width, height):
    out = io.BytesIO()
    Image.new("1", (width, height)).save(out, "PNG")
    return out.getvalue()


def check(data, expected, script="validate.py"):
    result = run(data, script)
    assert result == expected, (expected, result)
    print(len(data), "bytes", result.decode(), flush=True)


assert confined()
with patch("supervisor.confined", return_value=False):
    check(pdf(), b"temporary")
for count in (1, 2, 3):
    check(pdf(count), b"tooManyPages" if count > 2 else b"validated")
for variant in ("encrypted", "link", "action"):
    check(pdf(protection=variant), b"encrypted" if variant == "encrypted" else b"unsafe")
check(pdf()[:-30], b"corrupt")
check(image(4999, 5001), b"validated")
check(image(5000, 5000), b"validated")
check(image(5001, 5000), b"pixelLimit")
check(image(100, 100)[:41], b"corrupt")
jpeg = io.BytesIO()
Image.new("RGB", (200, 300)).save(jpeg, "JPEG")
check(jpeg.getvalue(), b"validated")
check(jpeg.getvalue()[:-2], b"corrupt")
# Only this test invokes the supervisor with an alternate child program.
check(b"""import resource, sys
assert resource.getrlimit(resource.RLIMIT_AS) == (536870912, 536870912)
try:
    bytearray(536870913)
except MemoryError:
    sys.exit(46)
""", b"memoryLimit", "-")
start = time.monotonic()
check(b"import time; time.sleep(60)", b"parserTimeout", "-")
assert 30 <= time.monotonic() - start < 36
check(pdf(), b"validated")
