extends SceneTree
func _initialize():
	var map=load("res://scenes/map.tscn").instantiate()
	root.add_child.call_deferred(map)
	await process_frame
	var world=map.get_node("OpenWorld")
	for k in [Vector2i(40,40),Vector2i(44,28),Vector2i(42,27),Vector2i(5,5)]:
		world._worker_build_phys_tile(k)
		var data=world._ready_phys.pop_back()
		world._apply_physics_tile_data(data)
		var area=0
		for patch in data.patches: area+=(patch.width-1)*(patch.depth-1)
		print(k," patches ",data.patches.size()," area ",area)
		if area!=2500: quit(1);return
	for f in 3: await physics_frame
	var misses=0
	var mismatch=0
	var space=map.get_world_3d().direct_space_state
	for x in 50:
		for z in 50:
			var pt=world.to_global(Vector3(700.5+x,0,-99.5+z))
			var hit=space.intersect_ray(PhysicsRayQueryParameters3D.create(pt+Vector3.UP*400, pt-Vector3.UP*400))
			if hit.is_empty(): misses+=1
			elif hit.collider.get_meta("surface_kind",-1)!=WorldData.get_surface_type(700.5+x,-99.5+z): mismatch+=1
	print("2500 rays, misses ",misses," mismatches ",mismatch)
	if misses>0 or mismatch>150: quit(1);return
	quit()
