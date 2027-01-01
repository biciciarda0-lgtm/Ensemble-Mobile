"""Verify all triangles of the 1m source grid, including duplicated shard borders."""
import numpy as np
parts=[np.fromfile('/tmp/grid610_%d.bin'%i,'<f4').reshape(501,3001,2) for i in range(6)]
assert all(np.array_equal(a[-1],b[0]) for a,b in zip(parts,parts[1:]))
grid=np.concatenate([p[:-1] for p in parts]+[parts[-1][-1:]])
assert np.isfinite(grid).all()
h,r=grid.transpose(2,0,1)
print('points',h.size,'height',h.min(),h.max())
# Both diagonals. The projected twice-area is 1 so no zero area or reversed grid faces.
dx=np.diff(h,axis=1)
dz=np.diff(h,axis=0)
for a,b in [(dx[:-1],dz[:,1:]),(dx[1:],dz[:,:-1]),(dx[:-1],dz[:,:-1]),(dx[1:],dz[:,1:])]:
 slope=np.hypot(a,b)
 assert np.isfinite(slope).all()
 print('faces',slope.size,'max slope degrees',np.degrees(np.arctan(slope.max())), 'steep',np.sum(slope>1))
for axis in [0,1]:
 delta=np.abs(np.diff(h,n=2,axis=axis))
 road=(r[1:-1] if axis==0 else r[:,1:-1])<-1
 for mask in [True,road,road & ((h[1:-1] if axis==0 else h[:,1:-1])>0)]:
  t=delta*mask
  z,x=np.unravel_index(t.argmax(),t.shape)
  print('axis',axis,'step >5cm',np.sum(t>.05),'max',t.max(),'xz',x-1500+axis,z-1499-axis)
