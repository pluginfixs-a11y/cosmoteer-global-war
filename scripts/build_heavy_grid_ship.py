#!/usr/bin/env python3
"""Builds the 7.1 heavy grid test ship ("globalwar.heavy_grid") from vanilla Model-L.

The .ship.png format (Cosmoteer 0.30.5a) is a PNG whose R/G/B/A low-order bits carry a
COSMOSHIP+gzip OBNode stream (TextureDataStream, 1 bit per RGB channel, big-endian length in
the first four bytes, bits packed LSB-first inside each byte). Two Model-L cores (40 parts /
26 doors each) are placed 146 tiles apart and joined by a grid of 1x1 cosmoteer.structure parts:
a 134x16 rectangle (x=6..139, y=-6..9) minus prohibited cells, plus two 4-cell attachment paths
at y=-5 (x=2..5 and x=140..143) that touch the cores' allowed-contiguity sides.
Blueprint validity uses normal rects for overlap/MaxBorders, PhysicalRect for contiguity and
ProhibitedZones, and PartRules.AllowedContiguity in both directions (a flipped structure_1x2_wedge
does not accept a neighbor below it), so filler never touches prohibited zones and every part is
connected through allowed adjacency.

Usage: python scripts/build_heavy_grid_ship.py [--game DIR] [--out-dir DIR]
"""
import argparse
import gzip
import hashlib
import json
import os
import re
import struct
import sys
from pathlib import Path

from PIL import Image

TEMPLATE_REL = Path('Data/builtin_ships/Starter/Model-L.ship.png')
CORE_SHIFT_X = 146
FILL_X0, FILL_X1 = 6, 139      # inclusive, 134 columns between the two core normal rects
FILL_Y0, FILL_Y1 = -6, 9       # inclusive, 16 rows
PATHS = [
    [(2, -5), (3, -5), (4, -5), (5, -5)],
    [(143, -5), (142, -5), (141, -5), (140, -5)],
]
PARTS_PER_CORE = 40
DOORS_PER_CORE = 26
ADJACENCY = {
    'topleft': 1, 'top': 2, 'topright': 4, 'right': 8,
    'bottomright': 16, 'bottom': 32, 'bottomleft': 64, 'left': 128,
}
SIDES = ADJACENCY['top'] | ADJACENCY['right'] | ADJACENCY['bottom'] | ADJACENCY['left']


class Node:
    __slots__ = ('typ', 'value')

    def __init__(self, typ, value):
        self.typ = typ
        self.value = value


def read_var(data, pos):
    b = data[pos]
    pos += 1
    n = 1
    if b & 1:
        n += 1
        if b & 2:
            n += 1
            if b & 4:
                n += 1
    v = b
    for i in range(1, n):
        v |= data[pos] << (i * 8)
        pos += 1
    return v >> min(n, 3), pos


def write_var(val):
    if val > 536870911:
        raise ValueError('value too large for OBNode variable length uint')
    n = 1 if val < 128 else (2 if val < 16384 else (4 if val >= 2097152 else 3))
    v = val << min(n, 3)
    if n == 2:
        v |= 1
    elif n == 3:
        v |= 3
    elif n == 4:
        v |= 7
    return bytes((v >> (i * 8)) & 0xFF for i in range(n))


def read_string(data, pos):
    ln = 0
    shift = 0
    while True:
        b = data[pos]
        pos += 1
        ln |= (b & 0x7F) << shift
        shift += 7
        if not (b & 0x80):
            break
    s = data[pos:pos + ln].decode('utf-8')
    return s, pos + ln


def write_string(s):
    raw = s.encode('utf-8')
    ln = len(raw)
    out = bytearray()
    while True:
        x = ln & 0x7F
        ln >>= 7
        if ln:
            out.append(x | 0x80)
        else:
            out.append(x)
            break
    return bytes(out) + raw


def bw_string(s):
    """BinaryWriter.Write(string): 7-bit encoded UTF-8 byte length + bytes."""
    raw = s.encode('utf-8')
    ln = len(raw)
    out = bytearray()
    while True:
        x = ln & 0x7F
        ln >>= 7
        if ln:
            out.append(x | 0x80)
        else:
            out.append(x)
            break
    return bytes(out) + raw


def parse_node(data, pos, nodes):
    b = data[pos]
    pos += 1
    if b == 0xFF:
        idx, pos = read_var(data, pos)
        return Node('ref', idx), pos
    if b == 254:
        return Node('null', None), pos
    node = Node(b, None)
    nodes.append(node)
    if b == 1:  # Data
        ln, pos = read_var(data, pos)
        node.value = data[pos:pos + ln]
        pos += ln
    elif b == 2:  # ChildList
        n, pos = read_var(data, pos)
        lst = []
        for _ in range(n):
            c, pos = parse_node(data, pos, nodes)
            lst.append(c)
        node.value = lst
    elif b == 3:  # ChildMap
        n, pos = read_var(data, pos)
        d = {}
        for _ in range(n):
            k, pos = read_string(data, pos)
            c, pos = parse_node(data, pos, nodes)
            d[k] = c
        node.value = d
    elif b == 4:  # Link
        c, pos = parse_node(data, pos, nodes)
        node.value = None if c.typ == 'null' else c
    elif b in (0, 5):  # Unset / Null
        node.value = None
    else:
        raise ValueError(f'unknown OBNode type {b} at {pos - 1}')
    return node, pos


def serialize_node(node, out):
    if node.typ == 'ref':
        out += b'\xff'
        out += write_var(node.value)
        return
    if node.typ == 'null':
        out += b'\xfe'
        return
    typ = node.typ
    if typ == 1:
        out += b'\x01'
        out += write_var(len(node.value))
        out += node.value
    elif typ == 2:
        out += b'\x02'
        out += write_var(len(node.value))
        for c in node.value:
            serialize_node(c, out)
    elif typ == 3:
        out += b'\x03'
        out += write_var(len(node.value))
        for k in sorted(node.value.keys()):
            out += write_string(k)
            serialize_node(node.value[k], out)
    elif typ == 4:
        out += b'\x04'
        if node.value is None:
            out += b'\xfe'
        else:
            serialize_node(node.value, out)
    elif typ in (0, 5):
        out += bytes([typ])
    else:
        raise ValueError(f'cannot serialize node type {typ}')


def deep_clone(node):
    if node.typ == 'ref':
        return Node('ref', node.value)
    if node.typ == 2:
        return Node(2, [deep_clone(c) for c in node.value])
    if node.typ == 3:
        return Node(3, {k: deep_clone(v) for k, v in node.value.items()})
    if node.typ == 4:
        return Node(4, deep_clone(node.value) if node.value is not None else None)
    return Node(node.typ, node.value)


def read_bits_rgb(img):
    px = img.load()
    w, h = img.size
    bits = []
    for y in range(h):
        for x in range(w):
            r, g, b, _a = px[x, y]
            bits.append(r & 1)
            bits.append(g & 1)
            bits.append(b & 1)
    out = bytearray()
    for i in range(0, len(bits) - 7, 8):
        v = 0
        for j in range(8):
            v |= bits[i + j] << j
        out.append(v)
    return bytes(out)


def decode_ship(path):
    img = Image.open(path).convert('RGBA')
    raw = read_bits_rgb(img)
    length = struct.unpack('>I', raw[:4])[0]
    if length == 0 or length > len(raw) - 4:
        raise ValueError(f'{path}: bad embedded length {length} (max {len(raw) - 4})')
    payload = raw[4:4 + length]
    if payload[:9] != b'COSMOSHIP':
        raise ValueError(f'{path}: missing COSMOSHIP header')
    return gzip.decompress(payload[9:])


def encode_ship(ob_bytes, out_path):
    payload = b'COSMOSHIP' + gzip.compress(ob_bytes, compresslevel=9, mtime=0)
    need = 4 + len(payload)
    size = 512
    while size * size * 3 // 8 - 4 < need:
        size *= 2
    # Deterministic dark background; only the low bit of each RGB channel carries data.
    img = Image.new('RGBA', (size, size), (20, 24, 32, 255))
    px = img.load()
    raw = bytearray(size * size * 3 // 8)
    raw[0:4] = struct.pack('>I', len(payload))
    raw[4:4 + len(payload)] = payload
    total_bits = need * 8
    # Write only the bytes that belong to the stream; clear their low bits in the pixels.
    for bit_pos in range(total_bits):
        pix = bit_pos // 3
        ch = bit_pos % 3
        x, y = pix % size, pix // size
        r, g, b, a = px[x, y]
        byte_val = raw[bit_pos // 8]
        bit = (byte_val >> (bit_pos % 8)) & 1
        if ch == 0:
            r = (r & 0xFE) | bit
        elif ch == 1:
            g = (g & 0xFE) | bit
        else:
            b = (b & 0xFE) | bit
        px[x, y] = (r, g, b, a)
    out_path.parent.mkdir(parents=True, exist_ok=True)
    img.save(out_path, format='PNG')
    return need, size


def _ship_relative_rect(rect, part_loc, rot, flip_x, size):
    x, y, w, h = rect
    if flip_x:
        x = size[0] - x - w
    if rot == 1:
        x, y, w, h = size[1] - y - h, x, h, w
    elif rot == 2:
        x, y = size[0] - x - w, size[1] - y - h
    elif rot == 3:
        x, y, w, h = y, size[0] - x - w, h, w
    return (x + part_loc[0], y + part_loc[1], w, h)


def _resolve_rule_path(ref, current_dir, game_dir):
    ref = ref.strip().strip('<>')
    if ref.startswith('./') or ref.startswith('../'):
        return os.path.normpath(os.path.join(current_dir, ref))
    d = current_dir
    while True:
        cand = os.path.normpath(os.path.join(d, ref))
        if os.path.exists(cand):
            return cand
        parent = os.path.dirname(d)
        if parent == d:
            break
        d = parent
    cand = os.path.normpath(os.path.join(game_dir, ref))
    if os.path.exists(cand):
        return cand
    return os.path.normpath(os.path.join(current_dir, ref))


def _parse_rule_fields(chain):
    fields = {}
    for text in chain:
        text = re.sub(r'//[^\n]*', '', text)
        m = re.search(r'\bSize\s*=\s*\[\s*(-?\d+)\s*,\s*(-?\d+)\s*\]', text)
        if m:
            fields['Size'] = (int(m.group(1)), int(m.group(2)))
        m = re.search(r'\bPhysicalRect\s*=\s*\[\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\]', text)
        if m:
            fields['PhysicalRect'] = tuple(map(int, m.groups()))
        if re.search(r'\bSaveRect\s*=\s*&\s*PhysicalRect', text):
            fields['SaveRect'] = fields.get('PhysicalRect')
        else:
            m = re.search(r'\bSaveRect\s*=\s*\[\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\]', text)
            if m:
                fields['SaveRect'] = tuple(map(int, m.groups()))
        for key in ('ProhibitBelow', 'ProhibitAbove', 'ProhibitLeft', 'ProhibitRight'):
            m = re.search(r'(?m)^\s*' + key + r'\s*=\s*(\d+)', text)
            if m:
                fields[key] = int(m.group(1))
        m = re.search(r'(?m)^\s*IsRotateable\s*=\s*(true|false)', text)
        if m:
            fields['IsRotateable'] = (m.group(1) == 'true')
        m = re.search(r'(?m)^\s*IsFlippable\s*=\s*(true|false)', text)
        if m:
            fields['IsFlippable'] = (m.group(1) == 'true')
        m = re.search(r'(?m)^\s*AllowedContiguity\s*=\s*\[([^\]]*)\]', text)
        if m:
            fields['AllowedContiguity'] = [x.strip().lower() for x in m.group(1).split(',') if x.strip()]
        for mm in re.finditer(r'(?m)^\s*ProhibitRects\s*$', text):
            i = mm.end()
            while i < len(text) and text[i] in ' \t\r\n':
                i += 1
            if i < len(text) and text[i] == '[':
                depth = 0
                j = i
                while j < len(text):
                    if text[j] == '[':
                        depth += 1
                    elif text[j] == ']':
                        depth -= 1
                        if depth == 0:
                            break
                    j += 1
                rects = []
                for rm in re.finditer(r'\[\s*([A-Za-z0-9_]+)\s*,\s*\[\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*,\s*(-?\d+)\s*\]\s*\]', text[i:j + 1]):
                    rects.append((rm.group(1).lower(), tuple(map(int, rm.groups()[1:]))))
                fields['ProhibitRects'] = rects
        m = re.search(r'(?m)^\s*Prohibits\s*=\s*\[([^\]]*)\]', text)
        if m:
            fields['Prohibits'] = [x.strip().lower() for x in m.group(1).split(',') if x.strip()]
        m = re.search(r'(?m)^\s*ProhibitedBy\s*=\s*\[([^\]]*)\]', text)
        if m:
            fields['ProhibitedBy'] = [x.strip().lower() for x in m.group(1).split(',') if x.strip()]
        m = re.search(r'(?m)^\s*ProhibitedBy\s*:\s*\S+\s*\[([^\]]*)\]', text)
        if m:
            fields['ProhibitedBy'] = [x.strip().lower() for x in m.group(1).split(',') if x.strip()]
    return fields


def _rotate_flip(flags, rot, flip):
    b = flags & 0xFF
    if flip:
        b = (((b & 1) << 2) | ((b & 4) >> 2) | ((b & 0x80) >> 4) | ((b & 8) << 4)
             | ((b & 0x40) >> 2) | ((b & 0x10) << 2) | (b & 0x22)) & 0xFF
    num = rot * 2
    return ((b << num) | (b >> (8 - num))) & 0xFF if num else b


def setup_rule_info(game_dir):
    base = Path(game_dir) / 'Data' / 'ships'
    index = {}
    for root, dirs, files in os.walk(base):
        dirs.sort()
        for f in sorted(files):
            if f.endswith('.rules'):
                index.setdefault(f[:-6], os.path.join(root, f))
    cache = {}

    def load_chain(path):
        chain = []
        seen = set()
        while path and path not in seen:
            seen.add(path)
            text = open(path, encoding='utf-8').read()
            chain.append(text)
            m = re.search(r'(?m)^\s*Part\s*:\s*<([^>]+)>', text)
            path = _resolve_rule_path(m.group(1), os.path.dirname(path), game_dir) if m else None
        chain.reverse()
        return chain

    def info(part_id):
        if part_id in cache:
            return cache[part_id]
        name = part_id.split('.', 1)[1]
        path = index.get(name)
        if not path:
            raise FileNotFoundError(f'rules for part {part_id!r} not found under {base}')
        f = _parse_rule_fields(load_chain(path))
        if 'Size' not in f:
            raise ValueError(f'no Size in {path}')
        cache[part_id] = f
        return f

    def rects(part_id, save_loc, rot, flip_x):
        """Returns (normal_rect, physical_rect, prohibited_rects, allowed_flags) in ship cells."""
        f = info(part_id)
        size = f['Size']
        if not f.get('IsRotateable', True):
            rot = 0
        if not f.get('IsFlippable', False):
            flip_x = False
        save = f.get('SaveRect')
        save_off = (0, 0)
        if save is not None:
            r = _ship_relative_rect(save, (0, 0), rot, flip_x, size)
            save_off = (r[0], r[1])
        loc = (save_loc[0] - save_off[0], save_loc[1] - save_off[1])
        normal = _ship_relative_rect((0, 0, size[0], size[1]), loc, rot, flip_x, size)
        phys = f.get('PhysicalRect')
        physical = _ship_relative_rect(phys, loc, rot, flip_x, size) if phys is not None else normal
        prohibit = []
        for key, mk in (
            ('ProhibitBelow', lambda n: (0, size[1], size[0], n)),
            ('ProhibitAbove', lambda n: (0, -n, size[0], n)),
            ('ProhibitLeft', lambda n: (-n, 0, n, size[1])),
            ('ProhibitRight', lambda n: (size[0], 0, n, size[1])),
        ):
            n = f.get(key, 0)
            if n > 0:
                for cat in f.get('Prohibits', ['default']):
                    prohibit.append((cat, _ship_relative_rect(mk(n), loc, rot, flip_x, size)))
        for cat, rect in f.get('ProhibitRects', []):
            prohibit.append((cat, _ship_relative_rect(rect, loc, rot, flip_x, size)))
        allowed = 0
        for name in f.get('AllowedContiguity', ['top', 'left', 'bottom', 'right']):
            allowed |= ADJACENCY[name]
        allowed = _rotate_flip(allowed, rot, flip_x)
        return normal, physical, prohibit, allowed

    return rects, info


def _cells(rect):
    return {(rect[0] + dx, rect[1] + dy) for dx in range(rect[2]) for dy in range(rect[3])}


def _shift(cells, dx, dy):
    return {(x + dx, y + dy) for x, y in cells}


def part_id_of(part_node):
    data = part_node.value['ID'].value
    ln = data[0]
    return data[1:1 + ln].decode('utf-8')


def shift_node_data(node, key, dx, dy):
    n = node.value[key]
    x, y = struct.unpack('<2i', n.value)
    n.value = struct.pack('<2i', x + dx, y + dy)


def make_part(part_id, x, y, rot=0, flip=False):
    return Node(3, {
        'ID': Node(1, bw_string(part_id)),
        'Location': Node(1, struct.pack('<2i', x, y)),
        'Rotation': Node(1, struct.pack('<i', rot)),
        'FlipX': Node(1, b'\x01' if flip else b'\x00'),
    })


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--game', default=os.environ.get('COSMOTEER_GAME', r'D:\steam\steamapps\common\Cosmoteer'))
    ap.add_argument('--out-dir', default=str(Path(__file__).resolve().parent.parent / 'mod' / 'ships' / 'heavy_grid'))
    args = ap.parse_args()

    template = Path(args.game) / TEMPLATE_REL
    if not template.exists():
        raise FileNotFoundError(template)
    ob = decode_ship(template)
    nodes = []
    root, pos = parse_node(ob, 0, nodes)
    if pos != len(ob) or root.typ != 3:
        raise ValueError('template OBNode parse mismatch')
    base_parts = root.value['Parts'].value
    base_doors = root.value['Doors'].value
    if len(base_parts) != PARTS_PER_CORE or len(base_doors) != DOORS_PER_CORE:
        raise ValueError(f'unexpected Model-L layout: parts={len(base_parts)} doors={len(base_doors)}')

    out_root = deep_clone(root)
    for key, value in [('Name', 'Heavy Grid 2220'), ('Author', 'Global War test'), ('Description', '2000+ part grid-limit test ship: 2x Model-L core + structure grid')]:
        out_root.value[key] = Node(1, bw_string(value))

    rects, rule_info = setup_rule_info(args.game)

    # Collect all placed parts as tuples: (part_id, save_loc, rot, flip_x, part_node_or_None).
    placed = []
    for shift in (0, CORE_SHIFT_X):
        for p in base_parts:
            cp = deep_clone(p)
            shift_node_data(cp, 'Location', shift, 0)
            placed.append((part_id_of(cp), struct.unpack('<2i', cp.value['Location'].value),
                           struct.unpack('<i', cp.value['Rotation'].value)[0],
                           cp.value['FlipX'].value[0] != 0, cp))
    doors = []
    for shift in (0, CORE_SHIFT_X):
        for d in base_doors:
            cd = deep_clone(d)
            shift_node_data(cd, 'Cell', shift, 0)
            doors.append(cd)

    # Compute core normal/physical/prohibited cells to place the filler grid safely.
    core_normal = set()
    core_prohibited = set()
    for pid, save_loc, rot, flip_x, _node in placed:
        normal, _physical, prohibited, _allowed = rects(pid, save_loc, rot, flip_x)
        core_normal |= _cells(normal)
        for cat, pr in prohibited:
            if cat == 'default':
                core_prohibited |= _cells(pr)
    # placed already contains both shifted cores, so the occupied/prohibited union is final.
    all_normal = set(core_normal)
    all_prohibited = set(core_prohibited)

    filler = {(x, y) for x in range(FILL_X0, FILL_X1 + 1) for y in range(FILL_Y0, FILL_Y1 + 1)}
    filler -= all_prohibited
    filler -= all_normal
    for path in PATHS:
        for cell in path:
            if cell in all_normal or cell in all_prohibited:
                raise ValueError(f'attachment cell {cell} is normal or prohibited')
            filler.add(cell)
    overlap = filler & all_normal
    forbidden_hit = filler & all_prohibited
    if overlap or forbidden_hit:
        raise ValueError(f'filler overlaps core normal rects {sorted(overlap)[:4]} or prohibited cells {sorted(forbidden_hit)[:4]}')

    for cell in sorted(filler):
        placed.append(('cosmoteer.structure', cell, 0, False, None))

    # Exact validity mirror of BlueprintPartsManager/BlueprintContiguityManager/BlueprintPart:
    # normal-rect overlap (HasPartAt), prohibited zones by ProhibitedBy category, and allowed
    # contiguity in both directions over PhysicalRect.
    parts = []
    part_geo = []
    normal_owner = {}
    phys_owner = {}
    prohibit_cells = set()
    for idx, (pid, save_loc, rot, flip_x, node) in enumerate(placed):
        normal, physical, prohibited, allowed = rects(pid, save_loc, rot, flip_x)
        nc = _cells(normal)
        if any(c in normal_owner for c in nc):
            raise ValueError(f'normal-rect overlap for {pid} at {save_loc}')
        for c in nc:
            normal_owner[c] = idx
        pc = _cells(physical)
        for c in pc:
            if c in phys_owner:
                raise ValueError(f'physical-rect overlap for {pid} at {save_loc} with {placed[phys_owner[c]][0]}')
            phys_owner[c] = idx
        for cat, pr in prohibited:
            if cat == 'default':
                prohibit_cells |= _cells(pr)
        rules = rule_info(pid)
        prohibited_by = rules.get('ProhibitedBy', [])
        part_geo.append({'pid': pid, 'normal': normal, 'physical': physical, 'allowed': allowed,
                         'prohibited_by': prohibited_by, 'save_loc': save_loc, 'rot': rot, 'flip': flip_x})
        parts.append(node if node is not None else make_part(pid, save_loc[0], save_loc[1], rot, flip_x))

    prohibited_parts = []
    for idx, g in enumerate(part_geo):
        if 'default' in g['prohibited_by'] and any(c in prohibit_cells for c in _cells(g['physical'])):
            prohibited_parts.append((g['pid'], g['save_loc']))
    if prohibited_parts:
        raise ValueError(f'ProhibitedZones for {len(prohibited_parts)} parts: {prohibited_parts[:4]}')

    adj = [set() for _ in part_geo]
    for idx, g in enumerate(part_geo):
        flags = g['allowed']
        x0, y0, w, h = g['physical']
        x1, y1 = x0 + w, y0 + h
        cells = []
        if flags & ADJACENCY['top']:
            cells += [((x, y0 - 1), ADJACENCY['top']) for x in range(x0, x1)]
        if flags & ADJACENCY['right']:
            cells += [((x1, y), ADJACENCY['right']) for y in range(y0, y1)]
        if flags & ADJACENCY['bottom']:
            cells += [((x, y1), ADJACENCY['bottom']) for x in range(x1 - 1, x0 - 1, -1)]
        if flags & ADJACENCY['left']:
            cells += [((x0 - 1, y), ADJACENCY['left']) for y in range(y1 - 1, y0 - 1, -1)]
        for cell, adir in cells:
            other = phys_owner.get(cell)
            if other is None or other == idx:
                continue
            back = _rotate_flip(part_geo[other]['allowed'], 2, False)
            if adir & back:
                adj[idx].add(other)
                adj[other].add(idx)
    start = 0
    seen = {start}
    stack = [start]
    while stack:
        v = stack.pop()
        for w in adj[v]:
            if w not in seen:
                seen.add(w)
                stack.append(w)
    if len(seen) != len(part_geo):
        raise ValueError(f'NotContiguous: reached {len(seen)} of {len(part_geo)} parts')

    out_root.value['Parts'] = Node(2, parts)
    out_root.value['Doors'] = Node(2, doors)

    # Validate part counts and blueprint (normal) bounds using vanilla rules sizes/offsets.
    min_x = min_y = 10 ** 9
    max_x = max_y = -10 ** 9
    for g in part_geo:
        x, y, w, h = g['normal']
        min_x, min_y = min(min_x, x), min(min_y, y)
        max_x, max_y = max(max_x, x + w), max(max_y, y + h)
    width_tiles = max_x - min_x
    height_tiles = max_y - min_y
    if len(parts) < 2000:
        raise ValueError(f'part count {len(parts)} < 2000')
    if width_tiles <= 120:
        raise ValueError(f'width {width_tiles} does not exceed vanilla 120x120')
    if width_tiles > 1000 or height_tiles > 1000:
        raise ValueError(f'bounds {width_tiles}x{height_tiles} exceed Huge 1000x1000')

    out = bytearray()
    serialize_node(out_root, out)
    out_dir = Path(args.out_dir)
    png_path = out_dir / 'heavy_grid.ship.png'
    need, img_size = encode_ship(bytes(out), png_path)

    # Self-check: decode the written PNG and verify the payload round-trips.
    if decode_ship(png_path) != bytes(out):
        raise ValueError('written PNG does not round-trip')

    sha = hashlib.sha256(png_path.read_bytes()).hexdigest()
    meta = {
        'id': 'globalwar.heavy_grid',
        'file': 'heavy_grid.ship.png',
        'parts': len(parts),
        'doors': len(doors),
        'width_tiles': width_tiles,
        'height_tiles': height_tiles,
        'min_x': min_x,
        'max_x': max_x,
        'min_y': min_y,
        'max_y': max_y,
        'png_sha256': sha,
        'png_bytes': png_path.stat().st_size,
        'image_size': img_size,
        'embedded_bytes': need,
        'source_template': 'Data/builtin_ships/Starter/Model-L.ship.png',
        'generator': 'scripts/build_heavy_grid_ship.py',
    }
    (out_dir / 'heavy_grid.meta.json').write_text(json.dumps(meta, indent=2) + '\n', encoding='utf-8')
    print(json.dumps(meta, indent=2))


if __name__ == '__main__':
    try:
        main()
    except Exception as exc:  # noqa: BLE001 - CLI should fail loudly with a readable reason
        print('ERROR:', exc, file=sys.stderr)
        sys.exit(1)
