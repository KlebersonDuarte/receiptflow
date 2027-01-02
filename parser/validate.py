import io
import math
import sys

from PIL import Image
from pypdf import PdfReader
from pypdf.generic import ArrayObject, DictionaryObject, IndirectObject
import pypdfium2 as pdfium

VALID, CORRUPT, ENCRYPTED, UNSAFE, PAGES, PIXELS, MEMORY, UNSUPPORTED = range(8)
MAX_PIXELS = 25_000_000
Image.MAX_IMAGE_PIXELS = MAX_PIXELS


def image(data):
    if data.startswith(b"\xff\xd8") and not data.endswith(b"\xff\xd9"):
        return CORRUPT
    if data.startswith(b"\x89PNG") and not data.endswith(b"IEND\xaeB`\x82"):
        return CORRUPT
    with Image.open(io.BytesIO(data), formats=("JPEG", "PNG")) as source:
        if source.width * source.height > MAX_PIXELS:
            return PIXELS
        if getattr(source, "n_frames", 1) != 1:
            return UNSUPPORTED
        source.verify()
    with Image.open(io.BytesIO(data), formats=("JPEG", "PNG")) as source:
        source.load()
    return VALID


def check_objects(root):
    pending, seen = [root], set()
    forbidden = {"/A", "/AA", "/OpenAction", "/JS", "/JavaScript", "/Launch",
                 "/URI", "/EmbeddedFiles", "/EF", "/XFA", "/RichMedia", "/AcroForm"}
    while pending:
        obj = pending.pop()
        if isinstance(obj, IndirectObject):
            if obj.idnum in seen:
                continue
            seen.add(obj.idnum)
            obj = obj.get_object()
        if isinstance(obj, DictionaryObject):
            if forbidden.intersection(obj) or obj.get("/Subtype") == "/Link":
                return UNSAFE
            if obj.get("/Subtype") == "/Image" and int(obj["/Width"]) * int(obj["/Height"]) > MAX_PIXELS:
                return PIXELS
            pending.extend(obj.values())
        elif isinstance(obj, ArrayObject):
            pending.extend(obj)
    return VALID


def pdf(data):
    if not data.rstrip().endswith(b"%%EOF"):
        return CORRUPT
    reader = PdfReader(io.BytesIO(data), strict=True)
    if reader.is_encrypted:
        return ENCRYPTED
    if len(reader.pages) > 2:
        return PAGES
    if not reader.pages:
        return CORRUPT
    error = check_objects(reader.trailer)
    if error:
        return error
    with pdfium.PdfDocument(data) as doc:
        if len(doc) != len(reader.pages):
            return CORRUPT
        for page in doc:
            width, height = (math.ceil(n * 2) for n in page.get_size())
            if min(width, height) <= 0:
                return CORRUPT
            if width * height > MAX_PIXELS:
                return PIXELS
            page.render(scale=2, may_draw_forms=False).close()
            page.close()
    return VALID


def validate(data):
    try:
        return pdf(data) if data.startswith(b"%PDF-") else image(data)
    except Image.DecompressionBombError:
        return PIXELS
    except MemoryError:
        return MEMORY
    except Exception:
        return CORRUPT


if __name__ == "__main__":
    sys.exit(40 + validate(sys.stdin.buffer.read(4_000_001)))
