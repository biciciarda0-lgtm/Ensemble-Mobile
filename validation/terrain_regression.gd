extends SceneTree

func old_needed(w: OpenWorld, focuses: Array[Dictionary]) -> Dictionary:
	var needed: Dictionary = {}
	var tile_rad := int(ceil(w.PHYS_LOAD_RADIUS / w.PHYS_TILE_SIZE))
	for f in focuses:
		var pos: Vector2 = f["pos"]
		var ahead: Vector2 = f["ahead"]
		var pts := [pos]
		if ahead.length_squared() > 25.0:
			pts.append(pos + ahead)
		for pt in pts:
			var center := w._world_to_phys_tile(pt.x, pt.y)
			for dz in range(-tile_rad, tile_rad + 1):
				for dx in range(-tile_rad, tile_rad + 1):
					var tk := center + Vector2i(dx,dz)
					if tk.x < 0 or tk.y < 0 or tk.x >= w.PHYS_TILES_PER_AXIS or tk.y >= w.PHYS_TILES_PER_AXIS:
						continue
					var tc := w._phys_tile_center(tk)
					if tc.distance_to(pt) > w.PHYS_LOAD_RADIUS or WorldData.is_in_build_hub(tc.x, tc.y, -25.0):
						continue
					needed[tk] = true
	return needed

func _initialize() -> void:
	var w := OpenWorld.new()
	var rng := RandomNumberGenerator.new()
	rng.seed = 6053
	var old_us := 0
	var new_us := 0
	var count := 0
	for n in 600:
		var f: Array[Dictionary] = []
		var anchor := Vector2(rng.randf_range(-1600,1600),rng.randf_range(-1600,1600))
		for i in (n % 48) + 1:
			var p := anchor + Vector2(rng.randf_range(-20,20),rng.randf_range(-20,20))
			if n % 4 == 0:
				p = Vector2(rng.randf_range(-1550,1550),rng.randf_range(-1550,1550))
			var ahead := Vector2(rng.randf_range(-150,150),rng.randf_range(-150,150))
			if n % 3 == 0:
				ahead = Vector2.ZERO
			elif n % 7 == 0:
				ahead = Vector2(5,0)
			f.append({"pos":p,"ahead":ahead})
		var start := Time.get_ticks_usec()
		var old := old_needed(w,f)
		old_us += Time.get_ticks_usec() - start
		start = Time.get_ticks_usec()
		var new := w._needed_physics_tiles(f)
		new_us += Time.get_ticks_usec() - start
		if old.size() != new.size():
			push_error("tile count mismatch at %d" % n)
			w.free()
			quit(1)
			return
		for key in old:
			if not new.has(key):
				push_error("tile coverage mismatch at %d" % n)
				w.free()
				quit(1)
				return
		count += 1
	# Empty deterministic chunks do not consume the live mesh-cache budget.
	var empty := {"key":Vector2i(0,0),"pines":[],"broads":[],"rocks":[],"cacti":[]}
	w._apply_foliage_data(empty)
	w._apply_foliage_data(empty)
	if w._empty_foliage_regions.size() != 1 or w._foliage_regions.size() != 0:
		push_error("empty foliage cache regression")
		w.free()
		quit(1)
		return
	print("PASS: ",count," exact tile sets; 0 missing/extra; old_us=",old_us," new_us=",new_us)
	print("PASS: empty foliage cache independent and idempotent")
	w.free()
	quit(0)
