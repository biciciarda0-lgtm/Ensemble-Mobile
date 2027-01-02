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
const LOD0_DISTANCES := [200.0, 240.0, 325.0, 410.0]
const LOD1_DISTANCES := [360.0, 510.0, 740.0, 980.0]
const FOLIAGE_DISTANCES := [160.0, 280.0, 420.0, 600.0]
const WATER_QUALITY := [0.15, 0.45, 0.80, 1.0]
const TERRAIN_QUALITY := [0.0, 0.45, 0.85, 1.0]
const FOG_DENSITIES := [0.00055, 0.00042, 0.00032, 0.00024]
const SHADOW_DISTANCES := [48.0, 72.0, 100.0, 140.0]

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
		if DisplayServer.get_name() != "headless" and env.sky and not env.sky.sky_material is PanoramaSkyMaterial:
			var panorama := PanoramaSkyMaterial.new()
			panorama.panorama = load("res://assets/dev64/noon.hdr")
			panorama.energy_multiplier = .8
			env.sky.sky_material = panorama
			env.reflected_light_source = Environment.REFLECTION_SOURCE_SKY
		env.tonemap_mode = Environment.TONE_MAPPER_ACES if idx >= 2 else Environment.TONE_MAPPER_LINEAR
		env.tonemap_white = 4.0 if idx >= 2 else 1.0
		env.fog_enabled = true
		if not _captured: env.fog_density = FOG_DENSITIES[idx]
		env.fog_aerial_perspective = 0.25 if idx == 0 else (0.45 if idx == 1 else 0.65)
		env.fog_sky_affect = 0.35

	if DisplayServer.get_name() != "headless":
		RenderingServer.directional_shadow_atlas_set_size([1024,1024,2048,4096][idx],true)
		RenderingServer.directional_soft_shadow_filter_set_quality(RenderingServer.SHADOW_QUALITY_SOFT_LOW if idx==3 else RenderingServer.SHADOW_QUALITY_HARD)
	if _sun_light:
		_sun_light.directional_shadow_blend_splits=true
		_sun_light.shadow_normal_bias = .48
		_sun_light.shadow_bias = .018
		_sun_light.shadow_blur = 1.3 if idx==3 else 1.0
		_sun_light.directional_shadow_max_distance = SHADOW_DISTANCES[idx]
		_sun_light.directional_shadow_mode = (
			DirectionalLight3D.SHADOW_ORTHOGONAL if idx <= 1 else (DirectionalLight3D.SHADOW_PARALLEL_4_SPLITS if idx==3 else DirectionalLight3D.SHADOW_PARALLEL_2_SPLITS)
		)

var _daylight:=-1.
var _clock:=0.
var _weather_step:=0.
var _weather_elapsed := 0.
var _twilight_bias := 0.
var _captured:=false
var _base_light:=1.
var _base_rotation:Vector3
var _under:=false
var _rain:GPUParticles3D
func _process(delta:float) -> void:
	if not _world_env or not _world_env.environment or not _open_world is Node3D: return
	var cam:=get_viewport().get_camera_3d()
	if not cam: return
	_clock+=delta
	var at:=(_open_world as Node3D).to_local(cam.global_position)
	var submerged:=at.y < WorldData.WATER_LEVEL and at.x>=120 and at.x<=780 and at.z>=-1080 and at.z<=1384
	_weather_elapsed += delta
	_weather_step-=delta
	if _weather_step>0 and submerged==_under: return
	_weather_step=.1
	var elapsed := minf(_weather_elapsed,.25)
	_weather_elapsed = 0.
	if submerged!=_under: _submerge(submerged)
	if DisplayServer.get_name()!="headless":
		var dist:=Vector2(at.x,at.z).distance_to(WorldData.INDUSTRIAL_CENTER)
		var vp:=get_viewport()
		var want:=_last_profile >= 3 or (_last_profile == 2 and dist < (265. if vp.use_occlusion_culling else 195.))
		if vp.use_occlusion_culling!=want: vp.use_occlusion_culling=want
	_under=submerged
	if submerged and _bubbles: _bubbles.global_position=cam.global_position+Vector3.DOWN*1.5
	var env:=_world_env.environment
	if not _captured:
		if _sun_light:
			_base_light=_sun_light.light_energy
			_base_rotation=_sun_light.rotation_degrees
		_captured=true
	var hour:=int(Engine.get_meta("formnix_day",0))
	var light:=smoothstep(-.28,.36,cos(_clock*TAU/1440.)) if hour==0 else (1. if hour==1 else .0)
	if _daylight<0.: _daylight=light
	_daylight=move_toward(_daylight,light,elapsed*.18)
	light=_daylight
	var mode:=int(Engine.get_meta("formnix_weather",0))
	var rain:=mode==2 or (mode==0 and fmod(_clock,480.)>394.)
	_storm=move_toward(_storm,float(rain),elapsed*.15)
	_wetness=move_toward(_wetness,float(rain),elapsed*(.16 if rain else .035))
	var gust:=1.+.21*sin(_clock*.81)+.11*sin(_clock*1.57)+_storm*.82
	RenderingServer.global_shader_parameter_set("weather69",Vector4(light,_wetness,gust,_storm))
	# Distance fog is evaluated by the mobile renderer without a volume pass.
	var phase := _clock*TAU/1440.
	var dusk := sin(phase) if hour == 0 else (1. if hour == 2 else -1.)
	_twilight_bias = move_toward(_twilight_bias,dusk,elapsed*.48)
	var twilight := 4.*light*(1.-light)*(1.-.8*_storm)
	var warm := Color("f5c19e").lerp(Color("f1966d"),.5+.5*_twilight_bias)
	var horizon := Color("223753").lerp(Color("bfd4df"),light).lerp(warm,.56*twilight)
	horizon = horizon.lerp(Color("344254").lerp(Color("94a4ac"),light),_storm)
	env.adjustment_enabled=_last_profile>=2
	env.adjustment_saturation=.89+.13*light-.15*_storm
	env.adjustment_contrast=1.015+.035*light-.025*_storm
	env.ambient_light_color=Color("93b3de").lerp(Color("f1f6ff"),light).lerp(warm,.18*twilight)
	env.ambient_light_energy=(.52+.48*light)*(1.-.17*_storm)
	env.fog_enabled=true
	env.fog_mode=Environment.FOG_MODE_EXPONENTIAL if submerged else Environment.FOG_MODE_DEPTH
	env.fog_depth_begin=lerpf(65.,14.,_storm)
	env.fog_depth_end=[560.,720.,820.,940.][maxi(0,_last_profile)]*(1.-.42*_storm-.09*twilight)
	env.fog_depth_curve=1.65-.42*_storm
	env.fog_density=(.079+clampf((WorldData.WATER_LEVEL-at.y)*.006,0.,.06)) if submerged else .78+.15*_storm
	env.fog_sky_affect=1. if submerged else .24+.38*_storm
	env.fog_light_color=Color("086577").lerp(Color("022938"),clampf((WorldData.WATER_LEVEL-at.y)/10.,0.,1.)) if submerged else horizon
	env.fog_aerial_perspective=0. if submerged else .28+.16*light
	env.background_energy_multiplier=(.04+.96*light)*(1.-.41*_storm)*(.25 if submerged else 1.)
	if _sun_light:
		var shadows:=bool(Engine.get_meta("shadows612",true)) and bool(Engine.get_meta("probe612",true)) and light>(.065 if _sun_light.shadow_enabled else .105)
		if _sun_light.shadow_enabled!=shadows: _sun_light.shadow_enabled=shadows
		_sun_light.light_energy=_base_light*(.085+.915*light)*(1.-.48*_storm)
		_sun_light.light_color=Color("89b6ff").lerp(Color("fff6e5"),light).lerp(warm,.88*twilight)
		_sun_light.rotation_degrees=_base_rotation+Vector3(12.*twilight,18.*_twilight_bias if hour==0 else 0.,0.)
	if rain and not submerged and not _rain:
		_rain=GPUParticles3D.new()
		var material:=ParticleProcessMaterial.new()
		material.emission_shape=ParticleProcessMaterial.EMISSION_SHAPE_BOX
		material.emission_box_extents=Vector3(10,.1,10)
		material.direction=Vector3(.1,-1,0)
		material.initial_velocity_min=17.
		material.initial_velocity_max=21.
		material.spread=3.
		_rain.process_material=material
		var line:=BoxMesh.new()
		line.size=Vector3(.012,.3,.012)
		var tint:=StandardMaterial3D.new()
		tint.albedo_color=Color(.68,.83,.96,.43)
		tint.transparency=BaseMaterial3D.TRANSPARENCY_ALPHA
		line.material=tint
		_rain.draw_pass_1=line
		_rain.lifetime=.76
		_rain.local_coords=true
		_rain.visibility_aabb=AABB(Vector3(-14,-25,-14),Vector3(28,28,28))
		_rain.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(_rain)
	if _rain:
		_rain.emitting=_storm>0. and not submerged
		_rain.amount_ratio=_storm
		(_rain.process_material as ParticleProcessMaterial).direction=Vector3(.16*gust,-1,.06)
		var density:int=[165,280,510,840][maxi(_last_profile,0)]
		if _rain.amount!=density: _rain.amount=density
		_rain.global_position=cam.global_position+Vector3.UP*10.

var _wetness:=0.
var _storm:=0.
var _filter:AudioEffectLowPassFilter
var _bubbles:GPUParticles3D

func _submerge(active:bool) -> void:
	if active and not _filter:
		_filter=AudioEffectLowPassFilter.new()
		_filter.cutoff_hz=940.
		AudioServer.add_bus_effect(0,_filter)
	elif not active and _filter:
		for i in AudioServer.get_bus_effect_count(0):
			if AudioServer.get_bus_effect(0,i)==_filter:
				AudioServer.remove_bus_effect(0,i)
				break
		_filter=null
	if active and not _bubbles and DisplayServer.get_name()!="headless":
		_bubbles=GPUParticles3D.new()
		var mat:=ParticleProcessMaterial.new()
		mat.emission_shape=ParticleProcessMaterial.EMISSION_SHAPE_BOX
		mat.emission_box_extents=Vector3(2,.15,2)
		mat.gravity=Vector3.UP*1.4
		mat.scale_min=.45
		mat.scale_max=1.35
		_bubbles.process_material=mat
		var bead:=SphereMesh.new()
		bead.radius=.018
		bead.height=.036
		bead.radial_segments=6
		bead.rings=3
		var tint:=StandardMaterial3D.new()
		tint.albedo_color=Color(.55,.92,.98,.38)
		tint.transparency=BaseMaterial3D.TRANSPARENCY_ALPHA
		bead.material=tint
		_bubbles.draw_pass_1=bead
		_bubbles.amount=36
		_bubbles.lifetime=2.
		_bubbles.visibility_aabb=AABB(Vector3(-3,-3,-3),Vector3(6,8,6))
		_bubbles.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
		add_child(_bubbles)
	if _bubbles: _bubbles.emitting=active

func _exit_tree() -> void:
	_submerge(false)
	if is_inside_tree(): get_viewport().use_occlusion_culling=false
	RenderingServer.global_shader_parameter_set("weather69",Vector4(1,0,1,0))
