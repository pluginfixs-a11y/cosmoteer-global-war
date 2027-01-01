#!/usr/bin/env python3
"""Builds the 8.7 anchor test ship ("globalwar.anchor_station") from the Model-L starter hull.

Purpose: .test-run scenario for the O-14 station anchor (docs/Tech_Stations.md, specs/020-stage8/8.7-stations).
The ship is a regular Model-L starter (it has a reactor + crew, so crew can deliver battery to the
anchor) plus one globalwar.station_anchor part in legal free cells, bridged with structure filler
when needed. The generator reuses the 7.1/7.8 OBNode/COSMOSHIP encoder (build_heavy_grid_ship.py) and
the geometry helpers of build_boost_probe_ship.py with the anchor part's own field mirror.

Usage: python scripts/build_anchor_station_ship.py [--game DIR] [--template Model-L] [--out-dir DIR]
"""
import argparse
import hashlib
import json
import os
import re
import sys
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(SCRIPTS_DIR))
import build_heavy_grid_ship as hg  # noqa: E402
import build_boost_probe_ship as bp  # noqa: E402

ANCHOR_ID = 'globalwar.station_anchor'
SHIP_ID = 'globalwar.anchor_station'
STRUCTURE_ID = 'cosmoteer.structure'

ANCHOR_FIELDS = {
    'Size': (2, 2),
    'PhysicalRect': (0, 0, 2, 2),
    'SaveRect': (0, 0, 2, 2),
    'ProhibitBelow': 0,
    'ProhibitAbove': 0,
    'ProhibitLeft': 0,
    'ProhibitRight': 0,
    'Prohibits': ['default'],
    'ProhibitedBy': ['default'],
    'AllowedContiguity': ['topleft', 'top', 'topright', 'right', 'bottomright', 'bottom', 'bottomleft', 'left'],
    'IsRotateable': True,
    'IsFlippable': False,
}


def verify_anchor_fields(mod_rules_path):
    text = Path(mod_rules_path).read_text(encoding='utf-8')
    text = re.sub(r'//.*', '', text)

    def need(pattern, what):
        if not re.search(pattern, text):
            raise ValueError(f'anchor rules: cannot find {what}')

    need(r'ID\s*=\s*' + re.escape(ANCHOR_ID), 'ID')
    need(r'Size\s*=\s*\[\s*2\s*,\s*2\s*\]', 'Size [2,2]')
    need(r'PhysicalRect\s*=\s*\[\s*0\s*,\s*0\s*,\s*2\s*,\s*2\s*\]', 'PhysicalRect [0,0,2,2]')
    need(r'SaveRect\s*=\s*&PhysicalRect', 'SaveRect = &PhysicalRect')
    for key in ('ProhibitBelow', 'ProhibitAbove', 'ProhibitLeft', 'ProhibitRight'):
        need(key + r'\s*=\s*0\b', key + ' = 0')
    need(r'Prohibits\s*=\s*\[default\]', 'Prohibits = [default]')
    need(r'ProhibitedBy\s*=\s*\[default\]', 'ProhibitedBy = [default]')
    need(r'IsRotateable\s*=\s*true', 'IsRotateable = true')
    need(r'IsFlippable\s*=\s*false', 'IsFlippable = false')


def find_anchor_candidate(hull_geo, rule_info):
    """Finds an anchor placement that is compatible with the hull and attachable (directly or via structure)."""
    bp.SUPER_ID = ANCHOR_ID
    bp.SUPER_FIELDS = ANCHOR_FIELDS
    anchor_cands, _ = bp.find_extra_placements(hull_geo, rule_info)
    reach = bp.reachable_structure_cells(hull_geo, rule_info)
    reach_geo = [bp.make_geo(STRUCTURE_ID, c, 0, False, rule_info) for c in sorted(reach)]

    def attachable(g):
        if bp.adjacency_to_any(g, hull_geo):
            return True
        for sg in reach_geo:
            if bp.neighbors_allowed(g, sg) and bp.compatible([g], sg):
                return True
        return False

    for g in anchor_cands:
        if not attachable(g):
            continue
        try:
            added, all_geo = bp.bridge_with_structure(0, [g], hull_geo + [g], rule_info)
        except ValueError:
            continue
        return g, added, all_geo
    raise ValueError('no attachable anchor placement around the hull')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--game', default=os.environ.get('COSMOTEER_GAME', r'D:\steam\steamapps\common\Cosmoteer'))
    ap.add_argument('--template', default='Model-L', choices=sorted(bp.TEMPLATES.keys()))
    ap.add_argument('--out-dir', default=str(SCRIPTS_DIR.parent / 'mod' / 'ships' / 'anchor_station'))
    args = ap.parse_args()

    verify_anchor_fields(SCRIPTS_DIR.parent / 'mod' / 'ships' / 'station_anchor' / 'station_anchor.rules')
    template = Path(args.game) / bp.TEMPLATES[args.template]
    if not template.exists():
        raise FileNotFoundError(template)
    ob = hg.decode_ship(template)
    nodes = []
    root, pos = hg.parse_node(ob, 0, nodes)
    if pos != len(ob) or root.typ != 3:
        raise ValueError('template OBNode parse mismatch')
    rule_rects, rule_info = hg.setup_rule_info(args.game)

    hull_parts = []
    for p in root.value['Parts'].value:
        pid = hg.part_id_of(p)
        loc = tuple(__import__('struct').unpack('<2i', p.value['Location'].value))
        rot = __import__('struct').unpack('<i', p.value['Rotation'].value)[0]
        flip = p.value['FlipX'].value[0] != 0
        hull_parts.append((pid, loc, rot, flip))
    doors = [hg.deep_clone(d) for d in root.value['Doors'].value]

    bp.SUPER_ID = ANCHOR_ID
    bp.SUPER_FIELDS = ANCHOR_FIELDS
    hull_geo = [bp.make_geo(pid, loc, rot, flip, rule_info) for pid, loc, rot, flip in hull_parts]
    anchor, added_cells, all_geo = find_anchor_candidate(hull_geo, rule_info)

    # Final mirror of the game blueprint validation.
    normal_owner = {}
    phys_owner = {}
    prohibit_default = set()
    for idx, g in enumerate(all_geo):
        nc = hg._cells(g['normal'])
        if nc & set(normal_owner):
            raise ValueError(f'normal-rect overlap for {g["pid"]} at {g["save_loc"]}')
        for c in nc:
            normal_owner[c] = idx
        pc = hg._cells(g['physical'])
        if pc & set(phys_owner):
            raise ValueError(f'physical-rect overlap for {g["pid"]} at {g["save_loc"]}')
        for c in pc:
            phys_owner[c] = idx
        for cat, rect in g['prohibit']:
            if cat == 'default':
                prohibit_default |= hg._cells(rect)
    for g in all_geo:
        if 'default' in g['prohibited_by'] and (hg._cells(g['physical']) & prohibit_default):
            raise ValueError(f'ProhibitedZones for {g["pid"]} at {g["save_loc"]}')
    ok, _ = bp.connected(all_geo)
    if not ok:
        raise ValueError('NotContiguous')

    out_root = hg.deep_clone(root)
    for key, value in [('Name', 'Global War Anchor Station'), ('Author', 'Global War test'),
                       ('Description', 'Test ship: anchor part for the O-14 anchor scenario')]:
        out_root.value[key] = hg.Node(1, hg.bw_string(value))
    parts_nodes = []
    for g in all_geo:
        parts_nodes.append(hg.make_part(g['pid'], g['save_loc'][0], g['save_loc'][1], g['rot'], g['flip']))
    out_root.value['Parts'] = hg.Node(2, parts_nodes)
    out_root.value['Doors'] = hg.Node(2, doors)

    all_cells = set()
    for g in all_geo:
        all_cells |= hg._cells(g['normal'])
    min_x = min(c[0] for c in all_cells)
    min_y = min(c[1] for c in all_cells)
    max_x = max(c[0] for c in all_cells) + 1
    max_y = max(c[1] for c in all_cells) + 1
    width_tiles = max_x - min_x
    height_tiles = max_y - min_y
    if width_tiles > 1000 or height_tiles > 1000:
        raise ValueError(f'bounds {width_tiles}x{height_tiles} exceed Huge 1000x1000')

    out = bytearray()
    hg.serialize_node(out_root, out)
    out_dir = Path(args.out_dir)
    out_dir.mkdir(parents=True, exist_ok=True)
    png_path = out_dir / 'anchor_station.ship.png'
    need, img_size = hg.encode_ship(bytes(out), png_path)
    if hg.decode_ship(png_path) != bytes(out):
        raise ValueError('written PNG does not round-trip')
    sha = hashlib.sha256(png_path.read_bytes()).hexdigest()
    meta = {
        'id': SHIP_ID,
        'file': 'anchor_station.ship.png',
        'template': args.template,
        'parts': len(all_geo),
        'hull_parts': len(hull_parts),
        'anchor_part': ANCHOR_ID,
        'anchor_position': list(anchor['save_loc']),
        'structure_filler': len(added_cells),
        'doors': len(doors),
        'width_tiles': width_tiles,
        'height_tiles': height_tiles,
        'min_x': min_x,
        'max_x': max_x - 1,
        'min_y': min_y,
        'max_y': max_y - 1,
        'png_sha256': sha,
        'png_bytes': png_path.stat().st_size,
        'image_size': img_size,
        'embedded_bytes': need,
        'source_template': str(bp.TEMPLATES[args.template]).replace('\\', '/'),
        'generator': 'scripts/build_anchor_station_ship.py',
        'structure_cells': [list(c) for c in added_cells],
    }
    (out_dir / 'anchor_station.meta.json').write_text(json.dumps(meta, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(meta, indent=2))


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:  # noqa: BLE001 - CLI should fail loudly with a readable reason
        print(f'error: {exc}', file=sys.stderr)
        sys.exit(1)
