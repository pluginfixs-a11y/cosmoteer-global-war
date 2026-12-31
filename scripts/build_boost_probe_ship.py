#!/usr/bin/env python3
"""Builds the 7.8 boost test ship ("globalwar.boost_probe") from a vanilla starter hull.

Purpose: verify the x5-x10 super-boost in the live game (docs/Tech_Base.md, specs/019-stage7/7.8-mvp).
BoostMath.ComputeMultiplier gives x10 only for mass <= 3000 t with 5 globalwar.super_engine parts
and x5 for a ship without super engines. The probe carries exactly 5 super engines and one small
shield generator (so the "shields are off while boosting" check is not vacuous: Model-L has no
shield generator of its own).

The generator reuses the 7.1 heavy-grid OBNode/COSMOSHIP encoder (scripts/build_heavy_grid_ship.py):
  * template: Data/builtin_ships/Starter/Model-L.ship.png (or --template Model-M/Model-S);
  * adds 5 x globalwar.super_engine + 1 x cosmoteer.shield_gen_small into legal free cells,
    bridging gaps with cosmoteer.structure filler cells when needed;
  * validates the same blueprint rules as the game (normal/physical rect overlap, ProhibitedZones,
    AllowedContiguity in both directions, contiguity of all parts);
  * writes boost_probe.ship.png + boost_probe.meta.json.

The geometry of globalwar.super_engine is mirrored here explicitly (the heavy-grid rule index only
sees vanilla Data/ships rules) and cross-checked against mod/ships/super_engine/super_engine.rules;
a rule change fails the generator loudly instead of producing an invalid blueprint.

Usage: python scripts/build_boost_probe_ship.py [--game DIR] [--template Model-L] [--out-dir DIR]
"""
import argparse
import hashlib
import json
import os
import re
import struct
import sys
from pathlib import Path

SCRIPTS_DIR = Path(__file__).resolve().parent
sys.path.insert(0, str(SCRIPTS_DIR))
import build_heavy_grid_ship as hg  # noqa: E402

SUPER_ID = 'globalwar.super_engine'
SHIELD_ID = 'cosmoteer.shield_gen_small'
STRUCTURE_ID = 'cosmoteer.structure'
SHIP_ID = 'globalwar.boost_probe'

TEMPLATES = {
    'Model-L': Path('Data/builtin_ships/Starter/Model-L.ship.png'),
    'Model-M': Path('Data/builtin_ships/Starter/Model-M.ship.png'),
    'Model-S': Path('Data/builtin_ships/Starter/Model-S.ship.png'),
}

# Verified against mod/ships/super_engine/super_engine.rules (Part : base_med_part_terran_overclock):
# Size [2,3], PhysicalRect [0,0,2,2], SaveRect = &PhysicalRect, ProhibitBelow 18, Prohibits/ProhibitedBy
# default, all 4 sides allowed contiguity, rotateable, not flippable.
SUPER_FIELDS = {
    'Size': (2, 3),
    'PhysicalRect': (0, 0, 2, 2),
    'SaveRect': (0, 0, 2, 2),
    'ProhibitBelow': 18,
    'ProhibitAbove': 0,
    'ProhibitLeft': 0,
    'ProhibitRight': 0,
    'Prohibits': ['default'],
    'ProhibitedBy': ['default'],
    'AllowedContiguity': ['topleft', 'top', 'topright', 'right', 'bottomright', 'bottom', 'bottomleft', 'left'],
    'IsRotateable': True,
    'IsFlippable': False,
}

ADJ = hg.ADJACENCY


def verify_super_fields(mod_rules_path):
    """Cross-checks every geometry field SUPER_FIELDS mirrors against mod/ships/super_engine/super_engine.rules
    (Size, PhysicalRect, SaveRect=&PhysicalRect, ProhibitBelow; no ProhibitAbove/Left/Right). The remaining
    fields (AllowedContiguity, IsFlippable, Prohibits/ProhibitedBy) come from the vanilla base chain and are
    mirrored here for the blueprint validator; a change there is caught by the in-game blueprint load."""
    text = Path(mod_rules_path).read_text(encoding='utf-8')
    def need(pattern, what):
        m = re.search(pattern, text)
        if not m:
            raise ValueError(f'super_engine rules: cannot find {what}')
        return tuple(int(g) for g in m.groups()) if m.groups() else None
    if need(r'(?m)^\s*Size\s*=\s*\[\s*(\d+)\s*,\s*(\d+)\s*\]', 'Size') != SUPER_FIELDS['Size']:
        raise ValueError('super_engine rules: Size changed, update SUPER_FIELDS in build_boost_probe_ship.py')
    if need(r'(?m)^\s*PhysicalRect\s*=\s*\[\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*,\s*(\d+)\s*\]', 'PhysicalRect') != SUPER_FIELDS['PhysicalRect']:
        raise ValueError('super_engine rules: PhysicalRect changed, update SUPER_FIELDS')
    if need(r'(?m)^\s*ProhibitBelow\s*=\s*(\d+)', 'ProhibitBelow') != (SUPER_FIELDS['ProhibitBelow'],):
        raise ValueError('super_engine rules: ProhibitBelow changed, update SUPER_FIELDS')
    if not re.search(r'(?m)^\s*SaveRect\s*=\s*&\s*PhysicalRect\b', text):
        raise ValueError('super_engine rules: SaveRect is no longer &PhysicalRect, update SUPER_FIELDS')
    for key in ('ProhibitAbove', 'ProhibitLeft', 'ProhibitRight'):
        m = re.search(r'(?m)^\s*' + key + r'\s*=\s*(\d+)', text)
        if m and int(m.group(1)) != 0:
            raise ValueError(f'super_engine rules: {key} is non-zero, update SUPER_FIELDS')


def geo(fields, save_loc, rot=0, flip_x=False):
    """Returns (normal_rect, physical_rect, prohibited_rects, allowed_flags) in ship cells."""
    size = fields['Size']
    if not fields.get('IsRotateable', True):
        rot = 0
    if not fields.get('IsFlippable', False):
        flip_x = False
    save = fields.get('SaveRect')
    save_off = (0, 0)
    if save is not None:
        r = hg._ship_relative_rect(save, (0, 0), rot, flip_x, size)
        save_off = (r[0], r[1])
    loc = (save_loc[0] - save_off[0], save_loc[1] - save_off[1])
    normal = hg._ship_relative_rect((0, 0, size[0], size[1]), loc, rot, flip_x, size)
    phys = fields.get('PhysicalRect')
    physical = hg._ship_relative_rect(phys, loc, rot, flip_x, size) if phys is not None else normal
    prohibit = []
    for key, mk in (
        ('ProhibitBelow', lambda n: (0, size[1], size[0], n)),
        ('ProhibitAbove', lambda n: (0, -n, size[0], n)),
        ('ProhibitLeft', lambda n: (-n, 0, n, size[1])),
        ('ProhibitRight', lambda n: (size[0], 0, n, size[1])),
    ):
        n = fields.get(key, 0)
        if n > 0:
            for cat in fields.get('Prohibits', ['default']):
                prohibit.append((cat, hg._ship_relative_rect(mk(n), loc, rot, flip_x, size)))
    for cat, rect in fields.get('ProhibitRects', []):
        prohibit.append((cat, hg._ship_relative_rect(rect, loc, rot, flip_x, size)))
    allowed = 0
    for name in fields.get('AllowedContiguity', ['top', 'left', 'bottom', 'right']):
        allowed |= ADJ[name]
    allowed = hg._rotate_flip(allowed, rot, flip_x)
    return normal, physical, prohibit, allowed


def fields_for(part_id, rule_info):
    if part_id == SUPER_ID:
        return SUPER_FIELDS
    try:
        return rule_info(part_id)
    except Exception as exc:  # pragma: no cover - loud failure on unexpected rules
        raise ValueError(f'rules for part {part_id!r} not found: {exc}') from exc


def part_geo(part_id, save_loc, rot, flip, rule_info):
    return geo(fields_for(part_id, rule_info), save_loc, rot, flip)


def neighbors_allowed(ga, gb):
    """True when part a (phys rect, allowed flags) accepts part b on one side and b accepts a."""
    if not (ga['allowed'] and gb['allowed']):
        return False
    ax, ay, aw, ah = ga['physical']
    bx, by, bw, bh = gb['physical']
    # b directly below a: a allows bottom, b allows top
    if bx < ax + aw and bx + bw > ax and by == ay + ah:
        return bool(ga['allowed'] & ADJ['bottom']) and bool(gb['allowed'] & ADJ['top'])
    # b directly above a
    if bx < ax + aw and bx + bw > ax and by + bh == ay:
        return bool(ga['allowed'] & ADJ['top']) and bool(gb['allowed'] & ADJ['bottom'])
    # b right of a
    if by < ay + ah and by + bh > ay and bx == ax + aw:
        return bool(ga['allowed'] & ADJ['right']) and bool(gb['allowed'] & ADJ['left'])
    # b left of a
    if by < ay + ah and by + bh > ay and bx + bw == ax:
        return bool(ga['allowed'] & ADJ['left']) and bool(gb['allowed'] & ADJ['right'])
    return False


def compatible(existing, cand):
    """existing: list of part_geo; cand: part_geo. Mirrors the game blueprint checks."""
    cn = hg._cells(cand['normal'])
    cp = hg._cells(cand['physical'])
    c_proh_default = set()
    for cat, rect in cand['prohibit']:
        if cat == 'default':
            c_proh_default |= hg._cells(rect)
    if c_proh_default and 'default' in cand['prohibited_by'] and (c_proh_default & cp):
        return False
    for g in existing:
        if cn & hg._cells(g['normal']):
            return False
        if cp & hg._cells(g['physical']):
            return False
        g_proh = set()
        for cat, rect in g['prohibit']:
            if cat == 'default':
                g_proh |= hg._cells(rect)
        if 'default' in cand['prohibited_by'] and (cp & g_proh):
            return False
        if 'default' in g['prohibited_by'] and (hg._cells(g['physical']) & c_proh_default):
            return False
    return True


def make_geo(part_id, save_loc, rot, flip, rule_info):
    normal, physical, prohibit, allowed = part_geo(part_id, save_loc, rot, flip, rule_info)
    fields = fields_for(part_id, rule_info)
    return {
        'pid': part_id, 'save_loc': save_loc, 'rot': rot, 'flip': flip,
        'normal': normal, 'physical': physical, 'prohibit': prohibit,
        'allowed': allowed, 'prohibited_by': fields.get('ProhibitedBy', []),
    }


def find_extra_placements(hull_geo, rule_info, expand=14):
    hull_xs = [c[0] for g in hull_geo for c in hg._cells(g['normal'])]
    hull_ys = [c[1] for g in hull_geo for c in hg._cells(g['normal'])]
    x0, x1 = min(hull_xs) - expand, max(hull_xs) + expand
    y0, y1 = min(hull_ys) - expand, max(hull_ys) + expand
    super_cands = []
    shield_cands = []
    for y in range(y0, y1 + 1):
        for x in range(x0, x1 + 1):
            g = make_geo(SUPER_ID, (x, y), 0, False, rule_info)
            if compatible(hull_geo, g):
                super_cands.append(g)
            s = make_geo(SHIELD_ID, (x, y), 0, False, rule_info)
            if compatible(hull_geo, s):
                shield_cands.append(s)
    # Prefer placements close to the hull center (compact, attached to the hull).
    cx = (min(hull_xs) + max(hull_xs)) / 2.0
    cy = (min(hull_ys) + max(hull_ys)) / 2.0
    def dist(g):
        px, py, pw, ph = g['physical']
        return ((px + pw / 2.0 - cx) ** 2 + (py + ph / 2.0 - cy) ** 2, g['save_loc'])
    super_cands.sort(key=dist)
    shield_cands.sort(key=dist)
    return super_cands, shield_cands


def adjacency_to_any(g, others):
    return any(neighbors_allowed(g, o) for o in others)


def reachable_structure_cells(hull_geo, rule_info, expand=14):
    """All 1x1 cosmoteer.structure cells that can be legally attached to the hull (directly or via
    other structure cells): free cells allowed-adjacent to a hull part, grown through free cells.
    Structure has ProhibitedBy=default, so it must not sit in a hull part's prohibited zone."""
    hull_normal = set()
    hull_phys = set()
    hull_proh = set()
    for g in hull_geo:
        hull_normal |= hg._cells(g['normal'])
        hull_phys |= hg._cells(g['physical'])
        for cat, rect in g['prohibit']:
            if cat == 'default':
                hull_proh |= hg._cells(rect)
    xs = [c[0] for c in hull_normal]
    ys = [c[1] for c in hull_normal]
    bx0, bx1 = min(xs) - expand, max(xs) + expand
    by0, by1 = min(ys) - expand, max(ys) + expand
    blocked = hull_normal | hull_phys | hull_proh
    reach = set()
    frontier = []
    for (x, y) in list(blocked):
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            c = (x + dx, y + dy)
            if c in blocked or c in reach:
                continue
            if c[0] < bx0 or c[0] > bx1 or c[1] < by0 or c[1] > by1:
                continue
            sg = make_geo(STRUCTURE_ID, c, 0, False, rule_info)
            if any(neighbors_allowed(sg, g) for g in hull_geo):
                reach.add(c)
                frontier.append(c)
    i = 0
    while i < len(frontier):
        x, y = frontier[i]
        i += 1
        for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
            c = (x + dx, y + dy)
            if c in blocked or c in reach:
                continue
            if c[0] < bx0 or c[0] > bx1 or c[1] < by0 or c[1] > by1:
                continue
            reach.add(c)
            frontier.append(c)
    return reach


def find_modules(hull_geo, rule_info, limit_super=5):
    super_cands, shield_cands = find_extra_placements(hull_geo, rule_info)
    if len(super_cands) < limit_super:
        raise ValueError(f'not enough super_engine candidates: {len(super_cands)}')
    reach = reachable_structure_cells(hull_geo, rule_info)
    reach_geo = [make_geo(STRUCTURE_ID, c, 0, False, rule_info) for c in sorted(reach)]

    def attachable(g):
        # directly adjacent to the hull, or adjacent to a reachable structure cell that itself
        # remains legal next to this module (structure cannot sit in the module's prohibited zone)
        if adjacency_to_any(g, hull_geo):
            return True
        for sg in reach_geo:
            if neighbors_allowed(g, sg) and compatible([g], sg):
                return True
        return False

    super_cands = [g for g in super_cands if attachable(g)]
    shield_cands = [g for g in shield_cands if attachable(g)]
    if len(super_cands) < limit_super:
        raise ValueError(f'not enough attachable super_engine candidates: {len(super_cands)}')
    super_by_loc = {g['save_loc']: g for g in super_cands}
    # Constructive layout: a horizontal row of 5 super engines (side by side, physical 2x2) outside
    # the hull, plus the shield at either end of the row; structure filler bridges the row to the
    # hull. Rows are tried from bottom (below the hull) upwards and close to the hull first.
    ys = sorted({y for (x, y) in super_by_loc}, key=lambda y: (abs(y - (min(c[1] for g in hull_geo for c in hg._cells(g['normal'])) + max(c[1] for g in hull_geo for c in hg._cells(g['normal']))) / 2.0), y))
    xs_all = sorted({x for (x, y) in super_by_loc})
    candidates = []
    for y in ys:
        for x in xs_all:
            row = [super_by_loc.get((x + 2 * i, y)) for i in range(limit_super)]
            if any(g is None for g in row):
                continue
            good = True
            for i in range(len(row)):
                for j in range(i + 1, len(row)):
                    if not (compatible([row[i]], row[j]) and compatible([row[j]], row[i])):
                        good = False
                        break
                if not good:
                    break
            if good:
                candidates.append(row)
        if len(candidates) >= 24:
            break
    if not candidates:
        raise ValueError('no horizontal row of 5 super_engine parts fits around the hull')
    shield_by_loc = {g['save_loc']: g for g in shield_cands}
    for row in candidates:
        x0 = row[0]['save_loc'][0]
        y0 = row[0]['save_loc'][1]
        shield_try = []
        for loc in ((x0 - 2, y0), (x0 + 2 * limit_super, y0), (x0 - 2, y0 - 1), (x0 + 2 * limit_super, y0 - 1),
                    (x0 - 2, y0 + 1), (x0 + 2 * limit_super, y0 + 1), (x0, y0 - 3), (x0, y0 + 3)):
            if loc in shield_by_loc:
                shield_try.append(shield_by_loc[loc])
        # any other compatible shield as a last resort
        if len(shield_try) < 2:
            shield_try += [s for s in shield_cands[:6] if s not in shield_try]
        for s in shield_try:
            if not all(compatible([c], s) and compatible([s], c) for c in row):
                continue
            modules = row + [s]
            try:
                cells_s, geo_s = bridge_with_structure(0, modules, hull_geo + modules, rule_info)
            except ValueError:
                continue
            return row, s, cells_s, geo_s
    raise ValueError('no connectable row of 5 super_engine parts + shield around the hull')


def connected(all_geo):
    n = len(all_geo)
    adj = [[] for _ in range(n)]
    for i in range(n):
        for j in range(i + 1, n):
            if neighbors_allowed(all_geo[i], all_geo[j]):
                adj[i].append(j)
                adj[j].append(i)
    seen = {0}
    stack = [0]
    while stack:
        v = stack.pop()
        for w in adj[v]:
            if w not in seen:
                seen.add(w)
                stack.append(w)
    return len(seen) == n, seen


def bridge_with_structure(hull_count, modules_geo, all_geo, rule_info, expand=14):
    """Adds 1x1 cosmoteer.structure cells (if needed) so every module is connected to the hull."""
    ok, seen = connected(all_geo)
    if ok:
        return [], all_geo
    structure_fields = fields_for(STRUCTURE_ID, rule_info)
    xs = [c[0] for g in all_geo for c in hg._cells(g['normal'])]
    ys = [c[1] for g in all_geo for c in hg._cells(g['normal'])]
    bx0, bx1 = min(xs) - expand, max(xs) + expand
    by0, by1 = min(ys) - expand, max(ys) + expand
    occupied_normal = set()
    occupied_phys = set()
    for g in all_geo:
        occupied_normal |= hg._cells(g['normal'])
        occupied_phys |= hg._cells(g['physical'])
    extra = list(all_geo)
    added_cells = []
    # Greedy growth: repeatedly add a 1x1 structure cell adjacent (allowed) to the connected
    # component, preferring cells that touch an unconnected module or minimize the Manhattan distance
    # to one. Structure itself declares ProhibitedBy=default (like hull parts), so compatible() rejects
    # any structure cell inside another part's prohibited zone; its own prohibited extents are zero.
    for _ in range(600):
        ok, seen = connected(extra)
        if ok:
            break
        connected_phys = set()
        unconnected_phys = set()
        for idx, g in enumerate(extra):
            if idx in seen:
                connected_phys |= hg._cells(g['physical'])
            else:
                unconnected_phys |= hg._cells(g['physical'])
        cand_cells = set()
        for (px, py) in connected_phys:
            for dx, dy in ((1, 0), (-1, 0), (0, 1), (0, -1)):
                c = (px + dx, py + dy)
                if c in occupied_normal or c in occupied_phys:
                    continue
                if c[0] < bx0 or c[0] > bx1 or c[1] < by0 or c[1] > by1:
                    continue
                cand_cells.add(c)
        best = None
        best_score = None
        for c in sorted(cand_cells):
            sg = make_geo(STRUCTURE_ID, c, 0, False, rule_info)
            if not compatible(extra, sg):
                continue
            if not any(neighbors_allowed(sg, extra[idx]) for idx in seen):
                continue
            touch = sum(1 for idx, g in enumerate(extra) if idx not in seen and neighbors_allowed(sg, g))
            dist = min(abs(c[0] - ux) + abs(c[1] - uy) for (ux, uy) in unconnected_phys)
            score = (-touch, dist, c)
            if best_score is None or score < best_score:
                best_score = score
                best = c
        if best is None:
            break
        sg = make_geo(STRUCTURE_ID, best, 0, False, rule_info)
        extra.append(sg)
        added_cells.append(best)
        occupied_normal |= hg._cells(sg['normal'])
        occupied_phys |= hg._cells(sg['physical'])
    ok, _ = connected(extra)
    if not ok:
        raise ValueError('not contiguous even with structure filler')
    return added_cells, extra


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--game', default=os.environ.get('COSMOTEER_GAME', r'D:\steam\steamapps\common\Cosmoteer'))
    ap.add_argument('--template', default='Model-L', choices=sorted(TEMPLATES.keys()))
    ap.add_argument('--out-dir', default=str(SCRIPTS_DIR.parent / 'mod' / 'ships' / 'boost_probe'))
    args = ap.parse_args()

    verify_super_fields(SCRIPTS_DIR.parent / 'mod' / 'ships' / 'super_engine' / 'super_engine.rules')
    template = Path(args.game) / TEMPLATES[args.template]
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
        loc = struct.unpack('<2i', p.value['Location'].value)
        rot = struct.unpack('<i', p.value['Rotation'].value)[0]
        flip = p.value['FlipX'].value[0] != 0
        hull_parts.append((pid, loc, rot, flip))
    doors = [hg.deep_clone(d) for d in root.value['Doors'].value]

    hull_geo = [make_geo(pid, loc, rot, flip, rule_info) for pid, loc, rot, flip in hull_parts]
    supers, shield, added_cells, all_geo = find_modules(hull_geo, rule_info, limit_super=5)
    modules = supers + [shield]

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
    ok, _ = connected(all_geo)
    if not ok:
        raise ValueError('NotContiguous')

    out_root = hg.deep_clone(root)
    for key, value in [('Name', 'Global War Boost Probe'), ('Author', 'Global War test'),
                       ('Description', 'Test ship: 5 super engines + shield generator (x10 boost check)')]:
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
    png_path = out_dir / 'boost_probe.ship.png'
    need, img_size = hg.encode_ship(bytes(out), png_path)
    if hg.decode_ship(png_path) != bytes(out):
        raise ValueError('written PNG does not round-trip')
    sha = hashlib.sha256(png_path.read_bytes()).hexdigest()
    meta = {
        'id': SHIP_ID,
        'file': 'boost_probe.ship.png',
        'template': args.template,
        'parts': len(all_geo),
        'hull_parts': len(hull_parts),
        'super_engines': len(supers),
        'shield_generators': 1,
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
        'source_template': str(TEMPLATES[args.template]).replace('\\', '/'),
        'generator': 'scripts/build_boost_probe_ship.py',
        'super_engines_positions': [list(g['save_loc']) for g in supers],
        'shield_position': list(shield['save_loc']),
        'structure_cells': [list(c) for c in added_cells],
    }
    (out_dir / 'boost_probe.meta.json').write_text(json.dumps(meta, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(meta, indent=2))


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:  # noqa: BLE001 - CLI should fail loudly with a readable reason
        print('ERROR:', exc, file=sys.stderr)
        sys.exit(1)
