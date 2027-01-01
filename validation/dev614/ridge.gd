extends SceneTree
func _initialize():
	for n in [OpenWorld.LOD0_DIVS,OpenWorld.LOD1_DIVS,OpenWorld.LOD2_DIVS]:
		var grid := PackedVector3Array()
		for z in n+1:
			for x in n+1: grid.append(Vector3(x,33.,z))
		var shape := OpenWorld._ridge(grid,n)
		assert(shape.get_indices().size()==48)
		for v in shape.get_vertices(): assert(v.y <= 32.)
		grid.fill(Vector3.ZERO)
		assert(OpenWorld._ridge(grid,n)==null)
	for track in ["forest","river"]:
		var stream = load("res://assets/dev614/"+track+".ogg")
		assert(stream.get_length()>10.9)
	print("RIDGE_AUDIO_OK")
	quit()
