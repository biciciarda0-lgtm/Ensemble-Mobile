class_name OpenWorld
extends Node3D

## Ensemble Mobile Alpha 0.5.0 PART 3 REV2 — 3000m x 3000m (9 km²) Open World
## Major Rev2 Upgrades:
##  1. Decoupled Visual Chunks (200m, 3 LODs: 4m / 10m / 25m + 4m edge skirts)
##     and Physical Terrain Tiles (50m x 50m HeightMapShape3D at EXACT 1.0m resolution).
##  2. Physics tracks ALL Players/*/Character (fixing Rev1 bug) AND ALL Plots descendant
##     RigidBody3D vehicles (remote-controlled, parked, far-away, multiplayer) with velocity lookahead.
##  3. Physics tile loading is 100% independent of graphics profiles or camera view distance.
##  4. True WorkerThreadPool async terrain/heightmap/foliage generation with strict thread-safety
##     and deduplicated priority queue (Physics > Near Visual > Far Visual > Foliage).
##  5. Bounded LRU caches actually free distant visual chunks & foliage MultiMeshes (no RAM growth).
##  6. Per-biome Jolt PhysicsMaterial friction on every 50m x 50m physics tile.

# Visual chunk settings (15 x 15 = 225 chunks of 200m x 200m)
const LOD0_DIVS := 50   # 4.0m vertex spacing (near)
const LOD1_DIVS := 20   # 10.0m vertex spacing (mid)
const LOD2_DIVS := 8    # 25.0m vertex spacing (far)
const SKIRT_DEPTH := 4.0
var MAX_VISUAL_CHUNKS := 85
var MAX_FOLIAGE_REGIONS := 48
const VISUAL_EVICT_MARGIN := 180.0
const LOD_HYSTERESIS := 25.0
const FOLIAGE_EVICT_MARGIN := 184.0

# Physical terrain tile settings (60 x 60 = 3600 tiles of 50m x 50m, 1.0m HeightMapShape3D)
const PHYS_TILE_SIZE := 50.0
const PHYS_TILES_PER_AXIS := 60
const PHYS_SAMPLES := 51           # 51x51 vertices -> exact 1.0m x 1.0m spacing
const PHYS_LOAD_RADIUS := 140.0    # Always loaded around EVERY active player/vehicle
const PHYS_LOAD_RADIUS_SQ := PHYS_LOAD_RADIUS * PHYS_LOAD_RADIUS
const PHYS_UNLOAD_RADIUS := 205.0  # Hysteresis margin prevents border thrashing
const PHYS_UNLOAD_RADIUS_SQ := PHYS_UNLOAD_RADIUS * PHYS_UNLOAD_RADIUS
const PHYS_LOOKAHEAD_SEC := 1.8    # Velocity prediction for high-speed vehicles / jetpacks
const PHYS_LOOKAHEAD_MAX := 150.0
const MAX_PHYS_APPLY_PER_FRAME := 8
const MAX_VIS_APPLY_PER_FRAME := 1
const MAX_FOL_APPLY_PER_FRAME := 1

var _terrain_mat: ShaderMaterial
var _water_mat: ShaderMaterial
var _ind_wall_mat: StandardMaterial3D
var _ind_roof_mat: StandardMaterial3D
var _ind_steel_mat: StandardMaterial3D
var _ind_concrete_mat: StandardMaterial3D

# Shared PhysicsMaterials per surface type (zero per-tile allocation)
var _phys_mats: Dictionary = {}

# Visual chunk LRU cache: Vector2i -> {root, mesh_node, lod, last_used}
var _vis_chunks: Dictionary = {}
# Foliage region LRU cache: Vector2i -> {node, last_used}
var _foliage_regions: Dictionary = {}
# Physical tile cache: Vector2i -> {body, last_pinned_tick, surface}
var _phys_tiles: Dictionary = {}

# Async WorkerThreadPool management (strictly thread-safe)
var _mutex := Mutex.new()
var _inflight_vis: Dictionary = {}   # Vector2i -> bool
var _inflight_phys: Dictionary = {}  # Vector2i -> bool
var _inflight_fol: Dictionary = {}   # Vector2i -> bool
var _ready_phys: Array[Dictionary] = []
var _ready_vis: Array[Dictionary] = []
var _ready_fol: Array[Dictionary] = []
var _active_task_ids: Array[int] = []
var _shutting_down := false

# Streaming & profile state
var _last_scan:=Vector2.INF
var _scan_ahead:=Vector2.ZERO
var _scan_again:=true
var _stream_timer := 0.0
var _phys_timer := 0.0
var _tick_counter := 0
var _view_distance := 760.0
var _lod0_distance := 320.0
var _lod1_distance := 620.0
var _foliage_distance := 280.0
var _clouds_node: MultiMeshInstance3D = null

var _chunks_root: Node3D
var _phys_root: Node3D
var _ground:StaticBody3D
var _stream_last_us:=0
var _stream_parts:=PackedInt64Array([0,0,0,0,0])
var _foliage_root: Node3D

# Real measured stats for WorldPerfOverlay
var _last_build_ms := 0.0
var _stream_peak_us := 0

func take_stream_peak_ms() -> float:
	var peak := _stream_peak_us
	_stream_peak_us = 0
	return float(peak) * 0.001
var _frame_counter := 0
var _view_distance_requested := 900.0
var _raw_focus_count := 0
var _merged_focus_count := 0
var _empty_foliage_regions: Dictionary = {} # deterministic seed, at most 225 map keys
var _active_vehicle_bodies := 0
var _sleeping_vehicle_bodies := 0
var _frozen_vehicle_bodies := 0
var _foliage_requeue_avoided := 0

# Cached focus tracking (refreshed periodically without stalling 120 Hz physics)
var _cached_phys_focuses: Array[Dictionary] = [] # {pos: Vector2, radius: float}

func _ready() -> void:
	Engine.set_meta("formnix_water_plane",to_global(Vector3.UP*WorldData.WATER_LEVEL).y)
	if OS.has_feature("android"):
		var memory := OS.get_memory_info()
		if memory.get("available", 0) > 3000000000 and memory.get("physical", 0) >= 8000000000:
			MAX_VISUAL_CHUNKS = 105
			MAX_FOLIAGE_REGIONS = 60
	WorldData.ensure_roads()
	_regular_cap = MAX_VISUAL_CHUNKS
	_init_shared_resources()
	if DisplayServer.get_name() != "headless":
		_active_task_ids.append(WorkerThreadPool.add_task(_warm_herbs))

	_chunks_root = Node3D.new()
	_chunks_root.name = "TerrainChunks"
	add_child(_chunks_root)

	_phys_root = Node3D.new()
	_phys_root.name = "PhysicsTiles"
	add_child(_phys_root)

	_foliage_root = Node3D.new()
	_foliage_root.name = "FoliageRegions"
	add_child(_foliage_root)

	if DisplayServer.get_name() != "headless":
		add_to_group("footstep_surface")
		_step_player = AudioStreamPlayer.new()
		_step_player.volume_db = -13.0
		add_child(_step_player)
		for track in ["forest", "river"]:
			var stream := load("res://assets/dev614/" + track + ".ogg") as AudioStreamOggVorbis
			if stream == null: continue
			stream.loop = true
			var player := AudioStreamPlayer.new()
			player.stream = stream
			player.volume_db = -80.
			add_child(player)
			_ambience[track] = player
			player.play()
	# Share one body with the central slab. Jolt filters internal edges only
	# within a body. HeightMaps keep their original sample spacing.
	_ground=get_node_or_null("../Terrain") as StaticBody3D
	if not _ground:
		_ground=StaticBody3D.new()
		add_child(_ground)
	_ground.set_meta("terrain610",self)
	_build_perimeter()
	_build_water_surface()
	_build_industrial_zone()
	preload("res://scenes/world/districts.gd").new().build(self,get_node("IndustrialZone"))
	_build_clouds()

	# Prebuild immediate Build Hub ring synchronously so spawn is solid on frame 1
	_prebuild_hub()
	_update_physics_streaming()
	_update_visual_streaming()

func _exit_tree() -> void:
	Engine.remove_meta("formnix_water_plane")
	_mutex.lock()
	_shutting_down = true
	var tasks := _active_task_ids.duplicate()
	_active_task_ids.clear()
	_ready_phys.clear()
	_ready_vis.clear()
	_ready_fol.clear()
	_inflight_vis.clear()
	_inflight_phys.clear()
	_inflight_fol.clear()
	_mutex.unlock()

	for tid in tasks:
		WorkerThreadPool.wait_for_task_completion(tid)

	_vis_chunks.clear()
	_foliage_regions.clear()
	_empty_foliage_regions.clear()
	if is_instance_valid(_ground):
		_ground.remove_meta("terrain610")
		for entry in _phys_tiles.values():
			if is_instance_valid(entry.collider): entry.collider.queue_free()
	_phys_tiles.clear()

func apply_graphics_profile(view_dist: float, lod0_dist: float, lod1_dist: float, foliage_dist: float, water_quality: float, terrain_quality: float, show_clouds: bool) -> void:
	# Strictly visual-only: NEVER touches _phys_tiles or physics load/unload radii!
	_view_distance_requested = view_dist
	var tier := 3 if terrain_quality >= .99 else 2 if terrain_quality > .7 else 1 if terrain_quality > .2 else 0
	var changed := _grove.tier != tier
	_grove.set_tier(tier)
	if _terrain_mat and DisplayServer.get_name() != "headless":
		_set_surface_maps(tier)
	_ultra = terrain_quality >= .99
	_view_distance = minf(view_dist,[610.,720.,820.,940.][tier])
	MAX_FOLIAGE_REGIONS = 54 if _ultra else 44
	MAX_VISUAL_CHUNKS = 118 if _ultra else _regular_cap
	if changed or not is_equal_approx(_foliage_distance,minf(foliage_dist,[225.,310.,400.,490.][tier])):
		_pending_grass.clear()
		_pending_regions.clear()
		for build in _tree_builds.values():
			if is_instance_valid(build.layer): build.layer.queue_free()
		_tree_builds.clear()
		for entry in _vis_chunks.values():
			if entry.has("patches"): _clear_meadow(entry)
		for key in _foliage_regions:
			_pending_regions[key]=true
	if _ultra and _terrain_mat and not _detail and DisplayServer.get_name() != "headless":
		_detail = NoiseTexture2D.new()
		_detail.width = 512
		_detail.height = 512
		_detail.seamless = true
		_detail.generate_mipmaps = true
		var noise := FastNoiseLite.new()
		noise.frequency = .084
		noise.fractal_octaves = 3
		_detail.noise = noise
		_terrain_mat.set_shader_parameter("detail_map",_detail)
	_lod0_distance = minf(lod0_dist,285.)
	_lod1_distance = minf(lod1_dist,540.)
	_foliage_distance = minf(foliage_dist,[225.,310.,400.,490.][tier])
	if _terrain_mat:
		_terrain_mat.set_shader_parameter("quality_level", terrain_quality)
	if _water_mat:
		_water_mat.set_shader_parameter("quality_level", water_quality)
	if _clouds_node:
		_clouds_node.visible = false # Clouds are integrated in the panorama.
	if _chunks_root:
		_update_visual_streaming()

func get_perf_stats() -> Dictionary:
	_mutex.lock()
	var queued_phys := _ready_phys.size()
	var queued_vis := _ready_vis.size()
	var queued_fol := _ready_fol.size()
	var inflight := _inflight_phys.size() + _inflight_vis.size() + _inflight_fol.size()
	_mutex.unlock()
	var candidate_count:=0
	var fixed_count:=0
	for region:Dictionary in _foliage_regions.values():
		var inventory:Dictionary=region.data
		var count:int=inventory.pines.size()+inventory.broads.size()
		fixed_count+=inventory.pines_fixed.size()+inventory.broads_fixed.size()
		if region.get("cards_only",region.far): fixed_count+=count
		else: candidate_count+=count
	return {
		"tree_candidates":candidate_count, "fixed_cards":fixed_count,
		"stream_ms":_stream_last_us*.001, "stream_parts_us":_stream_parts,
		"vis_chunks": _vis_chunks.size(),
		"max_vis_chunks": MAX_VISUAL_CHUNKS,
		"phys_tiles": _phys_tiles.size(),
		"foliage_regions": _foliage_regions.size(),
		"empty_foliage_regions": _empty_foliage_regions.size(),
		"active_vehicle_bodies": _active_vehicle_bodies,
		"sleeping_vehicle_bodies": _sleeping_vehicle_bodies,
		"frozen_vehicle_bodies": _frozen_vehicle_bodies,
		"foliage_requeue_avoided": _foliage_requeue_avoided,
		"max_foliage": MAX_FOLIAGE_REGIONS,
		"inflight_jobs": inflight,
		"ready_jobs": queued_phys + queued_vis + queued_fol,
		"grass_queue":_pending_grass.size(),
		"tree_queue":_pending_regions.size()+_tree_builds.size(),
		"detail_us":_detail_us,
		"phys_tiles_queued": queued_phys,
		"vis_chunks_queued": queued_vis,
		"fol_regions_queued": queued_fol,
		"raw_focus_count": _raw_focus_count,
		"focus_tile_buckets": _merged_focus_count,
		"view_distance_requested": _view_distance_requested,
		"view_distance_effective": _view_distance,
		"last_build_ms": _last_build_ms,
	}

func _set_surface_maps(tier: int) -> void:
	var suffix: String = ["256","512","",""][tier]
	for key: String in ["grass","dirt","sand","rock","concrete"]:
		var file := "meadow" if key=="grass" and suffix=="" else key+suffix
		_terrain_mat.set_shader_parameter(key+"_tex",load("res://assets/dev64/"+file+".png"))
		var use_map := tier>=2 or tier==1 and key in ["grass","concrete"]
		_terrain_mat.set_shader_parameter(key+"_pbr",load("res://assets/dev64/"+key+"_pbr.png") if use_map else null)
	for layer in ["forest","mud","earth"]:
		_terrain_mat.set_shader_parameter(layer+"_tex",load("res://assets/dev65/"+layer+".jpg") if tier >= 2 else null)
	var roads := get_node_or_null("RoadNetwork")
	if roads and roads.has_method("set_surface_maps"):
		roads.call("set_surface_maps",tier)

func _init_shared_resources() -> void:
	var terrain_shader := load("res://shaders/open_world_terrain.gdshader") as Shader
	_terrain_mat = ShaderMaterial.new()
	_terrain_mat.shader = terrain_shader
	_terrain_mat.set_shader_parameter("shade_map",load("res://assets/dev614/shade618.png"))
	if DisplayServer.get_name() != "headless":
		_set_surface_maps(_grove.tier)
	_terrain_mat.set_shader_parameter("quality_level", 0.5)

	var water_shader := load("res://shaders/mobile_water.gdshader") as Shader
	_water_mat = ShaderMaterial.new()
	_water_mat.shader = water_shader
	_water_mat.set_shader_parameter("quality_level", 0.45)

	# Shared per-surface Jolt PhysicsMaterials
	var frictions := {
		WorldData.SurfaceType.CONCRETE: 1.05,
		WorldData.SurfaceType.ASPHALT: 1.10,
		WorldData.SurfaceType.GRASS: 0.78,
		WorldData.SurfaceType.DIRT: 0.60,
		WorldData.SurfaceType.SAND: 0.48,
		WorldData.SurfaceType.ROCK: 0.88,
		WorldData.SurfaceType.SNOW: 0.42,
		WorldData.SurfaceType.WATER: 0.45,
	}
	for s_type in frictions.keys():
		var pm := PhysicsMaterial.new()
		pm.friction = frictions[s_type]
		pm.bounce = 0.0
		_phys_mats[s_type] = pm

	_ind_wall_mat = StandardMaterial3D.new()
	_ind_wall_mat.albedo_color = Color(0.68, 0.71, 0.74)
	_ind_wall_mat.roughness = 0.85

	_ind_roof_mat = StandardMaterial3D.new()
	_ind_roof_mat.albedo_color = Color(0.32, 0.38, 0.44)
	_ind_roof_mat.roughness = 0.78

	_ind_steel_mat = StandardMaterial3D.new()
	_ind_steel_mat.albedo_color = Color(0.86, 0.62, 0.14)
	_ind_steel_mat.roughness = 0.55
	_ind_steel_mat.metallic = 0.45

	_ind_concrete_mat = StandardMaterial3D.new()
	_ind_concrete_mat.albedo_texture = load("res://assets/map/textures/part3/concrete_albedo.png")
	_ind_concrete_mat.albedo_color = Color(0.82, 0.83, 0.84)
	_ind_concrete_mat.roughness = 0.90
	_ind_concrete_mat.uv1_scale = Vector3(0.1, 0.1, 1.0)
	_ind_concrete_mat.uv1_triplanar = true

var _ambience := {}
var _step_player: AudioStreamPlayer
var _steps: Dictionary = {}

func play_step(at_pos: Vector3, metal: bool) -> void:
	var p := to_local(at_pos)
	var kind := 8 if metal else int(WorldData.get_surface_type(p.x,p.z))
	if not _steps.has(kind):
		var rng := RandomNumberGenerator.new()
		rng.seed = 4700 + kind
		var wave := AudioStreamWAV.new()
		wave.format = AudioStreamWAV.FORMAT_16_BITS
		wave.mix_rate = 16000
		var samples := PackedByteArray()
		samples.resize(6400)
		var tone := float([108,85,58,75,50,142,62,230,540][kind])
		var brightness := float([0.35,0.54,0.87,0.4,0.22,0.62,0.73,0.9,0.24][kind])
		var noise := 0.0
		for i in 3200:
			var t := i / 16000.0
			noise = lerpf(noise,rng.randf_range(-1,1),brightness)
			var body := sin(TAU*t*tone) * (0.48 if kind == 8 else 0.26)
			var env := minf(1,t*600) * exp(-t*(24 if kind >= 6 else 35)) * (1.0-t*5)
			samples.encode_s16(2*i,int(23500 * env * (body + noise*0.78)))
		wave.data = samples
		_steps[kind] = wave
	_step_player.stream = _steps[kind]
	_step_player.pitch_scale = randf_range(0.93,1.07)
	_step_player.play()

func _build_perimeter() -> void:
	var barriers := StaticBody3D.new()
	barriers.name = "WorldPerimeter"
	add_child(barriers)
	var half := WorldData.HALF_SIZE
	for side in [-1.0, 1.0]:
		for axis in [Vector3.RIGHT, Vector3.BACK]:
			var wall := CollisionShape3D.new()
			var box := BoxShape3D.new()
			box.size = Vector3(6, 720, half * 2 + 12) if axis == Vector3.RIGHT else Vector3(half * 2 + 12, 720, 6)
			wall.shape = box
			wall.position = axis * (half + 3.0) * side + Vector3.UP * 160
			barriers.add_child(wall)

func _prebuild_hub() -> void:
	# Only the spawn cell needs an immediate visual. The independent hub
	# collider remains continuous even while workers build its eight neighbours.
	var spawn:=Vector2i(7,7)
	_apply_visual_chunk_data(_compute_visual_chunk_data(spawn,0))
	for cx in range(6, 9):
		for cz in range(6, 9):
			var key := Vector2i(cx, cz)
			if key!=spawn: _queue_visual_chunk(key,0)
	# Guarantee immediate surrounding physics ring is ready on frame 0
	ensure_ground_ready(Vector3.ZERO)

# Keep strong references across profile switches. Load resources on workers;
# creating meshes, materials and scene nodes stays on the main thread.
var _herb_sources: Array = []
var _tree_builds: Dictionary = {}
var _detail_us := PackedInt64Array([0,0,0,0,0,0])

func _warm_herbs() -> void:
	var sources := []
	var families := {"field":9,"short":9,"fern":1,"wild":6,"clover":6,"tall":6}
	for family in families:
		sources.append(load("res://assets/dev613/"+family+".png"))
		for i in families[family]:
			sources.append(load("res://assets/dev613/"+family+str(i)+".res"))
	_mutex.lock()
	if not _shutting_down: _herb_sources = sources
	_mutex.unlock()

var _pending_grass:Array[Array]=[]
var _pending_regions:Dictionary={}
var _previous_focus:=Vector2.INF
var _ahead:=Vector2.ZERO

func _service_greenery(start:int) -> void:
	var section := Time.get_ticks_usec()
	if not _tree_builds.is_empty() and (section-start<1450 or _frame_counter%4==0):
		_step_tree_build(section)
	_detail_us[3] = Time.get_ticks_usec()-section
	section = Time.get_ticks_usec()
	# Do not invalidate resident foliage until its replacement can be attached.
	if not _pending_regions.is_empty() and (Time.get_ticks_usec()-start<1400 or _frame_counter%11==0):
		var k:Vector2i=_pending_regions.keys()[0]
		_pending_regions.erase(k)
		if _foliage_regions.has(k):
			var old:Dictionary=_foliage_regions[k]
			if old.tier != _grove.tier or old.distance != _foliage_distance:
				_foliage_regions.erase(k)
				_apply_foliage_data(old.data)
				old.node.queue_free()
				_detail_us[4] = Time.get_ticks_usec()-section
				return
			var focus:=_collect_visual_focus()
			var far:=minf(_region_distance(k,focus+_ahead),_region_distance(k,focus))>_grove.card_distance()+52.
			if far!=old.far or old.get("cards_only",true)!=(far or not _allow_3d):
				_switch_trees(old,far)
	_detail_us[4] = Time.get_ticks_usec()-section
	if _pending_grass.is_empty(): return
	_mutex.lock()
	var warm := not _herb_sources.is_empty()
	_mutex.unlock()
	if not warm and DisplayServer.get_name()!="headless": return
	section = Time.get_ticks_usec()
	for i in 1:
		if _pending_grass.is_empty(): break
		if (i>0 or _frame_counter%3!=0) and Time.get_ticks_usec()-start>1750: break
		var job:Array=_pending_grass.pop_front()
		if not is_instance_id_valid(job[0]): continue
		var parent=instance_from_id(job[0])
		if not is_instance_valid(parent) or parent.is_queued_for_deletion(): continue
		var cells:Dictionary=job[1]
		cells[job[2]]=_grove.grass_cell(parent,job[3])
	_detail_us[5] = Time.get_ticks_usec()-section

func _process(delta: float) -> void:
	_detail_us.fill(0)
	var stream_start := Time.get_ticks_usec()
	_frame_counter += 1
	if _clouds_node and _clouds_node.visible:
		_clouds_node.position.x = fmod(_clouds_node.position.x + delta * 1.8, 300.0)

	# Reap completed worker tasks cleanly
	_reap_completed_tasks()

	# Priority 1: Apply completed 1.0m Physics tiles first (guarantees solid ground under vehicles!)
	var phys_done := 0
	while phys_done < MAX_PHYS_APPLY_PER_FRAME:
		_mutex.lock()
		var item: Dictionary = _ready_phys.pop_front() if not _ready_phys.is_empty() else {}
		if not item.is_empty(): _inflight_phys.erase(item["key"])
		_mutex.unlock()
		if item.is_empty():
			break
		_apply_physics_tile_data(item)
		phys_done += 1

	var lap:=Time.get_ticks_usec()
	_stream_parts[0]=lap-stream_start
	# Priority 2: Apply completed visual chunks
	var vis_done := 0
	while vis_done < MAX_VIS_APPLY_PER_FRAME:
		# Keep physics priority. Always service one queued chunk before deferring.
		if (vis_done>0 or _frame_counter%3!=1) and Time.get_ticks_usec()-stream_start>1700: break
		_mutex.lock()
		var item: Dictionary = _ready_vis.pop_front() if not _ready_vis.is_empty() else {}
		if not item.is_empty(): _inflight_vis.erase(item["key"])
		_mutex.unlock()
		if item.is_empty():
			break
		var vkey: Vector2i = item["key"]
		var is_hub_v := (vkey.x >= 6 and vkey.x <= 8 and vkey.y >= 6 and vkey.y <= 8)
		if is_hub_v or _chunk_center(vkey).distance_to(_collect_visual_focus()) <= _view_distance + VISUAL_EVICT_MARGIN:
			_apply_visual_chunk_data(item)
		vis_done += 1

	_stream_parts[1]=Time.get_ticks_usec()-lap
	lap=Time.get_ticks_usec()
	# Priority 3: Apply completed foliage MultiMesh batches
	var fol_done := 0
	while fol_done < MAX_FOL_APPLY_PER_FRAME:
		if _frame_counter%5!=2 and Time.get_ticks_usec()-stream_start>1750: break
		_mutex.lock()
		var item: Dictionary = _ready_fol.pop_front() if not _ready_fol.is_empty() else {}
		if not item.is_empty(): _inflight_fol.erase(item["key"])
		_mutex.unlock()
		if item.is_empty():
			break
		var fkey: Vector2i = item["key"]
		if _chunk_center(fkey).distance_to(_collect_visual_focus()) <= _foliage_distance + FOLIAGE_EVICT_MARGIN:
			_apply_foliage_data(item)
		fol_done += 1

	_stream_parts[2]=Time.get_ticks_usec()-lap
	lap=Time.get_ticks_usec()
	# Faster cadence for physics focus tracking (every 0.12s) vs visual streaming (every 0.35s)
	_phys_timer += delta
	if _phys_timer >= 0.08:
		_phys_timer = 0.0
		_update_physics_streaming()

	_stream_timer += delta
	if _stream_timer >= 0.35:
		var focus:=_collect_visual_focus()
		if not _ambience.is_empty():
			var forest := canopy(Vector3(focus.x, 0., focus.y)) / 9.
			var river := 1. - smoothstep(22., 84., WorldData.river_distance(focus.x, focus.y))
			for track in _ambience:
				var player: AudioStreamPlayer = _ambience[track]
				var gain := .34 * river if track == "river" else .26 * forest
				player.volume_db = linear_to_db(maxf(.0001, lerpf(db_to_linear(player.volume_db), gain, .28)))
				player.stream_paused = player.volume_db < -70. and gain == 0.
		var movement:=focus-_previous_focus
		_ahead=(movement*2.0/_stream_timer).limit_length(110.) if movement.length_squared()<3600. else Vector2.ZERO
		_previous_focus=focus
		_stream_timer = 0.0
		if _scan_again or focus.distance_squared_to(_last_scan)>4. or _ahead.distance_squared_to(_scan_ahead)>16.:
			_update_visual_streaming()
	_stream_parts[3]=Time.get_ticks_usec()-lap
	lap=Time.get_ticks_usec()
	_service_greenery(stream_start)
	_stream_parts[4]=Time.get_ticks_usec()-lap
	_stream_last_us=Time.get_ticks_usec()-stream_start
	_stream_peak_us=maxi(_stream_peak_us,_stream_last_us)

func _reap_completed_tasks() -> void:
	_mutex.lock()
	var remaining: Array[int] = []
	for tid in _active_task_ids:
		if WorkerThreadPool.is_task_completed(tid):
			WorkerThreadPool.wait_for_task_completion(tid)
		else:
			remaining.append(tid)
	_active_task_ids = remaining
	_mutex.unlock()

# ------------------------------------------------------------------------------
# FOCUS TRACKING (FIXED: tracks CharacterBody3D + ALL RigidBody3D vehicles!)
# ------------------------------------------------------------------------------
func _collect_physics_focuses() -> Array[Dictionary]:
	var focuses: Array[Dictionary] = []
	_active_vehicle_bodies = 0
	_sleeping_vehicle_bodies = 0
	_frozen_vehicle_bodies = 0
	# Always pin Build Hub center (Wait: central 400x400 flat box collider already exists in Map/Terrain)
	var scene := get_node_or_null("../..")
	if not scene:
		return focuses

	# 1. ALL Players (local & multiplayer): read PlayerHandle/Character (CharacterBody3D), NOT PlayerHandle!
	var players_node := scene.get_node_or_null("Players")
	if players_node:
		for p in players_node.get_children():
			var char_body := p.get_node_or_null("Character") as CharacterBody3D
			if char_body:
				var lp := to_local(char_body.global_position)
				var lv := char_body.velocity
				var ahead := Vector2(lv.x, lv.z) * PHYS_LOOKAHEAD_SEC
				if ahead.length() > PHYS_LOOKAHEAD_MAX:
					ahead = ahead.normalized() * PHYS_LOOKAHEAD_MAX
				focuses.append({"pos": Vector2(lp.x, lp.z), "ahead": ahead})

	# 2. ALL Vehicles / Assemblies under Plots (parked, moving, remote-controlled, multiplayer!)
	var plots_node := scene.get_node_or_null("Plots")
	if plots_node:
		var stack: Array[Node] = [plots_node]
		while not stack.is_empty():
			var cur: Node = stack.pop_back()
			if cur is RigidBody3D:
				var rb := cur as RigidBody3D
				if rb.freeze:
					_frozen_vehicle_bodies += 1
				elif rb.sleeping:
					_sleeping_vehicle_bodies += 1
				else:
					_active_vehicle_bodies += 1
				var lp := to_local(rb.global_position)
				if _ultra and not rb.sleeping and not rb.freeze and rb.has_meta("tire_radius") and DisplayServer.get_name() != "headless":
					_spray(rb,lp)
				var lv := rb.linear_velocity
				var ahead := Vector2.ZERO if rb.sleeping or rb.freeze else (Vector2(lv.x,lv.z)*PHYS_LOOKAHEAD_SEC).limit_length(PHYS_LOOKAHEAD_MAX)
				focuses.append({"pos": Vector2(lp.x, lp.z), "ahead": ahead})
				continue
			for ch in cur.get_children():
				stack.push_back(ch)

	# 3. Free camera safeguard (when camera flies away from character)
	var cam := get_viewport().get_camera_3d()
	if cam:
		var cp := to_local(cam.global_position)
		focuses.append({"pos": Vector2(cp.x, cp.z), "ahead": Vector2.ZERO})

	return focuses

func _collect_visual_focus() -> Vector2:
	var cam := get_viewport().get_camera_3d()
	if cam:
		var cp := to_local(cam.global_position)
		return Vector2(cp.x, cp.z)
	return Vector2.ZERO

# ------------------------------------------------------------------------------
# PHYSICS TILE STREAMING (50m x 50m HeightMapShape3D at 1.0m resolution)
# ------------------------------------------------------------------------------
func _world_to_phys_tile(x: float, z: float) -> Vector2i:
	var tx := int(floor((x + WorldData.HALF_SIZE) / PHYS_TILE_SIZE))
	var tz := int(floor((z + WorldData.HALF_SIZE) / PHYS_TILE_SIZE))
	return Vector2i(clampi(tx, 0, PHYS_TILES_PER_AXIS - 1), clampi(tz, 0, PHYS_TILES_PER_AXIS - 1))

func _phys_tile_center(key: Vector2i) -> Vector2:
	return Vector2(
		-WorldData.HALF_SIZE + (float(key.x) + 0.5) * PHYS_TILE_SIZE,
		-WorldData.HALF_SIZE + (float(key.y) + 0.5) * PHYS_TILE_SIZE
	)

# Group by the exact candidate tile square, never expand/shrink a focus radius.
# Every original center and predicted point participates in the distance test.
func _needed_physics_tiles(focuses: Array[Dictionary]) -> Dictionary:
	var buckets: Dictionary = {}
	for f in focuses:
		var pos: Vector2 = f["pos"]
		var ahead: Vector2 = f["ahead"]
		var center := _world_to_phys_tile(pos.x, pos.y)
		if not buckets.has(center):
			buckets[center] = {}
		buckets[center][pos] = true
		if ahead.length_squared() > 25.0:
			var pt := pos + ahead
			# Sweep the middle too for fast vehicles and submit it before the far endpoint.
			if ahead.length_squared()>PHYS_TILE_SIZE*PHYS_TILE_SIZE:
				var mid:=pos+ahead*.5
				var mk:=_world_to_phys_tile(mid.x,mid.y)
				if not buckets.has(mk): buckets[mk]={}
				buckets[mk][mid]=true
			center = _world_to_phys_tile(pt.x, pt.y)
			if not buckets.has(center):
				buckets[center] = {}
			buckets[center][pt] = true
	_merged_focus_count = buckets.size() # tile buckets, not approximated foci
	var needed: Dictionary = {}
	var tile_rad := int(ceil(PHYS_LOAD_RADIUS / PHYS_TILE_SIZE))
	for center: Vector2i in buckets:
		var points: Array = buckets[center].keys()
		for dz in range(-tile_rad, tile_rad + 1):
			for dx in range(-tile_rad, tile_rad + 1):
				var tk := center + Vector2i(dx, dz)
				if tk.x < 0 or tk.y < 0 or tk.x >= PHYS_TILES_PER_AXIS or tk.y >= PHYS_TILES_PER_AXIS or needed.has(tk):
					continue
				var tc := _phys_tile_center(tk)
				if WorldData.is_in_build_hub(tc.x, tc.y, -25.0):
					continue
				for pt: Vector2 in points:
					if tc.distance_squared_to(pt) <= PHYS_LOAD_RADIUS_SQ:
						needed[tk] = true
						break
	return needed

func _update_physics_streaming() -> void:
	_tick_counter += 1
	var section := Time.get_ticks_usec()
	var raw_focuses := _collect_physics_focuses()
	_raw_focus_count = raw_focuses.size()
	var needed := _needed_physics_tiles(raw_focuses)

	_detail_us[0] = Time.get_ticks_usec()-section
	section = Time.get_ticks_usec()
	# Guarantee each active body's immediate center tile exists synchronously (no spawn/teleport void!)
	var checked:Dictionary={}
	for f in raw_focuses:
		var fpos: Vector2 = f["pos"]
		var center_tk := _world_to_phys_tile(fpos.x, fpos.y)
		if checked.has(center_tk): continue
		checked[center_tk]=true
		var ctc := _phys_tile_center(center_tk)
		if not WorldData.is_in_build_hub(ctc.x, ctc.y, -25.0) and not _phys_tiles.has(center_tk):
			# A priority tile may already be waiting in the worker completion queue.
			var ready := {}
			_mutex.lock()
			for i in _ready_phys.size():
				if _ready_phys[i].key == center_tk:
					ready = _ready_phys.pop_at(i)
					_inflight_phys.erase(center_tk)
					break
			_mutex.unlock()
			_apply_physics_tile_data(_compute_phys_tile_data(center_tk) if ready.is_empty() else ready)
	_detail_us[1] = Time.get_ticks_usec()-section
	section = Time.get_ticks_usec()

	# Pin active tiles and schedule missing ones on WorkerThreadPool
	for tk in needed.keys():
		if _phys_tiles.has(tk):
			_phys_tiles[tk]["last_pinned"] = _tick_counter
		else:
			_queue_phys_tile(tk)

	# Unload only tiles beyond hysteresis radius of EVERY focus point (zero risk to parked/remote vehicles!)
	var to_unload: Array[Vector2i] = []
	for tk in _phys_tiles:
		var tile_entry: Dictionary = _phys_tiles[tk]
		if int(tile_entry["last_pinned"]) == _tick_counter:
			continue
		var tc: Vector2 = tile_entry["center"]
		var keep := false
		for f in raw_focuses:
			var fpos: Vector2 = f["pos"]
			if tc.distance_squared_to(fpos) <= PHYS_UNLOAD_RADIUS_SQ or tc.distance_squared_to(fpos + (f["ahead"] as Vector2)) <= PHYS_UNLOAD_RADIUS_SQ:
				keep = true
				break
		if not keep:
			to_unload.append(tk)
			if to_unload.size() >= 6: break

	for tk in to_unload:
		var body := _phys_tiles[tk]["body"] as Node3D
		if is_instance_valid(body):
			body.queue_free()
		var old:CollisionShape3D=_phys_tiles[tk].collider
		_ground.remove_child(old)
		old.queue_free()
		_phys_tiles.erase(tk)
	_detail_us[2] = Time.get_ticks_usec()-section

func _queue_phys_tile(key: Vector2i) -> void:
	_mutex.lock()
	if _shutting_down or _inflight_phys.has(key):
		_mutex.unlock()
		return
	_inflight_phys[key] = true
	var tid := WorkerThreadPool.add_task(_worker_build_phys_tile.bind(key))
	_active_task_ids.append(tid)
	_mutex.unlock()

func ensure_ground_ready(world_pos: Vector3) -> void:
	var lp := to_local(world_pos)
	var center_tk := _world_to_phys_tile(lp.x, lp.z)
	for dz in range(-1, 2):
		for dx in range(-1, 2):
			var tk := Vector2i(center_tk.x + dx, center_tk.y + dz)
			if tk.x < 0 or tk.y < 0 or tk.x >= PHYS_TILES_PER_AXIS or tk.y >= PHYS_TILES_PER_AXIS:
				continue
			var tc := _phys_tile_center(tk)
			if WorldData.is_in_build_hub(tc.x, tc.y, -25.0) or _phys_tiles.has(tk):
				continue
			_apply_physics_tile_data(_compute_phys_tile_data(tk))

func _worker_build_phys_tile(key: Vector2i) -> void:
	var data := _compute_phys_tile_data(key)
	_mutex.lock()
	if not _shutting_down:
		_ready_phys.append(data)
	_mutex.unlock()

func _compute_phys_tile_data(key: Vector2i) -> Dictionary:
	var min_x := -WorldData.HALF_SIZE + float(key.x) * PHYS_TILE_SIZE
	var min_z := -WorldData.HALF_SIZE + float(key.y) * PHYS_TILE_SIZE
	var heights := PackedFloat32Array()
	heights.resize(PHYS_SAMPLES * PHYS_SAMPLES)

	for gz in PHYS_SAMPLES:
		var z := min_z + float(gz) # exact 1.0m step
		var row_off := gz * PHYS_SAMPLES
		for gx in PHYS_SAMPLES:
			var x := min_x + float(gx)
			heights[row_off + gx] = WorldData.get_height(x, z)

	var center := Vector2(min_x + PHYS_TILE_SIZE * 0.5, min_z + PHYS_TILE_SIZE * 0.5)
	# Merge adjacent 5 m cells into rectangles. Shared edges use the same 1 m heights.
	var surfaces := PackedInt32Array()
	surfaces.resize(100)
	for row in 10:
		var sz := min_z + float(row) * 5.0 + 2.5
		var row_base := row * 10
		for col in 10:
			surfaces[row_base + col] = WorldData.get_surface_type(min_x + float(col) * 5.0 + 2.5, sz)
	return {"key":key,"center":center,"heights":heights,"surfaces":surfaces}

func tire_surface(point:Vector3) -> int:
	var p:=to_local(point)
	var key:=_world_to_phys_tile(p.x,p.z)
	if not _phys_tiles.has(key): return _tire_material(WorldData.get_surface_type(p.x,p.z), p.x)
	var base:=_phys_tile_center(key)-Vector2(25,25)
	var x:=clampi(floori((p.x-base.x)/5.),0,9)
	var z:=clampi(floori((p.z-base.y)/5.),0,9)
	var surface:int=_phys_tiles[key].surfaces[x+10*z]
	# Preserve broad homogeneous cells. Refine contacts around the road corridor.
	var road:=WorldData._get_road_info_raw(p.x,p.z)
	if road.x < road.y*.55+3.6 or WorldData.on_trail(p.x,p.z,6.) or WorldData.is_in_build_hub(p.x,p.z):
		surface=WorldData.get_surface_type(p.x,p.z)
	return _tire_material(surface,p.x)

# Only the tire response uses the two extra material IDs. Preserve existing
# biome indices for footsteps, maps, save data and terrain generation.
static func _tire_material(surface: int, x: float) -> int:
	if surface == WorldData.SurfaceType.DIRT:
		if x > 550.:
			return 9 # forest mud
		if x < -650.:
			return 10 # canyon gravel
	return surface

func trace_contact(point:Vector3,normal:Vector3,detail:String) -> void:
	var p:=to_local(point)
	var cell:=Vector2i(floori(p.x),floori(p.z))
	var key:=_world_to_phys_tile(p.x,p.z)
	# HeightMapShape does not expose a stable face ID. Record both possible
	# diagonal halves and the four source heights for offline reconstruction.
	var heights:=[]
	for dz in 2:
		for dx in 2: heights.append(WorldData.get_height(cell.x+dx,cell.y+dz))
	var u:=p.x-cell.x
	var v:=p.z-cell.y
	var overlay:=get_node_or_null("PerfOverlay")
	if overlay: overlay.call("record610","GROUND610 %s local=%s tile=%s cell=%s diag_candidates=%d/%d heights=%s normal=%s"%[detail,p,key,cell,int(u>v),int(u+v>1.),heights,normal])

func _apply_physics_tile_data(data: Dictionary) -> void:
	var key: Vector2i = data["key"]
	if _phys_tiles.has(key):
		return
	var t0 := Time.get_ticks_usec()
	var tile := Node3D.new()
	tile.name = "Phys_%d_%d" % [key.x,key.y]
	var center: Vector2 = data["center"]
	tile.position = Vector3(center.x,0,center.y)
	var shape:=HeightMapShape3D.new()
	shape.map_width=PHYS_SAMPLES
	shape.map_depth=PHYS_SAMPLES
	shape.map_data=data.heights
	var col:=CollisionShape3D.new()
	col.shape=shape
	col.transform=_ground.global_transform.affine_inverse()*global_transform*tile.transform
	_ground.add_child(col)
	_attach_props(tile,key)
	_phys_root.add_child(tile)
	_phys_tiles[key] = {"body": tile, "collider":col, "surfaces":data.surfaces, "center": center, "last_pinned": _tick_counter}
	_last_build_ms = float(Time.get_ticks_usec() - t0) / 1000.0

# ------------------------------------------------------------------------------
# VISUAL CHUNK STREAMING (200m x 200m, 3 LODs + vertical skirts + LRU cache)
# ------------------------------------------------------------------------------
func _chunk_center(key: Vector2i) -> Vector2:
	return Vector2(
		-WorldData.HALF_SIZE + (float(key.x) + 0.5) * WorldData.CHUNK_SIZE,
		-WorldData.HALF_SIZE + (float(key.y) + 0.5) * WorldData.CHUNK_SIZE
	)

func _update_visual_streaming() -> void:
	var cam_pos := _collect_visual_focus()
	var terrain_jobs:Array=[]
	var foliage_jobs:Array=[]

	for cx in WorldData.CHUNKS_PER_AXIS:
		for cz in WorldData.CHUNKS_PER_AXIS:
			var key := Vector2i(cx, cz)
			var center := _chunk_center(key)
			var dist := minf(center.distance_to(cam_pos),center.distance_to(cam_pos+_ahead))
			var is_hub := (cx >= 6 and cx <= 8 and cz >= 6 and cz <= 8)

			if is_hub or dist <= _view_distance:
				if _vis_chunks.has(key):
					_vis_chunks[key]["last_used"] = _frame_counter
					var cur_lod := int(_vis_chunks[key]["lod"])
					if cur_lod==0 and _vis_chunks[key].has("patches"):
						_sync_meadow(_vis_chunks[key],cam_pos,dist)
					var want_lod := cur_lod
					if is_hub:
						want_lod = 0
					elif cur_lod == 0:
						if dist > _lod0_distance + LOD_HYSTERESIS:
							want_lod = 1 if dist <= _lod1_distance + LOD_HYSTERESIS else 2
					elif cur_lod == 1:
						if dist <= _lod0_distance - LOD_HYSTERESIS:
							want_lod = 0
						elif dist > _lod1_distance + LOD_HYSTERESIS:
							want_lod = 2
					else:
						if dist <= _lod0_distance - LOD_HYSTERESIS:
							want_lod = 0
						elif dist <= _lod1_distance - LOD_HYSTERESIS:
							want_lod = 1
					if want_lod != cur_lod:
						terrain_jobs.append([dist,key,want_lod])
				else:
					var init_lod := 0 if (is_hub or dist <= _lod0_distance) else (1 if dist <= _lod1_distance else 2)
					terrain_jobs.append([dist,key,init_lod])

				if dist <= _foliage_distance + 144.0 and center.distance_to(cam_pos)<=_foliage_distance+FOLIAGE_EVICT_MARGIN:
					if _foliage_regions.has(key):
						_foliage_regions[key]["last_used"] = _frame_counter
						var region:Dictionary=_foliage_regions[key]
						var edge:=minf(_region_distance(key,cam_pos),_region_distance(key,cam_pos+_ahead))
						if region.has("far") and ((region.far and edge<_grove.card_distance()+38.) or (not region.far and edge>_grove.card_distance()+74.)):
							_pending_regions[key]=true
					elif _empty_foliage_regions.has(key):
						_foliage_requeue_avoided += 1
					else:
						foliage_jobs.append([dist,key])

	_last_scan=cam_pos
	_scan_ahead=_ahead
	_scan_again=not terrain_jobs.is_empty() or not foliage_jobs.is_empty()
	terrain_jobs.sort_custom(func(a,b): return a[0]<b[0])
	foliage_jobs.sort_custom(func(a,b): return a[0]<b[0])
	for job in terrain_jobs:
		if _inflight_vis.size()>=10: break
		_queue_visual_chunk(job[1],job[2])
	for job in foliage_jobs:
		if _inflight_fol.size()>=5: break
		_queue_foliage_region(job[1])
	_evict_distant_visual_chunks(cam_pos)
	_evict_distant_foliage(cam_pos)

func _evict_distant_visual_chunks(cam_pos: Vector2) -> void:
	var evict_dist := _view_distance + VISUAL_EVICT_MARGIN
	var evict_dist_sq := evict_dist * evict_dist
	var to_evict: Array[Vector2i] = []
	for key in _vis_chunks:
		var is_hub: bool = (key.x >= 6 and key.x <= 8 and key.y >= 6 and key.y <= 8)
		if is_hub:
			continue
		if _chunk_center(key).distance_squared_to(cam_pos) > evict_dist_sq:
			to_evict.append(key)
	for key in to_evict:
		var root := _vis_chunks[key]["root"] as Node3D
		if is_instance_valid(root):
			root.queue_free()
		_vis_chunks.erase(key)

	# Hard LRU cap safety so RAM stays strictly bounded even after exploring all 9 km²
	while _vis_chunks.size() > MAX_VISUAL_CHUNKS:
		var oldest_key := Vector2i(-1, -1)
		var oldest_frame := 999999999
		for key in _vis_chunks.keys():
			var is_hub: bool = (key.x >= 6 and key.x <= 8 and key.y >= 6 and key.y <= 8)
			if is_hub:
				continue
			var lu := int(_vis_chunks[key]["last_used"])
			if lu < oldest_frame:
				oldest_frame = lu
				oldest_key = key
		if oldest_key.x < 0:
			break
		var root := _vis_chunks[oldest_key]["root"] as Node3D
		if is_instance_valid(root):
			root.queue_free()
		_vis_chunks.erase(oldest_key)

func _evict_distant_foliage(cam_pos: Vector2) -> void:
	var evict_dist := _foliage_distance + FOLIAGE_EVICT_MARGIN
	var evict_dist_sq := evict_dist * evict_dist
	var to_evict: Array[Vector2i] = []
	for key in _foliage_regions:
		if _chunk_center(key).distance_squared_to(cam_pos) > evict_dist_sq:
			to_evict.append(key)
	for key in to_evict:
		var node := _foliage_regions[key]["node"] as Node3D
		if is_instance_valid(node):
			node.queue_free()
		_foliage_regions.erase(key)

	while _foliage_regions.size() > MAX_FOLIAGE_REGIONS:
		var oldest_key := Vector2i(-1, -1)
		var oldest_frame := 999999999
		for key in _foliage_regions.keys():
			var lu := int(_foliage_regions[key]["last_used"])
			if lu < oldest_frame:
				oldest_frame = lu
				oldest_key = key
		if oldest_key.x < 0:
			break
		var node := _foliage_regions[oldest_key]["node"] as Node3D
		if is_instance_valid(node):
			node.queue_free()
		_foliage_regions.erase(oldest_key)

func _queue_visual_chunk(key: Vector2i, lod: int) -> void:
	_mutex.lock()
	if _shutting_down or _inflight_vis.has(key):
		_mutex.unlock()
		return
	_inflight_vis[key] = true
	var tid := WorkerThreadPool.add_task(_worker_build_visual_chunk.bind(key, lod))
	_active_task_ids.append(tid)
	_mutex.unlock()

func _worker_build_visual_chunk(key: Vector2i, lod: int) -> void:
	var data := _compute_visual_chunk_data(key, lod)
	_mutex.lock()
	if not _shutting_down:
		_ready_vis.append(data)
	_mutex.unlock()

func _compute_visual_chunk_data(key: Vector2i, lod: int) -> Dictionary:
	var divs := LOD0_DIVS if lod == 0 else (LOD1_DIVS if lod == 1 else LOD2_DIVS)
	var min_x := -WorldData.HALF_SIZE + float(key.x) * WorldData.CHUNK_SIZE
	var min_z := -WorldData.HALF_SIZE + float(key.y) * WorldData.CHUNK_SIZE
	var step := WorldData.CHUNK_SIZE / float(divs)
	var row := divs + 1

	var grid_v := PackedVector3Array()
	var grid_c := PackedColorArray()
	var grass_cells := PackedByteArray()
	if lod == 0: grass_cells.resize(row*row)
	grid_v.resize(row * row)
	grid_c.resize(row * row)

	for gz in row:
		var z := min_z + float(gz) * step
		for gx in row:
			var x := min_x + float(gx) * step
			var rinfo := WorldData._get_road_info_raw(x, z)
			var y := WorldData._get_height_with_road(x, z, rinfo)
			var w := WorldData._get_biome_weights_with_road(x, z, rinfo.x, rinfo.y, rinfo.z > 0.5)
			grid_v[gz * row + gx] = Vector3(x, y, z)
			grid_c[gz * row + gx] = Color(w.x, w.y, w.z, w.w)
			if lod == 0 and rinfo.x>rinfo.y*.5+2.25 and y>WorldData.WATER_LEVEL+.45 and y<76 and w.w<.32 and w.y<.41 and w.z<.52 and w.x<.52 and not (x>-44 and x< -8 and z< -228 and z> -417):
				grass_cells[gz*row+gx] = 1

	var main_tris := divs * divs * 6
	var skirt_tris := divs * 4 * 6
	var verts := grid_v.duplicate()
	var cols := grid_c.duplicate()
	var norms := PackedVector3Array()
	var indices := PackedInt32Array()
	var idx := row*row
	verts.resize(idx+skirt_tris)
	cols.resize(idx+skirt_tris)
	norms.resize(idx+skirt_tris)
	indices.resize(main_tris+skirt_tris)
	var cursor:=0
	for gz in divs:
		for gx in divs:
			var i0 := gz * row + gx
			var i1 := i0 + 1
			var i2 := i0 + row + 1
			var i3 := i0 + row
			var v0 := grid_v[i0]; var v1 := grid_v[i1]; var v2 := grid_v[i2]; var v3 := grid_v[i3]
			var n1 := (v2 - v0).cross(v1 - v0).normalized()
			var n2 := (v3 - v0).cross(v2 - v0).normalized()

			norms[i0]+=n1+n2
			norms[i1]+=n1
			norms[i2]+=n1+n2
			norms[i3]+=n2
			indices[cursor]=i0
			indices[cursor+1]=i1
			indices[cursor+2]=i2
			indices[cursor+3]=i0
			indices[cursor+4]=i2
			indices[cursor+5]=i3
			cursor+=6
	for j in idx: norms[j]=norms[j].normalized()
	for j in skirt_tris: indices[cursor+j]=idx+j

	# Vertical edge skirts hide cracks seamlessly across LOD0 <-> LOD1 <-> LOD2 transitions
	var drop := Vector3(0.0, -SKIRT_DEPTH, 0.0)
	for i in divs:
		# North edge
		var a := grid_v[i]; var b := grid_v[i + 1]; var ca := grid_c[i]; var cb := grid_c[i + 1]
		idx = _emit_skirt(verts, cols, norms, idx, a, b, ca, cb, drop, Vector3.FORWARD)
		# South edge
		var s0 := divs * row + i
		idx = _emit_skirt(verts, cols, norms, idx, grid_v[s0 + 1], grid_v[s0], grid_c[s0 + 1], grid_c[s0], drop, Vector3.BACK)
		# West edge
		var w0 := i * row; var w1 := (i + 1) * row
		idx = _emit_skirt(verts, cols, norms, idx, grid_v[w1], grid_v[w0], grid_c[w1], grid_c[w0], drop, Vector3.LEFT)
		# East edge
		var e0 := i * row + divs; var e1 := (i + 1) * row + divs
		idx = _emit_skirt(verts, cols, norms, idx, grid_v[e0], grid_v[e1], grid_c[e0], grid_c[e1], drop, Vector3.RIGHT)

	return {"key": key, "lod": lod, "indices":indices, "verts": verts, "cols": cols, "norms": norms,
		"patches": _cached_meadow(key,grid_v,grass_cells,row) if lod==0 else {}}

# Sample the rendered triangles. Reuse their heights and road mask without extra noise calls.
static func canopy(p:Vector3)->int:
	var row:String=Forest613.COVER[clampi(floori((p.z+1500.)*.1),0,299)]
	return row.unicode_at(clampi(floori((p.x+1500.)*.1),0,299))-48

static func _meadow(key: Vector2i, grid: PackedVector3Array, mask: PackedByteArray, row: int) -> Dictionary:
	var rng := RandomNumberGenerator.new()
	rng.seed = 46159 + key.x*991 + key.y*173
	var patches := {}
	for z in row-1:
		for x in row-1:
			var i := z*row+x
			if mask[i]+mask[i+1]+mask[i+row]+mask[i+row+1] < 2:
				continue
			var a := grid[i]
			if maxf(absf(a.y-grid[i+1].y), absf(a.y-grid[i+row].y)) > 2.25 or absf(a.y-grid[i+row+1].y) > 2.7: continue
			var shade:=canopy(a)
			if shade>=6: continue
			var cell := Vector2i(x/10,z/10)
			for j in (4 if shade <= 1 else 1):
				if shade>0 and rng.randi_range(0,8)<shade: continue
				var u := rng.randf()
				var v := rng.randf()
				var p := a*(1-maxf(u,v))+grid[i+row+1]*minf(u,v)
				p += grid[i+1 if u>v else i+row]*absf(u-v)
				if canopy(p)>=6 or WorldData.on_trail(p.x,p.z,.35): continue
				if mask[i]+mask[i+1]+mask[i+row]+mask[i+row+1] < 4:
					var road := WorldData._get_road_info_raw(p.x,p.z)
					if road.x<road.y*.5+2. or p.y<WorldData.WATER_LEVEL+.4 or WorldData.is_in_build_hub(p.x,p.z) or WorldData.is_in_industrial_zone(p.x,p.z): continue
				p.y -= .035
				var scale_factor := rng.randf_range(.7,1.35)
				if p.y < WorldData.WATER_LEVEL + 2.4 and WorldData.river_distance(p.x, p.z) < 48.:
					scale_factor *= 1.45
				if not patches.has(cell): patches[cell] = []
				patches[cell].append(Transform3D(Basis(Vector3.UP,rng.randf()*TAU).scaled(Vector3(scale_factor*1.6,scale_factor,scale_factor*1.6)),p))
	return patches

static func _emit_skirt(verts: PackedVector3Array, cols: PackedColorArray, norms: PackedVector3Array, idx: int, a: Vector3, b: Vector3, ca: Color, cb: Color, drop: Vector3, n: Vector3) -> int:
	var ad := a + drop
	var bd := b + drop
	verts[idx] = a; cols[idx] = ca; norms[idx] = n; idx += 1
	verts[idx] = ad; cols[idx] = ca; norms[idx] = n; idx += 1
	verts[idx] = bd; cols[idx] = cb; norms[idx] = n; idx += 1
	verts[idx] = a; cols[idx] = ca; norms[idx] = n; idx += 1
	verts[idx] = bd; cols[idx] = cb; norms[idx] = n; idx += 1
	verts[idx] = b; cols[idx] = cb; norms[idx] = n; idx += 1
	return idx

# Sections follow mesh edges. Each top stays below every vertex on its span.
static func _ridge(grid: PackedVector3Array, n: int) -> ArrayOccluder3D:
	var points := PackedVector3Array()
	var faces := PackedInt32Array()
	var mid := n >> 1
	for axis in [1, n + 1]:
		var origin := mid * (n + 1 if axis == 1 else 1)
		for segment in 4:
			var start: int = origin + ((segment * n) >> 2) * axis
			var end: int = origin + (((segment + 1) * n) >> 2) * axis
			var low := grid[start].y
			for i in range(start, end + 1, axis):
				low = minf(low, grid[i].y)
			if low < 24.: continue
			var a := grid[start]
			var b := grid[end]
			var offset := points.size()
			a.y = low - 1.
			b.y = a.y
			points.append_array([a,b,Vector3(b.x,-8.,b.z),Vector3(a.x,-8.,a.z)])
			for i in [0,1,2,0,2,3]: faces.append(offset+i)
	if faces.is_empty(): return null
	var ridge := ArrayOccluder3D.new()
	ridge.set_arrays(points,faces)
	return ridge

func _apply_visual_chunk_data(data: Dictionary) -> void:
	var t0 := Time.get_ticks_usec()
	var key: Vector2i = data["key"]
	var lod: int = data["lod"]

	var arrays := []
	arrays.resize(Mesh.ARRAY_MAX)
	arrays[Mesh.ARRAY_VERTEX] = data["verts"]
	arrays[Mesh.ARRAY_NORMAL] = data["norms"]
	arrays[Mesh.ARRAY_COLOR] = data["cols"]
	arrays[Mesh.ARRAY_INDEX] = data["indices"]

	var mesh := ArrayMesh.new()
	mesh.add_surface_from_arrays(Mesh.PRIMITIVE_TRIANGLES, arrays, [], {}, Mesh.ARRAY_FLAG_COMPRESS_ATTRIBUTES if lod>0 else 0)

	var entry: Dictionary = _vis_chunks.get(key, {})
	if entry.is_empty():
		var root := Node3D.new()
		root.name = "Chunk_%d_%d" % [key.x, key.y]
		_chunks_root.add_child(root)
		var mi := MeshInstance3D.new()
		mi.name = "Mesh"
		mi.material_override = _terrain_mat
		mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		root.add_child(mi)
		entry = {"root": root, "mesh_node": mi, "lod": -1, "last_used": _frame_counter}
		_vis_chunks[key] = entry

	(entry["mesh_node"] as MeshInstance3D).mesh = mesh
	entry.mesh_node.visible=_draw_ground
	if DisplayServer.get_name() != "headless":
		var ridge := _ridge(data.verts, [LOD0_DIVS,LOD1_DIVS,LOD2_DIVS][lod])
		if ridge and not entry.has("ridge"):
			entry.ridge = OccluderInstance3D.new()
			entry.root.add_child(entry.ridge)
		if entry.has("ridge"): entry.ridge.occluder = ridge
		_clear_meadow(entry)
		entry["patches"] = data.get("patches",{})
		var focus := _collect_visual_focus()
		_sync_meadow(entry,focus,_chunk_center(key).distance_to(focus))
	entry["lod"] = lod
	entry["last_used"] = _frame_counter
	_last_build_ms = float(Time.get_ticks_usec() - t0) / 1000.0

# ------------------------------------------------------------------------------
# ASYNC FOLIAGE GENERATION (MultiMeshInstance3D, bounded LRU cache)
# ------------------------------------------------------------------------------
func _queue_foliage_region(key: Vector2i) -> void:
	_mutex.lock()
	if _shutting_down or _inflight_fol.has(key):
		_mutex.unlock()
		return
	_inflight_fol[key] = true
	var tid := WorkerThreadPool.add_task(_worker_build_foliage.bind(key))
	_active_task_ids.append(tid)
	_mutex.unlock()

func _worker_build_foliage(key: Vector2i) -> void:
	var data := _scatter(key)
	# Filter cover on the worker. Never touch scene nodes or profile state here.
	data.cover=_select_cover(data)
	if DisplayServer.get_name()!="headless":
		data.textures = _grove.warm_region(data)
	_mutex.lock()
	if not _shutting_down:
		_ready_fol.append(data)
	_mutex.unlock()

var _stands:Resource=load("res://assets/dev611/stands.res") if ResourceLoader.exists("res://assets/dev611/stands.res") else null

const Forest613=preload("res://scenes/world/forest613.gd")
const Forest617=preload("res://scenes/world/forest617.gd")
const Forest615=preload("res://scenes/world/forest615.gd")

func _partition_stands(data: Dictionary, key: Vector2i, from_cache: bool) -> Dictionary:
	var index := key.x * 15 + key.y
	var flags: PackedByteArray = Forest615.FIXED[index].hex_decode()
	var retained: PackedByteArray = Forest617.KEEP[index].hex_decode()
	var n:=0
	for group in ["pines","broads"]:
		var near:Array[Transform3D]=[]
		var fixed:Array[Transform3D]=[]
		for t:Transform3D in data[group]:
			var ordinal := n
			n += 1
			if from_cache:
				if (ordinal >> 3) >= retained.size() or (retained[ordinal >> 3] & (1 << (ordinal % 8))) == 0:
					continue
			elif absi(hash(t.origin)) % 100 >= 40 or absi(hash(t.origin)) % 9 < canopy(t.origin):
				continue
			if WorldData.on_trail(t.origin.x,t.origin.z,.85): continue
			var size:=t.basis.y.length()
			var target:=clampf(size*1.4, .49, 25./(9.6 if group=="pines" else 8.4))
			t.basis=t.basis.scaled(Vector3.ONE*target/maxf(size,.001))
			var is_near_candidate := not ((ordinal >> 3) < flags.size() and (flags[ordinal >> 3] & (1 << (ordinal % 8))) != 0)
			if not from_cache:
				is_near_candidate = maxf(absf(t.origin.x),absf(t.origin.z)) < 1450.
			if is_near_candidate:
				near.append(t)
			else:
				fixed.append(t)
		data[group]=near
		data[group+"_fixed"]=fixed
	return data

func _scatter(key: Vector2i, include_cover:=true) -> Dictionary:
	if _stands:
		var name_key:="cell_%d_%d"%[key.x,key.y]
		if _stands.has_meta(name_key):
			var data:Dictionary=bytes_to_var(_stands.get_meta(name_key))
			if not include_cover: data.erase("cover")
			return _partition_stands(data, key, true)
	return _partition_stands(_generate_scatter(key, include_cover), key, false)

func _generate_scatter(key:Vector2i,include_cover:=true) -> Dictionary:
	var min_x := -WorldData.HALF_SIZE + float(key.x) * WorldData.CHUNK_SIZE
	var min_z := -WorldData.HALF_SIZE + float(key.y) * WorldData.CHUNK_SIZE
	var rng := RandomNumberGenerator.new()
	rng.seed = WorldData.WORLD_SEED + key.x * 73856093 + key.y * 19349663

	var pines: Array[Transform3D] = []
	var broads: Array[Transform3D] = []
	var rocks: Array[Transform3D] = []
	var cacti: Array[Transform3D] = []

	for _i in 244:
		var x := rng.randf_range(min_x + 4.0, min_x + WorldData.CHUNK_SIZE - 4.0)
		var z := rng.randf_range(min_z + 4.0, min_z + WorldData.CHUNK_SIZE - 4.0)
		if (absf(x-460)<8 and z>710 and z<840):
			continue
		if WorldData.is_in_build_hub(x, z, 28.0) or WorldData.is_in_industrial_zone(x, z, 20.0):
			continue
		var rinfo := WorldData._get_road_info_raw(x, z)
		if rinfo.x < rinfo.y * 0.9 + 5.0:
			continue
		var y := WorldData._get_height_with_road(x, z, rinfo)
		if y < WorldData.WATER_LEVEL + 1.2 or y > 72.0:
			continue

		var w := WorldData._get_biome_weights_with_road(x, z, rinfo.x, rinfo.y, rinfo.z > 0.5)
		var s := rng.randf_range(0.8, 1.55)
		var rot := rng.randf() * TAU
		var base_t := Transform3D(Basis(Vector3.UP, rot).scaled(Vector3(s, s * rng.randf_range(0.9, 1.25), s)), Vector3(x, y, z))

		if w.y > 0.48:
			if rng.randf() < 0.42:
				cacti.append(base_t.translated_local(Vector3(0.0, 1.5, 0.0)))
			elif rng.randf() < 0.45:
				rocks.append(base_t.scaled_local(Vector3(rng.randf_range(1.1, 2.2), rng.randf_range(0.7, 1.6), rng.randf_range(1.0, 2.0))))
		elif w.z > 0.45:
			if rng.randf() < 0.55:
				rocks.append(base_t.scaled_local(Vector3(rng.randf_range(1.0, 2.4), rng.randf_range(0.8, 1.8), rng.randf_range(1.0, 2.1))))
		elif rng.randf() < .09:
			rocks.append(base_t)

	# One jittered lattice across all regions. Sparse meadows, dense eastern stands,
	# and narrow bands of saplings down to ~2 m between adjacent trunks.
	for iz in 64:
		for ix in 64:
			var x := min_x + (ix + rng.randf_range(.31,.69))*3.125
			var z := min_z + (iz + rng.randf_range(.31,.69))*3.125
			var patch := .49*sin(x*.022+z*.009)+.34*cos(z*.031-x*.007)+.17*sin(x*.074-z*.051)
			var east := WorldData._forest_factor(x,z)
			var woodland := smoothstep(.27,.94,patch+.66*east)
			var density := .004 + .27*woodland + .67*smoothstep(.91,1.32,patch+.66*east)
			if z < -620.: density = maxf(density,.065+.06*patch)
			if rng.randf() > density: continue
			if WorldData.is_in_build_hub(x,z,28.) or WorldData.is_in_industrial_zone(x,z,20.): continue
			if absf(x-460.) < 10. and z>710. and z<840.: continue
			var road := WorldData._get_road_info_raw(x,z)
			if road.x < road.y*.9+5.: continue
			var h := WorldData._get_height_with_road(x,z,road)
			if h < WorldData.WATER_LEVEL+1.2 or h>146.: continue
			var w := WorldData._get_biome_weights_with_road(x,z,road.x,road.y,road.z>.5)
			if w.y>.4 or w.w>.4 or (w.z>.48 and h<70.): continue
			if h>70. and (rng.randf()>1.-smoothstep(111.,146.,h) or absf(WorldData.get_height(x+1.,z)-h)>.68 or absf(WorldData.get_height(x,z+1.)-h)>.68): continue
			var scale_y := rng.randf_range(.43,.78) if rng.randf()<.21 else rng.randf_range(.91,1.92)
			var width := scale_y*rng.randf_range(.79,1.13)
			var basis := Basis(Vector3.UP,rng.randf()*TAU).scaled(Vector3(width,scale_y,width))
			var t := Transform3D(basis,Vector3(x,h-.09,z))
			if h>70. or rng.randf()<.19+.44*east+.23*woodland: pines.append(t)
			else: broads.append(t)

	if not include_cover:
		return {"key":key,"pines":pines,"broads":broads,"rocks":rocks,"cacti":cacti}
	var cover:Array[Transform3D]=[]
	var trees := pines+broads
	for i in 2:
		for j in range(0,trees.size(),maxi(1,ceili(trees.size()/180.))):
			var tr:Transform3D=trees[j]
			if tr.origin.y>76.: continue
			var p:=tr.origin+Vector3.RIGHT.rotated(Vector3.UP,float(i)*2.4)*(.95+.25*i)
			p.y=WorldData.get_height(p.x,p.z)-.04
			cover.append(Transform3D(Basis(Vector3.UP,float(i)),p))
	return {"cover":cover,"key": key, "pines": pines, "broads": broads, "rocks": rocks, "cacti": cacti}

# Only build fine cells where the camera could see a full tree. Use the
# nearest edge, not just the center, to keep diagonal approaches consistent.
func _region_distance(key:Vector2i,focus:Vector2) -> float:
	var gap:=(_chunk_center(key)-focus).abs()-Vector2.ONE*(WorldData.CHUNK_SIZE*.5)
	return gap.max(Vector2.ZERO).length()

func _apply_foliage_data(data: Dictionary) -> void:
	var key: Vector2i = data["key"]
	if _foliage_regions.has(key) or _empty_foliage_regions.has(key):
		return
	var pines: Array = data["pines"]
	var broads: Array = data["broads"]
	var rocks: Array = data["rocks"]
	var cacti: Array = data["cacti"]
	if not _scatters.has(key):
		_scatters[key]={"pines":pines,"broads":broads,"rocks":rocks,"cacti":cacti}
	if data.pines_fixed.is_empty() and data.broads_fixed.is_empty() and pines.is_empty() and broads.is_empty() and rocks.is_empty() and cacti.is_empty():
		_empty_foliage_regions[key] = true
		return

	var focus:=_collect_visual_focus()
	var far := minf(_region_distance(key,focus+_ahead),_region_distance(key,focus))>_grove.card_distance()+52.
	var region_node := Node3D.new()
	region_node.visible = show_trees
	region_node.name = "Fol_%d_%d" % [key.x, key.y]
	_foliage_root.add_child(region_node)

	if DisplayServer.get_name() != "headless":
		_grove.fixed_cards(region_node,data.pines_fixed,"pine",_foliage_distance)
		_grove.fixed_cards(region_node,data.broads_fixed,"broad",_foliage_distance)
		_grove.place(region_node,rocks,"rock",_foliage_distance)
		_grove.place(region_node, cacti, "cactus", _foliage_distance)

	var entry := {"tier":_grove.tier,"distance":_foliage_distance,"node":region_node,"last_used":_frame_counter,"far":far,"data":data}
	_foliage_regions[key] = entry
	if DisplayServer.get_name() != "headless": _switch_trees(entry,far)

func _step_tree_build(start: int) -> void:
	var key: Vector2i = _tree_builds.keys()[0]
	var build: Dictionary = _tree_builds[key]
	if not _foliage_regions.has(key) or not is_instance_valid(build.owner) or _foliage_regions[key].node != build.owner:
		_tree_builds.erase(key)
		return
	var entry: Dictionary = _foliage_regions[key]
	if entry.tier != _grove.tier or entry.distance != _foliage_distance:
		build.layer.queue_free()
		_tree_builds.erase(key)
		return
	for i in 4:
		if build.jobs.is_empty(): break
		var job: Array = build.jobs.pop_back()
		_grove.place(build.layer,job[1],job[0],entry.distance)
		if Time.get_ticks_usec()-start >= 850: break
	if build.jobs.is_empty():
		entry.models = build.layer
		_tree_builds.erase(key)
		_switch_trees(entry,entry.far)

func _switch_trees(entry:Dictionary,far:bool)->void:
	# Retain both representations only for visited regions, until region eviction.
	var cards:=far or not _allow_3d
	var slot:="billboards" if cards else "models"
	if not cards and not entry.has(slot):
		var key: Vector2i = entry.data.key
		if not _tree_builds.has(key) or _tree_builds[key].owner != entry.node:
			# Cells use the same 40 m boundaries and ordering as Grove.place.
			var groups := {}
			for kind in ["pine","broad"]:
				for t:Transform3D in entry.data["pines" if kind=="pine" else "broads"]:
					var cell := Vector3i(floori(t.origin.x/40.),floori(t.origin.z/40.),int(kind=="pine"))
					if not groups.has(cell): groups[cell] = [kind,[]]
					groups[cell][1].append(t)
			var layer := Node3D.new()
			layer.visible = false
			entry.node.add_child(layer)
			_tree_builds[key] = {"owner":entry.node,"layer":layer,"jobs":groups.values()}
		# Keep the cheap representation visible until the last cell is complete.
		cards = true
		slot = "billboards"
	if not entry.has(slot):
		var next:=Node3D.new()
		var data:Dictionary=entry.data
		_grove.place(next,data.pines,"pine",_foliage_distance,cards)
		_grove.place(next,data.broads,"broad",_foliage_distance,cards)
		entry.node.add_child(next)
		entry[slot]=next
	if entry.has("dynamic_trees"): entry.dynamic_trees.visible=false
	entry.dynamic_trees=entry[slot]
	entry.dynamic_trees.visible=true
	if not far and not entry.has("dressed"):
		_dress(entry.node,entry.data)
		entry.dressed=true
	if entry.node.has_node("Understory"): entry.node.get_node("Understory").visible=show_grass and not far
	entry.far=far
	entry.cards_only=cards

# ------------------------------------------------------------------------------
# WATER, INDUSTRIAL ZONE, AND CLOUDS (Preserved & shared materials)
# ------------------------------------------------------------------------------
func _build_water_surface() -> void:
	var st := SurfaceTool.new()
	st.begin(Mesh.PRIMITIVE_TRIANGLES)

	const STEP := 24.0
	# Cache shared shore samples. Each grid point is evaluated exactly once.
	const ROW:=103
	var heights:=PackedFloat64Array()
	heights.resize(ROW*28)
	for x in 28:
		for z in ROW:
			heights[x*ROW+z]=WorldData.get_height(120.+STEP*x,-1080.+STEP*z)
	for x in 27:
		var gx:=120.+STEP*x
		for z in ROW-1:
			var gz:=-1080.+STEP*z
			var i:=x*ROW+z
			var h00:=heights[i]
			var h10:=heights[i+ROW]
			var h11:=heights[i+ROW+1]
			var h01:=heights[i+1]
			if minf(minf(h00, h10), minf(h11, h01)) < WorldData.WATER_LEVEL + 0.8:
				var s00 := clampf(1.0 - (WorldData.WATER_LEVEL - h00) / 5.5, 0.0, 1.0)
				var s10 := clampf(1.0 - (WorldData.WATER_LEVEL - h10) / 5.5, 0.0, 1.0)
				var s11 := clampf(1.0 - (WorldData.WATER_LEVEL - h11) / 5.5, 0.0, 1.0)
				var s01 := clampf(1.0 - (WorldData.WATER_LEVEL - h01) / 5.5, 0.0, 1.0)
				var wy := WorldData.WATER_LEVEL
				st.set_color(Color(s00, 0, 0)); st.add_vertex(Vector3(gx, wy, gz))
				st.set_color(Color(s10, 0, 0)); st.add_vertex(Vector3(gx + STEP, wy, gz))
				st.set_color(Color(s11, 0, 0)); st.add_vertex(Vector3(gx + STEP, wy, gz + STEP))

				st.set_color(Color(s00, 0, 0)); st.add_vertex(Vector3(gx, wy, gz))
				st.set_color(Color(s11, 0, 0)); st.add_vertex(Vector3(gx + STEP, wy, gz + STEP))
				st.set_color(Color(s01, 0, 0)); st.add_vertex(Vector3(gx, wy, gz + STEP))


	st.generate_normals()
	var water_mi := MeshInstance3D.new()
	water_mi.name = "WaterSurface"
	water_mi.mesh = st.commit()
	water_mi.material_override = _water_mat
	water_mi.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(water_mi)

func _add_static_box(parent: Node3D, node_name: String, pos: Vector3, size: Vector3, mat: Material, with_col: bool = true) -> void:
	var bm := BoxMesh.new()
	bm.size = size
	var mi := MeshInstance3D.new()
	mi.name = node_name
	mi.mesh = bm
	mi.material_override = mat
	mi.position = pos
	parent.add_child(mi)
	if with_col and size.y>4. and minf(size.x,size.z)>4.:
		var blocker:=OccluderInstance3D.new()
		var box:=BoxOccluder3D.new()
		box.size=size-Vector3.ONE*.3
		blocker.occluder=box
		blocker.position=pos
		parent.add_child(blocker)
	if with_col:
		var col := CollisionShape3D.new()
		var bs := BoxShape3D.new()
		bs.size = size
		col.shape = bs
		col.position = pos
		parent.add_child(col)

func _build_industrial_zone() -> void:
	var ind := StaticBody3D.new()
	ind.name = "IndustrialZone"
	ind.position = Vector3(WorldData.INDUSTRIAL_CENTER.x, WorldData.INDUSTRIAL_HEIGHT, WorldData.INDUSTRIAL_CENTER.y)
	ind.physics_material_override = _phys_mats[WorldData.SurfaceType.CONCRETE]
	add_child(ind)

	_add_static_box(ind, "WarehouseA", Vector3(-62, 6, -52), Vector3(44, 12, 26), _ind_wall_mat)
	_add_static_box(ind, "WarehouseARoof", Vector3(-62, 12.6, -52), Vector3(46, 1.2, 28), _ind_roof_mat, false)

	_add_static_box(ind, "HangarLeftWall", Vector3(42, 6.5, -66), Vector3(2.0, 13.0, 32.0), _ind_wall_mat)
	_add_static_box(ind, "HangarRightWall", Vector3(82, 6.5, -66), Vector3(2.0, 13.0, 32.0), _ind_wall_mat)
	_add_static_box(ind, "HangarRoof", Vector3(62, 13.5, -66), Vector3(44.0, 1.4, 34.0), _ind_roof_mat, false)

	_add_static_box(ind, "LoadingDock", Vector3(-55, 1.0, 28), Vector3(46, 2.0, 16), _ind_concrete_mat)

	for lx in [-18.0, 18.0]:
		for lz in [-10.0, 10.0]:
			_add_static_box(ind, "CraneLeg", Vector3(lx - 26.0, 10.0, 68.0 + lz), Vector3(1.6, 20.0, 1.6), _ind_steel_mat)
	_add_static_box(ind, "CraneBeamFront", Vector3(-26, 20.5, 58.0), Vector3(40.0, 2.0, 1.8), _ind_steel_mat, false)
	_add_static_box(ind, "CraneBeamBack", Vector3(-26, 20.5, 78.0), Vector3(40.0, 2.0, 1.8), _ind_steel_mat, false)

	_add_static_box(ind, "MachineryPad", Vector3(0, -0.05, 0), Vector3(240, 0.2, 210), _ind_concrete_mat, false)

func _build_clouds() -> void:
	var cloud_mesh := SphereMesh.new()
	cloud_mesh.radius = 22.0
	cloud_mesh.height = 10.0
	cloud_mesh.radial_segments = 8
	cloud_mesh.rings = 4
	var cloud_mat := StandardMaterial3D.new()
	cloud_mat.albedo_color = Color(0.97, 0.98, 1.0, 0.72)
	cloud_mat.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
	cloud_mat.shading_mode = BaseMaterial3D.SHADING_MODE_UNSHADED
	cloud_mesh.material = cloud_mat

	var mm := MultiMesh.new()
	mm.transform_format = MultiMesh.TRANSFORM_3D
	mm.mesh = cloud_mesh
	mm.instance_count = 36
	var rng := RandomNumberGenerator.new()
	rng.seed = WorldData.WORLD_SEED + 77
	for i in 36:
		var pos := Vector3(rng.randf_range(-1300.0, 1300.0), rng.randf_range(210.0, 275.0), rng.randf_range(-1300.0, 1300.0))
		var sc := Vector3(rng.randf_range(1.6, 3.8), rng.randf_range(0.65, 1.1), rng.randf_range(1.4, 3.0))
		mm.set_instance_transform(i, Transform3D(Basis.IDENTITY.scaled(sc), pos))

	_clouds_node = MultiMeshInstance3D.new()
	_clouds_node.name = "HighAltitudeClouds"
	_clouds_node.multimesh = mm
	_clouds_node.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
	add_child(_clouds_node)

# Shared visual landmarks and server collision shapes use one seeded layout.
var _scatters := {}
var _stone_hulls := {}
var _shape_cache := {}
# Eviction drops only the cache reference, never an active collider.
func _rock_shape(tr:Transform3D)->ConvexPolygonShape3D:
	if _shape_cache.has(tr): return _shape_cache[tr]
	var id := _grove.variant_of(tr,"rock")
	if not _stone_hulls.has(id):
		var mesh := _grove.MODELS.get_meta(id) as ArrayMesh
		_stone_hulls[id] = mesh.create_convex_shape(true,true).points
	var stone := ConvexPolygonShape3D.new()
	stone.points = Transform3D(tr.basis,Vector3.ZERO)*(_stone_hulls[id] as PackedVector3Array)
	if _shape_cache.size()>=512: _shape_cache.erase(_shape_cache.keys()[0])
	_shape_cache[tr]=stone
	return stone

var _ultra := false
var _grove := preload("res://scenes/world/grove.gd").new()
var _detail: NoiseTexture2D
var _regular_cap := 85

func _attach_props(tile: Node3D, key: Vector2i) -> void:
	var region := Vector2i(key.x >> 2, key.y >> 2)
	if not _scatters.has(region):
		var local:=_scatter(region,false)
		_scatters[region]={"pines":local.pines,"broads":local.broads,"rocks":local.rocks,"cacti":local.cacti}
	var source:Dictionary = _scatters[region]
	if not source.has("tiles"):
		var tiles:Dictionary={}
		for group in ["pines","broads","rocks","cacti"]:
			for tr:Transform3D in source[group]:
				var tk:=_world_to_phys_tile(tr.origin.x,tr.origin.z)
				if not tiles.has(tk): tiles[tk]={"pines":[],"broads":[],"rocks":[],"cacti":[]}
				tiles[tk][group].append(tr)
		source.tiles=tiles
	if not source.tiles.has(key): return
	var data:Dictionary=source.tiles[key]
	var body: StaticBody3D
	for kind in ["pines","broads","rocks","cacti"]:
		for tr: Transform3D in data[kind]:
			if not body:
				body = StaticBody3D.new()
				body.name = "Landmarks"
				tile.add_child(body)
			var col := CollisionShape3D.new()
			var lift := 0.0
			if kind == "rocks":
				col.shape = _rock_shape(tr)
				lift = -.33
			else:
				var trunk := CylinderShape3D.new()
				trunk.radius = (.29 if kind=="cacti" else .36 if kind=="pines" else .42)*tr.basis.x.length()
				trunk.height = (3.2 if kind=="cacti" else 3.4 if kind=="pines" else 3.6)*tr.basis.y.length()
				if kind == "cacti":
					var barrel := _grove.variant_of(tr, "cactus") == "Barrel"
					trunk.height = (1.0 if barrel else 3.2) * tr.basis.y.length()
					trunk.radius = (.42 if barrel else .25) * tr.basis.x.length()
				col.shape = trunk
				lift = 1.65 if kind=="pines" else 1.75 if kind=="broads" else trunk.height / (2. * tr.basis.y.length()) - 1.5
			col.position = tr.origin + tr.basis.y*lift - tile.position
			body.add_child(col)

var show_grass := true
var show_trees := true
var _allow_3d:=true
var _draw_ground:=true
var _patch_cache:Dictionary={}
var _patch_lock:=Mutex.new()

# Worker threads publish immutable transforms. FIFO cap bounds retained memory
# across map traversal and quality changes. Never share scene nodes with workers.
func _cached_meadow(key:Vector2i, grid:PackedVector3Array, mask:PackedByteArray, row:int) -> Dictionary:
	_patch_lock.lock()
	var hit = _patch_cache.get(key)
	_patch_lock.unlock()
	if hit != null: return hit
	var patches := _meadow(key,grid,mask,row)
	_patch_lock.lock()
	if _patch_cache.size()>=12: _patch_cache.erase(_patch_cache.keys()[0])
	_patch_cache[key]=patches
	_patch_lock.unlock()
	return patches

func _clear_meadow(entry:Dictionary) -> void:
	if entry.has("grass"):
		entry.grass.queue_free()
		entry.erase("grass")
		entry.erase("cells")

func _sync_meadow(entry:Dictionary,focus:Vector2,dist:float) -> void:
	if entry.patches.is_empty(): return
	if dist > _grove.reach()+190.:
		_clear_meadow(entry)
		return
	if not show_grass or dist>_grove.reach()+145.: return
	if not entry.has("grass"):
		entry.grass=Node3D.new()
		entry.grass.visible=show_grass
		entry.root.add_child(entry.grass)
		entry.cells={}
	var projected:=focus+_ahead
	for key in entry.patches:
		if entry.cells.has(key): continue
		var items:Array=entry.patches[key]
		var pos:Vector3=items[0].origin
		# Map origin -1500 lies half a cell away from a multiple of 40.
		var center:=Vector2(roundf(pos.x/40.)*40.,roundf(pos.z/40.)*40.)
		if minf(center.distance_to(focus),center.distance_to(projected))>_grove.reach()+45.: continue
		entry.cells[key]=null
		var task:Array=[entry.grass.get_instance_id(),entry.cells,key,items]
		if center.distance_squared_to(focus)<8100.: _pending_grass.push_front(task)
		else: _pending_grass.append(task)

func set_visual_probe(kind:String,active:bool) -> void:
	if kind=="terrain":
		_draw_ground=active
		for entry in _vis_chunks.values(): entry.mesh_node.visible=active
	elif kind=="water":
		var water:=get_node_or_null("WaterSurface") as Node3D
		if water: water.visible=active
	elif kind=="shade":
		if _terrain_mat: _terrain_mat.set_shader_parameter("canopy_shade",active)
	elif kind=="grass":
		_scan_again=true
		show_grass=active
		for entry in _vis_chunks.values():
			if entry.has("grass"): entry.grass.visible=active
		for entry in _foliage_regions.values():
			if entry.node.has_node("Understory"): entry.node.get_node("Understory").visible=active and not entry.far
	elif kind=="lod":
		_allow_3d=active
		for k in _foliage_regions:
			if not _foliage_regions[k].far: _pending_regions[k]=true
	elif kind=="trees":
		show_trees=active
		for entry in _foliage_regions.values(): entry.node.visible=active

func _select_cover(data:Dictionary)->Array:
	var tufts:Array=[]
	for tr:Transform3D in data.get("cover",[]):
		var shade:=canopy(tr.origin)
		if shade>=6 or WorldData.on_trail(tr.origin.x,tr.origin.z,.5): continue
		if shade>=2 and shade<=6 and absi(hash(tr.origin))%4==0:
			tr.basis=tr.basis.scaled(Vector3(2.25,2.5,2.25))
		tufts.append(tr)
		if tufts.size()>=80: break
	return tufts

func _dress(region: Node3D, data: Dictionary) -> void:
	var count:int=[0,32,54,80][_grove.tier]
	if count==0: return
	var tufts:Array=data.get("cover",[]).slice(0,count)
	if not tufts.is_empty():
		var cover:=Node3D.new()
		cover.name="Understory"
		cover.visible=show_grass
		region.add_child(cover)
		_grove.place(cover,tufts,"cover",_foliage_distance)

# No per-tick particle nodes. Recycle up to eight brief tire trails.
var _sprays: Array[GPUParticles3D] = []
var _spray_index := 0
func _spray(rb: RigidBody3D, p: Vector3) -> void:
	if rb.sleeping or rb.freeze or not rb.has_meta("tire_radius") or rb.linear_velocity.length_squared()<16:
		return
	var cam := get_viewport().get_camera_3d()
	if not cam or cam.global_position.distance_squared_to(rb.global_position)>1600.0:
		return
	var ground := WorldData.get_height(p.x,p.z)
	var wet := ground<WorldData.WATER_LEVEL
	var base := WorldData.WATER_LEVEL if wet else ground
	if absf(p.y-float(rb.get_meta("tire_radius"))-base)>.32:
		return
	var surface := WorldData.get_surface_type(p.x,p.z)
	if not wet and surface in [2,3,4,6]: _imprint(rb,p,ground)
	if not wet and surface<2:
		return
	if _sprays.size()<8:
		var plume := GPUParticles3D.new()
		plume.emitting = false
		plume.amount = 7
		plume.lifetime = .36
		plume.one_shot = true
		plume.explosiveness = .85
		plume.cast_shadow = GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		var mat := ParticleProcessMaterial.new()
		mat.direction = Vector3.UP
		mat.spread = 52
		mat.initial_velocity_min = .8
		mat.initial_velocity_max = 2.2
		mat.gravity = Vector3.DOWN*5
		mat.scale_min = .4
		mat.scale_max = 1.5
		plume.process_material = mat
		var quad := QuadMesh.new()
		quad.size = Vector2(.13,.13)
		var paint := StandardMaterial3D.new()
		paint.billboard_mode = BaseMaterial3D.BILLBOARD_ENABLED
		paint.transparency = BaseMaterial3D.TRANSPARENCY_ALPHA
		paint.vertex_color_use_as_albedo = true
		quad.material = paint
		plume.draw_pass_1 = quad
		add_child(plume)
		_sprays.append(plume)
	var fx := _sprays[_spray_index%_sprays.size()]
	_spray_index = (_spray_index+1)%8
	if fx.emitting:
		return
	fx.position = Vector3(p.x,base+.08,p.z)
	var pm := fx.process_material as ParticleProcessMaterial
	if wet:
		pm.color = Color(.64,.86,1,.6)
	elif surface == WorldData.SurfaceType.SNOW:
		pm.color = Color(.94,.96,1.,.55)
	elif _tire_material(surface, p.x) == 9:
		pm.color = Color(.29,.18,.11,.64)
	else:
		pm.color = Color(.69,.49,.26,.33)
	fx.restart()

# Ring buffer of tyre imprints. One draw, no per-track scene nodes.
var _tracks:MultiMesh
var _last_mark:Dictionary={}
var _slot:=0
func _imprint(body:RigidBody3D,p:Vector3,h:float) -> void:
	var id:=body.get_instance_id()
	var here:=Vector3(p.x,h+.038,p.z)
	var prev:Vector3=_last_mark.get(id,here)
	if _last_mark.size()>96: _last_mark.clear()
	_last_mark[id]=here
	var step:=here-prev
	if step.x*step.x+step.z*step.z<.05 or step.length_squared()>25. or absf(step.y)>.48: return
	if not _tracks:
		_tracks=MultiMesh.new()
		_tracks.transform_format=MultiMesh.TRANSFORM_3D
		var strip:=PlaneMesh.new()
		strip.size=Vector2(.19,1.)
		var paint:=StandardMaterial3D.new()
		paint.albedo_color=Color(.095,.068,.04,.38)
		paint.transparency=BaseMaterial3D.TRANSPARENCY_ALPHA
		strip.material=paint
		_tracks.mesh=strip
		_tracks.instance_count=160
		_tracks.visible_instance_count=0
		var batch:=MultiMeshInstance3D.new()
		batch.multimesh=_tracks
		batch.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(batch)
	var axes:=Basis.looking_at(step.normalized(),Vector3.UP).scaled_local(Vector3(1,1,step.length()+.015))
	_tracks.set_instance_transform(_slot,Transform3D(axes,(prev+here)*.5))
	_slot=(_slot+1)%160
	if _tracks.visible_instance_count<160: _tracks.visible_instance_count+=1
