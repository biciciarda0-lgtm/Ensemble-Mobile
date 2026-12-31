extends SceneTree
func _initialize():
	call_deferred("run")
func run():
	assert(not ProjectSettings.get_setting("display/window/frame_pacing/android/enable_frame_pacing"))
	WorldData.ensure_roads()
	var w := preload("res://scenes/world/open_world.gd").new()
	var forest := w._compute_visual_chunk_data(Vector2i(11,6),0)
	var same := w._compute_visual_chunk_data(Vector2i(11,6),0)
	assert(forest.patches==same.patches)
	var count := 0
	for list in forest.patches.values():
		count += list.size()
		for t: Transform3D in list:
			assert(t.is_finite())
	assert(count>200)
	assert(w._compute_visual_chunk_data(Vector2i(7,7),0).patches.is_empty())
	assert(w._compute_visual_chunk_data(Vector2i(11,6),1).patches.is_empty())
	print("GRASS_OK ",count)
	var district := preload("res://scenes/world/districts.gd").new()
	district.visual = true
	var depot := StaticBody3D.new()
	depot.position = Vector3(-560,1.5,-300)
	w.add_child(depot)
	district.build(w,depot)
	var shapes := w.find_children("*","CollisionShape3D",true,false)
	# 8 chantier props, 12 training markers, 9 pier shapes, up to 3 depots.
	assert(shapes.size()>=29 and shapes.size()<=32)
	print("DISTRICT_OK ",shapes.size())
	for id in ["Mini","Sport","Heavy"]:
		var n := (load("res://build_assets/Mechanics/Thrusters/Jet"+id+".tscn") as PackedScene).instantiate()
		assert(n.get_node("Collider").shape.size==[Vector3(.5,.5,1),Vector3(1,1,1.5),Vector3(1.5,1.5,2.5)][n.AssetId-240])
		assert(not n.get_node("Plume").visible)
		n.free()
	print("JET_SCENES_OK")
	w.free()
	print("DEV65_OK")
	quit()
