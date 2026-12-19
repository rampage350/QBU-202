import numpy as np, math
def qmul(a,b):
    ax,ay,az,aw=a; bx,by,bz,bw=b
    return (aw*bx+ax*bw+ay*bz-az*by, aw*by-ax*bz+ay*bw+az*bx, aw*bz+ax*by-ay*bx+az*bw, aw*bw-ax*bx-ay*by-az*bz)
def rx(d): h=math.radians(d)/2; return (math.sin(h),0,0,math.cos(h))
def rz(d): h=math.radians(d)/2; return (0,0,math.sin(h),math.cos(h))
def clean(q):
    q=tuple(0.0 if abs(v)<1e-9 else v for v in q)
    if q[3]<0 or (q[3]==0 and q[0]<0): q=tuple(-v for v in q)
    return q
BASE=rx(-90)                       # slot node of a TOP-facing vanilla part (cancels the game's Euler(90,0,0))
TOP=clean(BASE)
BOTTOM=clean(qmul(rz(180),BASE))   # part up -> -Y
LEFT=clean(qmul(rz(90),BASE))      # part up -> -X
RIGHT=clean(qmul(rz(-90),BASE))    # part up -> +X
# node name -> rotation, per part prefab
FIX={
 'qbu202_handguard_standard':{'mod_tactical_000':BOTTOM,'mod_mount_001':LEFT,'mod_mount_002':RIGHT,'mod_foregrip':TOP},
 'qbu202_handguard_short':{'mod_tactical_003':BOTTOM,'mod_mount_002':LEFT,'mod_mount_003':RIGHT},
 'qbu202_barrel_extra_short':{'mod_muzzle':TOP},
 'qbu202_barrel_short':{'mod_muzzle':TOP},
 'qbu202_barrel_long':{'mod_muzzle':TOP},
 'qbu202_receiver':{'mod_foregrip':TOP},
}
MODPLACER_ROT={'qbu202_tactical_grip':(90.0,0.0,0.0),'qbu202_muzzle_brake':(90.0,0.0,0.0)}
if __name__=='__main__':
    from tree import q2m
    for k,v in dict(TOP=TOP,BOTTOM=BOTTOM,LEFT=LEFT,RIGHT=RIGHT).items():
        M=q2m(*v)@q2m(*rx(90))
        print(k,np.round(v,5),'-> part up',np.round(M[:,1],2),'fwd',np.round(M[:,2],2))
