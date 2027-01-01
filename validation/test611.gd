extends SceneTree
func _initialize():
	WorldData.ensure_roads()
	var w:=OpenWorld.new()
	var grove:=preload("res://scenes/world/grove.gd").new()
	grove.set_tier(3)
	for id in ["Pine","Tall","Oak","Birch","Grass","Fern","Shrub","Log","Stump"]:
		var a:=grove._asset(id)
		print(id," ",a.local*a.mesh.get_aabb())
		for i in a.mesh.get_surface_count():
			var m=a.mesh.surface_get_material(i)
			if m is ShaderMaterial: print("bark ",m.get_shader_parameter("bark")," ",m.get_shader_parameter("leaf"))
	var old:Mesh=load("res://assets/dev67/asphalt.res")
	var new_road:Mesh=load("res://assets/dev611/asphalt.res")
	assert(old.get_faces()==new_road.get_faces())
	print("identical asphalt triangles ",old.get_faces().size()/3)
	var total:=0
	var snow:=0
	var peak:=0
	var dense:=0
	var times:=[]
	for x in 15:
		for z in 15:
			var k:=Vector2i(x,z)
			var start:=Time.get_ticks_usec()
			var a:=w._scatter(k)
			times.append(Time.get_ticks_usec()-start)
			var b:=w._scatter(k,false)
			if x==14 and z==8:
				var shapes:=0
				b.rocks=[]
				b.cacti=[]
				w._scatters[k]=b
				for j in 16:
					var tile:=Node3D.new()
					w._attach_props(tile,k*4+Vector2i(j%4,j/4))
					if tile.get_child_count(): shapes+=tile.get_child(0).get_child_count()
					tile.free()
				assert(shapes==a.pines.size()+a.broads.size())
				print("matched colliders ",shapes)
			assert(a.pines==b.pines and a.broads==b.broads)
			var trees:Array=a.pines+a.broads
			if trees.size()>peak:
				peak=trees.size()
				print("peak ",peak," ",k)
			if x==11 and z==6:
				grove.place(w,a.pines,"pine",900.)
				grove.place(w,a.broads,"broad",900.)
				grove.place(w,a.cover,"cover",900.)
			var cells:={}
			for t in trees:
				var p:Vector3=t.origin
				var r:=WorldData._get_road_info_raw(p.x,p.z)
				assert(r.x>r.y*.9+4.99)
				var c:=Vector2i(floori(p.x/20.),floori(p.z/20.))
				cells[c]=cells.get(c,0)+1
				dense=maxi(dense,cells[c])
				if p.y>82.: snow+=1
			total+=trees.size()
	times.sort()
	print("total ",total," snow ",snow," max20 ",dense," scatter us median p95 max ",times[112]," ",times[213]," ",times.back())
	w.free()
	quit()
