class_name WorldGraphicsController
extends Node

## Rev2: Synchronizes visual-only graphics profile parameters (Low / Medium / High / Ultra)
## with the OpenWorld visual chunk manager, terrain/water shader quality, clouds, fog,
## and directional shadows. NEVER modifies physics ticks or 1.0m physics tile loading.

@export var open_world_path: NodePath = NodePath("..")

var _open_world: Node = null
var _world_env: WorldEnvironment = null
var _sun_light: DirectionalLight3D = null
var _last_profile: int = -1

# 0 = Low, 1 = Medium, 2 = High, 3 = Ultra
const VIEW_DISTANCES := [560.0, 920.0, 1400.0, 1900.0]
const LOD0_DISTANCES := [200.0, 320.0, 460.0, 620.0]
const LOD1_DISTANCES := [380.0, 620.0, 920.0, 1260.0]
const FOLIAGE_DISTANCES := [160.0, 280.0, 420.0, 600.0]
const WATER_QUALITY := [0.15, 0.45, 0.80, 1.0]
const TERRAIN_QUALITY := [0.0, 0.45, 0.85, 1.0]
const FOG_DENSITIES := [0.00055, 0.00042, 0.00032, 0.00024]
const SHADOW_DISTANCES := [48.0, 72.0, 115.0, 180.0]

func _ready() -> void:
	_open_world = get_node_or_null(open_world_path)
	var root := get_tree().root
	if root:
		_world_env = root.find_child("Sky", true, false) as WorldEnvironment
		_sun_light = root.find_child("SunLight", true, false) as DirectionalLight3D
	call_deferred("_initial_profile")

func _initial_profile() -> void:
	if _last_profile < 0:
		apply_profile(1)

func apply_profile(profile_index: int) -> void:
	var idx := clampi(profile_index, 0, 3)
	if idx == _last_profile:
		return
	_last_profile = idx

	if _open_world and _open_world.has_method("apply_graphics_profile"):
		_open_world.call(
			"apply_graphics_profile",
			VIEW_DISTANCES[idx],
			LOD0_DISTANCES[idx],
			LOD1_DISTANCES[idx],
			FOLIAGE_DISTANCES[idx],
			WATER_QUALITY[idx],
			TERRAIN_QUALITY[idx],
			idx >= 1
		)

	if _world_env and _world_env.environment:
		var env := _world_env.environment
		env.tonemap_mode = Environment.TONE_MAPPER_ACES if idx >= 2 else Environment.TONE_MAPPER_LINEAR
		env.tonemap_white = 4.0 if idx >= 2 else 1.0
		env.fog_enabled = true
		env.fog_density = FOG_DENSITIES[idx]
		env.fog_aerial_perspective = 0.25 if idx == 0 else (0.45 if idx == 1 else 0.65)
		env.fog_sky_affect = 0.35

	if DisplayServer.get_name() != "headless":
		RenderingServer.directional_shadow_atlas_set_size([1024,1024,2048,4096][idx],true)
		RenderingServer.directional_soft_shadow_filter_set_quality(RenderingServer.SHADOW_QUALITY_SOFT_LOW if idx==3 else RenderingServer.SHADOW_QUALITY_HARD)
	if _sun_light:
		_sun_light.shadow_blur = 1.3 if idx==3 else 1.0
		_sun_light.directional_shadow_max_distance = SHADOW_DISTANCES[idx]
		_sun_light.directional_shadow_mode = (
			DirectionalLight3D.SHADOW_ORTHOGONAL if idx <= 1 else DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS if idx==2 else DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS
		)
