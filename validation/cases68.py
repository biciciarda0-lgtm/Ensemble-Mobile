"""Blender 4.3 offline housing generator. Run from project root."""
import bpy as b,json,re,pathlib
b.ops.wm.read_factory_settings(use_empty=True)
result={}
for name in 'Gearbox Reducer Clutch Differential Angledrive Discbrake Longshaft Driveshaft'.split():
 p=pathlib.Path('build_assets/Mechanics/Hinges/'+name+'.tscn')
 data=p.read_text()
 color=list(map(float,re.search(r'albedo_color = Color\((.*?)\)',data)[1].split(',')))
 dims={'Longshaft':(.16,1.8),'Driveshaft':(.16,.8),'Gearbox':(.5,.3),'Reducer':(.5,.3),'Clutch':(.41,.3),'Differential':(.30,.3),'Angledrive':(.26,.28),'Discbrake':(.5,.28)}
 w,h=dims[name]
 faces=[]
 def part(x,y,z,sx,sy,sz,c,bevel=0):
  b.ops.mesh.primitive_cube_add(location=(x,-z,y))
  obj=b.context.object
  obj.dimensions=(sx,sz,sy)
  b.ops.object.transform_apply(location=False,rotation=False,scale=True)
  if bevel:
   mod=obj.modifiers.new('Machined edges','BEVEL')
   mod.width=bevel
   mod.segments=1
   b.ops.object.modifier_apply(modifier=mod.name)
  mesh=obj.data
  mesh.calc_loop_triangles()
  for tri in mesh.loop_triangles:
   points=[]
   for i in reversed(tri.vertices[:]):
    v=obj.matrix_world@mesh.vertices[i].co
    points.append([v.x,v.z,-v.y])
   faces.append([c,points])
  b.data.objects.remove(obj,do_unlink=True)
 part(0,0,0,w-.016,h,.484,color,.022)
 for t in [-1,1]:
  part(0,t*(h*.5-.04),0,w,.024,.5,[.17,.19,.21,1],.006)
 for j in range(3):
  for side in [-1,1]:
   part(side*(w*.5-.006),0,(j-1)*.079,.012,h-.125,.021,[.46,.49,.53,1])
 result[name]=faces
pathlib.Path('/tmp/cases68.json').write_text(json.dumps(result))
