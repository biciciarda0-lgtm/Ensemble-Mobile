extends "res://scenes/world/open_world.gd"

# Render a bounded slice of the actual map. No streaming, gameplay or network in the menu.
func _ready() -> void:
	set_process(false)
	set_physics_process(false)
	WorldData.ensure_roads()
	_grove.set_tier(3)
	_init_shared_resources()
	_set_surface_maps(3)
	_terrain_mat.set_shader_parameter("quality_level",1.)
	_chunks_root=Node3D.new()
	_foliage_root=Node3D.new()
	add_child(_chunks_root)
	add_child(_foliage_root)
	var sky:=Sky.new()
	var panorama:=PanoramaSkyMaterial.new()
	panorama.panorama=load("res://assets/dev64/noon.hdr")
	sky.sky_material=panorama
	var env:=Environment.new()
	env.sky=sky
	env.background_mode=Environment.BG_SKY
	env.ambient_light_source=Environment.AMBIENT_SOURCE_SKY
	env.tonemap_mode=Environment.TONE_MAPPER_ACES
	env.fog_enabled=true
	env.fog_density=.0028
	env.fog_light_color=Color("bcd5dd")
	$Camera.environment=env
	$Camera.look_at($Focus.global_position)
	for z in [7,6,5,4,3,2]:
		for x in [10,11,9,12,8]:
			var key:=Vector2i(x,z)
			var lod:=0 if z>=6 and x in [10,11] else 2
			_apply_visual_chunk_data(_compute_visual_chunk_data(key,lod))
			if z>=5 and x in [9,10,11]: _apply_foliage_data(_scatter(key))
			if x==8 and DisplayServer.get_name()!="headless":
				await get_tree().process_frame
				if not is_inside_tree():return
	var surface:=preload("res://scenes/world/road_network.gd").new()
	add_child(surface)
	surface.set_surface_maps(3)
func _exit_tree()->void:
	# This isolated viewport never owns the active session's water plane.
	pass
