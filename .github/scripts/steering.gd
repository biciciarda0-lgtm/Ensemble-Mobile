extends SceneTree
# Standalone Jolt fixture. Mirrors the reference law without requiring a live player.
func _initialize():
	await process_frame
	Engine.physics_ticks_per_second = 120
	var rig := []
	for i in 4:
		var base := StaticBody3D.new()
		base.position.x = i * 4.0
		root.add_child(base)
		var head := RigidBody3D.new()
		head.position = base.position
		head.mass = [10,10,40,100][i]
		var shape := CollisionShape3D.new()
		shape.shape = BoxShape3D.new()
		head.add_child(shape)
		root.add_child(head)
		var joint := HingeJoint3D.new()
		joint.position = base.position
		joint.rotation.x = -PI/2 if i%2 else PI/2
		root.add_child(joint)
		joint.node_a = base.get_path()
		joint.node_b = head.get_path()
		joint.set_flag(HingeJoint3D.FLAG_ENABLE_MOTOR,true)
		joint.set_param(HingeJoint3D.PARAM_MOTOR_MAX_IMPULSE,450.0/120)
		rig.append([head,joint])
	var start := 0.0
	for degrees in [45,-45,0]:
		var goal := deg_to_rad(degrees)
		var frames := roundi(absf(goal-start)*120/(PI/4))
		var arrivals := [-1,-1,-1,-1]
		var reference := start
		for f in range(1,frames+61):
			await physics_frame
			var u := minf(1.0,float(f)/frames)
			var target := lerpf(start,goal,u*u*(3-2*u))
			for i in 4:
				var h: RigidBody3D = rig[i][0]
				var j: HingeJoint3D = rig[i][1]
				var actual := h.rotation.y
				var v := clampf((target-reference)*120+10*(reference-actual),-1.5*PI/4,1.5*PI/4)
				j.set_param(HingeJoint3D.PARAM_MOTOR_TARGET_VELOCITY,-v*signf(j.global_basis.z.y))
				if absf(actual-goal)<.01 and arrivals[i]<0: arrivals[i]=f
				if f==frames+60 and absf(actual-goal)>.01:
					push_error("Missed target")
					quit(1)
					return
			reference = target
		print("target ",degrees," arrival ticks ",arrivals)
		start = goal
	quit()
