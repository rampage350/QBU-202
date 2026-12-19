#!/usr/bin/env python3
"""Re-orient the slot nodes that take stock EFT attachments (see rots.py).
usage: fix_attach_rot.py <bundle dir in> <bundle dir out>"""
import sys, os
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from fix_bundles import Edit
from rots import FIX, MODPLACER_ROT

def patch(src, dst, part):
    e = Edit(src); e.index()
    for node, q in FIX.get(part, {}).items():
        tp = e.find(node)
        old = e.get(tp)['m_LocalRotation']
        e.set_tf(tp, rot=dict(zip('xyzw', q)))
        print('  %s/%s rot %s -> %s' % (part, node, tuple(round(old[k], 3) for k in 'xyzw'), tuple(round(v, 3) for v in q)))
    if part in MODPLACER_ROT:
        n = 0
        for pid, c in e.cls.items():
            if c != 114 or pid in e.deleted: continue
            d = e.get(pid)
            if 'ModRotation' in d:
                d['ModRotation'] = dict(zip('xyz', MODPLACER_ROT[part])); e.put(pid); n += 1
        assert n == 1, 'expected 1 ModPlacer in %s, found %d' % (part, n)
        print('  %s ModPlacer.ModRotation -> %s' % (part, MODPLACER_ROT[part]))
    return e.save(dst)

if __name__ == '__main__':
    src, dst = sys.argv[1], sys.argv[2]
    os.makedirs(dst, exist_ok=True)
    for f in sorted(os.listdir(src)):
        s = os.path.join(src, f); part = f[:-len('.bundle')]
        if part in FIX or part in MODPLACER_ROT: patch(s, dst, part)
        else: open(os.path.join(dst, f), 'wb').write(open(s, 'rb').read())
