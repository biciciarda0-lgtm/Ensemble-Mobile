class_name WorldData
extends RefCounted

## Deterministic single source of truth for Ensemble Mobile Alpha 0.5.0 Open World.
## Every host and client computes the exact same heights, biomes, roads, lake/river,
## and prop placement from WORLD_SEED without network replication overhead.

const WORLD_SEED := 50052026
const HALF_SIZE := 1500.0        # Total world: 3000m x 3000m (9 km²)
const CHUNK_SIZE := 200.0        # 15 x 15 chunk grid
const CHUNKS_PER_AXIS := 15
const WATER_LEVEL := -6.5        # Lake & river surface height (local Y)

# Region centers (local coordinates relative to Map node at world (460, 80.4, -736))
const HUB_HALF := 200.0          # 400m x 400m completely flat central Build Hub
const INDUSTRIAL_CENTER := Vector2(-560.0, -300.0)
const INDUSTRIAL_HALF := Vector2(140.0, 130.0)
const INDUSTRIAL_HEIGHT := 1.5
const LAKE_CENTER := Vector2(460.0, 560.0)
const LAKE_RADIUS := 215.0

# Surface identifiers for physics, audio, and dust FX
enum SurfaceType {
	CONCRETE = 0,
	ASPHALT = 1,
	GRASS = 2,
	DIRT = 3,
	SAND = 4,
	ROCK = 5,
	SNOW = 6,
	WATER = 7,
}

# Cached deterministic road polylines (built once lazily, protected by mutex for WorkerThreadPool safety)
static var _roads_mutex := Mutex.new()
static var _roads_built := false
static var _roads: Array[Dictionary] = []
static var _bridges: Array[Dictionary] = []
# Dev5.2 Rev1: Precomputed per-road AABBs (with 0.01 m guard margin) and Vector2 segment arrays
# Using Vector2 matches Dev5.1's exact 32-bit float projection/distance semantics (0.0 parity delta).
static var _road_aabbs: Array[Vector4] = [] # (min_x, min_z, max_x, max_z)
static var _road_meta_w: PackedFloat64Array = PackedFloat64Array()
static var _road_meta_dirt: PackedByteArray = PackedByteArray()
static var _road_seg_start: PackedInt32Array = PackedInt32Array()
static var _road_seg_count: PackedInt32Array = PackedInt32Array()
static var _seg_a := PackedVector2Array()
static var _seg_ab := PackedVector2Array()
static var _seg_len_sq := PackedFloat64Array()

static func ensure_roads() -> void:
	# Always acquire _roads_mutex so ARM64 weak memory ordering has a full acquire/release fence.
	# (Double-checked unlocked bool read is unsafe without atomic acquire semantics.)
	_roads_mutex.lock()
	if _roads_built:
		_roads_mutex.unlock()
		return
	_roads.clear()
	_bridges.clear()

	# 1. Main Ring Road (Asphalt loop connecting all major regions around the Build Hub)
	var ring_pts: Array[Vector2] = []
	const RING_SEGS := 48
	for i in RING_SEGS + 1:
		var a := (float(i) / float(RING_SEGS)) * TAU
		var r := 520.0 + 48.0 * sin(a * 2.0) + 28.0 * cos(a * 3.0 - 0.6)
		ring_pts.append(Vector2(cos(a) * r, sin(a) * r))
	_roads.append({"id": "ring_road", "kind": "asphalt", "width": 16.0, "points": ring_pts, "closed": true, "has_lines": true})

	# 2. Four Hub Arterial Roads connecting central 400x400 hub to the Ring Road
	_roads.append({"id": "hub_north", "kind": "asphalt", "width": 16.0, "points": [
		Vector2(0, -195), Vector2(0, -340), ring_pts[36]
	], "has_lines": true})
	_roads.append({"id": "hub_south", "kind": "asphalt", "width": 16.0, "points": [
		Vector2(0, 195), Vector2(-10, 360), ring_pts[12]
	], "has_lines": true})
	_roads.append({"id": "hub_west", "kind": "asphalt", "width": 16.0, "points": [
		Vector2(-195, 0), Vector2(-340, -15), Vector2(-430, -110), ring_pts[27]
	], "has_lines": true})
	_roads.append({"id": "hub_east", "kind": "asphalt", "width": 16.0, "points": [
		Vector2(195, 0), Vector2(360, 12), ring_pts[0]
	], "has_lines": true})

	# 3. Mountain Switchback Asphalt Road (sweeping hairpins climbing North Peak)
	_roads.append({"id": "mountain_switchback", "kind": "asphalt", "width": 12.0, "points": [
		ring_pts[36], Vector2(120, -560), Vector2(210, -640),
		Vector2(140, -735), Vector2(-60, -765), Vector2(-200, -830),
		Vector2(-120, -935), Vector2(70, -965), Vector2(190, -1045),
		Vector2(90, -1150), Vector2(-80, -1185), Vector2(-180, -1260)
	], "has_lines": true})

	# 4. Forest Dirt Trails (Eastern / Northeastern pine forest)
	_roads.append({"id": "forest_trail_main", "kind": "asphalt", "width": 12.0, "points": [
		ring_pts[0], Vector2(690, -80), Vector2(820, -240),
		Vector2(920, -450), Vector2(860, -690), Vector2(690, -840),
		Vector2(490, -890), Vector2(330, -740), Vector2(210, -640)
	], "has_lines": true})
	_roads.append({"id": "forest_trail_loop", "kind": "dirt", "width": 8.0, "points": [
		Vector2(690, -80), Vector2(870, 50), Vector2(1060, 120),
		Vector2(1180, -60), Vector2(1140, -270), Vector2(920, -450)
	], "has_lines": false})

	# 5. Desert Canyon Asphalt Highway (SW red-rock canyon corridor)
	_roads.append({"id": "desert_highway", "kind": "asphalt", "width": 16.0, "points": [
		ring_pts[17], Vector2(-430, 520), Vector2(-560, 620),
		Vector2(-700, 720), Vector2(-840, 810), Vector2(-990, 910),
		Vector2(-1140, 1020)
	], "has_lines": true})

	# 6. Desert Dirt Off-Road Spur (sandy dunes loop)
	_roads.append({"id": "desert_dirt_spur", "kind": "dirt", "width": 8.0, "points": [
		Vector2(-560, 620), Vector2(-470, 790), Vector2(-340, 940),
		Vector2(-500, 1090), Vector2(-720, 1050), Vector2(-840, 810)
	], "has_lines": false})

	# 7. Southern Lake Scenic Road connecting South Hub & Desert to Lake shore
	_roads.append({"id": "lake_south_road", "kind": "asphalt", "width": 12.0, "points": [
		ring_pts[12], Vector2(110, 640), Vector2(260, 760),
		Vector2(470, 845), Vector2(720, 760), Vector2(860, 560),
		Vector2(870, 310), Vector2(870, 50)
	], "has_lines": true})

	_roads.append({"id":"west_run","kind":"asphalt","width":16.0,"has_lines":true,"points":[
		Vector2(-1140,1020),Vector2(-1210,860),Vector2(-1210,0),Vector2(-1210,-560),
		Vector2(-1110,-710),Vector2(-860,-740),Vector2(-660,-570),Vector2(-560,-300),ring_pts[27]]})
	_roads.append({"id":"speed_link","kind":"asphalt","width":16.0,"has_lines":true,"points":[
		Vector2(-1210,0),Vector2(-900,0),ring_pts[24],Vector2(-340,-15)]})
	_roads.append({"id":"alpine_return","kind":"asphalt","width":12.0,"has_lines":true,"points":[
		Vector2(-180,-1260),Vector2(-450,-1280),Vector2(-780,-1160),Vector2(-960,-940),Vector2(-860,-740)]})
	_roads.append({"id":"east_link","kind":"asphalt","width":12.0,"has_lines":true,"points":[
		Vector2(690,-80),Vector2(815,-35),Vector2(870,50)]})
	# All consumers share these sample positions. Never spline the render mesh separately.
	for road in _roads:
		var points: Array = road.points
		var smooth: Array[Vector2] = []
		for i in points.size()-1:
			var a: Vector2 = points[i]
			var b: Vector2 = points[i+1]
			var prev: Vector2 = points[i-1] if i>0 else (points[-2] if road.get("closed",false) else a)
			var after: Vector2 = points[i+2] if i+2<points.size() else (points[1] if road.get("closed",false) else b)
			var steps := maxi(3,ceili(a.distance_to(b)/24.))
			for j in steps:
				var q := a.cubic_interpolate(b,prev,after,float(j)/steps)
				if road.id=="west_run" and i in [1,2]:
					q = a.lerp(b,float(j)/steps)
				smooth.append(q)
		smooth.append(points[-1])
		road.points = smooth
		for i in smooth.size()-1:
			if over_water((smooth[i]+smooth[i+1])*.5):
				_bridges.append({"start":smooth[i],"end":smooth[i+1],"width":road.width,"id":road.id})
	_rebuild_road_accel_cache()
	_roads_built = true
	_roads_mutex.unlock()

static var _cells := {}
static var _segment_class := PackedVector2Array()
static func _rebuild_road_accel_cache() -> void:
	_road_aabbs.clear()
	_road_meta_w.clear()
	_road_meta_dirt.clear()
	_road_seg_start.clear()
	_road_seg_count.clear()
	_seg_a.clear()
	_seg_ab.clear()
	_seg_len_sq.clear()

	var total_segs := 0
	for road in _roads:
		var pts: Array = road["points"]
		total_segs += maxi(pts.size() - 1, 0)
	_cells.clear()
	_segment_class.resize(total_segs)
	_seg_a.resize(total_segs)
	_seg_ab.resize(total_segs)
	_seg_len_sq.resize(total_segs)

	var cursor := 0
	for road in _roads:
		var pts: Array = road["points"]
		var min_x := 1e9
		var min_z := 1e9
		var max_x := -1e9
		var max_z := -1e9
		var start_idx := cursor
		for i in pts.size() - 1:
			var a: Vector2 = pts[i]
			var b: Vector2 = pts[i + 1]
			var ab := b - a
			min_x = minf(min_x, minf(a.x, b.x))
			min_z = minf(min_z, minf(a.y, b.y))
			max_x = maxf(max_x, maxf(a.x, b.x))
			max_z = maxf(max_z, maxf(a.y, b.y))
			_segment_class[cursor] = Vector2(road.width,1. if road.kind=="dirt" else 0.)
			for cx in range(floori((minf(a.x,b.x)-52)/100),floori((maxf(a.x,b.x)+52)/100)+1):
				for cz in range(floori((minf(a.y,b.y)-52)/100),floori((maxf(a.y,b.y)+52)/100)+1):
					var key := Vector2i(cx,cz)
					if not _cells.has(key): _cells[key] = []
					_cells[key].append(cursor)
			_seg_a[cursor] = a
			_seg_ab[cursor] = ab
			_seg_len_sq[cursor] = ab.length_squared()
			cursor += 1
		_road_aabbs.append(Vector4(min_x - 0.01, min_z - 0.01, max_x + 0.01, max_z + 0.01))
		_road_meta_w.append(float(road["width"]))
		_road_meta_dirt.append(1 if road["kind"] == "dirt" else 0)
		_road_seg_start.append(start_idx)
		_road_seg_count.append(cursor - start_idx)

static func get_roads() -> Array[Dictionary]:
	ensure_roads()
	return _roads

static func get_bridges() -> Array[Dictionary]:
	ensure_roads()
	return _bridges

# Smooth noise helpers (pure trigonometric multi-octave FBM: identical on every CPU/platform)
static func _fbm_low(x: float, z: float) -> float:
	var n := 0.0
	n += 0.50 * sin(x * 0.0041 + 0.7) * cos(z * 0.0038 - 0.4)
	n += 0.28 * sin((x * 0.71 + z * 0.70) * 0.0089 + 1.9)
	n += 0.14 * cos((x * 0.65 - z * 0.76) * 0.0173 - 0.8)
	n += 0.08 * sin((x * 0.31 + z * 0.95) * 0.0310 + 2.3)
	return n

static func _fbm_detail(x: float, z: float) -> float:
	return (
		0.55 * sin(x * 0.023 + cos(z * 0.019) * 1.1) +
		0.30 * cos((x - z) * 0.037 + 0.6) +
		0.15 * sin((x + z) * 0.059 - 1.2)
	)

static func _river_center_x(z: float) -> float:
	# Winding river flowing from North mountains (-1100) through (290, 0) into Lake (460, 560) and South
	return 290.0 + 95.0 * sin(z * 0.0024 + 0.35) + 42.0 * cos(z * 0.0061)

static func river_distance(x: float, z: float) -> float:
	# Taper the river into the terrain instead of a vertical cliff at either end.
	if z < -1080. or z > 1360.: return 9999.
	var end_distance:=minf(z+1080.,1360.-z)
	return absf(x-_river_center_x(z))+78.*(1.-smoothstep(0.,96.,end_distance))

static func lake_distance(x: float, z: float) -> float:
	var p := Vector2(x, z) - LAKE_CENTER
	var warped := p.length() + 18.0 * sin(atan2(p.y, p.x) * 4.0 + 0.8)
	return warped

static func is_in_build_hub(x: float, z: float, margin: float = 0.0) -> bool:
	return absf(x) <= (HUB_HALF + margin) and absf(z) <= (HUB_HALF + margin)

static func is_in_industrial_zone(x: float, z: float, margin: float = 0.0) -> bool:
	return (
		absf(x - INDUSTRIAL_CENTER.x) <= (INDUSTRIAL_HALF.x + margin) and
		absf(z - INDUSTRIAL_CENTER.y) <= (INDUSTRIAL_HALF.y + margin)
	)

static func get_biome_weights(x: float, z: float) -> Vector4:
	var rinfo := _get_road_info_raw(x, z)
	return _get_biome_weights_with_road(x, z, rinfo.x, rinfo.y, rinfo.z > 0.5)

static func _get_biome_weights_with_road(x: float, z: float, road_d: float, road_w: float, road_is_dirt: bool) -> Vector4:
	# Returns Vector4(dirt, sand, rock, concrete) — remainder is meadow grass.
	var hub_box := maxf(absf(x), absf(z))
	var hub_w := 1.0 - smoothstep(HUB_HALF - 4.0, HUB_HALF + 32.0, hub_box)

	var ind_d := maxf(
		absf(x - INDUSTRIAL_CENTER.x) / INDUSTRIAL_HALF.x,
		absf(z - INDUSTRIAL_CENTER.y) / INDUSTRIAL_HALF.y
	)
	var ind_w := 1.0 - smoothstep(0.95, 1.25, ind_d)

	# Desert region (SW & South)
	var desert_field := smoothstep(-160.0, -480.0, x) * smoothstep(140.0, 420.0, z)
	var sand_w := clampf(desert_field * (1.0 - hub_w), 0.0, 1.0)

	# Canyon rock walls along the SW desert highway
	var canyon_wall_w := _canyon_wall_factor(x, z)

	# Mountain rockiness (North)
	var mtn_w := smoothstep(-320.0, -760.0, z) * (1.0 - smoothstep(680.0, 1080.0, absf(x - (-40.0))))
	var rock_w := clampf(maxf(canyon_wall_w, mtn_w * 0.65), 0.0, 1.0) * (1.0 - hub_w)

	# Dirt along shoreline, riverbanks, and forest trails
	var lake_d := lake_distance(x, z)
	var shore_dirt := (1.0 - smoothstep(LAKE_RADIUS - 18.0, LAKE_RADIUS + 26.0, lake_d))
	var river_d := river_distance(x, z)
	var bank_dirt := 1.0 - smoothstep(18.0, 42.0, river_d)
	var forest_dirt := _forest_factor(x, z) * 0.14
	var dirt_w := clampf(maxf(maxf(shore_dirt * 0.72, bank_dirt * 0.55), forest_dirt), 0.0, 1.0)

	# Road proximity turns underlying bed to dirt (under dirt trails) or clean shoulder
	if road_d < road_w * 0.95:
		if road_is_dirt:
			dirt_w = maxf(dirt_w, 1.0 - smoothstep(road_w * 0.42, road_w * 0.9, road_d))
		else:
			dirt_w = maxf(dirt_w, 0.35 * (1.0 - smoothstep(road_w * 0.5, road_w * 0.95, road_d)))

	var concrete_w := clampf(maxf(hub_w, ind_w * 0.95), 0.0, 1.0)
	return Vector4(dirt_w * (1.0 - concrete_w), sand_w * (1.0 - concrete_w), rock_w * (1.0 - concrete_w), concrete_w)

static func _forest_factor(x: float, z: float) -> float:
	var east := smoothstep(320.0, 560.0, x)
	var z_band := (1.0 - smoothstep(260.0, 460.0, z)) * smoothstep(-1050.0, -780.0, z)
	return east * z_band

static func _canyon_wall_factor(x: float, z: float) -> float:
	# Sculpted sandstone canyon flanking the SW desert highway
	var corridor := Vector2(x + 680.0, z - 710.0)
	var along := (corridor.x * -0.78 + corridor.y * 0.62)
	var across := absf(corridor.x * 0.62 + corridor.y * 0.78)
	var in_len := 1.0 - smoothstep(380.0, 580.0, absf(along))
	var wall_band := smoothstep(26.0, 52.0, across) * (1.0 - smoothstep(145.0, 230.0, across))
	return in_len * wall_band

# Returns Vector3(distance, width, is_dirt_flag) using exact AABB branch-and-bound pruning
# and bit-identical Vector2 projection math matching Dev5.1.
static func _get_road_info_raw(x: float, z: float) -> Vector3:
	ensure_roads()
	var p := Vector2(x,z)
	var best := 52.0*52.0
	var idx := -1
	var cell := Vector2i(floori(x/100),floori(z/100))
	if _cells.has(cell):
		for i: int in _cells[cell]:
			var diff := p-_seg_a[i]
			var ab := _seg_ab[i]
			var dist := (diff-ab*clampf(diff.dot(ab)/maxf(.001,_seg_len_sq[i]),0.,1.)).length_squared()
			if dist<best:
				idx=i
				best=dist
	if idx<0: return Vector3(99999.,10.,0.)
	return Vector3(sqrt(best),_segment_class[idx].x,_segment_class[idx].y)

static func _nearest_road_exact(x: float, z: float) -> Vector3:
	ensure_roads()
	var p := Vector2(x, z)
	var best_d := 99999.0
	var best_w := 10.0
	var best_dirt := 0.0
	var road_count := _road_aabbs.size()
	for r in road_count:
		var aabb: Vector4 = _road_aabbs[r]
		var dx := 0.0
		if p.x < aabb.x:
			dx = aabb.x - p.x
		elif p.x > aabb.z:
			dx = p.x - aabb.z
		var dz := 0.0
		if p.y < aabb.y:
			dz = aabb.y - p.y
		elif p.y > aabb.w:
			dz = p.y - aabb.w
		if dx * dx + dz * dz >= best_d * best_d:
			continue
		var w := _road_meta_w[r]
		var is_dirt := float(_road_meta_dirt[r])
		var seg_end := _road_seg_start[r] + _road_seg_count[r]
		for s in range(_road_seg_start[r], seg_end):
			var a: Vector2 = _seg_a[s]
			var ab: Vector2 = _seg_ab[s]
			var len_sq := _seg_len_sq[s]
			var t := 0.0 if len_sq < 0.001 else clampf((p - a).dot(ab) / len_sq, 0.0, 1.0)
			var d := p.distance_to(a + ab * t)
			if d < best_d:
				best_d = d
				best_w = w
				best_dirt = is_dirt
	return Vector3(best_d, best_w, best_dirt)

static func get_road_info(x: float, z: float) -> Dictionary:
	var raw := _nearest_road_exact(x, z)
	return {"distance": raw.x, "width": raw.y, "is_dirt": raw.z > 0.5}

static func _base_terrain_height(x: float, z: float) -> float:
	# 1. Green rolling plains everywhere outside flat hub
	var plains := 6.5 * _fbm_low(x, z) + 2.2 * _fbm_detail(x, z)

	# 2. Northern alpine mountain range (peaks ~135 m)
	var mtn_mask := smoothstep(-340.0, -760.0, z) * (1.0 - smoothstep(760.0, 1280.0, absf(x + 40.0)))
	var ridge_a := 0.5 + 0.5 * sin(x * 0.0046 + 0.4) * cos(z * 0.0042 - 0.5)
	var ridge_b := absf(sin((x * 0.7 + z * 0.7) * 0.0052))
	var mountains := mtn_mask * (52.0 + 78.0 * ridge_a + 26.0 * (1.0 - ridge_b))

	# Outer world scenic perimeter ridge so players see mountains at world edges
	var edge_d := maxf(absf(x), absf(z))
	var rim := smoothstep(1180.0, 1460.0, edge_d) * (34.0 + 28.0 * (0.5 + 0.5 * _fbm_low(x * 1.3, z * 1.3)))

	# 3. Forest hills (E/NE)
	var forest_m := _forest_factor(x, z)
	var forest_h := forest_m * (10.0 + 11.0 * _fbm_low(x * 1.4, z * 1.4))

	# 4. Desert dunes & layered red-rock canyon walls (SW/S)
	var desert_m := smoothstep(-180.0, -520.0, x) * smoothstep(160.0, 460.0, z)
	var dunes := desert_m * (5.5 + 6.5 * sin(x * 0.018 + z * 0.012 + _fbm_low(x, z) * 2.0))
	var canyon_w := _canyon_wall_factor(x, z)
	# Terraced mesa effect matching reference 1000475868 / 1000475870
	var raw_wall := canyon_w * (42.0 + 18.0 * (0.5 + 0.5 * _fbm_low(x * 2.1, z * 2.1)))
	var terraced_wall : float = round(raw_wall / 9.0) * 9.0 * 0.55 + raw_wall * 0.45

	var h : float = plains + mountains + rim + forest_h + dunes + terraced_wall

	# Regional undulations precede water carving, protected flats and road grading.
	var field := sin(x*.012+z*.008)+.68*cos(z*.017-x*.006)
	var amount := smoothstep(.08,1.25,field)*(1.-desert_m)
	if amount > .0:
		var u := x+4.*sin(.073*z)
		var v := z+3.*cos(.055*x)
		h += amount*(1.18*sin(.119*u+.043*v)*cos(.092*v)+.34*sin(.35*u-.09*v)*cos(.29*v))

	# 5. Lake & River carving
	var lake_d := lake_distance(x, z)
	if lake_d < LAKE_RADIUS + 85.0:
		var lake_carve := 1.0 - smoothstep(LAKE_RADIUS - 35.0, LAKE_RADIUS + 85.0, lake_d)
		var bed := WATER_LEVEL - 9.0 + 2.0 * _fbm_detail(x * 0.8, z * 0.8)
		h = lerpf(h, bed, lake_carve)

	var river_d := river_distance(x, z)
	if river_d < 78.0:
		var river_carve := 1.0 - smoothstep(16.0, 78.0, river_d)
		var river_bed := WATER_LEVEL - 4.8 + 0.8 * _fbm_detail(x, z)
		h = lerpf(h, river_bed, river_carve)

	# 6. Flatten Central Build Hub (400m x 400m completely flat at y = 0.0)
	var hub_box := maxf(absf(x), absf(z))
	if hub_box < HUB_HALF + 85.0:
		var hub_blend := 1.0 - smoothstep(HUB_HALF, HUB_HALF + 85.0, hub_box)
		h = lerpf(h, 0.0, hub_blend)

	# 7. Flatten Industrial Zone working yard
	var ind_d := maxf(
		absf(x - INDUSTRIAL_CENTER.x) / INDUSTRIAL_HALF.x,
		absf(z - INDUSTRIAL_CENTER.y) / INDUSTRIAL_HALF.y
	)
	if ind_d < 1.55:
		var ind_blend := 1.0 - smoothstep(1.0, 1.55, ind_d)
		h = lerpf(h, INDUSTRIAL_HEIGHT, ind_blend)

	return h

static func get_height(x: float, z: float) -> float:
	# Exact 0.0 inside central 400x400 Build Hub so Plots & TestRange never drift (early out avoids noise/road work)
	if maxf(absf(x), absf(z)) <= HUB_HALF:
		return 0.0
	return _get_height_with_road(x, z, _get_road_info_raw(x, z))

static func _get_height_with_road(x: float, z: float, rinfo: Vector3) -> float:
	if maxf(absf(x), absf(z)) <= HUB_HALF:
		return 0.0
	var h := _base_terrain_height(x, z)

	# Keep desert canyon highway floor flat & cleanly drivable between sandstone walls
	var cx := x + 680.0
	var cz := z - 710.0
	var along := (cx * -0.78 + cz * 0.62)
	var across := absf(cx * 0.62 + cz * 0.78)
	if absf(along) < 460.0 and across < 36.0:
		var c_blend := (1.0 - smoothstep(12.0, 36.0, across)) * (1.0 - smoothstep(350.0, 460.0, absf(along)))
		h = lerpf(h, 1.2, c_blend)

	# Blend the union of shoulder envelopes at junctions. The nearest
	# centerline can switch abruptly between roads of different widths.
	if rinfo.x < 30.4:
		var relative:=rinfo.x/rinfo.y
		if relative>.7:
			var p:=Vector2(x,z)
			for i:int in _cells.get(Vector2i(floori(x/100.),floori(z/100.)),[]):
				var width:=_segment_class[i].x
				if width<=rinfo.y: continue
				var diff:=p-_seg_a[i]
				var ab:=_seg_ab[i]
				relative=minf(relative,(diff-ab*clampf(diff.dot(ab)/maxf(.001,_seg_len_sq[i]),0.,1.)).length()/width)
		if relative>=1.9: return h
		var grade := road_grade(x,z)
		var bank := minf(river_distance(x,z)-17.,lake_distance(x,z)-LAKE_RADIUS+4.)
		var strength := smoothstep(0.,14.,bank)*(1.-smoothstep(.7,1.9,relative))
		h = lerpf(h,grade,strength)
		# Keep the bank underneath the bridge deck, including the shallow approach.
		if bank<25. and relative<.7:
			var inset:=.16*(1.-smoothstep(11.,25.,bank))*(1.-smoothstep(.5,.7,relative))
			h=minf(h,grade-inset)
	return h

static func road_grade(x:float,z:float) -> float:
	var mountain := (1.-smoothstep(-1100.,-345.,z))*(1.-smoothstep(570.,1330.,absf(x+40.)))
	var h := 86.*mountain + (1.-mountain)*1.5
	var yard := maxf(absf(x+560.)/140.,absf(z+300.)/130.)
	h = lerpf(1.5,h,smoothstep(1.,2.,yard))
	h = lerpf(h,1.5,smoothstep(1020.,1190.,-x)*(1.-smoothstep(910.,1160.,absf(z))))
	return h*smoothstep(200.,330.,maxf(absf(x),absf(z)))

static func over_water(p:Vector2) -> bool:
	return river_distance(p.x,p.y)<44. or lake_distance(p.x,p.y)<LAKE_RADIUS+42.

# Narrow, unwalled forest tracks. No extra mesh, collision seam or raised shoulder.
static func trail_x(z:float)->float:
	return 1130.+33.*sin(z*.021)+12.*sin(z*.048)

static func on_trail(x:float,z:float,margin:=0.)->bool:
	return x>1070. and x<1190. and z>=-505. and z<=275. and absf(x-trail_x(z))<1.55+margin

static func get_surface_type(x: float, z: float) -> SurfaceType:
	if is_in_build_hub(x, z):
		# Build Hub is guaranteed y = 0.0 (above WATER_LEVEL = -6.5); test center lanes directly
		if absf(x) < 65.0 and z > 28.0 and z < 88.0:
			return SurfaceType.CONCRETE
		if absf(x) < 90.0 and z > -121.0 and z < -99.0:
			return SurfaceType.DIRT
		if x > -185.0 and x < -105.0 and z > -170.0 and z < 110.0:
			return SurfaceType.ASPHALT
		return SurfaceType.CONCRETE
	var rinfo := _get_road_info_raw(x, z)
	var h := _get_height_with_road(x, z, rinfo)
	if h < WATER_LEVEL - 0.1:
		return SurfaceType.WATER
	if rinfo.x <= rinfo.y * 0.55:
		return SurfaceType.DIRT if rinfo.z > 0.5 else SurfaceType.ASPHALT
	var w := _get_biome_weights_with_road(x, z, rinfo.x, rinfo.y, rinfo.z > 0.5)
	if w.w > 0.5:
		return SurfaceType.CONCRETE
	if on_trail(x,z): return SurfaceType.DIRT
	if h > 82.0:
		return SurfaceType.SNOW
	if w.z > 0.45:
		return SurfaceType.ROCK
	if w.y > 0.45:
		return SurfaceType.SAND
	if w.x > 0.45:
		return SurfaceType.DIRT
	return SurfaceType.GRASS
