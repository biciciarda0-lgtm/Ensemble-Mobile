extends SceneTree
# Editor only. Keep the original vertex attributes and select simplifications
# from Godot's mesh importer. Never run simplification while driving.
func _initialize():
 var bank=load("res://assets/dev614/models.res")
 var before=0
 var after=0
 for id in bank.get_meta_list():
  var m=bank.get_meta(id)
  if not m is ArrayMesh:continue
  if id.begins_with("Oak8"):
   bank.remove_meta(id)
   continue
  if id.ends_with("Card") or id.begins_with("Stone") or id.begins_with("Moss") or id in ["Barrel","Giant"]:continue
  var out=ArrayMesh.new()
  var im=ImporterMesh.new()
  for i in m.get_surface_count():
   im.add_surface(Mesh.PRIMITIVE_TRIANGLES,m.surface_get_arrays(i))
  im.generate_lods(55.,25.,[])
  for i in m.get_surface_count():
   var a=m.surface_get_arrays(i)
   var original=a[Mesh.ARRAY_INDEX].size()
   var target=.30 if id.ends_with("Mid") else .60
   var best=absf(1.-target)
   var far_indices=PackedInt32Array()
   for l in im.get_surface_lod_count(i):
    var indices=im.get_surface_lod_indices(i,l)
    var ratio=float(indices.size())/original
    if id.ends_with("Mid") and indices.size()>=36 and ratio>.07 and ratio<.18 and (far_indices.is_empty() or indices.size()<far_indices.size()):
     far_indices=indices
    if ratio<target*.60 or absf(ratio-target)>=best or indices.size()<36:continue
    var imported=im.get_surface_arrays(i)
    imported[Mesh.ARRAY_INDEX]=indices
    a=imported
    best=absf(ratio-target)
   var final_count=a[Mesh.ARRAY_INDEX].size()
   before+=original
   after+=final_count
   print(id," ",m.surface_get_name(i)," ",original/3," -> ",final_count/3)
   var lods={}
   if far_indices.size()>0 and far_indices.size()<final_count*.75: lods[.11]=far_indices
   # Bake a soft radial canopy occlusion approximation. Preserve UVs and normals.
   var colors=PackedColorArray()
   for p in a[Mesh.ARRAY_VERTEX]:
    var inside=1.-smoothstep(.4,3.2,Vector2(p.x,p.z).length())
    colors.append(Color(1.-.16*inside*(1.-smoothstep(3.,10.,p.y)),1.,1.,1.))
   a[Mesh.ARRAY_COLOR]=colors
   out.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,a,[],lods)
   out.surface_set_name(i,m.surface_get_name(i))
  bank.set_meta(id,out)
 print("Total ",before/3," -> ",after/3)
 if after>=before or ResourceSaver.save(bank,"res://assets/dev614/baked.res",ResourceSaver.FLAG_COMPRESS)!=OK:
  quit(1)
  return
 quit()
