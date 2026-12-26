"""Генерирует иконку Lumyrix: src/Lumyrix/Assets/app.ico и app.png (требуется Pillow).

Мотив: солнце и полумесяц в одном круге — тёплая половина переходит в холодную,
вокруг лучи яркости. Символизирует яркость, тёплый/холодный и ночной режимы.
"""
import math
from pathlib import Path
from PIL import Image, ImageDraw, ImageFilter

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "src" / "Lumyrix" / "Assets" / "app.ico"
S = 1024  # рисуем с запасом и уменьшаем


def lerp(a, b, t):
    return tuple(int(a[i] + (b[i] - a[i]) * t) for i in range(len(a)))


def gradient(size, stops, angle_deg):
    """Линейный градиент по диагонали."""
    w, h = size
    img = Image.new("RGBA", size)
    px = img.load()
    a = math.radians(angle_deg)
    dx, dy = math.cos(a), math.sin(a)
    proj = [x * dx + y * dy for x, y in ((0, 0), (w, 0), (0, h), (w, h))]
    lo, hi = min(proj), max(proj)
    for y in range(h):
        for x in range(w):
            t = ((x * dx + y * dy) - lo) / (hi - lo)
            for i in range(len(stops) - 1):
                p0, c0 = stops[i]
                p1, c1 = stops[i + 1]
                if t <= p1 or i == len(stops) - 2:
                    k = 0 if p1 == p0 else max(0.0, min(1.0, (t - p0) / (p1 - p0)))
                    px[x, y] = lerp(c0, c1, k)
                    break
    return img


def draw():
    img = Image.new("RGBA", (S, S), (0, 0, 0, 0))

    # Фон — тёмная скруглённая плитка с лёгким фиолетовым отливом
    bg = gradient((S, S), [(0, (30, 27, 52, 255)), (1, (12, 14, 26, 255))], 60)
    mask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(mask).rounded_rectangle((24, 24, S - 24, S - 24), radius=220, fill=255)
    img.paste(bg, (0, 0), mask)

    cx, cy = S // 2, S // 2
    r = 250

    # Мягкое свечение
    glow = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    ImageDraw.Draw(glow).ellipse((cx - r - 70, cy - r - 70, cx + r + 70, cy + r + 70), fill=(255, 150, 90, 110))
    glow = glow.filter(ImageFilter.GaussianBlur(70))
    img = Image.alpha_composite(img, Image.composite(glow, Image.new("RGBA", (S, S)), mask))

    # Лучи яркости (12 штук, тёплые слева — холодные справа)
    rays = Image.new("RGBA", (S, S), (0, 0, 0, 0))
    rd = ImageDraw.Draw(rays)
    for i in range(12):
        a = math.radians(i * 30 + 15)
        t = (math.cos(a) * -1 + 1) / 2  # 0 справа ... 1 слева
        col = lerp((110, 170, 255, 255), (255, 176, 80, 255), t)
        r1, r2 = r + 52, r + 120
        x1, y1 = cx + math.cos(a) * r1, cy + math.sin(a) * r1
        x2, y2 = cx + math.cos(a) * r2, cy + math.sin(a) * r2
        rd.line((x1, y1, x2, y2), fill=col, width=40)
        for (x, y) in ((x1, y1), (x2, y2)):
            rd.ellipse((x - 20, y - 20, x + 20, y + 20), fill=col)
    img = Image.alpha_composite(img, rays)

    # Диск: тёплый → холодный градиент
    disk = gradient((S, S), [(0, (255, 190, 90, 255)), (0.45, (255, 110, 120, 255)), (1, (90, 120, 255, 255))], 20)
    dmask = Image.new("L", (S, S), 0)
    ImageDraw.Draw(dmask).ellipse((cx - r, cy - r, cx + r, cy + r), fill=255)
    # Вырез полумесяца в правой верхней части (ночной режим)
    ImageDraw.Draw(dmask).ellipse((cx - 10, cy - r - 70, cx + r + 120, cy + 150), fill=0)
    img = Image.composite(disk, img, dmask)

    # Звёздочка в вырезе
    sd = ImageDraw.Draw(img)
    sx, sy, sr = cx + 150, cy - 95, 46
    pts = []
    for i in range(8):
        a = math.radians(i * 45 - 90)
        rr = sr if i % 2 == 0 else sr * 0.32
        pts.append((sx + math.cos(a) * rr, sy + math.sin(a) * rr))
    sd.polygon(pts, fill=(200, 215, 255, 255))

    return img


if __name__ == "__main__":
    OUT.parent.mkdir(parents=True, exist_ok=True)
    big = draw().resize((256, 256), Image.LANCZOS)
    big.save(OUT, sizes=[(16, 16), (20, 20), (24, 24), (32, 32), (40, 40), (48, 48), (64, 64), (128, 128), (256, 256)])
    big.save(OUT.with_suffix(".png"))
    print(OUT)
