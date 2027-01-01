extends SceneTree
func _initialize():
	call_deferred("run")
func run():
	var presets=load("res://validation/Presets610.cs").new()
	assert(presets.Verify()==7)
	var map:Node=load("res://scenes/map.tscn").instantiate()
	root.add_child(map)
	var world:OpenWorld=map.get_node("OpenWorld")
	var pos:=Vector3(805,0,-205)
	world.ensure_ground_ready(world.to_global(pos))
	var key:=world._world_to_phys_tile(pos.x,pos.z)
	var tile:Dictionary=world._phys_tiles[key]
	assert(tile.collider.get_parent()==map.get_node("Terrain"))
	assert(tile.collider.shape.map_data.size()==2601)
	assert(tile.surfaces.size()==100)
	assert(world.tire_surface(world.to_global(pos)) in range(8))
	var panel=world.get_node("PerfOverlay")
	panel._capture610(1000000)
	panel._capture610(1016667)
	panel._capture610(1100000)
	assert(panel._spikes>0)
	world.trace_contact(world.to_global(pos),Vector3.UP,"test")
	assert("GROUND610" in panel._events[-1])
	print("DEV610_OK")
	map.queue_free()
	await process_frame
	quit()
