extends SceneTree
# Four free-rolling Jolt chassis per lane, flat control vs material and tile boundaries.
func _initialize():
	call_deferred("run")

func solid(parent:Node3D,shape:Shape3D,p:Vector3,m:float)->PhysicsBody3D:
	var body:PhysicsBody3D
	if m>0:
		var rb:=RigidBody3D.new()
		rb.mass=m
		rb.linear_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
		rb.angular_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
		body=rb
	else: body=StaticBody3D.new()
	var col:=CollisionShape3D.new()
	col.shape=shape
	if shape is CylinderShape3D: col.rotation.x=PI*.5
	body.add_child(col)
	body.position=p
	parent.add_child(body)
	return body

func run():
	var failed:=false
	for hz in [60,90,120]:
		Engine.physics_ticks_per_second=hz
		var stage:=Node3D.new()
		root.add_child(stage)
		var rigs:=[]
		for lane in 3:
			var width:int=[5,50,200][lane]
			var ground:=StaticBody3D.new()
			stage.add_child(ground)
			for x in range(0,200,width):
				var floor_shape:=HeightMapShape3D.new()
				floor_shape.map_width=width+1
				floor_shape.map_depth=25
				var samples:=PackedFloat32Array()
				samples.resize((width+1)*25)
				floor_shape.map_data=samples
				var col:=CollisionShape3D.new()
				col.position=Vector3(x+width*.5,0,lane*30)
				col.shape=floor_shape
				ground.add_child(col)
			for speed in [50,100,150,200]:
				var v:float=speed/3.6
				var radius:=.499 if speed<=100 else .749
				var box:=BoxShape3D.new()
				box.size=Vector3(3,.32,1.2)
				var p:=Vector3(3.25,radius+.002,lane*30+speed/10.-12.5)
				var chassis:=solid(stage,box,p,600.) as RigidBody3D
				chassis.linear_velocity=Vector3.RIGHT*v
				rigs.append([width,speed,chassis,0.,v])
				for side in [-1,1]:
					for axle in [-1,1]:
						var tire:=CylinderShape3D.new()
						tire.radius=radius
						tire.height=.5
						var at:=p+Vector3(axle*1.1,0,side)
						var wheel:=solid(stage,tire,at,32.) as RigidBody3D
						wheel.linear_velocity=Vector3.RIGHT*v
						wheel.angular_velocity=Vector3.FORWARD*v/radius
						var joint:=HingeJoint3D.new()
						joint.position=at
						stage.add_child(joint)
						joint.node_a=joint.get_path_to(chassis)
						joint.node_b=joint.get_path_to(wheel)
		for frame in hz*3:
			await physics_frame
			if frame<hz/5: continue
			for r in rigs:
				r[3]=maxf(r[3],absf(r[2].linear_velocity.y))
				r[4]=minf(r[4],r[2].linear_velocity.x)
		for r in rigs:
			if r[3]>1.0 or r[4]*3.6<r[1]*.98: failed=true
			print("DRIVE ",hz," ",r[0]," ",r[1]," ",r[3]," ",r[4]*3.6)
		stage.free()
		await physics_frame
	quit(1 if failed else 0)
