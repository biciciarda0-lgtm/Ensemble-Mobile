extends SceneTree

func _initialize():
	call_deferred("run")

func run():
	WorldData.ensure_roads()
	var w:=OpenWorld.new()
	w._grove.set_tier(3)
	w._init_shared_resources()
	w._chunks_root=Node3D.new()
	w.add_child(w._chunks_root)
	var key:=Vector2i(11,6)
	for level in [1,2]:
		w._apply_visual_chunk_data(w._compute_visual_chunk_data(key,level))
		assert(w._vis_chunks[key].mesh_node.mesh.get_surface_count()==1)
	for name in ["grove","meadow67","mobile_water","open_world_terrain","tree_atlas","road_surface"]:
		var shader:Shader=load("res://shaders/"+name+".gdshader")
		assert(not shader.get_shader_uniform_list().is_empty(),name)
	var patch:=w._compute_visual_chunk_data(key,0)
	var entry:Dictionary={"root":Node3D.new(),"patches":patch.patches}
	var center:=w._chunk_center(key)
	for speed in [100.,150.]:
		w._ahead=Vector2(speed/3.6*.95,0)
		for frame in 361:
			var pos:=center+Vector2(-270.+frame*speed/3.6/30.,0)
			if frame%10==0: w._sync_meadow(entry,pos,pos.distance_to(center))
			var count:=w._pending_grass.size()
			w._service_greenery(Time.get_ticks_usec())
			assert(count-w._pending_grass.size()<=3)
			if pos.distance_to(center)<40.:
				assert(entry.cells.size()==entry.patches.size())
				for cell in entry.cells.values(): assert(is_instance_valid(cell))
		print("FOREST ",speed," km/h cells=",entry.cells.size())
		w._clear_meadow(entry)
		await process_frame
	entry.root.free()
	var focuses:Array[Dictionary]=[]
	for i in 96:
		focuses.append({"pos":center+Vector2(i%12,i/12),"ahead":Vector2(75,0)})
	var tiles:=w._needed_physics_tiles(focuses)
	for item in focuses:
		for point:Vector2 in [item.pos,item.pos+item.ahead]:
			assert(tiles.has(w._world_to_phys_tile(point.x,point.y)))
	print("96 bodies, current and predicted centers covered")
	var wheel:=RigidBody3D.new()
	for i in 200: w._imprint(wheel,Vector3(i,0,0),0.)
	assert(w._tracks.visible_instance_count==160)
	wheel.free()
	var pilot:=preload("res://scenes/pilot.gd").new()
	root.add_child(pilot)
	var seat:Node3D=load("res://build_assets/Mechanics/DriverSeat.tscn").instantiate()
	root.add_child(seat)
	pilot.wheel=seat.get_node("Steering/Wheel")
	for i in 40:
		pilot.pedal=sin(i*.4)
		pilot.wheel.rotation.y=.85*pilot.pedal
		pilot.animate(.016,2,0.,0.,false,pilot.pedal)
		for j in pilot.joints: assert(pilot.rig.get_bone_global_pose(j).is_finite())
	pilot.free()
	seat.free()
	for id in ["Motor","MotorMini","MotorHeavyDieselSized","MotorIndustrialSized","Servo","FreeHinge","BallJoint"]:
		var part:Node=load("res://build_assets/Mechanics/Hinges/"+id+".tscn").instantiate()
		assert(part.get_node("Head/Head Hub").mesh.get_surface_count()==1)
		part.free()
	var ctl:=preload("res://scenes/world/world_graphics_controller.gd").new()
	var count:=AudioServer.get_bus_effect_count(0)
	ctl._submerge(true)
	assert(AudioServer.get_bus_effect_count(0)==count+1)
	ctl._submerge(false)
	assert(AudioServer.get_bus_effect_count(0)==count)
	ctl.free()
	w.free()
	print("DEV69_OK")
	quit()
