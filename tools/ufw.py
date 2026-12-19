"""Writer side: typetree serializer, serialized-file builder, UnityFS packer."""
import struct, sys
sys.path.insert(0, '.')
from ufs import *

def ser(sf, node, v, out):
    e = sf.e; t = node.type
    def al():
        while len(out) % 4: out.append(0)
    if t in PRIM:
        fmt, sz = PRIM[t]
        out += struct.pack(e + fmt, v)
        if node.flag & 0x4000: al()
        return
    if t == 'string':
        b = v.encode('utf-8'); out += struct.pack(e + 'i', len(b)); out += b; al(); return
    if len(node.children) == 1 and node.children[0].type == 'Array':
        ser(sf, node.children[0], v, out)
        if node.flag & 0x4000: al()
        return
    if t == 'Array':
        el = node.children[1]
        out += struct.pack(e + 'i', len(v))
        if isinstance(v, (bytes, bytearray)): out += v
        else:
            for x in v: ser(sf, el, x, out)
        if node.flag & 0x4000: al()
        return
    for c in node.children: ser(sf, c, v[c.name], out)
    if node.flag & 0x4000: al()

def obj_bytes(sf, obj):
    return sf.d[obj[1]:obj[1]+obj[2]]

def serialize_obj(sf, type_index, val):
    out = bytearray(); ser(sf, sf.types[type_index][1], val, out); return bytes(out)

def build_sf(sf, entries):
    """entries: list of (path_id, type_index, data bytes). returns serialized file bytes"""
    d = sf.d
    head = bytearray(d[48:sf.p_cnt])
    pos = 48 + len(head)
    body = bytearray(struct.pack('<i', len(entries)))
    pos += 4
    # data layout
    doff_rel = []; cur = 0
    for pid, ti, data in entries:
        cur = (cur + 7) & ~7; doff_rel.append(cur); cur += len(data)
    data_total = cur
    for (pid, ti, data), off in zip(entries, doff_rel):
        while (48 + len(head) + len(body)) % 4: body.append(0)
        body += struct.pack('<qqIi', pid, off, len(data), ti)
    tail = d[sf.p_end:sf.meta_end]
    meta = bytes(head) + bytes(body) + tail
    meta_end = 48 + len(meta)
    doff = (meta_end + 15) & ~15
    data = bytearray()
    for (pid, ti, dd), off in zip(entries, doff_rel):
        while len(data) < off: data.append(0)
        data += dd
    total = doff + len(data)
    hdr = bytearray(d[:48])
    hdr[20:48] = struct.pack('>Iqq', len(meta), total, doff) + d[40:48]
    return bytes(hdr) + meta + b'\0' * (doff - meta_end) + bytes(data)

def pack_bundle(b, node_data, unity='2022.3.43f1'):
    """b: original Bundle (for the node name/flags); node_data: {name: bytes}. Uncompressed single block."""
    names = list(b.files.keys())
    blob = b''.join(node_data[n] for n in names)
    info = bytearray(16)  # hash
    info += struct.pack('>i', 1) + struct.pack('>IIH', len(blob), len(blob), 0)
    info += struct.pack('>i', len(names))
    off = 0
    for n in names:
        nf = 4 if not n.endswith(('.resS', '.resource')) else 0
        info += struct.pack('>qqI', off, len(node_data[n]), nf) + n.encode() + b'\0'
        off += len(node_data[n])
    flags = 0x40 | 0x200
    hdr = bytearray(b'UnityFS\0' + struct.pack('>I', 8) + b'5.x.x\0' + unity.encode() + b'\0')
    hdr_len_placeholder = len(hdr) + 8 + 12
    p = hdr_len_placeholder
    p = (p + 15) & ~15
    info_start = p
    p += len(info)
    p = (p + 15) & ~15
    total = p + len(blob)
    hdr += struct.pack('>QIII', total, len(info), len(info), flags)
    hdr += b'\0' * (info_start - len(hdr))
    hdr += info
    hdr += b'\0' * (p - len(hdr))
    return bytes(hdr) + blob
