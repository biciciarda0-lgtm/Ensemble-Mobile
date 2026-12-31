extends SceneTree

func _initialize():
	call_deferred("run")

func run():
	var controller := preload("res://scenes/world/world_graphics_controller.gd").new()
	controller.free()
	var world := preload("res://scenes/world/open_world.gd").new()
	world._init_shared_resources()
	var roads := preload("res://scenes/world/road_network.gd").new()
	roads.name = "RoadNetwork"
	world.add_child(roads)
	roads._init_materials()
	var grove := preload("res://scenes/world/grove.gd").new()
	var pilot := preload("res://scenes/pilot.gd").new()
	root.add_child(pilot)
	assert(pilot.joints.size()==8)
	var pieces := pilot.find_children("*","MeshInstance3D",true,false)
	assert(not pieces.is_empty())
	for piece in pieces:
		var bounds: AABB = piece.mesh.get_aabb()
		assert(bounds.position.length() < 12 and bounds.end.length() < 12)
	for mode in [0,1,2,0]:
		for frame in 30:
			pilot.animate(.016,mode,frame*.2,.7,frame<4,.5,mode==0 and frame in range(4,15),mode==0 and frame>=15)
			for idx in pilot.joints:
				assert(pilot.rig.get_bone_global_pose(idx).is_finite())
	for level in [0,1,2,3,0]:
		world._set_surface_maps(level)
		assert(world._terrain_mat.get_shader_parameter("grass_tex").get_width()==[256,512,1024,1024][level])
		grove.set_tier(level)
		for id in ["CommonTree_5","CommonTree_1","BirchTree_4","MapleTree_4","Pine_1","Pine_5","Rock_Medium_1","Rock_Medium_2","Rock_Medium_3","Grass_Common_Short","Bush_Common","Flower_3_Group"]:
			assert(grove._asset(id).mesh.get_surface_count()>0)
		var region := Node3D.new()
		for kind in ["broad","pine","rock","cover"]:
			grove.place(region,[Transform3D.IDENTITY],kind,100)
		assert(region.get_child_count()==4)
		region.free()
	assert(load("res://assets/dev64/noon.hdr").get_width()==2048)
	pilot.free()
	world.free()
	print("DEV64_OK")
	quit()
