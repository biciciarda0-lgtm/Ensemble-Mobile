extends SceneTree
# Bake once from the same filtered transforms used by the renderer.
const N := 1536
func _initialize():
	WorldData.ensure_roads()
	var world := OpenWorld.new()
	var grid := PackedFloat32Array()
	grid.resize(N*N)
	var count := 0
	var selected := 0
	var fixed := 0
	var centers := PackedInt32Array()
	for mask in OpenWorld.Forest617.KEEP:
		for byte in mask.hex_decode():
			for bit in 8: selected += (byte >> bit) & 1
	for x in 15:
		for z in 15:
			var data := world._scatter(Vector2i(x,z),false)
			for kind in ["pines","broads","pines_fixed","broads_fixed"]:
				for t:Transform3D in data[kind]:
					count += 1
					if kind.ends_with("fixed"): fixed += 1
					var uv := (Vector2(t.origin.x,t.origin.z)+Vector2.ONE*1500.)*(N/3000.)-Vector2.ONE*.5
					var radius := clampf(t.basis.x.length()*(1.38 if kind.begins_with("pines") else 1.72),1.1,3.8)
					var cx := roundi(uv.x)
					var cy := roundi(uv.y)
					centers.append(clampi(cy,0,N-1)*N+clampi(cx,0,N-1))
					var reach := ceili(radius*2.6)
					for j in range(maxi(0,cy-reach),mini(N,cy+reach+1)):
						for i in range(maxi(0,cx-reach),mini(N,cx+reach+1)):
							var d := uv.distance_squared_to(Vector2(i,j))/(radius*radius)
							grid[j*N+i] += .59*exp(-d*1.55)+.095*exp(-d*.48)
	var bytes := PackedByteArray()
	bytes.resize(N*N)
	for i in grid.size(): bytes[i] = roundi(255.*minf(1.,grid[i]))
	var missed := 0
	for i in centers:
		if bytes[i]<75: missed+=1
	var image := Image.create_from_data(N,N,false,Image.FORMAT_L8,bytes)
	var path := "res://assets/dev614/shade618.png"
	var ok := image.save_png(path)==OK if "--bake" in OS.get_cmdline_user_args() else Image.load_from_file(path).get_data()==bytes
	print("SHADE618 mask=",selected," filtered=",count," fixed=",fixed," missed=",missed," match=",ok)
	world.free()
	quit(int(not ok or selected!=7786 or missed!=0 or count==0))
