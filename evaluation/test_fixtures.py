import json
import sys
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
    assert generate(tmp_path / "repeat") == actual
    assert actual["labels"] == expected["labels"]
    assert actual["files"].keys() == expected["files"].keys()
    assert len(set(actual["files"].values())) == 60
    for filename in actual["files"]:
        path = tmp_path / filename
        assert 0 < path.stat().st_size <= 4_000_000
        if path.suffix == ".pdf":
            document = PdfReader(path)
            assert len(document.pages) == 1
            text = document.pages[0].extract_text()
            assert "SEM VALOR FISCAL" in text
            record = next(entry for entry in labels["receipts"] if entry["id"] == path.stem)
            cents = record["amount"]
            total_line = next(line for line in text.splitlines() if line.startswith(
                ("TOTAL R$", "Valor total", "A PAGAR", "TOTAL DA COMPRA")
            ))
            assert total_line.split()[-1] == f"{cents // 100},{cents % 100:02}"
            assert record["merchant"].upper() in text.upper()
        else:
            with Image.open(path) as picture:
                assert picture.width * picture.height <= 25_000_000
                picture.verify()

    if sys.platform == "win32":
        # Only the original rendering platform defines the benchmark bytes.
        assert verify_reference(tmp_path) == []
        (tmp_path / "eval-01.pdf").write_bytes(b"damaged test copy")
        assert verify_reference(tmp_path) == ["eval-01.pdf"]
