extends RefCounted

const DIR := "res://assets/dev64/"
var cache := {}
var tier := 1

func set_tier(value: int) -> void:
	if tier != value:
		tier = value
		cache.clear()

func _asset(id: String) -> Dictionary:
	if cache.has(id):
		return cache[id]
	var scene := load(DIR+id+".gltf") as PackedScene
	var model := scene.instantiate()
	var source := model.find_children("*","MeshInstance3D",true,false)[0] as MeshInstance3D
	var mesh := source.mesh.duplicate() as Mesh
	var bounds := mesh.get_aabb()
	var scale := Vector3.ONE
	var shift := Vector3.ZERO
	var tree := "Tree" in id or "Pine" in id
	if tree:
		scale *= (8.2 if "Pine" in id else 6.8)/bounds.size.y
	elif "Rock" in id:
		scale = Vector3(2.46,1.76,2.0)/bounds.size
		shift = Vector3(0,.55,0)-bounds.get_center()*scale
	else:
		scale *= (.48 if "Grass" in id else .62 if "Flower" in id else 1.1)/bounds.size.y
	for i in mesh.get_surface_count():
		var mat := source.get_active_material(i) as StandardMaterial3D
		if mat == null:
			continue
		if "Leaves" in mat.resource_name or not tree and not "Rock" in id:
			var foliage := ShaderMaterial.new()
			foliage.shader = load("res://shaders/grove.gdshader")
			foliage.set_shader_parameter("leaf",mat.albedo_texture)
			foliage.set_shader_parameter("wind",[0.,.009,.017,.023][tier] * (1.0 if tree else 5.0))
			mesh.surface_set_material(i,foliage)
		else:
			var bark := mat.duplicate() as StandardMaterial3D
			bark.normal_enabled = tier >= 2 and bark.normal_texture != null
			bark.transparency = BaseMaterial3D.TRANSPARENCY_DISABLED
			mesh.surface_set_material(i,bark)
	model.free()
	cache[id] = {"mesh":mesh,"local":Transform3D(Basis.from_scale(scale),shift)}
	return cache[id]

# All resources are shared per world and tier. No scene instance per plant.
func reach() -> float:
	return [34.,55.,102.,218.][tier]

func _tuft(coarse:bool) -> Mesh:
	var key := "tuft5" if coarse else "tuft16"
	if not cache.has(key):
		var mesh := load("res://assets/dev67/"+key+".res").duplicate() as ArrayMesh
		var mat := ShaderMaterial.new()
		mat.shader = load("res://shaders/meadow67.gdshader")
		mat.set_shader_parameter("reach",reach())
		mat.set_shader_parameter("breeze",[0.,.018,.033,.052][tier])
		mesh.surface_set_material(0,mat)
		cache[key] = mesh
	return cache[key]

func _batch(parent:Node3D, items:Array, mesh:Mesh, local:Transform3D, limit:float, shadows:bool) -> MultiMeshInstance3D:
	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = mesh
	mm.instance_count = items.size()
	var packed := PackedFloat32Array()
	packed.resize(items.size()*12)
	for i in items.size():
		var t:Transform3D = items[i]*local
		for j in 3:
			var off := 12*i+4*j
			packed[off] = t.basis.x[j]
			packed[off+1] = t.basis.y[j]
			packed[off+2] = t.basis.z[j]
			packed[off+3] = t.origin[j]
	mm.buffer = packed
	var node := MultiMeshInstance3D.new()
	node.multimesh = mm
	node.lod_bias = [.075,.125,.18,.25][tier]
	node.visibility_range_end = limit
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if shadows else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node

func grass_cell(parent:Node3D, items:Array) -> MultiMeshInstance3D:
	# Deterministic interleaving keeps the reduced prefix spread across the cell.
	var stride:int = [8,4,2,1][tier]
	var ordered := items.slice(0,items.size(),stride*2)
	ordered.append_array(items.slice(stride,items.size(),stride*2))
	return _batch(parent,ordered,_tuft(true),Transform3D.IDENTITY,reach()+31.,false)

func grass_lod(node:MultiMeshInstance3D, detail:bool) -> void:
	var mm := node.multimesh
	var mesh := _tuft(not detail)
	if mm.mesh != mesh: mm.mesh = mesh
	var count := -1 if detail else ceili(mm.instance_count*.5)
	if mm.visible_instance_count != count: mm.visible_instance_count = count

func _card(kind:String) -> QuadMesh:
	var id := "atlas_"+kind
	if cache.has(id): return cache[id]
	var mesh := QuadMesh.new()
	var height := 8.2 if kind=="pine" else 6.8
	mesh.size = Vector2.ONE*height*1.04
	mesh.center_offset = Vector3.UP*height*.5
	var mat := ShaderMaterial.new()
	mat.shader = preload("res://shaders/tree_atlas.gdshader")
	mat.set_shader_parameter("atlas",load("res://assets/dev68/"+kind+".png"))
	mesh.material = mat
	cache[id]=mesh
	return mesh

func card_distance() -> float:
	return [75.,115.,175.,250.][tier]

func place(parent:Node3D, transforms:Array, kind:String, distance:float, far:bool=false) -> void:
	if transforms.is_empty(): return
	var group:=Node3D.new()
	parent.add_child(group)
	if kind=="cover":
		_batch(group,transforms,_tuft(true),Transform3D.IDENTITY,reach()+44.,false)
		return
	var tree := kind in ["pine","broad"]
	if far and tree:
		var canopy:=_batch(group,transforms,_card(kind),Transform3D.IDENTITY,distance+144.,false)
		canopy.extra_cull_margin=9.
		return
	var variants:Array = {"pine":["Pine_5","Pine_1"],"broad":["CommonTree_5","MapleTree_4","BirchTree_4","CommonTree_1"],"rock":["Rock_Medium_2","Rock_Medium_1","Rock_Medium_3"]}[kind]
	var cells:Dictionary={}
	for t:Transform3D in transforms:
		var cell := Vector2i(floori(t.origin.x/50.0),floori(t.origin.z/50.0)) if tree else Vector2i.ZERO
		if not cells.has(cell): cells[cell]=[]
		cells[cell].append(t)
	for cell in cells:
		var items:Array=cells[cell]
		var bounds:=AABB(items[0].origin,Vector3.ZERO)
		var batches:Dictionary={}
		for t:Transform3D in items:
			bounds=bounds.expand(t.origin)
			var id:String=variants[absi(hash(t.origin))%mini(variants.size(),tier+1)]
			if not batches.has(id): batches[id]=[]
			batches[id].append(t)
		# Shared bounds make all variants and the fallback switch at the same point.
		bounds=bounds.grow(7.).expand(bounds.end+Vector3.UP*16.)
		var split:float=card_distance()
		for id in batches:
			var asset:=_asset(id)
			var node:=_batch(group,batches[id],asset.mesh,asset.local,split if tree else minf(distance+144.,265.),tier>=2)
			if tree:
				# Identical bounds and a shared GPU instance buffer. Mid cells use
				# the imported mesh simplifications and no distant shadow pass.
				var close_range:float=[45.,65.,90.,125.][tier]
				var middle:=MultiMeshInstance3D.new()
				middle.multimesh=node.multimesh
				middle.custom_aabb=bounds
				middle.lod_bias=[.09,.14,.2,.32][tier]
				middle.visibility_range_begin=close_range
				middle.visibility_range_end=split
				middle.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
				group.add_child(middle)
				node.visibility_range_end=close_range
				node.lod_bias = [.3,.5,.8,1.5][tier]
				node.custom_aabb=bounds
				node.visibility_range_end_margin=0.
		if tree:
			var proxy:=_batch(group,items,_card(kind),Transform3D.IDENTITY,distance+144.,false)
			proxy.custom_aabb=bounds
			proxy.visibility_range_begin=split
			proxy.visibility_range_begin_margin=0.
