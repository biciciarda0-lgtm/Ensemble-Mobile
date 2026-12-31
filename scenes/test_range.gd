extends StaticBody3D

## Ensemble Mobile Alpha 0.5.0 — Professional Vehicle Test Center
## Placed inside the flat 400x400 m Build Hub (Plots at z in [-20..20] remain completely clear).
## Contains:
##  - 10°, 20°, 30°, 45° slope test ramps with labels
##  - 260m acceleration drag strip + marked braking test zone
##  - Slalom pylon handling course
##  - Progressive washboard suspension bumps
##  - Staggered cross-axle articulation test mounds
##  - Off-road rocky crawl lane
##  - 4 distinct friction surface test pads (Asphalt, Concrete, Dirt, Sand)
##  - Wide turnaround aprons & preserved DirtGripZone for legacy compatibility

var surface := SurfaceTool.new()

func vertex(p: Vector3, shade: Color) -> void:
	surface.set_color(shade)
	surface.add_vertex(p)

func strip(a: Vector3, b: Vector3, c: Vector3, d: Vector3, shade: Color) -> void:
	for p: Vector3 in [a, b, c, a, c, d]:
		vertex(p, shade)

func lane(x: float, start: float, end: float, h1: float, h2: float, shade: Color, half_w: float = 5.5) -> void:
	var a := Vector3(x - half_w, h1, start)
	var b := Vector3(x + half_w, h1, start)
	var c := Vector3(x + half_w, h2, end)
	var d := Vector3(x - half_w, h2, end)
	strip(a, b, c, d, shade)
	strip(a, d, Vector3(d.x, -0.05, end), Vector3(a.x, -0.05, start), shade.darkened(0.32))
	strip(b, Vector3(b.x, -0.05, start), Vector3(c.x, -0.05, end), c, shade.darkened(0.32))

func _add_label(text: String, pos: Vector3, color: Color = Color.WHITE, size: float = 0.05) -> void:
	var label := Label3D.new()
	label.text = text
	label.position = pos
	label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
	label.pixel_size = size
	label.modulate = color
	label.outline_size = 6
	add_child(label)

func _add_surface_pad(node_name: String, center: Vector3, size: Vector3, friction: float, tex_path: String, tint: Color, label_text: String) -> void:
	var body := StaticBody3D.new()
	body.name = node_name
	var phys := PhysicsMaterial.new()
	phys.friction = friction
	phys.bounce = 0.0
	body.physics_material_override = phys

	var col := CollisionShape3D.new()
	# Keep the grip surface flush with the continuous hub floor.
	# Only the contact plane matters. A vertical edge on a second convex
	# floor can catch a spinning cylinder even when the tops are coplanar.
	var hull := ConcavePolygonShape3D.new()
	var a:=Vector3(-size.x*.5,-center.y,-size.z*.5)
	var b:=Vector3(size.x*.5,-center.y,-size.z*.5)
	var c:=Vector3(size.x*.5,-center.y,size.z*.5)
	var d:=Vector3(-size.x*.5,-center.y,size.z*.5)
	hull.set_faces(PackedVector3Array([a,b,c,a,c,d]))
	col.shape = hull
	col.position = center
	# The acceleration straight shares the uninterrupted hub slab.
	if node_name=="AccelerationStrip": col.free()
	else: body.add_child(col)

	var bm := BoxMesh.new()
	bm.size = Vector3(size.x, 0.02, size.z)
	var mat := StandardMaterial3D.new()
	var tex := load(tex_path) as Texture2D
	if tex:
		mat.albedo_texture = tex
		mat.uv1_scale = Vector3(0.22, 0.22, 1.0)
		mat.uv1_triplanar = true
	mat.albedo_color = tint
	mat.roughness = 0.90
	var mi := MeshInstance3D.new()
	mi.mesh = bm
	mi.material_override = mat
	mi.position = Vector3(center.x, 0.001, center.z)
	mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	body.add_child(mi)

	add_child(body)
	if label_text != "":
		_add_label(label_text, Vector3(center.x, 2.2, center.z - size.z * 0.5 - 2.0), Color(0.95, 0.97, 1.0), 0.042)

func _add_slalom_course() -> void:
	var cone_mesh := CylinderMesh.new()
	cone_mesh.top_radius = 0.14
	cone_mesh.bottom_radius = 0.42
	cone_mesh.height = 1.15
	cone_mesh.radial_segments = 6
	var cone_mat := StandardMaterial3D.new()
	cone_mat.albedo_color = Color(0.98, 0.42, 0.08)
	cone_mat.roughness = 0.65
	cone_mesh.material = cone_mat

	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = cone_mesh
	const COUNT := 10
	mm.instance_count = COUNT
	for i in COUNT:
		var side := -4.5 if (i % 2 == 0) else 4.5
		var z := -110.0 + float(i) * 20.0
		mm.set_instance_transform(i, Transform3D(Basis.IDENTITY, Vector3(-114.0 + side, 0.58, z)))

	var mmi := MultiMeshInstance3D.new()
	mmi.name = "SlalomCones"
	mmi.multimesh = mm
	mmi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(mmi)
	_add_label("SLALOM", Vector3(-114.0, 2.6, -122.0), Color(1.0, 0.72, 0.25), 0.05)

func _add_drag_and_brake_strip() -> void:
	# 260m straight asphalt drag strip + 70m high-grip brake zone
	_add_surface_pad(
		"AccelerationStrip",
		Vector3(-145.0, -0.09, -35.0),
		Vector3(16.0, 0.2, 260.0),
		1.08,
		"res://assets/map/textures/part3/asphalt_albedo.png",
		Color(0.92, 0.92, 0.94),
		"DRAG 260m"
	)
	_add_surface_pad(
		"BrakeTestZone",
		Vector3(-145.0, -0.09, 130.0),
		Vector3(16.0, 0.2, 70.0),
		1.15,
		"res://assets/map/textures/part3/asphalt_albedo.png",
		Color(1.0, 0.85, 0.82),
		"BRAKE ZONE"
	)
	for m in [50, 100, 150, 200]:
		_add_label(str(m) + "m", Vector3(-156.5, 2.2, -165.0 + float(m)), Color(0.95, 0.95, 0.90), 0.04)

func _ready() -> void:
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	surface.set_smooth_group(-1)

	# 1. Slope test ramps (10, 20, 30, 45 deg)
	for i in 4:
		var angle: int = [10, 20, 30, 45][i]
		var x := -48.0 + 32.0 * i
		var height := 15.0 * tan(deg_to_rad(angle))
		var color := Color("36ad97").lerp(Color("ef773b"), i / 3.0)
		lane(x, 38, 53, 0, height, color)
		lane(x, 53, 64, height, height, color)
		lane(x, 64, 79, height, 0, color)
		_add_label(str(angle) + "°", Vector3(x, height + 2.2, 53), Color.WHITE, 0.048)

	# 2. Progressive washboard suspension bumps
	for i in 12:
		var start := -78.0 + i * 3.0
		var h := 0.06 + 0.025 * i
		lane(0, start, start + 0.65, 0, h, Color("eda651"))
		lane(0, start + 0.65, start + 1.3, h, 0, Color("e3b573"))
	_add_label("BUMPS", Vector3(0.0, 2.4, -84.0), Color(1.0, 0.85, 0.45), 0.045)

	# 3. Staggered cross-axle articulation test course
	for i in 8:
		var z0 := -86.0 + i * 6.5
		var side_x := 31.0 if (i % 2 == 0) else 37.0
		var h := 0.45 + 0.06 * (i % 3)
		lane(side_x, z0, z0 + 2.2, 0, h, Color("4b94c7"), 2.8)
		lane(side_x, z0 + 2.2, z0 + 4.4, h, 0, Color("3c7aa8"), 2.8)
	_add_label("CROSS-AXLE", Vector3(34.0, 2.4, -92.0), Color(0.65, 0.88, 1.0), 0.045)

	# 4. Rocky crawl lane (off-road torque & ground clearance)
	for i in 14:
		var rx := -46.0 + sin(float(i) * 1.7) * 3.6
		var rz := -86.0 + float(i) * 3.8
		var rh := 0.28 + 0.14 * (0.5 + 0.5 * cos(float(i) * 2.3))
		lane(rx, rz, rz + 1.4, 0, rh, Color("7d736a"), 1.9)
		lane(rx, rz + 1.4, rz + 2.8, rh, 0, Color("696058"), 1.9)
	_add_label("ROCK CRAWL", Vector3(-46.0, 2.4, -92.0), Color(0.90, 0.84, 0.78), 0.045)

	surface.generate_normals()
	var mesh := surface.commit()
	var mat := StandardMaterial3D.new()
	mat.vertex_color_use_as_albedo = true
	mat.roughness = 0.92
	var view := MeshInstance3D.new()
	view.name = "TestRangeMeshes"
	view.mesh = mesh
	view.material_override = mat
	view.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(view)

	var grass_mat := PhysicsMaterial.new()
	grass_mat.friction = 0.78
	grass_mat.bounce = 0.0
	physics_material_override = grass_mat
	set_meta("surface_kind", 2) # WorldSurfaceKind.Grass

	var collision := CollisionShape3D.new()
	collision.name = "TestRangeCollision"
	collision.shape = mesh.create_trimesh_shape()
	add_child(collision)

	# Concrete apron under slope ramps (preserved exact coordinates)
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

	# Dirt test track zone (preserved exact coordinates for dust/audio compatibility)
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

	# 5. Four dedicated Surface Test Pads (friction & audio comparison)
	_add_surface_pad("PadAsphalt", Vector3(-75.0, -0.09, 132.0), Vector3(34.0, 0.2, 28.0), 1.10, "res://assets/map/textures/part3/asphalt_albedo.png", Color.WHITE, "ASPHALT")
	_add_surface_pad("PadConcrete", Vector3(-25.0, -0.09, 132.0), Vector3(34.0, 0.2, 28.0), 1.05, "res://assets/map/textures/part3/concrete_albedo.png", Color.WHITE, "CONCRETE")
	_add_surface_pad("PadDirt", Vector3(25.0, -0.09, 132.0), Vector3(34.0, 0.2, 28.0), 0.60, "res://assets/map/textures/part3/dirt_albedo.png", Color.WHITE, "DIRT")
	_add_surface_pad("PadSand", Vector3(75.0, -0.09, 132.0), Vector3(34.0, 0.2, 28.0), 0.48, "res://assets/map/textures/part3/sand_albedo.png", Color.WHITE, "SAND")

	# 6. Drag strip, Brake zone & Slalom course
	_add_drag_and_brake_strip()
	_add_slalom_course()
