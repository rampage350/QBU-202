import sys; sys.path.insert(0, '.')
from ufs import *
import collections
def load(path):
    b = Bundle(path)
    cab = [n for n in b.files if not n.endswith(('.resS', '.resource'))][0]
    return b, SF(b.files[cab])
if __name__ == '__main__':
    b, sf = load(sys.argv[1])
    print(b.unity, list(b.files), sf.version, sf.externals)
    print(collections.Counter(o[4] for o in sf.objs))
