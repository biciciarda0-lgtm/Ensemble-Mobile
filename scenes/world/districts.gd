extends RefCounted

const DIR := "res://assets/dev65/"
var materials := {}
var world: Node3D
var visual := DisplayServer.get_name() != "headless"

func surface(id: String) -> StandardMaterial3D:
	if materials.has(id):
		return materials[id]
	var mat := StandardMaterial3D.new()
	if visual:
		mat.albedo_texture = load(DIR+id+".jpg")
		mat.uv1_triplanar = true
		mat.uv1_scale = Vector3.ONE*.28
		if id in ["brick","plate","paint"]:
			mat.normal_enabled = true
			mat.normal_texture = load(DIR+id+"_NormalGL.jpg")
			mat.roughness_texture = load(DIR+id+"_Roughness.jpg")
			if id != "brick":
				mat.metallic = .78
				mat.metallic_texture = load(DIR+id+"_Metalness.jpg")
	materials[id] = mat
	return mat

func _bounds(node: Node3D, tr: Transform3D) -> AABB:
	var local := tr*node.transform
	var box := AABB()
	if node is MeshInstance3D and node.mesh:
		box = local*node.get_aabb()
	for kid in node.get_children():
		if kid is Node3D:
			var child := _bounds(kid,local)
			if child.size.length_squared()>0:
				box = box.merge(child) if box.size.length_squared()>0 else child
	return box

func prop(id: String, p: Vector3, width: float, yaw := 0.0) -> void:
	var road:=WorldData._get_road_info_raw(p.x,p.z)
	if road.x <= road.y*.5+RoadNetwork.SHOULDER_EXTRA_W+width*.72: return
	var scene: PackedScene = load(DIR+id+".glb")
	var model := scene.instantiate() as Node3D
	var box := _bounds(model,Transform3D.IDENTITY)
	var scale_factor := width / maxf(.01,maxf(box.size.x,box.size.z))
	var body := StaticBody3D.new()
	body.name = id.get_file()
	body.position = p
	body.rotation.y = yaw
	var dims := box.size*scale_factor
	var col := CollisionShape3D.new()
	var shape := BoxShape3D.new()
	shape.size = Vector3(maxf(.12,dims.x*.91),dims.y,maxf(.12,dims.z*.91))
	col.shape = shape
	col.position.y = dims.y*.5
	body.add_child(col)
	if visual:
		var origin := box.get_center()
		origin.y = box.position.y
		model.transform = Transform3D(Basis.from_scale(Vector3.ONE*scale_factor),-origin*scale_factor)*model.transform
		for piece in model.find_children("*","MeshInstance3D",true,false):
			piece.visibility_range_end = 680.0 if width>8 else 220.0
		body.add_child(model)
	else:
		model.free()
	world.add_child(body)

func build(parent: Node3D, industrial: StaticBody3D) -> void:
	world = parent
	if visual:
		for part in industrial.get_children():
			if part is MeshInstance3D:
				var id := "paint" if "Roof" in part.name else "plate" if "Crane" in part.name or "Dock" in part.name else "brick"
				part.material_override = surface(id)
	# The ring road runs through the site. Reserve a generous shoulder.
	var depot := industrial.position
	for i in 3:
		var p := depot+Vector3(-96+i*40,0,91)
		var road := WorldData._get_road_info_raw(p.x,p.z)
		if road.x > road.y+18:
			prop("industrial/building-"+["a","c","f"][i],p,24,PI)
	for i in 7:
		prop("roads/construction-cone",depot+Vector3(44+6*i,0,-43),.65)
	prop("roads/construction-barrier",depot+Vector3(-54,0,39),3)
	# Slalom training lane along the southern rim of the existing flat hub.
	for i in 10:
		prop("racing/barrierRed" if i%2 else "racing/barrierWhite",Vector3(34+i*14,0,169+(-3 if i%2 else 3)),3.2)
	for z in [161,177]:
		prop("racing/bannerTowerGreen",Vector3(22,0,z),1.45)
	# A short pier on the south shore, find the actual shoreline of this seed.
	var center := WorldData.LAKE_CENTER
	var bank := int(center.y+WorldData.LAKE_RADIUS+60)
	while bank>center.y and WorldData.get_height(center.x,bank)>WorldData.WATER_LEVEL+.5:
		bank -= 1
	var pier := StaticBody3D.new()
	world.add_child(pier)
	world.call("_add_static_box",pier,"Pier",Vector3(center.x,WorldData.WATER_LEVEL+.3,bank-10),Vector3(6,.36,28),surface("wood"))
	for x in [-2.7,2.7]:
		for z in [-22,-14,-6,2]:
			world.call("_add_static_box",pier,"Pile",Vector3(center.x+x,WorldData.WATER_LEVEL-4,bank+z),Vector3(.33,10,.33),surface("wood"))
