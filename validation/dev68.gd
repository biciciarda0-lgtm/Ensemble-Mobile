extends SceneTree

func _initialize():
	WorldData.ensure_roads()
	var w:=OpenWorld.new()
	for r in WorldData.get_roads():
		assert(r.width in [8.,12.,16.])
	for x in range(-200,201,4):
		for z in range(-200,201,4):
			assert(WorldData.get_height(x,z)==0.)
	print("PASS hub height 10201 points")
	var g=w._grove
	g.set_tier(3)
	for kind in ["pine","broad"]:
		var root3:=Node3D.new()
		g.place(root3,[Transform3D.IDENTITY],kind,600.,false)
		var lod:=root3.get_child(0)
		assert(lod.get_child(0).visibility_range_end==125.)
		assert(lod.get_child(1).multimesh==lod.get_child(0).multimesh)
		assert(lod.get_child(1).visibility_range_begin==125. and lod.get_child(1).visibility_range_end==250.)
		assert(lod.get_child(-1).visibility_range_begin==250.)
		var card:Mesh=lod.get_child(-1).multimesh.mesh
		assert(card.get_faces().size()==6)
		assert(card.surface_get_material(0).get_shader_parameter("atlas").get_width()==1024)
		root3.free()
	print("PASS both impostors 8 views, 2 triangles, Ultra 250m")
	w._phys_mats[WorldData.SurfaceType.CONCRETE]=PhysicsMaterial.new()
	w._build_industrial_zone()
	for item in w.get_child(0).get_children():
		if item is MeshInstance3D and item.name!="MachineryPad":
			var p:Vector3=w.get_child(0).position+item.position
			var sz:Vector3=item.mesh.size
			var gap:=99999.
			for a in range(-ceili(sz.x*.5),ceili(sz.x*.5)+1):
				for b in range(-ceili(sz.z*.5),ceili(sz.z*.5)+1):
					var road:=WorldData._get_road_info_raw(p.x+a,p.z+b)
					gap=minf(gap,road.x-road.y*.5-1.8)
			print(item.name," clearance ",gap if gap<1000 else ">40")
			assert(gap>0.)
	for id in ["Gearbox","Reducer","Differential","Driveshaft","Longshaft","Clutch","Angledrive","Discbrake"]:
		var asset:Node=load("res://build_assets/Mechanics/Hinges/"+id+".tscn").instantiate()
		var shell:Mesh=asset.get_node("Housing").mesh
		assert(shell.get_surface_count()==1 and shell.get_faces().size()==612)
		assert(shell.get_aabb().get_center().length()<.0001)
		asset.free()
	print("PASS 8 single-surface housings")
	w.free()
	quit()
