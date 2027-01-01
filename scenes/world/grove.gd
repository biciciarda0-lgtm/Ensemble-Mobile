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
	var tree := id in ["Pine","Tall","Oak","Birch"]
	var prop := id in ["Grass","Fern","Shrub","Stump","Log"]
	var path := DIR+id+".gltf"
	if tree or prop: path = "res://assets/dev611/"+id+(".glb" if prop else ".gltf")
	var scene := load(path) as PackedScene
	var model := scene.instantiate()
	var source := model.find_children("*","MeshInstance3D",true,false)[0] as MeshInstance3D
	var mesh := source.mesh.duplicate() as Mesh
	var bounds := mesh.get_aabb()
	var scale := Vector3.ONE
	var shift := Vector3.ZERO
	
	if tree:
		scale *= (9.6 if id in ["Pine","Tall"] else 8.4)/bounds.size.y
		shift.y = -bounds.position.y*scale.y
	elif prop:
		scale *= float({"Grass":.46,"Shrub":.89,"Fern":.43,"Log":.29,"Stump":.58}[id])/bounds.size.y
		shift = -bounds.get_center()*scale
		shift.y = -bounds.position.y*scale.y-.045
	elif "Rock" in id:
		scale = Vector3(2.46,1.76,2.0)/bounds.size
		shift = Vector3(0,.55,0)-bounds.get_center()*scale
	else:
		scale *= (.48 if "Grass" in id else .62 if "Flower" in id else 1.1)/bounds.size.y
	for i in mesh.get_surface_count():
		var mat := source.get_active_material(i) as StandardMaterial3D
		if mat == null:
			continue
		if tree:
			var foliage := ShaderMaterial.new()
			foliage.shader = load("res://shaders/grove.gdshader")
			foliage.set_shader_parameter("leaf",mat.albedo_texture)
			foliage.set_shader_parameter("split",card_distance())
			foliage.set_shader_parameter("bark",mat.resource_name.begins_with("bark"))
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
	node.lod_bias = [.075,.125,.18,.25][tier]
	node.visibility_range_end = limit
	node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON if shadows else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	parent.add_child(node)
	return node

func grass_cell(parent:Node3D, items:Array) -> MultiMeshInstance3D:
	var stride:int=[6,4,2,1][tier]
	var p:Vector3=items[0].origin
	var seed613:=absi(hash(p))
	var base:=_batch(parent,items.slice(0,items.size(),stride*2),herb("field",seed613%9,reach()),Transform3D.IDENTITY,reach()+32.,false)
	if tier==0 or items.size()<2: return base
	var close:=minf(96.,reach())
	var dry:=sin(p.x*.024)+cos(p.z*.021)
	var variant:=3 if dry>1.1 else 0 if dry>.4 else 6
	var short:=_batch(base,items.slice(1,items.size(),stride*2),herb("short",variant+seed613%3,close),Transform3D.IDENTITY,close+32.,false)
	short.name="Detail"
	if items.size()>5:
		_batch(base,items.slice(2,items.size(),stride*5),herb("tall",seed613%6,close),Transform3D.IDENTITY,close+32.,false)
	if tier>=2 and items.size()>9:
		var accent:="wild" if seed613%2==0 else "clover"
		_batch(base,items.slice(4,items.size(),stride*13),herb(accent,seed613/2%6,48.),Transform3D.IDENTITY,80.,false)
	return base

func variant_of(t:Transform3D,kind:String)->String:
	var p:=t.origin
	var mix_value:=sin(p.x*.014)+cos(p.z*.017)+float(absi(hash(p))%100)*.035-1.75
	if kind=="pine": return "Tall" if mix_value>.25 else "Pine"
	return "Oak" if t.basis.y.length()>1.85 or mix_value>0. else "Birch"

func fixed_cards(parent:Node3D, items:Array, kind:String, distance:float)->void:
	var groups:={}
	for t:Transform3D in items:
		var id:=variant_of(t,kind)
		if not groups.has(id): groups[id]=[]
		groups[id].append(t)
	for id in groups:
		var node:=_batch(parent,groups[id],_card(id,true),Transform3D.IDENTITY,distance+154.,false)
		node.extra_cull_margin=16.

func _card(kind:String, permanent:=false) -> QuadMesh:
	var id := ("fixed_" if permanent else "atlas_")+kind
	if cache.has(id): return cache[id]
	var mesh := QuadMesh.new()
	var height := 9.6 if kind in ["Pine","Tall"] else 8.4
	mesh.size = Vector2.ONE*height*1.22
	mesh.center_offset = Vector3.UP*height*.5
	var mat := ShaderMaterial.new()
	mat.shader = preload("res://shaders/tree_atlas.gdshader")
	mat.set_shader_parameter("split",0. if permanent else card_distance())
	mat.set_shader_parameter("half_height",height*.5)
	mat.set_shader_parameter("atlas",load("res://assets/dev613/"+kind+".png"))
	mesh.material = mat
	cache[id]=mesh
	return mesh

func card_distance() -> float:
	return [48.,70.,95.,120.][tier]

func place(parent:Node3D, transforms:Array, kind:String, distance:float, far:bool=false) -> void:
	if transforms.is_empty(): return
	var group:=Node3D.new()
	parent.add_child(group)
	if kind=="cover":
		if tier>=1:
			_batch(group,transforms,herb("fern",0,48.),Transform3D.IDENTITY,193.,false)
		return
	var tree := kind in ["pine","broad"]
	if far and tree:
		fixed_cards(group,transforms,kind,distance)
		return
	var variants:Array = {"pine":["Pine","Tall"],"broad":["Oak","Birch"],"rock":["Rock_Medium_2","Rock_Medium_1","Rock_Medium_3"]}[kind]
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
			var id:String=variant_of(t,kind) if tree else variants[absi(hash(t.origin))%mini(variants.size(),tier+1)]
			if not batches.has(id): batches[id]=[]
			batches[id].append(t)
		# Shared bounds make all variants and the fallback switch at the same point.
		bounds=bounds.grow(14.).expand(bounds.end+Vector3.UP*27.)
		var split:float=card_distance()
		for id in batches:
			var asset:=_asset(id)
			var node:=_batch(group,batches[id],asset.mesh,asset.local,split if tree else minf(distance+144.,265.),tier>=2 and not tree)
			if tree:
				node.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_ON if tier>=2 else GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
				# Identical bounds and a shared GPU instance buffer. Mid cells use
				# the imported mesh simplifications and no distant shadow pass.
				var close_range:float=[22.,32.,46.,60.][tier]
				var middle:=MultiMeshInstance3D.new()
				middle.multimesh=node.multimesh
				middle.custom_aabb=bounds
				middle.lod_bias=[.09,.14,.2,.32][tier]
				middle.visibility_range_begin=close_range
				middle.visibility_range_end=split+64.
				middle.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
				group.add_child(middle)
				node.visibility_range_end=close_range
				node.lod_bias = [.3,.5,.8,1.5][tier]
				node.custom_aabb=bounds
				node.visibility_range_end_margin=4.
				middle.visibility_range_begin_margin=4.
				var proxy:=_batch(group,batches[id],_card(id),Transform3D.IDENTITY,distance+144.,false)
				proxy.custom_aabb=bounds
				proxy.visibility_range_begin=maxf(1.,split-64.)
				proxy.visibility_range_begin_margin=3.
