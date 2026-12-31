# Offline alternative to Shapely. GEOS 3.13, numpy. Process lifetime owns the geometry arena.
import ctypes as c, json,numpy as np,math
from collections import defaultdict
g=c.CDLL('libgeos_c.so.1')
P,I,D=c.c_void_p,c.c_int,c.c_double
def fn(name,out,*args):
 f=getattr(g,'GEOS'+name);f.restype=out;f.argtypes=args;return f
g.initGEOS(None,None)
read=fn('GeomFromWKT',P,c.c_char_p)
valid=fn('MakeValid',P,P)
boundary=fn('Boundary',P,P)
collection=fn('Geom_createCollection',P,I,c.POINTER(P),I)
union=fn('UnaryUnion',P,P)
faces=fn('Polygonize',P,c.POINTER(P),I)
child=fn('GetGeometryN',P,P,I)
size=fn('GetNumGeometries',I,P)
inside=fn('PointOnSurface',P,P)
contains=fn('Contains',c.c_byte,P,P)
tri=fn('ConstrainedDelaunayTriangulation',P,P)
ring=fn('GetExteriorRing',P,P)
seq=fn('Geom_getCoordSeq',P,P)
xy=fn('CoordSeq_getXY',I,P,I,c.POINTER(D),c.POINTER(D))
dist=fn('DistanceWithin',c.c_byte,P,P,D)
point=fn('Geom_createPointFromXY',P,D,D)
area=fn('Area',I,P,c.POINTER(D))
def coord(obj,i=0):
 x,y=D(),D();assert xy(seq(obj),i,c.byref(x),c.byref(y));return x.value,y.value
def merge(arr):return union(collection(7,(P*len(arr))(*arr),len(arr)))
def parts(a):return (child(a,i) for i in range(size(a)))
def key(x,y):return (math.floor(x/8),math.floor(y/8))
bins=defaultdict(list)
polys=[];sources=[]
for line in open('/tmp/road67.jsonl'):
 rid,d,v0,v1,points=json.loads(line)
 for k,(u0,u1) in enumerate([(0,.08),(0,1),(.92,1)]):
  corners=np.array([points[j] for j in (k,k+1,k+5,k+4)])
  p=valid(read(('POLYGON(('+','.join('%s %s'%tuple(q) for q in [*corners,corners[0]])+'))').encode()))
  x,y=key(*(corners.min(0)-.001));X,Y=key(*(corners.max(0)+.001))
  for a in range(x,X+1):
   for b in range(y,Y+1):bins[a,b].append(len(polys))
  polys.append(p);sources.append((int(k!=1),d,rid,k,corners,np.array([(u0,v0),(u1,v0),(u1,v1),(u0,v1)])))
lines=merge([boundary(p) for p in polys])
out=open('/tmp/tris67.jsonl','w')
total=baked=0
for f in parts(faces((P*1)(lines),1)):
 mid=inside(f)
 ids=[j for j in bins[key(*coord(mid))] if contains(polys[j],mid)]
 if not ids:continue
 i=min(ids,key=lambda j:sources[j][:3])
 edge,d,rid,k,corners,uv=sources[i]
 junction=len({sources[j][2] for j in ids})>1
 for t in parts(tri(f)):
  coords=np.array([coord(ring(t),j) for j in range(3)])
  signed=np.linalg.det(coords[1:]-coords[0])*.5
  if abs(signed)<1e-8:continue
  if signed<0:coords=coords[::-1]
  data=[]
  for p in coords:
   for ix in ([0,1,2],[0,2,3]):
    a,b,h=corners[ix];m=np.array([b-a,h-a]).T
    if abs(np.linalg.det(m))<1e-10:continue
    u,v=np.linalg.solve(m,p-a);w=np.array([1-u-v,u,v])
    if min(w)>=-1e-5:break
   tu,tv=w@uv[ix];fall=0.
   if edge:
    pt=point(*p)
    if not any(not sources[j][0] and dist(polys[j],pt,.0002) for j in bins[key(*p)]):
     fall=float(np.clip((.08-tu if k==0 else tu-.92)/.08,0.,1.))
   data.append([*p,tu,tv,fall])
  out.write(json.dumps([d,int(junction or edge),data])+'\n')
  total+=1;baked+=abs(signed)
out.close()
expected=D();assert area(merge(polys),c.byref(expected))
print(total,baked,expected.value);assert abs(baked-expected.value)<.02
