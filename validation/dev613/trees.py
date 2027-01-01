import numpy as np,ctypes as ct,json
from PIL import Image
draw=ct.CDLL('../draw.so').draw
N=384
for kind in ['Pine','Tall','Oak','Birch']:
 path='assets/dev611/'
 j=json.load(open(path+kind+'.gltf'));b=open(path+kind+'.bin','rb').read()
 def read(i):
  a=j['accessors'][i];v=j['bufferViews'][a['bufferView']]
  return np.frombuffer(b,{5125:'i',5123:'H',5126:'f'}[a['componentType']],offset=v['byteOffset'],count=a['count']*dict(VEC2=2,VEC3=3,SCALAR=1)[a['type']]).reshape(a['count'],-1)
 ps=np.vstack([read(1),read(6)]);height=np.ptp(ps[:,1]);print(kind,height)
 atlas=Image.new('RGBA',(960,960))
 for frame in range(25):
  angle=(frame%16)*np.pi/(8 if frame<16 else 4)
  pitch=0 if frame<16 else np.pi/4 if frame<24 else np.pi/2
  side=np.array([np.cos(angle),0,-np.sin(angle)])
  eye=np.array([np.sin(angle)*np.cos(pitch),np.sin(pitch),np.cos(angle)*np.cos(pitch)])
  up=np.cross(eye,side)
  out=np.zeros((N,N,4),'uint8');dep=np.full((N,N),-10,'f')
  for k in [0,5]:
   p=(read(k+1)-[0,ps[:,1].min()+height/2,0])/height
   v=np.c_[N*(.5+p@side/1.22),N*(.5-p@up/1.22),p@eye,read(k+3),read(k+4)].astype('f',order='C')
   idx=read(k).astype('i');tex=np.array(Image.open(path+j['images'][k//5]['uri']).convert('RGBA'))
   ptr=lambda a:ct.c_void_p(a.ctypes.data)
   draw(N,ptr(v),ptr(idx),idx.size,ptr(tex),tex.shape[1],tex.shape[0],ptr(dep),ptr(out),int(k==0))
  atlas.paste(Image.fromarray(out).resize((192,192),Image.Resampling.LANCZOS),(frame%5*192,frame//5*192))
 atlas.save('assets/dev613/'+kind+'.png')
