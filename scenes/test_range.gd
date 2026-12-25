extends StaticBody3D

# Keep the center open for all plots. One static mesh supplies both the
# running surface and its collision so wheels meet the visible slopes.
var surface := SurfaceTool.new()

func vertex(p: Vector3, shade: Color) -> void:
	surface.set_color(shade)
	surface.add_vertex(p)

func strip(a: Vector3, b: Vector3, c: Vector3, d: Vector3, shade: Color) -> void:
	for p: Vector3 in [a,b,c,a,c,d]:
		vertex(p,shade)

func hill(x: float, z: float) -> float:
	var r := Vector2(x * 0.8,z).length()
	var rise := smoothstep(116.0,320.0,r) * (1.0 - smoothstep(320.0,420.0,r))
	var road := smoothstep(7.0,32.0,abs(x - 42.0*sin(z/52.0)))
	return -0.12 + rise * (28.0 + road*(27.0+17.0*sin(x/31.0)+13.0*cos(z/22.0)+8.0*sin((x+z)/18.0)))

func point(x: float, z: float) -> Vector3:
	return Vector3(x,hill(x,z),z)

func lane(x: float, start: float, end: float, h1: float, h2: float, shade: Color) -> void:
	var a := Vector3(x-5,h1,start)
	var b := Vector3(x+5,h1,start)
	var c := Vector3(x+5,h2,end)
	var d := Vector3(x-5,h2,end)
	strip(a,b,c,d,shade)
	strip(a,d,Vector3(d.x,-0.05,end),Vector3(a.x,-0.05,start),shade.darkened(0.35))
	strip(b,Vector3(b.x,-0.05,start),Vector3(c.x,-0.05,end),c,shade.darkened(0.35))

func _ready() -> void:
	surface.begin(Mesh.PRIMITIVE_TRIANGLES)
	surface.set_smooth_group(-1)
	for x in range(-540,540,12):
		for z in range(-432,432,12):
			var a := point(x,z)
			var b := point(x+12,z)
			var c := point(x+12,z+12)
			var d := point(x,z+12)
			var y := maxf(maxf(a.y,b.y),maxf(c.y,d.y))
			if y > 0:
				var shade := Color("719457").lerp(Color("82766a"),smoothstep(12.0,54.0,y))
				strip(a,b,c,d,shade.lerp(Color("ebeff2"),smoothstep(68.0,83.0,y)))
	for i in 4:
		var angle: int = [10,20,30,45][i]
		var x := -42.0+28.0*i
		var height := 15.0*tan(deg_to_rad(angle))
		var color := Color("36ad97").lerp(Color("ef773b"),i/3.0)
		lane(x,30,45,0,height,color)
		lane(x,45,55,height,height,color)
		lane(x,55,70,height,0,color)
		var label := Label3D.new()
		label.text = str(angle)+"°"
		label.position = Vector3(x,height+2,45)
		label.billboard = BaseMaterial3D.BILLBOARD_ENABLED
		label.pixel_size = 0.045
		add_child(label)
	for i in 12:
		var start := -72.0 + i*3.0
		var h := 0.06 + 0.025*i
		lane(0,start,start+0.65,0,h,Color("eda651"))
		lane(0,start+0.65,start+1.3,h,0,Color("e3b573"))
	surface.generate_normals()
	var mesh := surface.commit()
	var mat := StandardMaterial3D.new()
	mat.vertex_color_use_as_albedo = true
	mat.roughness = 1.0
	var view := MeshInstance3D.new()
	view.mesh = mesh
	view.material_override = mat
	view.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(view)
	var collision := CollisionShape3D.new()
	collision.shape = mesh.create_trimesh_shape()
	add_child(collision)
