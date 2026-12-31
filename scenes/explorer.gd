extends Node3D
# Shared vertex-coloured meshes, one draw per articulated segment.
static var parts := {}
static var fabric: StandardMaterial3D
const INK := Color("18213b")
const TEAL := Color("187986")
const AQUA := Color("66dcc7")
const LEATHER := Color("6d3e36")
const AMBER := Color("f0a044")
const SKIN := Color("ffcdad")
const HAIR := Color("3a264d")
const BOOT := Color("292340")
var limbs: Array[Node3D] = []
var torso: Node3D
var head: Node3D
var phase := 0.0
var blend := 0.0
var last: Vector3
var wheel: Node3D
var steer := 0.0
var pose := 0
var low: MeshInstance3D
var close_model: Node3D
var pilot: Node3D

# Each shape is an ellipsoid or tapered ring strip in local joint space.
func segment(parent: Node3D, id: String, pivot: Vector3, shapes: Array) -> MeshInstance3D:
	var node := MeshInstance3D.new()
	parent.add_child(node)
	node.position = pivot
	if not parts.has(id):
		var st := SurfaceTool.new()
		st.begin(Mesh.PRIMITIVE_TRIANGLES)
		st.set_material(fabric)
		for shape in shapes:
			var center: Vector3 = shape[0]
			var radius: Vector3 = shape[1]
			var tint: Color = shape[2]
			var tilt := Basis(Vector3.BACK,float(shape[3]) if shape.size()>3 else 0.0)
			var sides := 10 if radius.length() > .15 else 7
			var rows := 6 if sides==10 else 4
			for j in rows:
				for i in sides:
					for k in ([2,1,3] if j==0 else ([0,1,2] if j==rows-1 else [0,1,2,2,1,3])):
						var a: float = TAU*(i+(k%2))/sides
						var b := PI*((j+floorf(k*.5))/rows-.5)
						var v := Vector3(sin(a)*cos(b),sin(b),cos(a)*cos(b))
						st.set_normal((tilt*(v/radius)).normalized())
						st.set_color(tint)
						st.add_vertex(center+tilt*(v*radius))
		st.index()
		parts[id] = st.commit()
	node.mesh = parts[id]
	return node

func _ready() -> void:
	if not fabric:
		fabric = StandardMaterial3D.new()
		fabric.vertex_color_use_as_albedo = true
		fabric.roughness = .79
		fabric.cull_mode = BaseMaterial3D.CULL_DISABLED
	last = global_position
	close_model = Node3D.new()
	add_child(close_model)
	low = segment(self,"far",Vector3.ZERO,[
		[Vector3(0,.49,0),Vector3(.245,.28,.235),HAIR],
		[Vector3(0,.47,.11),Vector3(.21,.215,.17),SKIN],
		[Vector3(0,.015,0),Vector3(.275,.34,.17),TEAL],
		[Vector3(0,.255,0),Vector3(.22,.07,.185),AMBER],
		[Vector3(-.103,-.54,0),Vector3(.104,.34,.11),INK],
		[Vector3(.103,-.54,0),Vector3(.104,.34,.11),INK]])
	low.hide()
	if DisplayServer.get_name() != "headless" and ResourceLoader.exists("res://assets/dev64/pilot.glb"):
		pilot = preload("res://scenes/pilot.gd").new()
		close_model.add_child(pilot)
		return
	torso = segment(close_model,"coat",Vector3.ZERO,[
		[Vector3(0,-.15,0),Vector3(.199,.155,.144),INK],
		[Vector3(0,.038,0),Vector3(.211,.282,.152),TEAL],
		[Vector3(0,.018,.139),Vector3(.013,.21,.013),AQUA],
		[Vector3(0,-.107,0),Vector3(.211,.053,.158),LEATHER],
		[Vector3(0,-.107,.155),Vector3(.047,.035,.012),AMBER],
		[Vector3(.153,-.105,.112),Vector3(.066,.064,.053),LEATHER],
		[Vector3(0,.07,-.161),Vector3(.185,.225,.107),LEATHER],
		[Vector3(0,.178,-.219),Vector3(.19,.099,.071),AMBER],
		[Vector3(-.105,.12,.119),Vector3(.023,.159,.02),LEATHER,.3],
		[Vector3(.105,.12,.119),Vector3(.023,.159,.02),LEATHER,-.3],
		[Vector3(0,.261,0),Vector3(.19,.087,.173),AMBER],
		[Vector3(-.16,.197,.126),Vector3(.045,.118,.035),AMBER,-.5]])
	var face := [
		[Vector3(0,.061,-.046),Vector3(.254,.258,.232),HAIR],
		[Vector3(0,.014,.048),Vector3(.221,.222,.198),SKIN],
		[Vector3(0,.198,.01),Vector3(.237,.125,.21),HAIR],
		[Vector3(0,.214,-.206),Vector3(.115,.125,.11),AMBER],
		[Vector3(0,.089,-.296),Vector3(.13,.237,.101),HAIR],
		[Vector3(0,-.104,.215),Vector3(.037,.008,.008),LEATHER],
		[Vector3(0,.203,.136),Vector3(.241,.055,.105),LEATHER]]
	for s in [-1.0,1.0]:
		face.append_array([
			[Vector3(s*.204,.005,.082),Vector3(.05,.22,.102),HAIR,s*.10],
			[Vector3(s*.149,.122,.179),Vector3(.054,.109,.054),HAIR,s*.49],
			[Vector3(s*.058,.159,.198),Vector3(.053,.118,.062),HAIR,s*.37],
			[Vector3(s*.088,.005,.232),Vector3(.054,.064,.019),INK,-s*.13],
			[Vector3(s*.087,-.002,.241),Vector3(.045,.054,.014),Color.WHITE],
			[Vector3(s*.081,-.002,.25),Vector3(.031,.049,.01),TEAL],
			[Vector3(s*.08,.009,.257),Vector3(.021,.035,.007),INK],
			[Vector3(s*.071,.026,.265),Vector3(.011,.012,.003),Color.WHITE],
			[Vector3(s*.139,-.057,.196),Vector3(.035,.012,.021),Color("f3a398")],
			[Vector3(s*.099,.225,.198),Vector3(.096,.077,.05),AMBER],
			[Vector3(s*.099,.225,.214),Vector3(.081,.062,.044),INK],
			[Vector3(s*.099,.225,.231),Vector3(.069,.052,.036),AQUA]])
	head = segment(torso,"face",Vector3(0,.48,0),face)
	for s in [-1.0,1.0]:
		var thigh := segment(close_model,"pants",Vector3(s*.105,-.182,0),[
			[Vector3(0,-.145,0),Vector3(.104,.197,.116),INK],
			[Vector3(0,-.28,.044),Vector3(.088,.09,.078),TEAL]])
		var shin := segment(thigh,"boot",Vector3(0,-.315,0),[
			[Vector3(0,-.118,0),Vector3(.087,.177,.088),BOOT],
			[Vector3(0,-.095,0),Vector3(.093,.041,.095),AMBER],
			[Vector3(0,-.292,.05),Vector3(.102,.083,.164),LEATHER],
			[Vector3(0,-.34,.05),Vector3(.105,.036,.17),BOOT]])
		var arm := segment(torso,"sleeve",Vector3(s*.217,.166,0),[
			[Vector3(0,-.096,0),Vector3(.088,.169,.092),TEAL],
			[Vector3(0,-.179,0),Vector3(.082,.042,.089),AQUA]])
		var glove := segment(arm,"glove",Vector3(0,-.222,0),[
			[Vector3(0,-.089,0),Vector3(.069,.14,.075),TEAL],
			[Vector3(0,-.169,0),Vector3(.072,.036,.078),AMBER],
			[Vector3(0,-.219,0),Vector3(.061,.085,.074),BOOT]])
		limbs.append_array([thigh,shin,arm,glove])

func sit(mode: int, rim: Node3D) -> void:
	if is_instance_valid(wheel):
		wheel.rotation.y = 0
	wheel = rim
	pose = mode
	set_meta("steer",0)
	set_meta("pedal",0)
	steer = 0

func _process(dt: float) -> void:
	var travel := global_position-last
	last = global_position
	var camera := get_viewport().get_camera_3d()
	if not camera or not is_visible_in_tree() and pose==0:
		return
	var far := camera.global_position.distance_squared_to(global_position)>1600.0
	low.visible = far
	close_model.visible = not far
	if far:
		return
	steer = move_toward(steer,float(get_meta("steer",0)),dt*4)
	if is_instance_valid(wheel):
		wheel.rotation.y = steer*.85
	var walking := Vector2(travel.x,travel.z).length()/maxf(dt,.001)
	var jumping := pose==0 and absf(travel.y)>dt*1.55
	blend = move_toward(blend,clampf(walking*.34,0,1) if pose==0 else 0,dt*9)
	phase += dt*clampf(walking*2.7,6,15)
	if pilot:
		pilot.set("wheel",wheel if is_instance_valid(wheel) else null)
		pilot.set("pedal",move_toward(float(pilot.get("pedal")),float(get_meta("pedal",0)),dt*6.))
		pilot.call("animate",dt,pose,phase,blend,jumping,steer,
			bool(get_meta("flight",false)),int(get_meta("build_until",0))>Time.get_ticks_msec())
		return
	var breath := sin(Time.get_ticks_msec()*.0028)
	close_model.position.y = .1 if pose else absf(sin(phase))*.032*blend
	torso.position.y = .006*breath
	head.rotation.z = breath*.02
	for i in 2:
		var j := i*4
		var side := float(i*2-1)
		var stride := side*sin(phase)*blend
		limbs[j].rotation.x = -1.47 if pose else (-.6 if jumping else stride*.66)
		limbs[j+1].rotation.x = 1.35 if pose else (.79 if jumping else maxf(0,-cos(phase)*side)*blend*.88)
		limbs[j+2].rotation.x = -1.57+side*steer*.42 if pose==2 else (-.53 if pose else -stride*.51)
		limbs[j+2].rotation.z = side*(.37 if jumping else .096)
		limbs[j+3].rotation.x = -.28 if pose==2 else (-.89 if pose else -.17-blend*.38)
