"""Render synthetic holdout documents from versioned, independently supplied labels."""

import hashlib
import json
from datetime import date
from pathlib import Path

import reportlab
from PIL import Image, ImageDraw, ImageFilter, ImageFont
from reportlab.pdfgen import canvas

ROOT = Path(__file__).resolve().parent
OUTPUT = ROOT.parent / "artifacts" / "evaluation"
LABELS = ROOT / "labels.json"
FONTS = Path(reportlab.__file__).parent / "fonts"


def money(cents):
    return f"{cents // 100},{cents % 100:02}"


def layout(receipt, catalog):
    template = receipt["template"]
    stamp = date.fromisoformat(receipt["date"]).strftime("%d/%m/%Y")
    merchant = receipt["merchant"]
    rows = [("TESTE / SEM VALOR FISCAL", "")]
    if template == "ledger":
        rows.extend([("Data", stamp), (merchant.upper(), ""), ("Produto", "Valor")])
    elif template == "till":
        rows.extend([(merchant, ""), ("CUPOM DE TESTE", stamp), ("", "")])
    elif template == "compact":
        rows.append((merchant, stamp))
    else:
        rows.extend([(merchant.upper(), ""), ("Compra", stamp), ("", "")])
    for code, quantity in receipt["items"]:
        name, price = catalog[code]
        detail = f"{quantity} x {money(price)}"
        if template == "ledger":
            rows.extend([(name, ""), (detail, money(price * quantity))])
        else:
            rows.append((f"{name}   {detail}", money(price * quantity)))
    if receipt["discount"]:
        rows.append(("Desconto", "-" + money(receipt["discount"])))
    amount = receipt["amount"]
    titles = {"market": "TOTAL R$", "ledger": "Valor total", "compact": "A PAGAR", "till": "TOTAL DA COMPRA"}
    rows.extend([(titles[template], money(amount)), ("Dinheiro", "100,00"), ("Troco", money(10000 - amount))])
    return rows


def render(receipt, catalog, path):
    rows = layout(receipt, catalog)
    spacing = {"market": 43, "ledger": 40, "compact": 34, "till": 48}[receipt["template"]]
    height = 92 + len(rows) * spacing
    if receipt["group"] == "digital":
        pdf = canvas.Canvas(str(path), pagesize=(360, height / 2), invariant=True)
        pdf.setFont("Courier" if receipt["template"] == "till" else "Helvetica", 12)
        for index, (left, right) in enumerate(rows):
            y = height / 2 - 32 - index * spacing / 2
            pdf.drawString(21, y, left)
            pdf.drawRightString(339, y, right)
        pdf.save()
        return

    image = Image.new("L", (720, height), 255)
    draw = ImageDraw.Draw(image)
    font = ImageFont.truetype(str(FONTS / "Vera.ttf"), 24)
    for index, (left, right) in enumerate(rows):
        y = 42 + index * spacing
        draw.text((42, y), left, font=font, fill=22)
        draw.text((678, y), right, font=font, anchor="ra", fill=22)
    if receipt["group"] == "difficult":
        angle = [-6, 5, -3, 8, 90][int(receipt["id"][-2:]) % 5]
        image = image.rotate(angle, expand=True, fillcolor=255, resample=Image.Resampling.BICUBIC)
        image = image.filter(ImageFilter.GaussianBlur(1.2))
        image.save(path, quality=46)
    else:
        image.save(path)


def digest(path):
    return hashlib.sha256(path.read_bytes()).hexdigest()


def generate(output):
    labels = json.loads(LABELS.read_text(encoding="utf-8"))
    output.mkdir(exist_ok=True, parents=True)
    files = {}
    for receipt in labels["receipts"]:
        suffix = {"digital": ".pdf", "clear": ".png", "difficult": ".jpg"}[receipt["group"]]
        path = output / (receipt["id"] + suffix)
        render(receipt, labels["catalog"], path)
        files[path.name] = digest(path)
    manifest = {"version": labels["version"], "labels": digest(LABELS), "files": files}
    (output / "manifest.json").write_text(json.dumps(manifest, indent=2), encoding="utf-8")
    return manifest


def verify_reference(output):
    reference = json.loads((ROOT / "manifest.json").read_text(encoding="utf-8"))
    if reference["labels"] != digest(LABELS):
        raise ValueError("Ground truth differs from the frozen evaluation set.")
    return [name for name, checksum in reference["files"].items()
            if not (output / name).is_file() or digest(output / name) != checksum]


if __name__ == "__main__":
    if not (OUTPUT / "manifest.json").exists():
        generate(OUTPUT)
    changed = verify_reference(OUTPUT)
    if changed:
        raise SystemExit(f"Holdout differs from the reference. Check renderer versions and files: {changed}")
    print("Verified all 60 frozen documents and their independent labels.")
