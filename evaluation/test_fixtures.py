import json
from collections import Counter
from pathlib import Path

from PIL import Image
from pypdf import PdfReader

from render import LABELS, generate, verify_reference


def test_frozen_holdout(tmp_path):
    labels = json.loads(LABELS.read_text(encoding="utf-8"))
    expected = json.loads(Path(__file__).with_name("manifest.json").read_text(encoding="utf-8"))
    assert Counter(row["group"] for row in labels["receipts"]) == {
        "digital": 20, "clear": 20, "difficult": 20
    }
    assert len({row["id"] for row in labels["receipts"]}) == 60
    for row in labels["receipts"]:
        gross = sum(labels["catalog"][code][1] * count for code, count in row["items"])
        assert gross - row["discount"] == row["amount"] > 0

    actual = generate(tmp_path)
    assert actual["labels"] == expected["labels"]
    assert actual["files"].keys() == expected["files"].keys()
    assert len(set(actual["files"].values())) == 60
    for filename in actual["files"]:
        path = tmp_path / filename
        assert 0 < path.stat().st_size <= 4_000_000
        if path.suffix == ".pdf":
            document = PdfReader(path)
            assert len(document.pages) == 1
            assert "SEM VALOR FISCAL" in document.pages[0].extract_text()
        else:
            with Image.open(path) as picture:
                assert picture.width * picture.height <= 25_000_000
                picture.verify()

    changed = verify_reference(tmp_path)
    (tmp_path / "eval-01.pdf").write_bytes(b"damaged test copy")
    assert "eval-01.pdf" in verify_reference(tmp_path)
    assert len(changed) < 60, "No document matches the frozen renderer output"
