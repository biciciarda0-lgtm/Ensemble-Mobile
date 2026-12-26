class_name RoadNetwork
extends Node3D

## Rev2 Road Network: Smooth Catmull-Rom asphalt roads, dirt trails, shoulder skirts
## (eliminating floating slivers on slopes), and reinforced concrete river bridges.
## Visual ribbons match WorldData.get_height(x, z) with shared materials (2 draw batches).

const ROAD_OFFSET_Y := 0.08
const SHOULDER_DROP_Y := -0.32
const SHOULDER_EXTRA_W := 1.4
const SUBDIV_STEP := 10.0

var _asphalt_mat: ShaderMaterial
var _dirt_mat: ShaderMaterial
var _bridge_deck_mat: StandardMaterial3D
var _bridge_rail_mat: StandardMaterial3D

func _ready() -> void:
	_init_materials()
	_build_roads()
	_build_bridges()

func _init_materials() -> void:
	var road_shader := load("res://shaders/road_surface.gdshader") as Shader
	var asphalt_tex := load("res://assets/map/textures/part3/asphalt_albedo.png") as Texture2D
	var dirt_tex := load("res://assets/map/textures/part3/dirt_albedo.png") as Texture2D
	var concrete_tex := load("res://assets/map/textures/part3/concrete_albedo.png") as Texture2D

	_asphalt_mat = ShaderMaterial.new()
	_asphalt_mat.shader = road_shader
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

func _sample_smooth_polyline(raw_pts: Array, closed: bool) -> Array[Vector2]:
	var out: Array[Vector2] = []
	var count := raw_pts.size()
	if count < 2:
		return out

	for i in count - 1:
		var p0: Vector2 = raw_pts[max(0, i - 1)] if not closed else raw_pts[(i - 1 + count) % count]
		var p1: Vector2 = raw_pts[i]
		var p2: Vector2 = raw_pts[i + 1]
		var p3: Vector2 = raw_pts[min(count - 1, i + 2)] if not closed else raw_pts[(i + 2) % count]
		var seg_len := p1.distance_to(p2)
		var steps := maxi(1, int(ceil(seg_len / SUBDIV_STEP)))
		for s in steps:
			var t := float(s) / float(steps)
			out.append(_catmull_rom(p0, p1, p2, p3, t))
	out.append(raw_pts[count - 1])
	return out

static func _catmull_rom(p0: Vector2, p1: Vector2, p2: Vector2, p3: Vector2, t: float) -> Vector2:
	var t2 := t * t
	var t3 := t2 * t
	return 0.5 * (
		(2.0 * p1) +
		(-p0 + p2) * t +
		(2.0 * p0 - 5.0 * p1 + 4.0 * p2 - p3) * t2 +
		(-p0 + 3.0 * p1 - 3.0 * p2 + p3) * t3
	)

static func _quad(st: SurfaceTool, v0: Vector3, v1: Vector3, v2: Vector3, v3: Vector3, uv0: Vector2, uv1: Vector2, uv2: Vector2, uv3: Vector2) -> void:
	st.set_uv(uv0); st.add_vertex(v0)
	st.set_uv(uv1); st.add_vertex(v1)
	st.set_uv(uv2); st.add_vertex(v2)
	st.set_uv(uv0); st.add_vertex(v0)
	st.set_uv(uv2); st.add_vertex(v2)
	st.set_uv(uv3); st.add_vertex(v3)

func _build_roads() -> void:
	var asphalt_st := SurfaceTool.new()
	asphalt_st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var dirt_st := SurfaceTool.new()
	dirt_st.begin(Mesh.PRIMITIVE_TRIANGLES)
	var has_asphalt := false
	var has_dirt := false

	for road in WorldData.get_roads():
		var is_dirt: bool = (road["kind"] == "dirt")
		var st := dirt_st if is_dirt else asphalt_st
		var half_w: float = float(road["width"]) * 0.5
		var closed: bool = road.get("closed", false)
		var pts := _sample_smooth_polyline(road["points"], closed)
		if pts.size() < 2:
			continue

		var dist_along := 0.0
		for i in pts.size() - 1:
			var p0 := pts[i]
			var p1 := pts[i + 1]
			var seg_len := p0.distance_to(p1)
			if seg_len < 0.05:
				continue

			var mid := (p0 + p1) * 0.5
			if WorldData.river_distance(mid.x, mid.y) < 22.0 or WorldData.lake_distance(mid.x, mid.y) < WorldData.LAKE_RADIUS - 8.0:
				dist_along += seg_len
				continue

			var dir := (p1 - p0) / seg_len
			var normal_xz := Vector2(-dir.y, dir.x)
			var right := normal_xz * half_w
			var right_skirt := normal_xz * (half_w + SHOULDER_EXTRA_W)

			var l0 := p0 - right
			var r0 := p0 + right
			var l1 := p1 - right
			var r1 := p1 + right

			var y_l0 := maxf(WorldData.get_height(l0.x, l0.y), WorldData.WATER_LEVEL + 0.35) + ROAD_OFFSET_Y
			var y_r0 := maxf(WorldData.get_height(r0.x, r0.y), WorldData.WATER_LEVEL + 0.35) + ROAD_OFFSET_Y
			var y_l1 := maxf(WorldData.get_height(l1.x, l1.y), WorldData.WATER_LEVEL + 0.35) + ROAD_OFFSET_Y
			var y_r1 := maxf(WorldData.get_height(r1.x, r1.y), WorldData.WATER_LEVEL + 0.35) + ROAD_OFFSET_Y

			var v0 := Vector3(l0.x, y_l0, l0.y)
			var v1 := Vector3(r0.x, y_r0, r0.y)
			var v2 := Vector3(r1.x, y_r1, r1.y)
			var v3 := Vector3(l1.x, y_l1, l1.y)

			var uv_y0 := dist_along
			var uv_y1 := dist_along + seg_len

			# Main drivable visual road ribbon
			_quad(st, v0, v1, v2, v3, Vector2(0, uv_y0), Vector2(1, uv_y0), Vector2(1, uv_y1), Vector2(0, uv_y1))

			# Angled shoulder skirts prevent visible gaps/floating edges on mountain slopes
			var sl0 := p0 - right_skirt
			var sr0 := p0 + right_skirt
			var sl1 := p1 - right_skirt
			var sr1 := p1 + right_skirt
			var sv_l0 := Vector3(sl0.x, y_l0 + SHOULDER_DROP_Y, sl0.y)
			var sv_l1 := Vector3(sl1.x, y_l1 + SHOULDER_DROP_Y, sl1.y)
			var sv_r0 := Vector3(sr0.x, y_r0 + SHOULDER_DROP_Y, sr0.y)
			var sv_r1 := Vector3(sr1.x, y_r1 + SHOULDER_DROP_Y, sr1.y)
			_quad(st, sv_l0, v0, v3, sv_l1, Vector2(0, uv_y0), Vector2(0.08, uv_y0), Vector2(0.08, uv_y1), Vector2(0, uv_y1))
			_quad(st, v1, sv_r0, sv_r1, v2, Vector2(0.92, uv_y0), Vector2(1, uv_y0), Vector2(1, uv_y1), Vector2(0.92, uv_y1))

			dist_along += seg_len
			if is_dirt:
				has_dirt = true
			else:
				has_asphalt = true

	if has_asphalt:
		asphalt_st.generate_normals()
		var mi := MeshInstance3D.new()
		mi.name = "AsphaltRoads"
		mi.mesh = asphalt_st.commit()
		mi.material_override = _asphalt_mat
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mi.visibility_range_end = 1900.0
		add_child(mi)

	if has_dirt:
		dirt_st.generate_normals()
		var mi := MeshInstance3D.new()
		mi.name = "DirtTrails"
		mi.mesh = dirt_st.commit()
		mi.material_override = _dirt_mat
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		mi.visibility_range_end = 1400.0
		add_child(mi)

func _build_bridges() -> void:
	for b in WorldData.get_bridges():
		var start_p: Vector2 = b["start"]
		var end_p: Vector2 = b["end"]
		var width: float = b["width"]
		var deck_y: float = b["deck_y"]
		var mid := (start_p + end_p) * 0.5
		var delta := end_p - start_p
		var length := delta.length()
		var yaw := atan2(delta.x, delta.y)

		var body := StaticBody3D.new()
		body.name = String(b["id"])
		body.position = Vector3(mid.x, deck_y, mid.y)
		body.rotation = Vector3(0.0, yaw, 0.0)

		var phys := PhysicsMaterial.new()
		phys.friction = 1.04
		phys.bounce = 0.0
		body.physics_material_override = phys

		# Bridge deck
		var deck_mesh := BoxMesh.new()
		deck_mesh.size = Vector3(width, 0.8, length + 8.0)
		var deck_mi := MeshInstance3D.new()
		deck_mi.mesh = deck_mesh
		deck_mi.material_override = _bridge_deck_mat
		deck_mi.position = Vector3(0.0, -0.4, 0.0)
		deck_mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_ON
		body.add_child(deck_mi)

		var deck_col := CollisionShape3D.new()
		var deck_shape := BoxShape3D.new()
		deck_shape.size = deck_mesh.size
		deck_col.shape = deck_shape
		deck_col.position = deck_mi.position
		body.add_child(deck_col)

		# Guardrails
		for side in [-1.0, 1.0]:
			var rail_mesh := BoxMesh.new()
			rail_mesh.size = Vector3(0.45, 0.9, length + 4.0)
			var rail_mi := MeshInstance3D.new()
			rail_mi.mesh = rail_mesh
			rail_mi.material_override = _bridge_rail_mat
			rail_mi.position = Vector3(side * (width * 0.5 - 0.25), 0.45, 0.0)
			body.add_child(rail_mi)

			var rail_col := CollisionShape3D.new()
			var rail_shape := BoxShape3D.new()
			rail_shape.size = rail_mesh.size
			rail_col.shape = rail_shape
			rail_col.position = rail_mi.position
			body.add_child(rail_col)

		# Concrete abutment ramps on both ends anchored to terrain height
		for end_sign in [-1.0, 1.0]:
			var ramp_mesh := BoxMesh.new()
			ramp_mesh.size = Vector3(width, 0.7, 12.0)
			var ramp_mi := MeshInstance3D.new()
			ramp_mi.mesh = ramp_mesh
			ramp_mi.material_override = _bridge_deck_mat
			ramp_mi.position = Vector3(0.0, -0.82, end_sign * (length * 0.5 + 8.8))
			ramp_mi.rotation = Vector3(end_sign * 0.11, 0.0, 0.0)
			body.add_child(ramp_mi)

			var ramp_col := CollisionShape3D.new()
			var ramp_shape := BoxShape3D.new()
			ramp_shape.size = ramp_mesh.size
			ramp_col.shape = ramp_shape
			ramp_col.position = ramp_mi.position
			ramp_col.rotation = ramp_mi.rotation
			body.add_child(ramp_col)

		add_child(body)
