extends MeshInstance3D

static var arrow: ArrayMesh

func _ready() -> void:
	if not arrow:
		var s := SurfaceTool.new()
		s.begin(Mesh.PRIMITIVE_TRIANGLES)
		for i in range(20):
			var a := Vector3.RIGHT.rotated(Vector3.UP,deg_to_rad(-240.0 + i*12))
			var b := Vector3.RIGHT.rotated(Vector3.UP,deg_to_rad(-228.0 + i*12))
			for p: Vector3 in [a*.145,a*.192,b*.192,a*.145,b*.192,b*.145]:
				s.add_vertex(p)
		s.add_vertex(Vector3(.222,0,0))
		s.add_vertex(Vector3(.17,0,-.093))
		s.add_vertex(Vector3(.116,0,0))
		arrow = s.commit()
	mesh = arrow
