"""Create disposable upload samples independently of the evaluation documents."""
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont
from reportlab.pdfgen.canvas import Canvas

destination = Path("artifacts/demo")
destination.mkdir(parents=True, exist_ok=True)
lines = [
    "EMPORIO MODELO",
    "EXEMPLO SEM VALOR FISCAL",
    "02/01/2027",
    "",
    "CHA DE HORTELA       6,50",
    "PAO DE QUEIJO        4,60",
    "-------------------------",
    "TOTAL R$            11,10",
    "PIX                 11,10",
]
paper = Image.new("RGB", (640, 820), "white")
draw = ImageDraw.Draw(paper)
font = ImageFont.load_default(size=32)
pdf = Canvas(str(destination / "sample.pdf"), pagesize=(320, 410), invariant=True)
pdf.setFont("Courier", 15)
for index, line in enumerate(lines):
    draw.text((50, 65 + 76 * index), line, fill="black", font=font)
    pdf.drawString(28, 360 - 38 * index, line)
pdf.save()
paper.save(destination / "sample.png")
paper.save(destination / "sample.jpg", quality=92)
print("Synthetic upload samples written to artifacts/demo")
