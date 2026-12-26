extends StaticBody3D

# Alpha 0.4.2 expanded world:
# 1. Wide flat central build zone (r < 195 m)
# 2. Gentle rolling grassy terrain & small hills (195 m <= r < 430 m)
# 3. Winding dirt tracks with smooth transitions
# 4. Distant mountain ring (430 m <= r <= 760 m)
# 5. Sparse low-poly trees (MultiMeshInstance3D) and simple high-altitude clouds
# 6. Preserved & refined slope test ramps (10, 20, 30, 45 deg) and suspension bumps
var surface := SurfaceTool.new()

func vertex(p: Vector3, shade: Color) -> void:
	surface.set_color(shade)
	surface.add_vertex(p)

func strip(a: Vector3, b: Vector3, c: Vector3, d: Vector3, shade: Color) -> void:
	for p: Vector3 in [a, b, c, a, c, d]:
		vertex(p, shade)

func road_factor(x: float, z: float) -> float:
	var track_a := absf(x - 62.0 * sin(z / 88.0))
	var track_b := absf(z - 54.0 * cos(x / 96.0))
	var d := minf(track_a, track_b)
	return 1.0 - smoothstep(5.5, 14.0, d)

func hill(x: float, z: float) -> float:
	var r := Vector2(x * 0.85, z).length()
	var road := road_factor(x, z)

	# Rolling meadow zone (gentle drivable hills and hollows)
	var meadow := smoothstep(195.0, 320.0, r) * (1.0 - smoothstep(420.0, 520.0, r))
	var rolling := (
		5.5 * sin(x / 46.0) * cos(z / 52.0) +
		3.2 * sin((x + z) / 34.0) +
		2.0 * cos((x - z) / 26.0)
	)
	var meadow_h := meadow * (4.0 + rolling) * (1.0 - 0.72 * road)

	# Distant scenic mountain ring far away from the build zone
	var ring := smoothstep(430.0, 620.0, r) * (1.0 - smoothstep(690.0, 780.0, r))
	var ridge := (
		46.0 +
		26.0 * sin(x / 68.0) +
		22.0 * cos(z / 58.0) +
		14.0 * sin((x + z) / 42.0)
	)
	var mountain_h := ring * maxf(0.0, ridge) * (1.0 - 0.45 * road)

	# Slightly recessed under the flat center so base plane never z-fights
	return -0.10 + meadow_h + mountain_h

func point(x: float, z: float) -> Vector3:
	return Vector3(x, hill(x, z), z)

func terrain_color(x: float, z: float, y: float) -> Color:
	var road := road_factor(x, z)
	var grass_a := Color("69964f")
	var grass_b := Color("558040")
	var grass := grass_a.lerp(grass_b, 0.5 + 0.5 * sin(x / 45.0) * cos(z / 45.0))
	var dirt := Color("9c7d5a")
	var rock := Color("7d746b")
	var snow := Color("edf1f5")

	var base := grass.lerp(dirt, road * 0.85)
	if y > 14.0:
		base = base.lerp(rock, smoothstep(14.0, 44.0, y))
	if y > 58.0:
		base = base.lerp(snow, smoothstep(58.0, 76.0, y))
	return base

func lane(x: float, start: float, end: float, h1: float, h2: float, shade: Color) -> void:
	var a := Vector3(x - 5.5, h1, start)
	var b := Vector3(x + 5.5, h1, start)
	var c := Vector3(x + 5.5, h2, end)
	var d := Vector3(x - 5.5, h2, end)
	strip(a, b, c, d, shade)
	strip(a, d, Vector3(d.x, -0.05, end), Vector3(a.x, -0.05, start), shade.darkened(0.32))
	strip(b, Vector3(b.x, -0.05, start), Vector3(c.x, -0.05, end), c, shade.darkened(0.32))

func _add_trees() -> void:
	var trunk_mesh := CylinderMesh.new()
	trunk_mesh.top_radius = 0.28
	trunk_mesh.bottom_radius = 0.42
	trunk_mesh.height = 3.2
	trunk_mesh.radial_segments = 6
	var trunk_mat := StandardMaterial3D.new()
	trunk_mat.albedo_color = Color("6b4b32")
	trunk_mat.roughness = 0.95
	trunk_mesh.material = trunk_mat

	var crown_mesh := CylinderMesh.new()
	crown_mesh.top_radius = 0.1
	crown_mesh.bottom_radius = 2.4
	crown_mesh.height = 5.4
	crown_mesh.radial_segments = 7
	var crown_mat := StandardMaterial3D.new()
	crown_mat.albedo_color = Color("3f7a38")
	crown_mat.roughness = 0.9
	crown_mesh.material = crown_mat

	var positions: Array[Transform3D] = []
	var rng := RandomNumberGenerator.new()
	rng.seed = 402026
	for _i in 120:
		var angle := rng.randf() * TAU
		var dist := rng.randf_range(215.0, 440.0)
		var x := cos(angle) * dist / 0.85
		var z := sin(angle) * dist
		if road_factor(x, z) > 0.25:
			continue
		var y := hill(x, z)
		if y > 24.0:
			continue
		var s := rng.randf_range(0.85, 1.45)
		var t := Transform3D(Basis.IDENTITY.scaled(Vector3(s, s, s)), Vector3(x, y, z))
		positions.append(t)

	if positions.is_empty():
		return

	var trunks := MultiMesh.new()
	trunks.transform_format = MultiMesh.TRANSFORM_3D
	trunks.mesh = trunk_mesh
	trunks.instance_count = positions.size()

	var crowns := MultiMesh.new()
	crowns.transform_format = MultiMesh.TRANSFORM_3D
	crowns.mesh = crown_mesh
	crowns.instance_count = positions.size()

	for i in positions.size():
		var t := positions[i]
		trunks.set_instance_transform(i, t.translated_local(Vector3(0, 1.6, 0)))
		crowns.set_instance_transform(i, t.translated_local(Vector3(0, 4.9, 0)))

	var trunk_node := MultiMeshInstance3D.new()
	trunk_node.multimesh = trunks
	trunk_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(trunk_node)

	var crown_node := MultiMeshInstance3D.new()
	crown_node.multimesh = crowns
	crown_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(crown_node)

func _add_clouds() -> void:
	var cloud_mesh := BoxMesh.new()
	cloud_mesh.size = Vector3(36.0, 4.5, 22.0)
	var cloud_mat := StandardMaterial3D.new()
	cloud_mat.albedo_color = Color(0.96, 0.97, 0.99, 0.82)
	cloud_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	cloud_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	cloud_mesh.material = cloud_mat

	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = cloud_mesh
	mm.instance_count = 24
	var rng := RandomNumberGenerator.new()
	rng.seed = 9001
	for i in 24:
		var pos := Vector3(rng.randf_range(-520.0, 520.0), rng.randf_range(120.0, 165.0), rng.randf_range(-520.0, 520.0))
		var sc := Vector3(rng.randf_range(0.8, 1.8), rng.randf_range(0.8, 1.4), rng.randf_range(0.8, 1.8))
		mm.set_instance_transform(i, Transform3D(Basis.IDENTITY.scaled(sc), pos))

	var clouds := MultiMeshInstance3D.new()
	clouds.multimesh = mm
	clouds.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(clouds)

func _ready() -> void:
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	surface.set_smooth_group(-1)
	const STEP := 16
	for x in range(-752, 752, STEP):
		for z in range(-752, 752, STEP):
			var a := point(x, z)
			var b := point(x + STEP, z)
			var c := point(x + STEP, z + STEP)
			var d := point(x, z + STEP)
			var y := maxf(maxf(a.y, b.y), maxf(c.y, d.y))
			if y > -0.05:
				var cx := x + STEP * 0.5
				var cz := z + STEP * 0.5
				strip(a, b, c, d, terrain_color(cx, cz, y))

	# Slope test ramps (10, 20, 30, 45 deg)
	for i in 4:
		var angle: int = [10, 20, 30, 45][i]
		var x := -48.0 + 32.0 * i
		var height := 15.0 * tan(deg_to_rad(angle))
		var color := Color("36ad97").lerp(Color("ef773b"), i / 3.0)
		lane(x, 38, 53, 0, height, color)
		lane(x, 53, 64, height, height, color)
		lane(x, 64, 79, height, 0, color)
		var label := Label3D.new()
		label.text = str(angle) + "°"
		label.position = Vector3(x, height + 2.2, 53)
		label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		label.pixel_size = 0.045
		add_child(label)

	# Suspension washboard test bumps
	for i in 12:
		var start := -78.0 + i * 3.0
		var h := 0.06 + 0.025 * i
		lane(0, start, start + 0.65, 0, h, Color("eda651"))
		lane(0, start + 0.65, start + 1.3, h, 0, Color("e3b573"))

	surface.generate_normals()
	var mesh := surface.commit()
	var mat := StandardMaterial3D.new()
	mat.vertex_color_use_as_albedo = true
	mat.roughness = 0.96
	var view := MeshInstance3D.new()
	view.mesh = mesh
	view.material_override = mat
	view.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(view)

	var grass_mat := PhysicsMaterial.new()
	grass_mat.friction = 0.78
	grass_mat.bounce = 0.0
	physics_material_override = grass_mat

	var collision := CollisionShape3D.new()
	collision.shape = mesh.create_trimesh_shape()
	add_child(collision)

	# Concrete test apron with higher grip around slope ramps and washboard lane
	var concrete_body := StaticBody3D.new()
	concrete_body.name = "ConcreteGripZone"
	var concrete_phys := PhysicsMaterial.new()
	concrete_phys.friction = 1.05
	concrete_phys.bounce = 0.0
	concrete_body.physics_material_override = concrete_phys
	var concrete_col := CollisionShape3D.new()
	var concrete_box := BoxShape3D.new()
	concrete_box.size = Vector3(130.0, 0.2, 60.0)
	concrete_col.shape = concrete_box
	concrete_col.position = Vector3(0.0, -0.105, 58.0)
	concrete_body.add_child(concrete_col)
	add_child(concrete_body)

	# Dirt test track zone with lower grip for controlled slip and dust feedback
	var dirt_body := StaticBody3D.new()
	dirt_body.name = "DirtGripZone"
	var dirt_phys := PhysicsMaterial.new()
	dirt_phys.friction = 0.60
	dirt_phys.bounce = 0.0
	dirt_body.physics_material_override = dirt_phys
	var dirt_col := CollisionShape3D.new()
	var dirt_box := BoxShape3D.new()
	dirt_box.size = Vector3(180.0, 0.2, 22.0)
	dirt_col.shape = dirt_box
	dirt_col.position = Vector3(0.0, -0.105, -110.0)
	dirt_body.add_child(dirt_col)
	add_child(dirt_body)

	_add_trees()
	_add_clouds()
