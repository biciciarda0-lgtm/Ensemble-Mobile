extends SceneTree
const OUT := "res://assets/dev67/"
func _initialize():
	WorldData.ensure_roads()
	var st := [SurfaceTool.new(),SurfaceTool.new()]
	var counts := [0,0]
	for tool in st: tool.begin(Mesh.PRIMITIVE_TRIANGLES)
	var f := FileAccess.open("/tmp/tris67.jsonl",FileAccess.READ)
	while f.get_position()<f.get_length():
		var row: Array = JSON.parse_string(f.get_line())
		var idx := int(row[0])
		var tool:SurfaceTool = st[idx]
		var verts := PackedVector3Array()
		for p in row[2]:
			var y:float = WorldData.road_grade(p[0],p[1])+RoadNetwork.ROAD_OFFSET_Y+p[4]*RoadNetwork.SHOULDER_DROP_Y
			verts.append(Vector3(p[0],y,p[1]))
		var normal := -(verts[1]-verts[0]).cross(verts[2]-verts[0])
		if normal.y<=0.00001: continue
		for j in 3:
			var p:Array=row[2][j]
			tool.set_normal(normal.normalized())
			tool.set_uv(Vector2(p[2],p[3]))
			tool.set_color(Color(1.-row[1],1,1))
			tool.add_vertex(verts[j])
		counts[idx]+=1
	for i in 2:
		if counts[i]>0:
			st[i].index()
			# SurfaceTool.index may merge coincident endpoints after float conversion.
			var arrays:Array=st[i].commit_to_arrays()
			var idx:PackedInt32Array=arrays[Mesh.ARRAY_INDEX]
			var probe:=ArrayMesh.new()
			probe.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,arrays)
			var xyz:=probe.get_faces()
			assert(xyz.size()==idx.size())
			var valid:=PackedInt32Array()
			for k in range(0,idx.size(),3):
				var a:=xyz[k]
				if (xyz[k+1]-a).cross(xyz[k+2]-a).y<0.:
					valid.append_array(idx.slice(k,k+3))
			arrays[Mesh.ARRAY_INDEX]=valid
			counts[i]=valid.size()/3
			var mesh:=ArrayMesh.new()
			mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,arrays)
			var err:=ResourceSaver.save(mesh,OUT+["asphalt","dirt"][i]+".res",ResourceSaver.FLAG_COMPRESS)
			assert(err==OK)
	print("BAKED ",counts)
	for n in [5,16]:
		var tool:=SurfaceTool.new()
		tool.begin(Mesh.PRIMITIVE_TRIANGLES)
		for j in n:
			var a:=floorf(j*.5)*2.39996
			var outward:=Vector3(cos(a),0,sin(a))
			var side:=outward.cross(Vector3.UP)
			var root:=outward*(.05+.145*float((j/2)%5)/4.)
			var top:Vector3=root+Vector3.UP*(.54+.041*(j%7))+outward*(.075+.035*(j%4))
			var width:=.024 if n==16 else .046
			# Adjacent blades share one root and lean apart.
			var sign_x:=1. if j%2==0 else -1.
			for v in [root,root+side*(sign_x*width*2.),top+side*(sign_x*(.065+.025*(j%3)))]:

				tool.set_normal(Vector3.UP)
				tool.add_vertex(v)
		tool.index()
		var err:=ResourceSaver.save(tool.commit(),OUT+"tuft%d.res"%n)
		assert(err==OK)
	quit()
