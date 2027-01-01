import numpy as np,json,glob,struct,io
from PIL import Image
from scipy.spatial.transform import Rotation
out='assets/dev613/'
for num,pat in enumerate(['grass_pack_of*','grass_pack_low*','realistic*','clover*','low_poly*']):
 f=glob.glob('../upload/'+pat)[0]
 b=open(f,'rb').read();n=struct.unpack_from('<I',b,12)[0];j=json.loads(b[20:20+n]);b=b[28+n:]
 def buf(i):
  v=j['bufferViews'][i];o=v.get('byteOffset',0);return b[o:o+v['byteLength']]
 def arr(i):
  a=j['accessors'][i];raw=buf(a['bufferView']);w={'SCALAR':1,'VEC2':2,'VEC3':3}[a['type']];dt=np.dtype({5123:'H',5125:'I',5126:'f',5121:'B'}[a['componentType']]);return np.ndarray((a['count'],w),dt,raw,a.get('byteOffset',0),strides=(j['bufferViews'][a['bufferView']].get('byteStride',w*dt.itemsize),dt.itemsize))
 matrices={}
 def walk(i,T):
  a=j['nodes'][i];m=np.eye(4);m[:3,3]=a.get('translation',[0]*3);m[:3,:3]=Rotation.from_quat(a.get('rotation',[0,0,0,1])).as_matrix()*a.get('scale',[1]*3)
  T=T@np.array(a.get('matrix',m.T.flatten())).reshape(4,4).T
  if 'mesh' in a: matrices[a['mesh']]=T
  for c in a.get('children',[]):walk(c,T)
 for i in j['scenes'][0]['nodes']: walk(i,np.eye(4))
 for i,mesh in enumerate(j['meshes']):
  if i>=[9,15,6,13,1][num] or num==3 and (i==0 or i%2==0):continue
  a=mesh['primitives'][0];m=j['materials'][a['material']]
  tex=(m['pbrMetallicRoughness']['baseColorTexture'] if 'pbrMetallicRoughness' in m else m['extensions']['KHR_materials_pbrSpecularGlossiness']['diffuseTexture'])['index']
  img=Image.open(io.BytesIO(buf(j['images'][j['textures'][tex]['source']]['bufferView']))).convert('RGBA')
  key=['field','short','wild','clover','fern'][num] if num!=1 or i<9 else 'tall'
  img.resize((512,512),Image.Resampling.LANCZOS).save(out+key+'.png')
  p=arr(a['attributes']['POSITION']);T=matrices[i];p=p@T[:3,:3].T+T[:3,3];s=np.ptp(p,axis=0)
  p-=p.min(0)+s*[.5,0,.5];p*=dict(field=.3,short=.34,tall=.73,wild=.49,clover=.22,fern=.62)[key]/s[1]
  uv=arr(a['attributes']['TEXCOORD_0']);idx=arr(a['indices']).flatten().reshape(-1,3)[:,::-1].flatten()
  print(key,i,np.round(np.ptp(p,axis=0),2),len(idx)//3,img.getextrema()[3])
  with open(out+key+str((i-1)//2 if num==3 else i%9)+'.json','w') as g:
   def fmt(x):return ','.join('%.6g'%v for v in x.flatten())
   # Godot 4 imports via intermediate Mesh arrays.
   print(json.dumps([p.round(6).flatten().tolist(),uv.round(6).tolist() if False else uv.flatten().astype(float).round(6).tolist(),idx.tolist()]),file=g)
