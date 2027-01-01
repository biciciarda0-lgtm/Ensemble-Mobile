extends SceneTree
const W=preload("res://scenes/world/world_data.gd")
# Run six shards with -- 0 through -- 5. Row-major pairs (elevation, signed asphalt edge).
func _initialize():
	W.ensure_roads()
	var k:=int(OS.get_cmdline_user_args()[0])
	var out:=FileAccess.open("/tmp/grid610_%d.bin"%k,FileAccess.WRITE)
	var row:=PackedFloat32Array()
	row.resize(6002)
	for z in range(-1500+k*500,-999+k*500):
		for i in 3001:
			var x:=i-1500
			var r:=W._get_road_info_raw(x,z)
			row[i*2]=W._get_height_with_road(x,z,r)
			row[i*2+1]=r.x-r.y*.5 if r.z<.5 else 100.
		out.store_buffer(row.to_byte_array())
	out.close()
	quit()
