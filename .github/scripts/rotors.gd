extends SceneTree
func _initialize():
	await process_frame
	var rotors: Array[RigidBody3D]=[]
	for i in 6:
		var b=RigidBody3D.new()
		b.position.x=i*3
		b.gravity_scale=0
		b.angular_damp_mode=RigidBody3D.DAMP_MODE_REPLACE
		b.angular_damp=0
		b.mass=[6,12,12,24,6,12][i]
		var c=CollisionShape3D.new()
		c.shape=BoxShape3D.new()
		b.add_child(c)
		root.add_child(b)
		rotors.append(b)
	for f in 3: await physics_frame
	for test in ["forward","reverse","neutral","open","lock","clutch","brake","loop"]:
		for i in 6: rotors[i].angular_velocity=Vector3.UP*(12 if i==0 else 0)
		await physics_frame
		var peak=0.0
		for f in 240:
			var w=[]
			var inv=[]
			var t=[0.,0.,0.,0.,0.,0.]
			var energy=0.0
			for b in rotors:
				w.append(b.angular_velocity.y)
				inv.append(b.get_inverse_inertia_tensor().y.y)
				energy+=.5*w.back()*w.back()/inv.back()
			peak=maxf(peak,energy)
			if test=="brake":
				t[0]=-0.4*w[0]*120/inv[0]
			elif test in ["open","lock"]:
				var q=.22*(w[0]-.5*(w[1]+w[2]))*120/(inv[0]+.25*(inv[1]+inv[2]))
				var bias=.25*(w[1]-w[2])*120/(inv[1]+inv[2]) if test=="lock" else 0.
				t[0]=-q
				t[1]=q*.5-bias-5*w[1]
				t[2]=q*.5+bias
			elif test not in ["neutral","clutch"]:
				for i in (6 if test=="loop" else 2):
					var k=(i+1)%6
					var r=1.0 if i>0 else (-3. if test=="reverse" else 3.)
					var q=.22*(w[i]-r*w[k])*120/(inv[i]+r*r*inv[k])
					t[i]-=q
					t[k]+=q*r
			for i in 6: rotors[i].apply_torque(Vector3.UP*t[i])
			await physics_frame
		print(test," ",Vector3(rotors[0].angular_velocity.y,rotors[1].angular_velocity.y,rotors[2].angular_velocity.y)," peak J ",peak)
		if not is_finite(peak) or peak>72.1: quit(1);return
	quit()
