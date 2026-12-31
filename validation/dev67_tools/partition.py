"""Run after export.gd with Shapely >=2.1. Partition before triangulating so
neighbouring ribbons share the same cut vertices, including shoulder edges."""
import json, shapely as s, numpy as np
from collections import defaultdict
polys, sources = [], []
for line in open('/tmp/road67.jsonl'):
    rid,d,v0,v1,points=json.loads(line)
    for k,(u0,u1) in enumerate([(0,.08),(0,1),(.92,1)]):
        corners=np.array([points[j] for j in (k,k+1,k+5,k+4)])
        p=s.Polygon(corners)
        if not p.is_valid: p=s.make_valid(p)
        polys.append(p)
        sources.append((int(k!=1),d,rid,k,corners,np.array([(u0,v0),(u1,v0),(u1,v1),(u0,v1)])))
tree=s.STRtree(polys)
faces=s.get_parts(s.polygonize(s.get_parts(s.union_all(s.boundary(polys)))))
owners=defaultdict(list)
for f,i in zip(*tree.query(s.point_on_surface(faces),predicate='within')):
    owners[f].append(i)
out=open('/tmp/tris67.jsonl','w')
total=area=intersections=0
for f,ids in owners.items():
    i=min(ids,key=lambda j:sources[j][:3])
    edge,d,rid,k,corners,uv=sources[i]
    junction=len({sources[j][2] for j in ids})>1
    intersections+=junction
    for tri in s.get_parts(s.constrained_delaunay_triangles(faces[f])):
        coords=np.asarray(s.orient_polygons(tri).exterior.coords)[:3]
        if tri.area<1e-8: continue
        data=[]
        for p in coords:
            for ix in ([0,1,2],[0,2,3]):
                a,b,c=corners[ix]
                m=np.array([b-a,c-a]).T
                if abs(np.linalg.det(m))<1e-10: continue
                u,v=np.linalg.solve(m,p-a)
                w=np.array([1-u-v,u,v])
                if min(w)>=-1e-5: break
            tu,tv=w@uv[ix]
            # Never lower an edge shared with any main strip.
            fall=0.
            if edge and not any(sources[t][0]==0 for t in tree.query(s.Point(p).buffer(.0002),predicate='intersects')):
                fall=np.clip((.08-tu if k==0 else tu-.92)/.08,0.,1.)
            data.append([*p,tu,tv,float(fall)])
        out.write(json.dumps([d,int(junction or edge),data])+'\n')
        total+=1
        area+=tri.area
union=s.union_all(polys).area
print('triangles',total,'overlap faces',intersections,'raw',sum(p.area for p in polys),'union',union,'baked',area)
assert abs(area-union)<.02
