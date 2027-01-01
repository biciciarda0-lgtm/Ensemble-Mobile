extends SceneTree

class Probe extends OpenWorld:
	func _ready() -> void:
		pass

func _initialize():
	call_deferred("run")

func run():
	WorldData.ensure_roads()
	var world = Probe.new()
	root.add_child(world)
	var total := 0
	var bad := 0
	var old := 0
	for x in range(-1500,1500,4):
		for z in range(-1500,1500,4):
			if WorldData.is_in_build_hub(x,z): continue
			var r = WorldData._get_road_info_raw(x,z)
			if r.x > r.y*.55 or WorldData.get_surface_type(x,z)!=1: continue
			var cached = WorldData.get_surface_type(floor(x/5.)*5.+2.5,floor(z/5.)*5.+2.5)
			var cells := PackedInt32Array()
			cells.resize(100)
			cells.fill(cached)
			world._phys_tiles[world._world_to_phys_tile(x,z)]={"surfaces":cells}
			total+=1
			if cached!=1: old+=1
			if world.tire_surface(Vector3(x,0,z))!=1: bad+=1
	print("Road samples ",total," coarse mismatches ",old," refined mismatches ",bad)
	world.free()
	quit(int(total<10000 or bad>0))
