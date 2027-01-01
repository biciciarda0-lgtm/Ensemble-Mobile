extends SceneTree
func _initialize():
	WorldData.ensure_roads()
	var world:=OpenWorld.new()
	var cache:=Resource.new()
	for x in 15:
		for z in 15:
			var a:=world._generate_scatter(Vector2i(x,z))
			cache.set_meta("cell_%d_%d"%[x,z],var_to_bytes(a))
	assert(ResourceSaver.save(cache,"res://assets/dev611/stands.res",ResourceSaver.FLAG_COMPRESS)==OK)
	world.free()
	# Encode junction and apron masks in unused color channels. No geometry changes.
	var source:Mesh=load("res://assets/dev67/asphalt.res")
	var arrays:=source.surface_get_arrays(0)
	var colors:PackedColorArray=arrays[Mesh.ARRAY_COLOR]
	var ends:Array[Vector2]=[]
	for road in WorldData.get_roads():
		if road.kind!="asphalt" or road.get("closed",false): continue
		for p:Vector2 in [road.points[0],road.points[-1]]:
			if p.length()>210.: ends.append(p)
	var joins:=0
	var starts:=0
	for i in colors.size():
		var v:Vector3=arrays[Mesh.ARRAY_VERTEX][i]
		var p:=Vector2(v.x,v.z)
		var join:=1.
		for e in ends: join=minf(join,smoothstep(10.,23.,e.distance_to(p)))
		var apron:=smoothstep(195.,211.,maxf(absf(p.x),absf(p.y)))
		if join<1.: joins+=1
		if apron<1.: starts+=1
		colors[i].g=join
		colors[i].b=apron
	arrays[Mesh.ARRAY_COLOR]=colors
	var mesh:=ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES,arrays)
	assert(ResourceSaver.save(mesh,"res://assets/dev611/asphalt.res",ResourceSaver.FLAG_COMPRESS)==OK)
	print("joint vertices ",joins," aprons ",starts)
	quit()
