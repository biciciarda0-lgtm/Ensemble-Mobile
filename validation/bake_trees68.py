"""Run with Blender 4.3 from the repository root. Source models in assets/dev64."""
import bpy as b, math, os
from mathutils import Vector
b.ops.wm.read_factory_settings(use_empty=True)
s=b.context.scene
s.render.engine='CYCLES'
s.cycles.samples=5
s.cycles.use_denoising=False
s.render.film_transparent=True
s.render.resolution_percentage=100
s.render.resolution_x=s.render.resolution_y=256
s.world=b.data.worlds.new('Sky')
s.world.color=(.85,.9,.96)
s.view_settings.view_transform='Standard'
b.ops.object.camera_add(location=(0,-20,0))
cam=s.camera=b.context.object
cam.data.type='ORTHO'
cam.rotation_euler=(math.pi/2,0,0)
b.ops.object.light_add(type='SUN',rotation=(.7,.45,.1))
b.context.object.data.energy=1.25
for name,kind in [('Pine_5','pine'),('CommonTree_5','broad')]:
 b.ops.import_scene.gltf(filepath=os.path.abspath('assets/dev64/'+name+'.gltf'))
 tree=next(o for o in s.objects if o.type=='MESH')
 pts=[tree.matrix_world@v.co for v in tree.data.vertices]
 lo=min(p.z for p in pts);hi=max(p.z for p in pts)
 cam.location.z=(lo+hi)/2
 cam.data.ortho_scale=max(hi-lo,2*max(math.hypot(p.x,p.y) for p in pts))*1.04
 print('SIZE',kind,cam.data.ortho_scale/(hi-lo),flush=True)
 for i in range(8):
  a=i*math.pi/4
  cam.location.x=20*math.sin(a);cam.location.y=-20*math.cos(a)
  cam.rotation_euler.z=a
  s.render.filepath=os.path.abspath('../'+kind+str(i)+'.png')
  b.ops.render.render(write_still=True)
 b.data.objects.remove(tree,do_unlink=True)
