extends RefCounted

const MODELS = preload("res://assets/dev614/models.res")
var cache := {}
var tier := 1

func set_tier(value: int) -> void:
	if tier != value:
		tier = value
		cache.clear()

func _model(id: String, permanent := false) -> ArrayMesh:
	# Use a complete matching LOD family when a source card is unavailable.
	if id in ["Oak8", "Oak8Mid", "Oak8Card"]:
		id = id.replace("Oak8", "Oak7")
	var key := id + ("Fixed" if permanent else "")
	if cache.has(key):
		return cache[key]
	var mesh := (MODELS.get_meta(id) as ArrayMesh).duplicate() as ArrayMesh
	for i in mesh.get_surface_count():
		var surface := mesh.surface_get_name(i)
		var texture_path := "res://assets/dev614/" + surface.left(-1)
		var card := id.ends_with("Card")
		var prop := id.begins_with("Stone") or id.begins_with("Moss") or id in ["Barrel", "Giant"]
		var material_key := surface + str(card, permanent, prop, id.ends_with("Mid"))
		if not cache.has(material_key):
			var mat := ShaderMaterial.new()
			if surface.ends_with("B") and not card and not prop:
				mat.shader = preload("res://shaders/grove_bark.gdshader")
			elif card or tier<2 or id.ends_with("Mid"):
				mat.shader = preload("res://shaders/grove_fast.gdshader")
			else:
				mat.shader = preload("res://shaders/grove.gdshader")
			mat.set_shader_parameter("leaf", load(texture_path))
			mat.set_shader_parameter("bark", surface.ends_with("B"))
			mat.set_shader_parameter("neutral", prop or surface.ends_with("S"))
			mat.set_shader_parameter("card", card)
			mat.set_shader_parameter("split", 0.0 if permanent or prop else card_distance())
			mat.set_shader_parameter("wind", 0.0 if prop or card else [0., .006, .009, .012][tier])
			cache[material_key] = mat
		mesh.surface_set_material(i, cache[material_key])
	cache[key] = mesh
	return mesh

# All resources are shared per world and tier. No scene instance per plant.
func reach() -> float:
	return [30.,44.,64.,86.][tier]

func herb(key:String, index:int, limit:float)->Mesh:
	var id:=key+str(index)
	if cache.has(id): return cache[id]
	var mesh:=load("res://assets/dev613/"+id+".res") as ArrayMesh
	var copy:=mesh.duplicate() as ArrayMesh
	if not cache.has(key):
		var mat:=ShaderMaterial.new()
		mat.shader=preload("res://shaders/meadow67.gdshader")
		mat.set_shader_parameter("leaf",load("res://assets/dev613/"+key+".png"))
		mat.set_shader_parameter("reach",limit)
		mat.set_shader_parameter("breeze",[.0,.035,.055,.07][tier])
		cache[key]=mat
	copy.surface_set_material(0,cache[key])
	cache[id]=copy
	return copy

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
	node.lod_bias = [.065,.09,.115,.15][tier]
	node.visibility_range_end = limit
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if shadows else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node

func _offsets(items:Array,dx:float)->Array:
	for i in items.size():
		var t:Transform3D=items[i]
		t.origin.x+=dx
		items[i]=t
	return items

func grass_cell(parent:Node3D, items:Array) -> MultiMeshInstance3D:
	var stride:int=[6,4,2,1][tier]
	var p:Vector3=items[0].origin
	var seed613:=absi(hash(p))
	var base:=_batch(parent,items.slice(0,items.size(),stride*2),herb("field",seed613%9,reach()),Transform3D.IDENTITY,reach()+32.,false)
	if tier==0 or items.size()<2: return base
	var close:=minf(48.,reach())
	var dry:=sin(p.x*.024)+cos(p.z*.021)
	var variant:=3 if dry>1.1 else 0 if dry>.4 else 6
	var short:=_batch(base,items.slice(1,items.size(),stride*2),herb("short",variant+seed613%3,close),Transform3D.IDENTITY,close+32.,false)
	short.name="Detail"
	if items.size()>5:
		_batch(base,_offsets(items.slice(2,items.size(),stride*6),.23),herb("tall",seed613%6,close),Transform3D.IDENTITY,close+32.,false)
	if tier>=2 and items.size()>9:
		var accent:="wild" if seed613%2==0 else "clover"
		_batch(base,_offsets(items.slice(4,items.size(),stride*14),-.19),herb(accent,seed613/2%6,48.),Transform3D.IDENTITY,80.,false)
	return base

# Adjacent cells share variants to cap the number of material batches.
func variant_of(t: Transform3D, kind: String) -> String:
	var point := t.origin
	var region := Vector2i(floori((point.x+1500.) / 200.), floori((point.z+1500.) / 200.))
	var seed_value := absi(hash(region))
	var choice := absi(hash(point)) % (3 if kind in ["rock","cactus"] else 2)
	if kind == "rock":
		return ("Moss" if point.x > 250. and point.z > -600. else "Stone") + str((seed_value + choice) % 4)
	if kind == "cactus":
		return "Barrel" if choice == 0 else "Giant"
	if kind == "pine":
		return "Pine" + str((seed_value + choice) % 15)
	return "Oak" + str((seed_value + choice) % 17)

func fixed_cards(parent: Node3D, items: Array, kind: String, distance: float) -> void:
	var groups := {}
	for t: Transform3D in items:
		var id := variant_of(t, kind)
		if not groups.has(id):
			groups[id] = []
		groups[id].append(t)
	for id in groups:
		_batch(parent, groups[id], _model(id + "Card", true), Transform3D.IDENTITY, distance + 154., false)

func card_distance() -> float:
	return [40., 50., 62., 76.][tier]

func place(parent: Node3D, transforms: Array, kind: String, distance: float, far := false) -> void:
	if transforms.is_empty():
		return
	if kind == "cover":
		if tier >= 1:
			_batch(parent, transforms, herb("fern", 0, 48.), Transform3D.IDENTITY, 92., false)
		return
	var tree := kind in ["pine", "broad"]
	if far and tree:
		fixed_cards(parent, transforms, kind, distance)
		return
	var cells := {}
	for t: Transform3D in transforms:
		var cell := Vector2i(floori(t.origin.x / 40.), floori(t.origin.z / 40.)) if tree else Vector2i.ZERO
		if not cells.has(cell):
			cells[cell] = {}
		var id := variant_of(t, kind)
		if not cells[cell].has(id):
			cells[cell][id] = []
		cells[cell][id].append(t)
	for cell in cells:
		for id: String in cells[cell]:
			var items: Array = cells[cell][id]
			if not tree:
				var offset := Vector3.DOWN * (1.5 if kind == "cactus" else .33)
				_batch(parent, items, _model(id), Transform3D(Basis.IDENTITY, offset), minf(distance + 144., 175.), false)
				continue
			var close_range: float = [13., 16., 20., 24.][tier]
			var near_id := id
			var pos: Vector3 = items[0].origin
			if tier>=2 and absi(hash(cell)) % 11 == 0:
				near_id = "Beech" if kind == "broad" else "Spruce"
			if kind == "pine" and pos.z < -550. and pos.y > 90.:
				near_id = "Snow"
			var near_node := _batch(parent, items, _model(near_id), Transform3D.IDENTITY, close_range, tier == 3)
			var mid := _batch(parent, items, _model(id + "Mid"), Transform3D.IDENTITY, card_distance() + 48., false)
			var proxy := _batch(parent, items, _model(id + "Card"), Transform3D.IDENTITY, distance + 144., false)
			var bounds := AABB(pos, Vector3.ZERO)
			for t: Transform3D in items:
				bounds = bounds.expand(t.origin)
			bounds = AABB(bounds.position-Vector3(12,2,12),bounds.size+Vector3(24,30,24))
			for layer in [near_node, mid, proxy]:
				layer.custom_aabb = bounds
			mid.visibility_range_begin = close_range
			near_node.visibility_range_end_margin = 4.
			mid.visibility_range_begin_margin = 4.
			# Godot tests the group center. Include the farthest origin and the
			# shader blend width so even a diagonal approach has continuous coverage.
			var radius:=0.
			var center:=bounds.get_center()
			for tr:Transform3D in items:
				radius=maxf(radius,center.distance_to(tr.origin))
			var margin:=radius+9.
			mid.visibility_range_end=card_distance()+margin
			proxy.visibility_range_begin=maxf(1.,card_distance()-margin)

# Worker-only prefetch. Never mutate the shared material cache off thread.
func warm_region(data: Dictionary) -> Array:
	var ids := {}
	for group in ["pines","broads","pines_fixed","broads_fixed","rocks","cacti"]:
		var kind := "pine" if group.begins_with("pine") else "broad" if group.begins_with("broad") else "rock" if group=="rocks" else "cactus"
		for t:Transform3D in data[group]:
			var id := variant_of(t,kind)
			if id=="Oak8": id="Oak7"
			if kind in ["pine","broad"]:
				ids[id+"Card"]=true
				if group.ends_with("_fixed"): continue
				ids[id+"Mid"]=true
				var cell := Vector2i(floori(t.origin.x/40.),floori(t.origin.z/40.))
				if absi(hash(cell))%11==0: ids["Beech" if kind=="broad" else "Spruce"]=true
				if kind=="pine" and t.origin.z < -550. and t.origin.y > 90.: ids.Snow=true
			ids[id]=true
	var paths := {}
	for id in ids:
		var mesh := MODELS.get_meta(id) as ArrayMesh
		for i in mesh.get_surface_count():
			paths[mesh.surface_get_name(i).left(-1)] = true
	var textures := []
	for path in paths: textures.append(load("res://assets/dev614/"+path))
	return textures
