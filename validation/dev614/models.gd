extends SceneTree

func _initialize() -> void:
	var grove = load("res://scenes/world/grove.gd").new()
	var models: Resource = grove.MODELS
	var failures := 0
	for key in models.get_meta_list():
		var mesh: ArrayMesh = grove._model(str(key))
		if not mesh.get_aabb().has_volume() or mesh.get_surface_count() == 0:
			print("Invalid bounds ", key)
			failures += 1
		for surface in mesh.get_surface_count():
			var mat := mesh.surface_get_material(surface) as ShaderMaterial
			if mat == null or mat.get_shader_parameter("leaf") == null:
				failures += 1
			if mesh.surface_get_name(surface).begins_with("Oak33."):
				print("Oak33 ", key)
	print("DEV614 models=", models.get_meta_list().size(), " failures=", failures)
	quit(1 if failures or models.get_meta_list().size() != 109 else 0)
