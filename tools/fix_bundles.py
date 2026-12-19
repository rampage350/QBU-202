#!/usr/bin/env python3
"""Fix the QBU202 AssetBundles so the in-game rifle matches the Unity assembly.

usage: fix_bundles.py <bundle dir in> <bundle dir out>
"""
import sys, os, random, copy
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
from dump import load
from ufw import *

MODEL = 'Weapon_root/Weapon_root_anim/weapon/qbu202_model'
RIG = 'Weapon_root/Weapon_root_anim/weapon'
S2 = 0.7071067811865476  # sin/cos 45deg
Q_ID = {'x': 0.0, 'y': 0.0, 'z': 0.0, 'w': 1.0}
Q_MINUS90X = {'x': -0.7071068286895752, 'y': 0.0, 'z': 0.0, 'w': 0.7071067094802856}


class Edit:
    def __init__(self, path):
        self.path = path
        self.b, self.sf = load(path)
        self.cab = next(iter(self.b.files))
        self.ents = {}        # pid -> [type_index, bytes]
        self.order = []
        for o in self.sf.objs:
            self.ents[o[0]] = [o[3], obj_bytes(self.sf, o)]
            self.order.append(o[0])
        self.cls = {o[0]: o[4] for o in self.sf.objs}
        self.tidx = {o[4]: o[3] for o in self.sf.objs}
        self.cache = {}
        self.rng = random.Random(0x51B02)
        self.deleted = set()

    # ---- object access
    def get(self, pid):
        if pid not in self.cache:
            ti, data = self.ents[pid]
            saved = self.sf.d
            try:
                self.sf.d = data; self.sf.p = 0
                self.cache[pid] = self.sf._rd(self.sf.types[ti][1])
            finally:
                self.sf.d = saved
        return self.cache[pid]

    def put(self, pid):
        ti = self.ents[pid][0]
        self.ents[pid][1] = serialize_obj(self.sf, ti, self.cache[pid])

    def new_id(self):
        while True:
            v = self.rng.getrandbits(63)
            if v not in self.ents: return v

    # ---- hierarchy
    def index(self):
        self.tf = {p: self.get(p) for p, c in self.cls.items() if c == 4 and p in self.ents}
        self.go_of = {p: t['m_GameObject']['m_PathID'] for p, t in self.tf.items()}
        self.root = [p for p, t in self.tf.items() if t['m_Father']['m_PathID'] == 0][0]
        self.paths = {}
        def rec(pid, prefix):
            for c in self.tf[pid]['m_Children']:
                cp = c['m_PathID']
                n = self.get(self.go_of[cp])['m_Name']
                p = (prefix + '/' + n) if prefix else n
                self.paths.setdefault(p, []).append(cp)
                rec(cp, p)
        rec(self.root, '')

    def find(self, path):
        r = self.paths.get(path)
        assert r and len(r) == 1, 'path not unique/found: %s (%s)' % (path, r)
        return r[0]

    def rename(self, path, new):
        tp = self.find(path)
        gp = self.go_of[tp]
        self.get(gp)['m_Name'] = new
        self.put(gp)

    def set_tf(self, tp, pos=None, rot=None):
        if pos is not None: self.get(tp)['m_LocalPosition'] = dict(zip('xyz', pos))
        if rot is not None: self.get(tp)['m_LocalRotation'] = dict(rot)
        self.put(tp)

    def delete_subtree(self, path):
        tp = self.find(path)
        stack = [tp]
        parent = self.tf[tp]['m_Father']['m_PathID']
        while stack:
            t = stack.pop()
            stack += [c['m_PathID'] for c in self.tf[t]['m_Children']]
            gp = self.go_of[t]
            self.deleted.add(t); self.deleted.add(gp)
            for c in self.get(gp)['m_Component']:
                self.deleted.add(c['component']['m_PathID'])
        par = self.get(parent)
        par['m_Children'] = [c for c in par['m_Children'] if c['m_PathID'] != tp]
        self.put(parent)

    def add_node(self, parent_path, name, pos, rot):
        pp = self.find(parent_path)
        gp, tp = self.new_id(), self.new_id()
        go = {'m_Component': [{'component': {'m_FileID': 0, 'm_PathID': tp}}], 'm_Layer': 0, 'm_Name': name, 'm_Tag': 0, 'm_IsActive': True}
        tf = {'m_GameObject': {'m_FileID': 0, 'm_PathID': gp}, 'm_LocalRotation': dict(rot), 'm_LocalPosition': dict(zip('xyz', pos)),
              'm_LocalScale': {'x': 1.0, 'y': 1.0, 'z': 1.0}, 'm_Children': [], 'm_Father': {'m_FileID': 0, 'm_PathID': pp}}
        self.ents[gp] = [self.tidx[1], serialize_obj(self.sf, self.tidx[1], go)]
        self.ents[tp] = [self.tidx[4], serialize_obj(self.sf, self.tidx[4], tf)]
        self.cls[gp] = 1; self.cls[tp] = 4
        self.order += [gp, tp]
        par = self.get(pp)
        par['m_Children'].append({'m_FileID': 0, 'm_PathID': tp})
        self.put(pp)
        self.added = getattr(self, 'added', []) + [gp, tp]
        return tp

    def fix_assetbundle(self):
        ab = [p for p, c in self.cls.items() if c == 142][0]
        d = self.get(ab)
        table = [e for e in d['m_PreloadTable'] if not (e['m_FileID'] == 0 and e['m_PathID'] in self.deleted)]
        for p in getattr(self, 'added', []):
            table.append({'m_FileID': 0, 'm_PathID': p})
        d['m_PreloadTable'] = table
        for kv in d['m_Container']:
            kv['second']['preloadSize'] = len(table)
        self.put(ab)

    def check_dangling(self):
        bad = []
        def walk(v, owner):
            if isinstance(v, dict):
                if 'm_PathID' in v and v.get('m_FileID') == 0 and v['m_PathID'] in self.deleted:
                    bad.append(owner)
                for x in v.values(): walk(x, owner)
            elif isinstance(v, list):
                for x in v: walk(x, owner)
        for p in self.order:
            if p in self.deleted or self.cls[p] == 74 : continue
            walk(self.get(p), (p, self.cls[p]))
        return bad

    def save(self, out_dir):
        for p in self.deleted:
            self.ents.pop(p, None)
        order = [p for p in self.order if p in self.ents]
        entries = [(p, self.ents[p][0], self.ents[p][1]) for p in order]
        sfbytes = build_sf(self.sf, entries)
        blob = pack_bundle(self.b, {self.cab: sfbytes})
        dst = os.path.join(out_dir, os.path.basename(self.path))
        open(dst, 'wb').write(blob)
        return dst


def fix_weapon(src, dst):
    e = Edit(src); e.index()
    # 1. attach-node names -> the server slot ids
    e.rename(MODEL + '/mod_receiver', 'mod_reciever')               # EFT slot id keeps the vanilla typo
    e.rename(MODEL + '/mod_stock', 'mod_stock_001')
    e.rename(RIG + '/weapon_slide1/weapon_slide2/bolt_rotor/qbu_mod_bolt', 'mod_charge')
    e.rename(RIG + '/weapon_trigger/qbu_mod_trigger', 'mod_trigger')
    e.index()
    # 2. remove the demo assembly baked into the weapon prefab (parts come from their own bundles)
    for p in [MODEL + '/mod_reciever/qbu202_receiver',
              MODEL + '/mod_pistol_grip/qbu202_pistol_grip',
              MODEL + '/mod_stock_001/qbu202_stock',
              MODEL + '/mod_barrel/qbu202_barrel_long',
              MODEL + '/mod_handguard/qbu202_handguard_standard',
              RIG + '/weapon_slide1/weapon_slide2/bolt_rotor/mod_charge/qbu202_bolt',
              RIG + '/weapon_trigger/mod_trigger/qbu202_trigger',
              RIG + '/mod_magazine/qbu_mod_magazine/mag_qbu202_standard']:
        e.delete_subtree(p)
    # weapon level mod_foregrip (no such weapon slot; the foregrip slot lives on the handguard) incl. the baked tactical grip
    e.index()
    e.delete_subtree(MODEL + '/mod_foregrip')
    e.index()
    # 3. attach nodes for the slots the server adds but the prefab never had (top rail of the receiver, rail top = y 0.090)
    for name, z in (('mod_scope', 0.047), ('mod_sight_rear', -0.060), ('mod_mount', 0.100), ('mod_mount_000', -0.020)):
        e.add_node(MODEL, name, (0.0, 0.0900, z), Q_MINUS90X)
    e.fix_assetbundle()
    bad = e.check_dangling()
    assert not bad, bad[:5]
    return e.save(dst)


def fix_mag(src, dst):
    e = Edit(src); e.index()
    # the weapon's mod_magazine node is in the rig frame, the part was authored in the Unity (Y up / Z forward) frame:
    # bake the +90deg X conversion (the one the removed qbu_mod_magazine wrapper did) into the mesh and cartridge nodes.
    def conv(p): return (p['x'], -p['z'], p['y'])
    for path, ps in list(e.paths.items()):
        leaf = path.split('/')[-1]
        if leaf.endswith('_mesh') or leaf.startswith('patron_'):
            tp = ps[0]
            t = e.get(tp)
            e.set_tf(tp, pos=conv(t['m_LocalPosition']), rot=Q_ID)
    return e.save(dst)


def fix_handguard(src, dst):
    e = Edit(src); e.index()
    tp = e.find('mod_foregrip')
    t = e.get(tp)['m_LocalPosition']
    # weapon-level foregrip node of the Unity assembly: (0, 0.0503, 0.2196) minus handguard node (0, 0.0652, 0.1885)
    e.set_tf(tp, pos=(0.0, -0.0149, 0.0311))
    return e.save(dst)


if __name__ == '__main__':
    src, dst = sys.argv[1], sys.argv[2]
    os.makedirs(dst, exist_ok=True)
    for f in sorted(os.listdir(src)):
        s = os.path.join(src, f)
        if f == 'weapon_qbu202.bundle': print('weapon ->', fix_weapon(s, dst))
        elif f.startswith('mag_qbu202_') : print('mag ->', fix_mag(s, dst))
        elif f == 'qbu202_handguard_standard.bundle': print('handguard ->', fix_handguard(s, dst))
        else:
            open(os.path.join(dst, f), 'wb').write(open(s, 'rb').read())
