class_name RoadNetwork
extends Node3D

## Rev2 Road Network: Smooth Catmull-Rom asphalt roads, dirt trails, shoulder skirts
## (eliminating floating slivers on slopes), and reinforced concrete river bridges.
## Visual ribbons match WorldData.get_height(x, z) with shared materials (2 draw batches).

const ROAD_OFFSET_Y := 0.08
const SHOULDER_DROP_Y := -0.32
const SHOULDER_EXTRA_W := 1.8
const SUBDIV_STEP := 5.0

var _asphalt_mat: ShaderMaterial
var _dirt_mat: ShaderMaterial
var _bridge_deck_mat: StandardMaterial3D
var _bridge_rail_mat: StandardMaterial3D

func _ready() -> void:
	_init_materials()
	_build_roads()

func _init_materials() -> void:
	var road_shader := load("res://shaders/road_surface.gdshader") as Shader
	var asphalt_tex := load("res://assets/map/textures/part3/asphalt_albedo.png") as Texture2D
	var dirt_tex := load("res://assets/map/textures/part3/dirt_albedo.png") as Texture2D
	var concrete_tex := load("res://assets/map/textures/part3/concrete_albedo.png") as Texture2D

	_asphalt_mat = ShaderMaterial.new()
	_asphalt_mat.shader = road_shader
	_asphalt_mat.set_shader_parameter("apron_tex",concrete_tex)
	_asphalt_mat.set_shader_parameter("surface_tex", asphalt_tex)
	_asphalt_mat.set_shader_parameter("is_dirt_road", false)
	_asphalt_mat.set_shader_parameter("has_center_line", true)
	_asphalt_mat.set_shader_parameter("has_edge_lines", true)

	_dirt_mat = ShaderMaterial.new()
	_dirt_mat.shader = road_shader
	_dirt_mat.set_shader_parameter("surface_tex", dirt_tex)
	_dirt_mat.set_shader_parameter("is_dirt_road", true)
	_dirt_mat.set_shader_parameter("has_center_line", false)
	_dirt_mat.set_shader_parameter("has_edge_lines", false)

	_bridge_deck_mat = StandardMaterial3D.new()
	_bridge_deck_mat.albedo_texture = concrete_tex
	_bridge_deck_mat.albedo_color = Color(0.76, 0.77, 0.79)
	_bridge_deck_mat.roughness = 0.88
	_bridge_deck_mat.uv1_scale = Vector3(0.2, 0.2, 1.0)
	_bridge_deck_mat.uv1_triplanar = true

	_bridge_rail_mat = StandardMaterial3D.new()
	_bridge_rail_mat.albedo_color = Color(0.55, 0.58, 0.62)
	_bridge_rail_mat.roughness = 0.65
	_bridge_rail_mat.metallic = 0.35

func _sample_smooth_polyline(raw_pts: Array, _closed: bool) -> Array[Vector2]:
	var out: Array[Vector2] = []
	var count := raw_pts.size()
	if count < 2:
		return out

	for i in count - 1:
		var p1: Vector2 = raw_pts[i]
		var p2: Vector2 = raw_pts[i+1]
		var steps := maxi(1,ceili(p1.distance_to(p2)/SUBDIV_STEP))
		for j in steps:
			out.append(p1.lerp(p2,float(j)/steps))
	out.append(raw_pts[-1])
	return out

func _side(pts:Array[Vector2],i:int,closed:bool) -> Vector2:
	var a:=pts[i-1] if i>0 else (pts[-2] if closed else pts[0])
	var b:=pts[i+1] if i+1<pts.size() else (pts[1] if closed else pts[-1])
	var d := (b-a).normalized()
	return Vector2(-d.y,d.x)

var spans:=PackedVector3Array()
var rails:Array[Transform3D]=[]
func _build_roads() -> void:
	# The planar partition is baked offline. Rebuild only water crossings for
	# authoritative physics, using exactly the original sample positions.
	for id in ["asphalt","dirt"]:
		var mi := MeshInstance3D.new()
		mi.name = "AsphaltRoads" if id=="asphalt" else "DirtTrails"
		if DisplayServer.get_name()!="headless": mi.mesh = load("res://assets/dev611/asphalt.res" if id=="asphalt" else "res://assets/dev67/dirt.res")
		mi.material_override = _asphalt_mat if id=="asphalt" else _dirt_mat
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mi.visibility_range_end = 1900.0 if id=="asphalt" else 1400.0
		add_child(mi)

	for road in WorldData.get_roads():
		var half_w: float = float(road["width"]) * 0.5
		var closed: bool = road.get("closed", false)
		var pts := _sample_smooth_polyline(road["points"], closed)
		if pts.size() < 2:
			continue

		for i in pts.size() - 1:
			var p0 := pts[i]
			var p1 := pts[i + 1]
			var seg_len := p0.distance_to(p1)
			if seg_len < 0.05:
				continue

			var mid := (p0 + p1) * 0.5
			if not WorldData.over_water(mid): continue
			var side0 := _side(pts,i,closed)
			var side1 := _side(pts,i+1,closed)
			var l0 := p0-side0*half_w
			var r0 := p0+side0*half_w
			var l1 := p1-side1*half_w
			var r1 := p1+side1*half_w
			var y_l0 := WorldData.road_grade(l0.x,l0.y)+ROAD_OFFSET_Y
			var y_r0 := WorldData.road_grade(r0.x,r0.y)+ROAD_OFFSET_Y
			var y_l1 := WorldData.road_grade(l1.x,l1.y)+ROAD_OFFSET_Y
			var y_r1 := WorldData.road_grade(r1.x,r1.y)+ROAD_OFFSET_Y
			var v0 := Vector3(l0.x, y_l0, l0.y)
			var v1 := Vector3(r0.x, y_r0, r0.y)
			var v2 := Vector3(r1.x, y_r1, r1.y)
			var v3 := Vector3(l1.x, y_l1, l1.y)

			# The 8 cm render offset must not become a physical step.
			for v:Vector3 in [v0,v2,v1,v0,v3,v2]:
				spans.append(v-Vector3.UP*ROAD_OFFSET_Y)
			_rail(v0,v3)
			_rail(v1,v2)

	if not spans.is_empty():
		var body:=get_node_or_null("../../Terrain") as StaticBody3D if is_inside_tree() else null
		if not body:
			body=StaticBody3D.new()
			add_child(body)
		var shape:=ConcavePolygonShape3D.new()
		shape.set_faces(spans)
		shape.backface_collision=true
		var col:=CollisionShape3D.new()
		col.shape=shape
		col.name="BridgeDeck610"
		if is_inside_tree(): col.transform=body.global_transform.affine_inverse()*global_transform
		body.add_child(col)
		var batch:=MultiMesh.new()
		batch.transform_format=MultiMesh.TRANSFORM_3D
		batch.mesh=BoxMesh.new()
		batch.instance_count=rails.size()
		for i in rails.size(): batch.set_instance_transform(i,rails[i])
		var sides:=MultiMeshInstance3D.new()
		sides.multimesh=batch
		sides.material_override=_bridge_rail_mat
		add_child(sides)

func _rail(a:Vector3,b:Vector3) -> void:
	# Both the visible guard and its wall must leave intersecting lanes open.
	for t:float in [0.,.333333,.5,.666667,1.]:
		var point:=a.lerp(b,t)
		var lane:=WorldData._get_road_info_raw(point.x,point.z)
		if lane.x<lane.y*.44: return
	var h:=Vector3.UP*.78
	spans.append_array(PackedVector3Array([a,b,a+h,b,b+h,a+h]))
	var basis:=Basis.looking_at(b-a)*Basis.from_scale(Vector3(.18,1.15,a.distance_to(b)+.04))
	rails.append(Transform3D(basis,(a+b)*.5+Vector3.UP*.205))

func set_surface_maps(tier: int) -> void:
	if not _asphalt_mat or not _dirt_mat:
		return
	var suffix: String = ["256","512","",""][tier]
	for mat: ShaderMaterial in [_asphalt_mat,_dirt_mat]:
		var key := "gravel" if mat==_dirt_mat else "asphalt"
		mat.set_shader_parameter("surface_tex",load("res://assets/dev64/"+key+suffix+".png"))
		mat.set_shader_parameter("relief",tier>=2)
		mat.set_shader_parameter("road_pbr",load("res://assets/dev64/"+key+"_pbr.png") if tier>=2 else null)
	_asphalt_mat.set_shader_parameter("apron_tex",load("res://assets/dev64/concrete"+suffix+".png"))
	_bridge_deck_mat.albedo_texture = load("res://assets/dev64/concrete"+suffix+".png")
