#!/usr/bin/env python3
"""Generates the 8.7 globalwar.station_anchor part sprites (own artwork, no third-party assets).

2x2 part -> 128x128 sprites: floor/walls/roof/roof_normals/icon/blueprints + _33/_66 LOD copies.
Run: python scripts/gen_anchor_sprites.py
"""
from pathlib import Path
from PIL import Image, ImageDraw

OUT = Path(__file__).resolve().parent.parent / 'mod' / 'ships' / 'station_anchor'
S = 128
SS = 4  # supersampling factor


def base(walls=False, roof=False, lod=False):
    n = S * SS
    img = Image.new('RGBA', (n, n), (0, 0, 0, 0))
    d = ImageDraw.Draw(img)
    # Outer frame
    if walls:
        d.rectangle([0, 0, n - 1, n - 1], fill=(44, 50, 58, 255))
        d.rectangle([4 * SS, 4 * SS, n - 5 * SS, n - 5 * SS], fill=(28, 32, 38, 255))
        for i in range(4):
            d.rectangle([14 * SS + i * 28 * SS, 7 * SS, 18 * SS + i * 28 * SS, 11 * SS], fill=(96, 106, 118, 255))
    else:
        # floor plate with subtle bevel and corner rivets
        d.rectangle([0, 0, n - 1, n - 1], fill=(34, 39, 46, 255))
        d.rectangle([2 * SS, 2 * SS, n - 3 * SS, n - 3 * SS], outline=(58, 66, 76, 255), width=2 * SS)
        for cx, cy in ((10, 10), (n - 12 * SS, 10), (10, n - 12 * SS), (n - 12 * SS, n - 12 * SS)):
            d.ellipse([cx, cy, cx + 4 * SS, cy + 4 * SS], fill=(86, 96, 108, 255))
    if roof:
        # raised circular housing + anchor glyph (ring with a vertical bar and two outward hooks)
        d.rectangle([10 * SS, 10 * SS, n - 11 * SS, n - 11 * SS], fill=(26, 30, 36, 255), outline=(66, 76, 88, 255), width=2 * SS)
        cx = cy = n // 2
        r = 34 * SS
        d.ellipse([cx - r, cy - r, cx + r, cy + r], outline=(76, 200, 214, 255), width=(4 if lod else 5) * SS)
        r2 = 20 * SS
        d.ellipse([cx - r2, cy - r2, cx + r2, cy + r2], outline=(214, 176, 84, 255), width=3 * SS)
        # vertical shaft + crossbar
        d.rectangle([cx - 3 * SS, cy - 30 * SS, cx + 3 * SS, cy + 8 * SS], fill=(214, 176, 84, 255))
        d.rectangle([cx - 14 * SS, cy - 18 * SS, cx + 14 * SS, cy - 12 * SS], fill=(214, 176, 84, 255))
        # two lower hooks
        d.arc([cx - 22 * SS, cy - 8 * SS, cx + 22 * SS, cy + 30 * SS], start=15, end=165, fill=(76, 200, 214, 255), width=4 * SS)
        d.rectangle([cx - 22 * SS, cy + 4 * SS, cx - 16 * SS, cy + 14 * SS], fill=(76, 200, 214, 255))
        d.rectangle([cx + 16 * SS, cy + 4 * SS, cx + 22 * SS, cy + 14 * SS], fill=(76, 200, 214, 255))
    return img.resize((S, S), Image.LANCZOS)


def normals():
    return Image.new('RGBA', (S, S), (128, 128, 255, 255))


def main():
    OUT.mkdir(parents=True, exist_ok=True)
    floor = base()
    walls = base(walls=True)
    roof = base(roof=True)
    floor.save(OUT / 'floor.png')
    walls.save(OUT / 'walls.png')
    roof.save(OUT / 'roof.png')
    normals().save(OUT / 'roof_normals.png')
    for suffix in ('_33', '_66'):
        floor.save(OUT / f'floor{suffix}.png')
        walls.save(OUT / f'walls{suffix}.png')
        roof.save(OUT / f'roof{suffix}.png')
        normals().save(OUT / f'roof_normals{suffix}.png')
    floor.save(OUT / 'icon.png')
    floor.save(OUT / 'blueprints.png')
    print('anchor sprites written to', OUT)


if __name__ == '__main__':
    main()
