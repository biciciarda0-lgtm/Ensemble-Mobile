extends SceneTree
func _initialize():
	var g=load("res://scenes/world/grove.gd").new()
	var root=Node3D.new()
	var items=[]
	for i in 80: items.append(Transform3D(Basis.IDENTITY,Vector3(i,0,i)))
	for tier in 4:
		g.set_tier(tier)
		for group in ["pine","broad"]:
			g.place(root,items,group,500.)
			g.fixed_cards(root,items,group,500.)
		g.grass_cell(root,items)
		for key in {"short":9,"tall":6,"field":9,"clover":6,"wild":6,"fern":1}:
			for i in {"short":9,"tall":6,"field":9,"clover":6,"wild":6,"fern":1}[key]:
				var mesh=g.herb(key,i,48.)
				assert(mesh.get_surface_count()==1 and mesh.surface_get_material(0).get_shader_parameter("leaf")!=null)
	print("37 plants and four tiers OK")
	root.free()
	quit()
