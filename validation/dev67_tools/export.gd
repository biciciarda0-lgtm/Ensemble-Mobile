extends SceneTree
func _initialize():
	WorldData.ensure_roads()
	var rn := RoadNetwork.new()
	var file := FileAccess.open("/tmp/road67.jsonl",FileAccess.WRITE)
	var id := 0
	for road in WorldData.get_roads():
		var closed: bool = road.get("closed",false)
		var pts := rn._sample_smooth_polyline(road.points,closed)
		var w: float = road.width*.5
		var dist := 0.
		for i in pts.size()-1:
			var length := pts[i].distance_to(pts[i+1])
			if length<.05: continue
			var section := []
			for j in [i,i+1]:
				var side := rn._side(pts,j,closed)
				for k in [-w-rn.SHOULDER_EXTRA_W,-w,w,w+rn.SHOULDER_EXTRA_W]:
					var p:Vector2 = pts[j]+side*k
					section.append([p.x,p.y])
			file.store_line(JSON.stringify([id,int(road.kind=="dirt"),dist,dist+length,section]))
			dist+=length
		id+=1
	file.close()
	rn.free()
	quit()
