# Rysuje ikona.ico (bez liter, zeby przetrwala zmiane nazwy): ciemny kafel i zolte slupki. python ikona.py
from pathlib import Path
from PIL import Image, ImageDraw

D = 1024
im = Image.new('RGBA', (D, D), (0, 0, 0, 0))
r = ImageDraw.Draw(im)
r.rounded_rectangle((32, 32, D - 32, D - 32), radius=220, fill=(27, 24, 41, 255), outline=(255, 216, 74, 255), width=36)
for i, h in enumerate((300, 520, 400, 220)):
    x = 232 + i * 152
    r.rounded_rectangle((x, 780 - h, x + 104, 780), radius=40, fill=(255, 216, 74, 255))
im.resize((256, 256), Image.LANCZOS).save(Path(__file__).with_name('ikona.ico'), sizes=[(s, s) for s in (16, 24, 32, 48, 64, 128, 256)])
