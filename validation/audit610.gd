extends SceneTree
func _initialize():
	call_deferred("run")

func run():
	WorldData.ensure_roads()
	var w:=OpenWorld.new()
	var total:=0
	var bad:=0
	var reversed:=0
	for x in 15:
		for z in 15:
			for lod in 3:
				var d:=w._compute_visual_chunk_data(Vector2i(x,z),lod)
				var v:PackedVector3Array=d.verts
				var ids:PackedInt32Array=d.indices
				var n:int=[50,20,8][lod]
				for j in range(0,ids.size(),3):
					var a:=v[ids[j]]
					var normal:=(v[ids[j+1]]-a).cross(v[ids[j+2]]-a)
					if not normal.is_finite() or normal.length_squared()<1.e-10: bad+=1
					if j<n*n*6 and normal.y>=0: reversed+=1
					total+=1
	print("TERRAIN610 triangles=",total," bad=",bad," reversed=",reversed)
	var roads:=RoadNetwork.new()
	roads._init_materials()
	roads._build_roads()
	var spans:=roads.spans
	var max_gap:=0.
	for i in range(0,spans.size(),3):
		var a:=spans[i]
		var normal:=(spans[i+1]-a).cross(spans[i+2]-a)
		if not normal.is_finite() or normal.length_squared()<1.e-10: bad+=1
		for j in 3:
			var p:=spans[i+j]
			max_gap=maxf(max_gap,absf(p.y-WorldData.road_grade(p.x,p.z)))
	print("BRIDGE610 triangles=",spans.size()/3," max_grade_error=",max_gap," bad_total=",bad)
	roads.free()
	w.free()
	quit(1 if bad+reversed>0 or max_gap>.001 else 0)
