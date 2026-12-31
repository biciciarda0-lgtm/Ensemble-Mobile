extends Node3D
var lamps:Array[SpotLight3D]=[]
var brake:Array[MeshInstance3D]=[]
var horn:=AudioStreamPlayer.new()
var marks:Array[MeshInstance3D]=[]
var last:=Vector3.INF
var cursor:=0
var dust:=CPUParticles3D.new()
var world:Node3D
var material:=StandardMaterial3D.new()
var red:=StandardMaterial3D.new()
var width:=.76
var rear:=1.15
var front:=1.4
var height:=.7

func _ready():
	visible=false
	material.albedo_color=Color(.055,.045,.035,.52)
	material.transparency=BaseMaterial3D.TRANSPARENCY_ALPHA
	red.albedo_color=Color("ff3215")
	red.emission_enabled=true
	red.emission=Color("ff1407")
	red.emission_energy_multiplier=3.
	for side in [-1.,1.]:
		var beam:=SpotLight3D.new()
		beam.light_color=Color("fff4d6")
		beam.light_energy=6.
		beam.spot_range=33.
		beam.spot_angle=27.
		beam.rotation_degrees.x=-6.
		add_child(beam)
		lamps.append(beam)
		var marker:=MeshInstance3D.new()
		var lens:=BoxMesh.new()
		lens.size=Vector3(.26,.105,.09)
		lens.material=red
		marker.mesh=lens
		add_child(marker)
		brake.append(marker)
	add_child(horn)
	add_child(dust)
	dust.emitting=false
	dust.amount=38
	dust.lifetime=.56
	dust.local_coords=false
	dust.direction=Vector3.UP
	dust.gravity=Vector3(0,-4,0)
	dust.initial_velocity_min=1.
	dust.initial_velocity_max=3.
	dust.spread=66.
	dust.scale_amount_min=.045
	dust.scale_amount_max=.13
	dust.mesh=BoxMesh.new()
	var particle:=StandardMaterial3D.new()
	particle.vertex_color_use_as_albedo=true
	dust.mesh.material=particle

func sound():
	if not visible or horn.playing:return
	if not horn.stream:
		var clip:=AudioStreamWAV.new()
		clip.mix_rate=22050
		clip.format=AudioStreamWAV.FORMAT_16_BITS
		var raw:=PackedByteArray()
		raw.resize(13230)
		for i in 6615:
			var t:=float(i)/22050.
			var tone:=sin(TAU*398*t)+.66*sin(TAU*499*t)+.14*sin(TAU*796*t)
			raw.encode_s16(i*2,roundi(6400.*tone*smoothstep(0.,.012,t)*(1.-smoothstep(.24,.3,t))))
		clip.data=raw
		horn.stream=clip
	horn.play()

func reset_driver():
	if not visible:return
	visible=false
	last=Vector3.INF
	dust.emitting=false
	horn.stop()

func fit(bounds:Vector4):
	width=clampf(bounds.x,.38,3.)
	front=clampf(bounds.y,.65,6.)
	rear=clampf(bounds.z,.65,6.)
	height=clampf(bounds.w,.22,2.)

func drive(pose:Transform3D,lights:bool,stop:bool,speed:float):
	visible=true
	global_transform=pose
	for i in 2:
		var x:=width*(2*i-1)
		lamps[i].position=Vector3(x,-height*.43,-front)
		lamps[i].visible=lights
		brake[i].position=Vector3(x,-height*.38,rear)
		brake[i].visible=stop or lights
	red.emission_energy_multiplier=4. if stop else .55
	dust.position=Vector3(0,-height,rear)
	if not is_instance_valid(world):
		world=get_tree().get_first_node_in_group("footstep_surface") as Node3D
		if not world:return
	var at:=world.to_local(global_transform*dust.position)
	if last.is_finite() and last.distance_squared_to(at)<.12 and speed>2.:return
	var before:=last
	last=at
	var ground:=WorldData.get_height(at.x,at.z)
	var water:=WorldData.WATER_LEVEL
	var splash:=ground<water and absf(at.y-water)<.65 and WorldData.over_water(Vector2(at.x,at.z))
	var surface:=WorldData.get_surface_type(at.x,at.z)
	var paved:=surface in [WorldData.SurfaceType.ASPHALT,WorldData.SurfaceType.CONCRETE]
	var low:=absf(at.y-ground)<.85
	dust.color=Color("a4e2ec") if splash else Color("b49973")
	dust.emitting=speed>4. and (splash or (low and not paved))
	if not (stop and paved and low and speed>4. and before.is_finite()):return
	var length:=before.distance_to(at)
	if length<.05 or length>3.:return
	for side in [-1.,1.]:
		if marks.size()<80:
			var mark:=MeshInstance3D.new()
			mark.mesh=BoxMesh.new()
			mark.material_override=material
			mark.cast_shadow=GeometryInstance3D.SHADOW_CASTING_SETTING_OFF
			world.add_child(mark)
			marks.append(mark)
		var trail:=marks[cursor]
		cursor=(cursor+1)%80
		var mid:Vector3=(before+at)*.5+global_basis.x*width*side
		mid.y=WorldData.get_height(mid.x,mid.z)+(.105 if surface==WorldData.SurfaceType.ASPHALT else .022)
		trail.transform=Transform3D(Basis.looking_at(at-before)*Basis.from_scale(Vector3(.18,.009,length+.025)),mid)
