import sys; sys.path.insert(0,'.')
from dump import *
CN={1:'GO',4:'Tf',23:'MR',33:'MF',65:'BoxCol',74:'AnimClip',95:'Animator',114:'Mono',115:'MonoScript',142:'AssetBundle',205:'LODGroup',137:'SkinnedMR',111:'Animation',64:'MeshCol'}
def tree(path, show_comp=True, maxdepth=99):
    b, sf = load(path)
    objs={o[0]:o for o in sf.objs}
    cache={}
    def get(pid):
        if pid not in cache: cache[pid]=sf.read(objs[pid])
        return cache[pid]
    tfs={pid:get(pid) for pid,o in objs.items() if o[4]==4}
    roots=[pid for pid,t in tfs.items() if t['m_Father']['m_PathID']==0]
    def f3(v): return '(%.4f,%.4f,%.4f)'%(v['x'],v['y'],v['z'])
    def f4(v): return '(%.3f,%.3f,%.3f,%.3f)'%(v['x'],v['y'],v['z'],v['w'])
    def rec(pid,depth):
        t=tfs[pid]; go=get(t['m_GameObject']['m_PathID'])
        comps=[]
        for c in go['m_Component']:
            cp=c['component']['m_PathID']
            if cp in objs:
                cid=objs[cp][4]
                if cid not in (4,): comps.append(CN.get(cid,str(cid)))
        print('  '*depth+go['m_Name'], 'pos',f3(t['m_LocalPosition']),'rot',f4(t['m_LocalRotation']),'sc',f3(t['m_LocalScale']), '['+','.join(comps)+']' if show_comp else '')
        if depth<maxdepth:
            for ch in t['m_Children']: rec(ch['m_PathID'],depth+1)
    for r in roots: rec(r,0)
    return b,sf,objs,get
if __name__=='__main__':
    tree(sys.argv[1])
