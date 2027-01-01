extends SceneTree
func _initialize():
	WorldData.ensure_roads()
	var w = OpenWorld.new()
	var top = {}
	var count = 0
	var bad = 0
	var props = 0
	for z in 60:
		var left
		for x in 60:
			var key = Vector2i(x,z)
			var heights = w._compute_phys_tile_data(key).heights
			for value in heights:
				if not is_finite(value): bad += 1
			for i in 51:
				if x:
					count += 1
					if heights[i*51] != left[i*51+50]: bad += 1
				if z:
					count += 1
					if heights[i] != top[x][2550+i]: bad += 1
			left = heights
			top[x] = heights
			var tile = Node3D.new()
			w._attach_props(tile, key)
			for body in tile.get_children():
				for shape in body.get_children():
					if not shape.shape or not shape.position.is_finite(): bad += 1
					props += 1
			tile.free()
	print("CHECK614 seams=", count, " props=",props," bad=",bad)
	w.free()
	quit(int(bad>0))
