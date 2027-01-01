import numpy as np
from scipy.spatial import cKDTree
from scipy.ndimage import gaussian_filter,distance_transform_edt
from PIL import Image
k,x,z,d,h=np.loadtxt("points").T
p=np.c_[x,z]
n=cKDTree(p).query_ball_point(p,25,return_length=True)
# Estimate local row spacing and depth from openings, including internal clearings.
density=gaussian_filter(np.histogram2d(z,x,300,range=[[-1500,1500]]*2)[0],1.35)*19.63
depth=distance_transform_edt(density>7)*10
ix=tuple(np.clip(((p[:,::-1]+1500)/10).astype(int),0,299).T)
edge=depth[ix]/np.sqrt(1963/np.maximum(n,1))
must=(d<=32)|(n<=10)
rank=np.where(must,-1,edge+np.minimum(d,52)*.003)
keep=rank<=np.partition(rank,13500)[13500]
print(keep.sum(),rank[keep].max(),np.percentile(d,[0,5,50,100]),np.mean(np.minimum(25,9*h*1.4))/np.mean(h*9))
with open('scenes/world/forest613.gd','w') as f:
 print('extends RefCounted\nconst DATA = [',file=f)
 for i in range(225):print('"'+np.packbits(keep[k==i],bitorder='little').tobytes().hex()+'",',file=f)
 print(']',file=f)
mask=np.clip((density-23)/45,0,1)*np.clip((depth-10)/24,0,1)
Image.fromarray((mask*255).astype('uint8')).save('assets/dev613/canopy.png')
with open('scenes/world/forest613.gd','a') as f:
 print('const COVER = [',file=f)
 for row in mask:print('"'+''.join(str(round(v*9)) for v in row)+'",',file=f)
 print(']',file=f)
