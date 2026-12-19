#!/usr/bin/env python3
"""Minimal UnityFS + SerializedFile typetree reader."""
import struct, lzma, sys, io

def lz4_block(src, usize):
    dst = bytearray()
    i = 0; n = len(src)
    while i < n:
        tok = src[i]; i += 1
        ll = tok >> 4
        if ll == 15:
            while True:
                b = src[i]; i += 1; ll += b
                if b != 255: break
        dst += src[i:i+ll]; i += ll
        if i >= n: break
        off = src[i] | (src[i+1] << 8); i += 2
        ml = tok & 15
        if ml == 15:
            while True:
                b = src[i]; i += 1; ml += b
                if b != 255: break
        ml += 4
        st = len(dst) - off
        if off >= ml: dst += dst[st:st+ml]
        else:
            for k in range(ml): dst.append(dst[st+k])
    return bytes(dst)

def decomp(data, flags, usize):
    t = flags & 0x3F
    if t == 0: return data
    if t == 1:
        d = lzma.LZMADecompressor(lzma.FORMAT_RAW, filters=[{'id': lzma.FILTER_LZMA1, 'dict_size': 1<<24, 'lc': data[0]%9, 'lp': (data[0]//9)%5, 'pb': data[0]//45}])
        # props 5 bytes
        pb = data[0]; dic = struct.unpack('<I', data[1:5])[0]
        lc = pb % 9; pb //= 9; lp = pb % 5; pbb = pb // 5
        d = lzma.LZMADecompressor(lzma.FORMAT_RAW, filters=[{'id': lzma.FILTER_LZMA1, 'dict_size': max(dic, 4096), 'lc': lc, 'lp': lp, 'pb': pbb}])
        return d.decompress(data[5:], usize)
    if t in (2, 3): return lz4_block(data, usize)
    raise Exception('comp %d' % t)

class Bundle:
    def __init__(self, path):
        b = open(path, 'rb').read(); self.raw = b
        p = 0
        def cstr():
            nonlocal p
            e = b.index(b'\0', p); s = b[p:e].decode(); p = e+1; return s
        assert cstr() == 'UnityFS'
        ver = struct.unpack_from('>I', b, p)[0]; p += 4
        cstr(); self.unity = cstr()
        size, cbi, ubi, flags = struct.unpack_from('>QIII', b, p); p += 20
        if ver >= 7: p = (p + 15) & ~15
        if flags & 0x80:
            info = b[len(b)-cbi:]
        else:
            info = b[p:p+cbi]; p += cbi
            if flags & 0x200: p = (p + 15) & ~15
        info = decomp(info, flags, ubi)
        q = 16
        nb = struct.unpack_from('>i', info, q)[0]; q += 4
        blocks = []
        for _ in range(nb):
            u, c, f = struct.unpack_from('>IIH', info, q); q += 10; blocks.append((u, c, f))
        nn = struct.unpack_from('>i', info, q)[0]; q += 4
        nodes = []
        for _ in range(nn):
            off, sz, fl = struct.unpack_from('>qqI', info, q); q += 20
            e = info.index(b'\0', q); name = info[q:e].decode(); q = e+1
            nodes.append((off, sz, fl, name))
        out = bytearray()
        for u, c, f in blocks:
            out += decomp(b[p:p+c], f, u); p += c
        self.files = {name: bytes(out[off:off+sz]) for off, sz, fl, name in nodes}

class TT:  # typetree node
    __slots__ = ('type', 'name', 'level', 'size', 'flag', 'children')

class SF:
    def __init__(self, data):
        self.d = data
        d = data
        meta, fsz, ver, doff = struct.unpack_from('>IIII', d, 0); p = 16
        self.version = ver
        if ver >= 22:
            meta, fsz, doff = struct.unpack_from('>Iqq', d, 20)  # after endian/reserved? handled below
        endian = d[p]; p += 4
        if ver >= 22:
            meta = struct.unpack_from('>I', d, p)[0]; fsz = struct.unpack_from('>q', d, p+4)[0]; doff = struct.unpack_from('>q', d, p+12)[0]; p += 28
        self.doff = doff
        self.e = '<' if endian == 0 else '>'
        e = self.e
        def rd(fmt):
            nonlocal p
            v = struct.unpack_from(e + fmt, d, p); p += struct.calcsize(fmt); return v if len(v) > 1 else v[0]
        def cs():
            nonlocal p
            en = d.index(b'\0', p); s = d[p:en].decode(); p = en+1; return s
        self.unity = cs(); self.platform = rd('I'); tt = d[p] != 0; p += 1
        nt = rd('i'); self.types = []
        for _ in range(nt):
            cid = rd('i')
            stripped = d[p]; p += 1
            sidx = rd('h')
            if cid == 114: p += 16
            p += 16
            root = None
            if tt:
                nn = rd('I'); sbs = rd('I')
                nsz = 32 if ver >= 19 else 24
                nodes = []
                for i in range(nn):
                    if ver >= 19:
                        v, lvl, fl, tso, nso, bs, idx, mf, rth = struct.unpack_from(e + 'HBBIIiiiQ', d, p)
                    else:
                        v, lvl, fl, tso, nso, bs, idx, mf = struct.unpack_from(e + 'HBBIIiii', d, p)
                    p += nsz
                    nodes.append((lvl, tso, nso, bs, mf))
                sb = d[p:p+sbs]; p += sbs
                common = None
                def gs(o):
                    if o & 0x80000000:
                        return COMMON.get(o & 0x7FFFFFFF, '?%d' % (o & 0x7FFFFFFF))
                    en = sb.index(b'\0', o); return sb[o:en].decode()
                stack = []
                for lvl, tso, nso, bs, mf in nodes:
                    n = TT(); n.type = gs(tso); n.name = gs(nso); n.level = lvl; n.size = bs; n.flag = mf; n.children = []
                    while stack and stack[-1].level >= lvl: stack.pop()
                    if stack: stack[-1].children.append(n)
                    else: root = n
                    stack.append(n)
                if ver >= 21:
                    nd = rd('i'); p += 4*nd
            self.types.append((cid, root))
        self.p_cnt = p
        nobj = rd('i'); self.objs = []
        for _ in range(nobj):
            p = (p + 3) & ~3
            pid = rd('q')
            if ver >= 22: bs = rd('q')
            else: bs = rd('I')
            bsz = rd('I'); ti = rd('i')
            cid = self.types[ti][0] if ver >= 16 else ti
            self.objs.append((pid, bs + doff, bsz, ti, cid))
        self.p_end = p
        self.meta_end = 48 + struct.unpack_from('>I', d, 20)[0]
        ns = rd('i')
        for _ in range(ns):
            rd('i'); p = (p + 3) & ~3; rd('q')
        nex = rd('i'); self.externals = []
        for _ in range(nex):
            cs(); p += 16; rd('i'); self.externals.append(cs())

    def read(self, obj):
        pid, off, sz, ti, cid = obj
        root = self.types[ti][1]
        self.p = off
        return self._rd(root)

    def _rd(self, n):
        d = self.d; e = self.e
        t = n.type
        if t in PRIM:
            fmt, sz = PRIM[t]
            v = struct.unpack_from(e + fmt, d, self.p)[0]; self.p += sz
            if n.flag & 0x4000: self.p = (self.p + 3) & ~3
            return v
        if t == 'string':
            ln = struct.unpack_from(e + 'i', d, self.p)[0]; self.p += 4
            s = d[self.p:self.p+ln].decode('utf-8', 'replace'); self.p += ln
            self.p = (self.p + 3) & ~3
            return s
        if t == 'Array' or (n.children and n.children[0].type == 'int' and n.children[0].name == 'size' and len(n.children) == 2 and n.children[1].name == 'data' and t != 'string' and False):
            pass
        if len(n.children) == 1 and n.children[0].type == 'Array':
            # wrapper (vector / map / TypelessData)
            r = self._rd(n.children[0])
            if n.flag & 0x4000: self.p = (self.p + 3) & ~3
            return r
        if t == 'Array':
            cnt = struct.unpack_from(e + 'i', d, self.p)[0]; self.p += 4
            el = n.children[1]
            if el.type in ('UInt8', 'char', 'SInt8') :
                v = d[self.p:self.p+cnt]; self.p += cnt
                if n.flag & 0x4000: self.p = (self.p + 3) & ~3
                return v
            out = [self._rd(el) for _ in range(cnt)]
            if n.flag & 0x4000: self.p = (self.p + 3) & ~3
            return out
        r = {}
        for c in n.children: r[c.name] = self._rd(c)
        if n.flag & 0x4000: self.p = (self.p + 3) & ~3
        return r

PRIM = {'int': ('i', 4), 'SInt32': ('i', 4), 'unsigned int': ('I', 4), 'UInt32': ('I', 4), 'SInt64': ('q', 8), 'long long': ('q', 8),
        'UInt64': ('Q', 8), 'unsigned long long': ('Q', 8), 'FileSize': ('Q', 8), 'float': ('f', 4), 'double': ('d', 8), 'bool': ('?', 1),
        'UInt8': ('B', 1), 'char': ('B', 1), 'SInt8': ('b', 1), 'short': ('h', 2), 'SInt16': ('h', 2), 'unsigned short': ('H', 2), 'UInt16': ('H', 2),
        'Type*': ('i', 4)}
COMMON = {}

_CS = "AABB\0AnimationClip\0AnimationCurve\0AnimationState\0Array\0Base\0BitField\0bitset\0bool\0char\0ColorRGBA\0Component\0data\0deque\0double\0dynamic_array\0FastPropertyName\0first\0float\0Font\0GameObject\0Generic Mono\0GradientNEW\0GUID\0GUIStyle\0int\0list\0long long\0map\0Matrix4x4f\0MdFour\0MonoBehaviour\0MonoScript\0m_ByteSize\0m_Curve\0m_EditorClassIdentifier\0m_EditorHideFlags\0m_Enabled\0m_ExtensionPtr\0m_GameObject\0m_Index\0m_IsArray\0m_IsStatic\0m_MetaFlag\0m_Name\0m_ObjectHideFlags\0m_PrefabInternal\0m_PrefabParentObject\0m_Script\0m_StaticEditorFlags\0m_Type\0m_Version\0Object\0pair\0PPtr<Component>\0PPtr<GameObject>\0PPtr<Material>\0PPtr<MonoBehaviour>\0PPtr<MonoScript>\0PPtr<Object>\0PPtr<Prefab>\0PPtr<Sprite>\0PPtr<TextAsset>\0PPtr<Texture>\0PPtr<Texture2D>\0PPtr<Transform>\0Prefab\0Quaternionf\0Rectf\0RectInt\0RectOffset\0second\0set\0short\0size\0SInt16\0SInt32\0SInt64\0SInt8\0staticvector\0string\0TextAsset\0TextMesh\0Texture\0Texture2D\0Transform\0TypelessData\0UInt16\0UInt32\0UInt64\0UInt8\0unsigned int\0unsigned long long\0unsigned short\0vector\0Vector2f\0Vector3f\0Vector4f\0m_ScriptingClassIdentifier\0Gradient\0Type*\0int2_storage\0int3_storage\0BoundsInt\0m_CorrespondingSourceObject\0m_PrefabInstance\0m_PrefabAsset\0FileSize\0Hash128\0"
_o = 0
for _s in _CS.split("\0")[:-1]:
    COMMON[_o] = _s; _o += len(_s) + 1
