extends SceneTree

func _initialize():
	WorldData.ensure_roads()
	var w := OpenWorld.new()
	w._grove.set_tier(2)
	var task := WorkerThreadPool.add_task(w._warm_herbs)
	var best := {}
	var population := -1
	for x in 15:
		for z in 15:
			var data := w._scatter(Vector2i(x,z))
			if data.pines.size()+data.broads.size()>population:
				population = data.pines.size()+data.broads.size()
				best = data
	WorkerThreadPool.wait_for_task_completion(task)
	assert(w._herb_sources.size()==43 and not w._herb_sources.has(null))
	var worker := WorkerThreadPool.add_task(func(): best.textures = w._grove.warm_region(best))
	WorkerThreadPool.wait_for_task_completion(worker)
	var loaded: Dictionary = best
	assert(loaded.textures.size()>0 and not loaded.textures.has(null))
	var node := Node3D.new()
	var entry := {"data":loaded,"node":node,"tier":2,"distance":w._foliage_distance,"far":false}
	w._foliage_regions[best.key] = entry
	w._switch_trees(entry,false)
	assert(entry.billboards.visible)
	var steps := 0
	while not w._tree_builds.is_empty():
		var count: int = w._tree_builds[best.key].jobs.size()
		w._step_tree_build(Time.get_ticks_usec())
		steps+=1
		if w._tree_builds.has(best.key): assert(count-w._tree_builds[best.key].jobs.size()<=4)
		assert(steps<200)
	var instances := 0
	for batch in entry.models.get_children(): instances+=batch.multimesh.instance_count
	assert(instances==3*population and entry.models.visible and not entry.billboards.visible)
	for i in 100: w._switch_trees(entry,i%2==0)
	assert(w._tree_builds.is_empty() and entry.models.visible)
	print("STREAM618_PASS trees=",population," frames=",steps," instances=",instances," switches=100")
	node.free()
	w.free()
	quit()
