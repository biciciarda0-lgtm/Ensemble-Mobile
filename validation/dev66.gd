extends SceneTree
func _initialize():
	call_deferred("check")
func check():
	WorldData.ensure_roads()
	var map:=OpenWorld.new()
	var trees:=0
	var conflicts:=0
	for x in 15:
		for z in 15:
			var data:=map._scatter(Vector2i(x,z))
			for t in data.pines+data.broads:
				var road:=WorldData._get_road_info_raw(t.origin.x,t.origin.z)
				trees+=1
				if road.x<road.y*.5: conflicts+=1
	print("DEV66 trees=",trees," road conflicts=",conflicts," routes=",WorldData.get_roads().size())
	assert(trees>=15000 and trees<=20000 and conflicts==0)
	var connected:Dictionary={}
	var routes:=WorldData.get_roads()
	for point in routes[0].points:connected[point]=true
	for j in routes.size():
		for route in routes:
			for p in route.points:
				if connected.has(p):
					for q in route.points:connected[q]=true
					break
	for route in routes:
		assert(connected.has(route.points[0]),route.id)
		for point in route.points:
			var r:=WorldData._get_road_info_raw(point.x,point.y)
			assert(r.x<.02)
			if not WorldData.over_water(point):
				assert(absf(WorldData.get_height(point.x,point.y)-WorldData.road_grade(point.x,point.y))<.02)
	print("ROUTES_CONNECTED ",connected.size())
	map.free()
	var hud:=Control.new()
	hud.size=Vector2(1700,800)
	root.add_child(hud)
	for path in ["assets/formnix_ui/loading_screen","scenes/world/atlas","assets/formnix_ui/menu_backdrop","scenes/world/road_kit"]:
		var item:Node=(load("res://"+path+".tscn") as PackedScene).instantiate()
		hud.add_child(item)
		if path.ends_with("road_kit"):
			item.drive(Transform3D.IDENTITY,true,true,5.)
			item.sound()
			item.reset_driver()
	await process_frame
	var streets:=hud.find_child("AsphaltRoads",true,false) as MeshInstance3D
	assert(streets)
	var vertices:PackedVector3Array=streets.mesh.get_faces()
	assert((vertices[1]-vertices[0]).cross(vertices[2]-vertices[0]).y<0)
	print("ROAD_MESH_OK ",vertices.size()/3)
	hud.queue_free()
	await process_frame
	print("DEV66_OK")
	quit()
