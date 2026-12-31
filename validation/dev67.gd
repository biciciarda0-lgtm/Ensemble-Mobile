extends SceneTree
func _initialize():
	call_deferred("check")

func check():
	WorldData.ensure_roads()
	var world:=OpenWorld.new()
	var grove=world._grove
	grove.set_tier(3)
	var sample:=Vector2i(11,6)
	var chunk:=world._compute_visual_chunk_data(sample,0)
	var repeat:=world._compute_visual_chunk_data(sample,0)
	assert(is_same(chunk.patches,repeat.patches))
	assert(chunk.indices.size()==16200 and chunk.verts.size()==3801)
	for lod in 3:
		var data:=world._compute_visual_chunk_data(sample,lod)
		for i in data.indices: assert(i>=0 and i<data.verts.size())
		for v in data.norms: assert(v.is_finite())
	var entry:Dictionary={"root":Node3D.new(),"patches":chunk.patches}
	var focus:=world._chunk_center(sample)
	world._sync_meadow(entry,focus,0)
	while not world._pending_grass.is_empty(): world._service_greenery(Time.get_ticks_usec())
	assert(entry.cells.size()==chunk.patches.size() and not entry.cells.is_empty())
	var before:=0
	var after:=0
	var tufts:=0
	var old_mesh:Mesh=grove._asset("Grass_Common_Short").mesh
	var old_faces:=old_mesh.get_faces().size()/3
	for k in entry.cells:
		var node:MultiMeshInstance3D=entry.cells[k]
		var mm:=node.multimesh
		assert(mm.instance_count==ceili(chunk.patches[k].size()*.5))
		var n:=mm.instance_count if mm.visible_instance_count<0 else mm.visible_instance_count
		tufts+=mm.instance_count
		before+=old_faces*mm.instance_count
		after+=n*(mm.mesh.get_faces().size()/3)
		var layer:MultiMesh=node.get_node("Detail").multimesh
		assert(layer.instance_count==chunk.patches[k].size() and layer.mesh.get_faces().size()==48)
		assert(mm.mesh.get_faces().size()==15 and mm.visible_instance_count==-1)
		world._sync_meadow(entry,focus+Vector2(38,0),38)
		assert(node.get_node("Detail").multimesh==layer and node.multimesh==mm)
		assert(node.cast_shadow==GeometryInstance3D.SHADOW_CASTING_SETTING_OFF)
	assert(after<before*.15)
	print("DEV67 grass sample ",tufts," tufts, base LOD triangles ",before," -> ",after)
	world._vis_chunks[sample]=entry
	world.set_visual_probe("grass",false)
	assert(not entry.grass.visible)
	world.set_visual_probe("grass",true)
	assert(entry.grass.visible)
	world._sync_meadow(entry,focus+Vector2(450,0),450)
	assert(not entry.has("grass"))
	world._vis_chunks.clear()
	entry.root.free()
	var trees:=world._scatter(sample)
	for kind in ["pine","broad"]:
		var group:=Node3D.new()
		var src:Array=trees[kind+"s"]
		assert(not src.is_empty())
		grove.place(group,src,kind,600.,true)
		var m:MultiMesh=group.get_child(0).get_child(0).multimesh
		assert(m.instance_count==src.size() and m.mesh.get_faces().size()/3<=24)
		group.free()
	var total:=0
	for key in ["asphalt","dirt"]:
		var mesh:Mesh=load("res://assets/dev67/"+key+".res")
		var points:=mesh.get_faces()
		for i in range(0,points.size(),3):
			var n:Vector3=(points[i+1]-points[i]).cross(points[i+2]-points[i])
			assert(n.y<0 and n.is_finite())
			total+=1
	assert(total==25342)
	world.free()
	print("DEV67_OK road triangles=",total)
	quit()
