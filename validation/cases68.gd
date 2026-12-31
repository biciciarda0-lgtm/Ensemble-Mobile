extends SceneTree
func _initialize():
	var data:Dictionary=JSON.parse_string(FileAccess.get_file_as_string("/tmp/cases68.json"))
	for id in data:
		var st:=SurfaceTool.new()
		st.begin(Mesh.PRIMITIVE_TRIANGLES)
		for face in data[id]:
			var c:Array=face[0]
			st.set_color(Color(c[0],c[1],c[2]))
			for v in face[1]:
				st.add_vertex(Vector3(v[0],v[1],v[2]))
		st.generate_normals()
		st.index()
		var mat:=StandardMaterial3D.new()
		mat.vertex_color_use_as_albedo=true
		mat.roughness=.41
		mat.metallic=.48
		st.set_material(mat)
		var mesh:=st.commit()
		var err:=ResourceSaver.save(mesh,"res://assets/dev68/"+id+".res",ResourceSaver.FLAG_COMPRESS)
		assert(err==OK)
		print(id," ",mesh.get_aabb().size," ",mesh.get_faces().size()/3)
	quit()
