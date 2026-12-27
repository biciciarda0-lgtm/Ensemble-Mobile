# Reduced four-rotor reference rig. The C# game adds moving housings, differential and losses.
extends SceneTree
func _initialize():
	await process_frame
	var rotors:Array[RigidBody3D]=[]
	for i in 4:
		var b=RigidBody3D.new()
		b.gravity_scale=0
		b.position.x=i*4
		b.mass=[4,4,4,40][i]
		b.angular_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
		b.angular_damp=0
		b.can_sleep=false
		var c=CollisionShape3D.new()
		c.shape=BoxShape3D.new()
		b.add_child(c)
		root.add_child(b)
		rotors.append(b)
	for f in 4: await physics_frame
	for r in [1.0,3.0,1.95,1.35,0.96,-3.0,0.0]:
		for b in rotors: b.angular_velocity=Vector3.ZERO
		for f in 2: await physics_frame
		for f in 480:
			var v=[]
			var inv=[]
			var t=[0.,0.,0.,0.]
			for b in rotors:
				v.append(b.angular_velocity.y)
				inv.append(b.get_inverse_inertia_tensor().y.y/120.)
			var load=-v[3]*4.
			v[3]+=load*inv[3]
			for sweep in 16:
				for i in [0,1,2,3,3,2,1,0]:
					var k= r if i==2 else 1.
					if k==0.: continue
					var cap=1000. if i==0 else 4000.
					var slip=(30. if i==0 else v[i-1])-k*v[i]
					var next=clampf(t[i]+slip/((0. if i==0 else inv[i-1])+k*k*inv[i]),-cap,cap)
					var d=next-t[i]
					t[i]=next
					if i>0: v[i-1]-=d*inv[i-1]
					v[i]+=k*d*inv[i]
			for i in 4: rotors[i].apply_torque(Vector3.UP*(t[i]*(r if i==2 else 1.)+(load if i==3 else -t[i+1])))
			await physics_frame
		var out=rotors[3].angular_velocity.y
		print(r," -> ",out)
		if absf(out-(0. if r==0 else 30./r))>.2: quit(1);return
	quit()
