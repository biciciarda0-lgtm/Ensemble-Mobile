extends SceneTree
func _initialize():
 var root="res://assets/dev613/"
 var total=0
 for file in DirAccess.get_files_at(root):
  if not file.ends_with(".json"): continue
  var d=JSON.parse_string(FileAccess.get_file_as_string(root+file))
  var a=[]
  a.resize(Mesh.ARRAY_MAX)
  var pos=PackedVector3Array()
  var uv=PackedVector2Array()
  var normals=PackedVector3Array()
  for i in range(0,d[0].size(),3):
   var v=Vector3(d[0][i],d[0][i+1],d[0][i+2])
   if file.begins_with("clover"): v*=Vector3(.42,.78,.42)
   pos.append(v)
   normals.append(Vector3.UP)
  for i in range(0,d[1].size(),2): uv.append(Vector2(d[1][i],d[1][i+1]))
  assert(uv.size()==pos.size() and d[2].max()<pos.size())
  a[Mesh.ARRAY_VERTEX]=pos
  a[Mesh.ARRAY_NORMAL]=normals
  a[Mesh.ARRAY_TEX_UV]=uv
  a[Mesh.ARRAY_INDEX]=PackedInt32Array(d[2])
  var m=ArrayMesh.new()
  m.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,a)
  var err=ResourceSaver.save(m,root+file.get_basename()+".res",ResourceSaver.FLAG_COMPRESS)
  assert(err==OK)
  total+=1
 print("packed ",total)
 quit()
