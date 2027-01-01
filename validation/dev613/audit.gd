extends SceneTree
func _initialize():
	call_deferred("run")

func run():
	WorldData.ensure_roads()
	var w:=OpenWorld.new()
	var total:=0
	var trees:=0
	var fixed:=0
	var plants:=0
	var bad:=0
	var reversed:=0
	for x in 15:
		for z in 15:
			var d613=w._scatter(Vector2i(x,z))
			trees+=d613.pines.size()+d613.broads.size()
			fixed+=d613.pines_fixed.size()+d613.broads_fixed.size()
			for lod in 3:
				var d:=w._compute_visual_chunk_data(Vector2i(x,z),lod)
				for patch in d.patches.values():
					for t in patch:
						plants+=1
						if w.canopy(t.origin)==9: bad+=1
				var v:PackedVector3Array=d.verts
				var ids:PackedInt32Array=d.indices
				var n:int=[50,20,8][lod]
				for j in range(0,ids.size(),3):
					var a:=v[ids[j]]
					var normal:=(v[ids[j+1]]-a).cross(v[ids[j+2]]-a)
					if not normal.is_finite() or normal.length_squared()<1.e-10: bad+=1
					if j<n*n*6 and normal.y>=0: reversed+=1
					total+=1
	print("Trees ",trees," fixed ",fixed," plants ",plants)
	if trees<12000 or trees>14000 or trees+fixed!=55615: bad+=1
	print("TERRAIN613 triangles=",total," bad=",bad," reversed=",reversed)
	var roads:=RoadNetwork.new()
	roads._build_roads()
	var spans:=roads.spans
	var max_gap:=0.
	var deck:=0
	var rail:=0
	var intrusions:=0
	for i in range(0,spans.size(),3):
		var a:=spans[i]
		var normal:=(spans[i+1]-a).cross(spans[i+2]-a)
		if not normal.is_finite() or normal.length_squared()<1.e-10: bad+=1
		if absf(normal.normalized().y)<.001:
			rail+=1
			var center:Vector3=(a+spans[i+1]+spans[i+2])/3.
			var road:=WorldData._get_road_info_raw(center.x,center.z)
			if road.x<road.y*.35: intrusions+=1
			for j in 3:
				var v:=spans[i+j]
				var gap:=v.y-WorldData.road_grade(v.x,v.z)
				if gap<.079 or gap>.861: bad+=1
			continue
		deck+=1
		for j in 3:
			var p:=spans[i+j]
			max_gap=maxf(max_gap,absf(p.y-WorldData.road_grade(p.x,p.z)))
	print("BRIDGE613 deck=",deck," rails=",rail," intrusions=",intrusions," triangles=",spans.size()/3," max_grade_error=",max_gap," bad_total=",bad)
	roads.free()
	w.free()
	quit(1 if deck==0 or intrusions>0 or bad+reversed>0 or max_gap>.001 else 0)
