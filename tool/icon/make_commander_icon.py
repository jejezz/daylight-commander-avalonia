#!/usr/bin/env python3
"""Daylight Commander 아이콘을 그려서 모든 플랫폼 아이콘을 만든다.

    python3 tool/icon/make_commander_icon.py

겹친 노란 폴더 두 개(2단 파일 매니저) + 오른쪽 아래 고양이 발자국 도장. 그림은 이 파일이 직접 그린다
(고양이 원본 이미지가 필요 없다). 그린 글리프를 assets/icon/source_glyph.png(1024px)에 저장하고,
플랫폼별 크기·모양은 generate_icons.py의 함수를 그대로 쓴다. 다른 점은 둘이다:
  - 판(plate)은 보라 그라디언트 대신 크림색 단색이다.
  - Windows·Linux 아이콘은 판 없이 폴더 모양만 쓴다.
daylight-pdf-flutter의 tool/icon/make_pdf_icon.py와 같은 방식이다(conventions/icons.md "도장 방식").
"""
from __future__ import annotations

import math
import sys
from pathlib import Path

from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parent))
import generate_icons as gi  # noqa: E402

ROOT = Path(__file__).resolve().parents[2]
ASSETS = ROOT / 'src/DaylightCommander.App/Assets'

SS = 4096            # 그리는 캔버스 (180 단위 좌표 → SS)
K = SS / 180
WHITE = (255, 255, 255, 255)
AMBER = (0xF2, 0xA9, 0x00, 255)
AMBER_DARK = (0xB9, 0x78, 0x00, 255)
CREAM = (0xF3, 0xEE, 0xE8)


def pts(*xy: float) -> list[tuple[float, float]]:
    return [(xy[i] * K, xy[i + 1] * K) for i in range(0, len(xy), 2)]


def circle(d, cx, cy, r, fill) -> None:
    d.ellipse(((cx - r) * K, (cy - r) * K, (cx + r) * K, (cy + r) * K), fill=fill)


def ellipse(d, cx, cy, rx, ry, rot, fill) -> None:
    a = math.radians(rot)
    poly = []
    for i in range(72):
        t = 2 * math.pi * i / 72
        x, y = rx * math.cos(t), ry * math.sin(t)
        poly.append(((cx + x * math.cos(a) - y * math.sin(a)) * K,
                     (cy + x * math.sin(a) + y * math.cos(a)) * K))
    d.polygon(poly, fill=fill)


def paw(d, cx, cy, s, fill) -> None:
    ellipse(d, cx, cy + 8 * s, 12 * s, 10 * s, 0, fill)
    for dx, dy, rot in ((-15, -4, -20), (-6, -14, 0), (6, -14, 0), (15, -4, 20)):
        ellipse(d, cx + dx * s, cy + dy * s, 4.5 * s, 6 * s, rot, fill)


def stroke(d, xy, w, fill) -> None:
    d.line(pts(*xy), fill=fill, width=round(w * K), joint='curve')
    for i in range(0, len(xy), 2):
        circle(d, xy[i], xy[i + 1], w / 2, fill)


def draw_glyph() -> Image.Image:
    page = Image.new('RGBA', (SS, SS), (0, 0, 0, 0))
    d = ImageDraw.Draw(page)
    d.polygon(pts(10, 50, 52, 50, 62, 62, 118, 62, 118, 138, 10, 138), fill=AMBER_DARK)   # 뒤 폴더 (왼쪽 단)
    d.polygon(pts(52, 74, 92, 74, 102, 86, 170, 86, 170, 158, 52, 158), fill=AMBER)       # 앞 폴더 (오른쪽 단)
    page = page.rotate(6, resample=Image.BICUBIC, center=(90 * K, 90 * K))  # -6° (반시계)

    d = ImageDraw.Draw(page)
    circle(d, 136, 140, 32, AMBER)
    circle(d, 136, 140, 28, WHITE)
    paw(d, 136, 143, 0.8, AMBER)
    art = page.crop(page.getbbox())
    return gi.centre(Image.new('RGBA', (gi.MASTER, gi.MASTER), (0, 0, 0, 0)),
                     gi.fit(art, gi.MASTER))


def cream_plate(size: int) -> Image.Image:
    return Image.new('RGB', (size, size), CREAM)


def main() -> None:
    glyph = draw_glyph()
    gi.ICON_DIR.mkdir(parents=True, exist_ok=True)
    glyph.save(gi.ICON_DIR / 'source_glyph.png')
    print('glyph    assets/icon/source_glyph.png')

    gi.gradient = cream_plate      # 판 색: 크림 단색
    gi.MAC_GLYPH = 620
    gi.DESKTOP_GLYPH_FRACTION = 0.80
    gi.WINDOWS_GLYPH_FRACTION = 1.0

    mac = gi.macos_icon(glyph)
    mac.save(gi.ICON_DIR / 'app_icon_1024.png')
    mac.resize((256, 256), Image.LANCZOS).save(gi.ICON_DIR / 'app_icon.png')

    ASSETS.mkdir(parents=True, exist_ok=True)
    frames = [gi.windows_icon(glyph, s) for s in gi.WINDOWS_ICON_SIZES]     # 판 없이 폴더만
    frames[0].save(ASSETS / 'app_icon.ico', format='ICO',
                   sizes=[(s, s) for s in gi.WINDOWS_ICON_SIZES], append_images=frames[1:])
    mac.resize((256, 256), Image.LANCZOS).save(ASSETS / 'app_icon.png')      # 정보 창

    (ROOT / 'installer/macos').mkdir(parents=True, exist_ok=True)           # package-macos.sh가 .icns로 만든다
    mac.save(ROOT / 'installer/macos/app_icon_1024.png')
    (ROOT / 'installer/linux').mkdir(parents=True, exist_ok=True)
    linux = gi.centre(Image.new('RGBA', (gi.MASTER, gi.MASTER), (0, 0, 0, 0)), gi.fit(glyph, gi.MASTER))
    linux.resize((512, 512), Image.LANCZOS).save(ROOT / 'installer/linux/app_icon.png')
    print('assets/icon, src/DaylightCommander.App/Assets/app_icon.ico+png, installer/macos/app_icon_1024.png, installer/linux/app_icon.png')


if __name__ == '__main__':
    main()
