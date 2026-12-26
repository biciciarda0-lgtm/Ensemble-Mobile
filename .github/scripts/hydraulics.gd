extends SceneTree
func _initialize():
	await process_frame
	var bodies := []
	for i in 3:
		var a := StaticBody3D.new()
		a.position.x = i*3
		root.add_child(a)
		var b := RigidBody3D.new()
		b.position = a.position
		b.mass = [10,100,400][i]
		var shape := CollisionShape3D.new()
		shape.shape = BoxShape3D.new()
		b.add_child(shape)
		root.add_child(b)
		var j := Generic6DOFJoint3D.new()
		j.position = a.position
		root.add_child(j)
		j.node_a = a.get_path()
		j.node_b = b.get_path()
		j.set_param_y(Generic6DOFJoint3D.PARAM_LINEAR_LOWER_LIMIT,0)
		j.set_param_y(Generic6DOFJoint3D.PARAM_LINEAR_UPPER_LIMIT,1.0)
		j.set_flag_y(Generic6DOFJoint3D.FLAG_ENABLE_LINEAR_MOTOR,true)
		j.set_param_y(Generic6DOFJoint3D.PARAM_LINEAR_DRIVE_FORCE_LIMIT,2000)
		j.set_param_y(Generic6DOFJoint3D.PARAM_LINEAR_MOTOR_TARGET_VELOCITY,1)
		bodies.append(b)
	for f in 240: await physics_frame
	var ext := Vector3(bodies[0].position.y,bodies[1].position.y,bodies[2].position.y)
	print("Ram extensions (m): ",ext)
	quit(0 if ext.distance_to(Vector3(1,1,0)) < .04 else 1)
