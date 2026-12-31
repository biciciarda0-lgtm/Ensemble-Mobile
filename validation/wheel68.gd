extends SceneTree

# Unpowered cylinder crossing the acceleration lane, plus a flat control path.
func _initialize():
	call_deferred("run")

func run():
	var floor_body:=StaticBody3D.new()
	var col:=CollisionShape3D.new()
	var slab:=BoxShape3D.new()
	slab.size=Vector3(400,1,400)
	col.shape=slab
	col.position.y=-.5
	floor_body.add_child(col)
	root.add_child(floor_body)
	var course:=preload("res://scenes/test_range.gd").new()
	root.add_child(course)
	for hz in [60,90,120]:
		Engine.physics_ticks_per_second=hz
		for path in [0,1]:
			var body:=RigidBody3D.new()
			body.linear_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
			body.angular_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
			body.linear_damp=0.
			body.angular_damp=0.
			var wheel:=CylinderShape3D.new()
			wheel.radius=.4
			wheel.height=.22
			var shape:=CollisionShape3D.new()
			shape.shape=wheel
			shape.rotation.x=PI*.5
			body.add_child(shape)
			var x:= -164. if path==1 else -18.
			body.position=Vector3(x,.401,0.)
			root.add_child(body)
			body.linear_velocity=Vector3(12,0,0)
			body.angular_velocity=Vector3(0,0,-30)
			var peak:=0.
			var speed:=12.
			for frame in hz*3:
				await physics_frame
				if frame>hz/3:
					peak=maxf(peak,absf(body.linear_velocity.y))
					speed=minf(speed,body.linear_velocity.x)
			print("WHEEL hz=",hz," lane=",path," travel=",body.position.x-x," min_speed=",speed," peak_vertical=",peak)
			if body.position.x-x<31. or peak>1.5 or speed<9.:
				quit(1)
				return
			body.queue_free()
			await physics_frame
	quit()
