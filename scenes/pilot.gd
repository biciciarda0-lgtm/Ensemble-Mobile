extends Node3D

var wheel:Node3D
var pedal:=0.
var rig: Skeleton3D
var player: AnimationPlayer
var joints: Array[int] = []
var clip: StringName
var water_blend := 0.0
var landing := 0.0
var airborne := false
var lean:=0.
var running:=0.
var flight_blend:=0.
var tool_blend:=0.
var seat_blend:=0.

func _ready() -> void:
	var model := (load("res://assets/dev64/pilot.glb") as PackedScene).instantiate()
	add_child(model)
	model.scale = Vector3.ONE*.295
	model.position.y = -.90
	rig = model.find_children("*","Skeleton3D",true,false)[0]
	player = model.find_children("*","AnimationPlayer",true,false)[0]
	player.callback_mode_process = AnimationMixer.ANIMATION_CALLBACK_MODE_PROCESS_MANUAL
	clip = player.get_animation_list()[0]
	player.get_animation(clip).loop_mode = Animation.LOOP_LINEAR
	player.play(clip)
	player.advance(0)
	for side in ["Left","Right"]:
		for bone in ["UpLeg","Leg","Arm","ForeArm"]:
			for i in rig.get_bone_count():
				if ("_"+side+bone+"_") in rig.get_bone_name(i):
					joints.append(i)
					break

func animate(dt: float, mode: int, stride: float, blend: float, jumping: bool, steer: float, flying:=false, building:=false) -> void:
	dt = minf(dt,.08)
	flight_blend=move_toward(flight_blend,1. if flying and mode==0 else 0.,dt*5.)
	tool_blend=move_toward(tool_blend,1. if building and mode==0 else 0.,dt*9.)
	seat_blend=move_toward(seat_blend,1. if mode else 0.,dt*6.)
	# Sample the imported clip first so additive poses never accumulate.
	player.advance(dt)
	if joints.size()!=8: return
	var wet := mode==0 and global_position.y < float(Engine.get_meta("formnix_water_plane",-INF))+.12
	water_blend = move_toward(water_blend,1.0 if wet else 0.,dt*4.)
	if airborne and not jumping and not wet: landing = 1.0
	airborne = jumping
	landing = move_toward(landing,0.,dt*4.)
	lean=move_toward(lean,steer*.13 if mode==2 else 0.,dt*.75)
	running=move_toward(running,blend if mode==0 and not jumping and not wet else 0.,dt*4.)
	rotation.z=lean+.034*sin(stride)*running
	rotation.x=lerpf(.105*running+.12*landing+.22*flight_blend,-.8,water_blend)
	position.y = lerpf(absf(sin(stride))*.028*blend-.09*landing,-.06,seat_blend)
	if mode==0 and not jumping and blend<.001 and water_blend==0 and landing==0 and flight_blend==0 and tool_blend==0 and seat_blend==0:
		return
	for i in 2:
		var side := float(2*i-1)
		var step := side*sin(stride)*blend
		var angles := [
			-1.43 if mode else (-.51 if jumping else step*.60),
			1.37 if mode else (.82 if jumping else maxf(0,-cos(stride)*side)*blend*.73),
			-1.25+side*steer*.33 if mode==2 else (-.48 if mode else -.13-step*.5-running*.18),
			-.36 if mode==2 else (-.68 if mode else -.24*blend)]
		var stroke := sin(player.current_animation_position*5.+side*1.57)
		angles[0] = lerpf(angles[0]-.31*landing,.25*stroke,water_blend)
		angles[1] = lerpf(angles[1]+.62*landing,.42-.23*stroke,water_blend)
		angles[2] = lerpf(angles[2],-1.5+1.2*stroke,water_blend)
		angles[3] = lerpf(angles[3],-.4-.3*stroke,water_blend)
		var air := [-.29+side*.14,.64-side*.12,.28,-.6]
		for k in 4:
			angles[k]=lerpf(angles[k],air[k],flight_blend)
			if mode: angles[k]*=seat_blend
		if i==1:
			angles[2]=lerpf(angles[2],-1.12,tool_blend)
			angles[3]=lerpf(angles[3],-.74,tool_blend)
		for k in 4:
			var j := joints[i*4+k]
			var parent := rig.get_bone_parent(j)
			var axis := rig.get_bone_global_pose(parent).basis.orthonormalized().inverse()*Vector3.RIGHT
			rig.set_bone_pose_rotation(j,Quaternion(axis.normalized(),angles[k])*rig.get_bone_pose_rotation(j))

	if mode==2 and is_instance_valid(wheel):
		var seat:=wheel.get_parent().get_parent() as Node3D
		for i in 2:
			var sign_x:=float(2*i-1)
			_reach(i*4+2,wheel.to_global(Vector3(.186*sign_x,0,0)),seat.global_basis*Vector3(sign_x,-1,-.35))
			var travel:=maxf(0.,pedal*sign_x)
			_reach(i*4,seat.to_global(Vector3(.143*sign_x,-.34-.045*travel,.37+.055*travel)),seat.global_basis*Vector3(sign_x*.17,1,.5))

# Two-link IK. All targets are transformed into the imported skeleton's space.
func _align_bone(id:int,source:Vector3,target:Vector3) -> void:
	if source.length_squared()<.000001 or target.length_squared()<.000001: return
	var parent:=rig.get_bone_parent(id)
	var axes:=rig.get_bone_global_pose(parent).basis.orthonormalized().inverse()
	var q:=Quaternion((axes*source).normalized(),(axes*target).normalized())
	rig.set_bone_pose_rotation(id,Quaternion.IDENTITY.slerp(q,seat_blend)*rig.get_bone_pose_rotation(id))

func _reach(offset:int,goal:Vector3,pole:Vector3) -> void:
	var a:=joints[offset]
	var b:=joints[offset+1]
	var ends:=rig.get_bone_children(b)
	if ends.is_empty(): return
	var start:=rig.get_bone_global_pose(a).origin
	var joint:=rig.get_bone_global_pose(b).origin
	var end:=rig.get_bone_global_pose(ends[0]).origin
	var upper:=joint.distance_to(start)
	var lower:=end.distance_to(joint)
	var delta:=rig.to_local(goal)-start
	if minf(upper,lower)<.001 or delta.length_squared()<.000001: return
	var d:=clampf(delta.length(),absf(upper-lower)+.0001,upper+lower-.0001)
	var axis:=delta.normalized()
	var along:=(d*d+upper*upper-lower*lower)/(2.*d)
	var bend:=(rig.global_basis.inverse()*pole).slide(axis).normalized()
	var elbow:=axis*along+bend*sqrt(maxf(0.,upper*upper-along*along))
	_align_bone(a,joint-start,elbow)
	joint=rig.get_bone_global_pose(b).origin
	end=rig.get_bone_global_pose(ends[0]).origin
	_align_bone(b,end-joint,start+axis*d-joint)
