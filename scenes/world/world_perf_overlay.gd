class_name WorldPerfOverlay
extends CanvasLayer

## Optional overlay with a bounded automatic hitch recorder.
## Displays ONLY genuine real-time Godot Engine Performance monitors & OpenWorld stats.
## Toggle with F3 key or call toggle_overlay() from HUD settings.

@export var open_world_path: NodePath = NodePath("..")

var _panel: PanelContainer
var _label: Label
var _open_world: Node = null
var _update_timer := 0.0
var _enabled := false

func _ready() -> void:
	if DisplayServer.get_name()!="headless":
		RenderingServer.viewport_set_measure_render_time(get_viewport().get_viewport_rid(),true)
	layer = 90
	_open_world = get_node_or_null(open_world_path)

	_panel = PanelContainer.new()
	_panel.name = "PerfPanel"
	_panel.visible = false
	_panel.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_panel.position = Vector2(18, 76)
	var style := StyleBoxFlat.new()
	style.bg_color = Color(0.05, 0.07, 0.11, 0.78)
	style.corner_radius_top_left = 8
	style.corner_radius_top_right = 8
	style.corner_radius_bottom_left = 8
	style.corner_radius_bottom_right = 8
	style.content_margin_left = 12
	style.content_margin_right = 12
	style.content_margin_top = 8
	style.content_margin_bottom = 8
	_panel.add_theme_stylebox_override("panel", style)

	_label = Label.new()
	_label.mouse_filter = Control.MOUSE_FILTER_IGNORE
	_label.add_theme_font_size_override("font_size", 14)
	_label.add_theme_color_override("font_color", Color(0.88, 0.96, 0.90))
	var stack:=VBoxContainer.new()
	_panel.add_child(stack)
	stack.add_child(_label)
	if _open_world and _open_world.has_method("set_visual_probe"):
		var buttons:=HBoxContainer.new()
		stack.add_child(buttons)
		for kind:String in ["grass","trees","shadow","lod"]:
			var b:=Button.new()
			b.text={"grass":"Çim","trees":"Bitki","shadow":"Gölge","lod":"3D"}[kind]
			b.toggle_mode=true
			b.button_pressed=true
			b.custom_minimum_size=Vector2(61,48)
			b.focus_mode=Control.FOCUS_NONE
			b.toggled.connect(_probe.bind(kind))
			buttons.add_child(b)
			_buttons.append(b)
	var diff:=CheckButton.new()
	diff.text="Otomatik diferansiyel"
	diff.button_pressed=bool(Engine.get_meta("diff613",true))
	diff.toggled.connect(func(on:bool): Engine.set_meta("diff613",on))
	stack.add_child(diff)
	var copy:=Button.new()
	copy.text="Kayıtları kopyala"
	copy.pressed.connect(_copy610)
	var controls:=HBoxContainer.new()
	stack.add_child(controls)
	controls.add_child(copy)
	_test=Button.new()
	_test.text="FPS testi"
	_test.pressed.connect(_toggle_run)
	controls.add_child(_test)
	add_child(_panel)

var _buttons:Array[Button]=[]
var _shadow_was_on:=false
func _probe(active:bool,kind:String) -> void:
	record610("PROBE615 %s %s"%[kind,active])
	_times.clear()
	_cursor=0
	_last_tick=0
	if kind=="shadow":
		Engine.set_meta("probe612",active)
		var sun:=get_tree().root.find_child("SunLight",true,false) as DirectionalLight3D
		if sun:
			if not active: _shadow_was_on=sun.shadow_enabled
			sun.shadow_enabled=active and _shadow_was_on
	else:
		_open_world.call("set_visual_probe",kind,active)

func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo and event.keycode == KEY_F3:
		toggle_overlay()

func toggle_overlay() -> void:
	_enabled = not _enabled
	_times.clear()
	_cursor = 0
	_last_tick = 0
	_panel.visible = _enabled
	if not _enabled:
		if _step>=0: _stop_run(false)
		for b in _buttons: b.button_pressed=true
	if _enabled:
		_refresh_metrics()

var _times := PackedFloat32Array()
var _last_tick := 0
var _cursor := 0

func _process(delta: float) -> void:
	if OS.has_feature("android"):
		_update_android_rate()
	if _step>=0: _measure_run()
	else: _capture610(Time.get_ticks_usec())
	if delta>.12 and _previous_us>_stall_next:
		_stall_next=_previous_us+3000000
		record610("STALL618 dt=%.3f physics_ticks=%d max_steps=%d"%[delta,Engine.physics_ticks_per_second,Engine.max_physics_steps_per_frame])
	if not _enabled:
		return
	var now := Time.get_ticks_usec()
	if _last_tick > 0 and now - _last_tick < 500000:
		var ms := (now - _last_tick) * 0.001
		if _times.size() < 240:
			_times.append(ms)
		else:
			_times[_cursor] = ms
			_cursor = (_cursor + 1) % 240
	_last_tick = now
	_update_timer += delta
	if _update_timer >= 0.25:
		_update_timer = 0.0
		_refresh_metrics()

func _refresh_metrics() -> void:
	var fps := Engine.get_frames_per_second()
	var frame_ms := Performance.get_monitor(Performance.TIME_PROCESS) * 1000.0
	var phys_ms := Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS) * 1000.0
	var draws := int(Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME))
	var mem_mb := Performance.get_monitor(Performance.MEMORY_STATIC) / (1024.0 * 1024.0)

	var text := "%.1f Hz | req %d | cap %d | VS %d\n" % [DisplayServer.screen_get_refresh_rate(), Engine.get_meta("requested_fps", -1), Engine.max_fps, DisplayServer.window_get_vsync_mode()]
	text += "FPS: %d | Process: %.2f ms\n" % [fps, frame_ms]
	if _times.size() >= 30:
		var ordered := _times.duplicate()
		ordered.sort()
		var n := ordered.size()
		text += "P95/99 %.1f/%.1f ms | %.1fk prim\n" % [ordered[ceili(n*.95)-1], ordered[ceili(n*.99)-1], Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME)*.001]
	text += "Physics: %.2f ms (%d Hz)\n" % [phys_ms, Engine.physics_ticks_per_second]
	text += "Draw Calls: %d | Static: %.1f MB\n" % [draws, mem_mb]

	if OS.has_feature("android"):
		text += "Game Mode %d | retries %d\n" % [Engine.get_meta("game_mode615",-1),_attempts]
		text += "Frame API %s | thermal %d\n" % ["missing" if _missing_policy else ("sent" if _policy else "waiting"), _policy.getThermal() if _policy else -1]
		text += "RSS/PSS MB: %s | GPU est: %.0f MB\n" % [Engine.get_meta("process_mb", "-"), Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0]
	if _open_world and _open_world.has_method("get_perf_stats"):
		var s: Dictionary = _open_world.call("get_perf_stats")
		text += "Loaded chunks: %d / %d\n" % [s["vis_chunks"], s["max_vis_chunks"]]
		text += "Phys Tiles (1m): %d\n" % s["phys_tiles"]
		text += "Foliage Regions: %d / %d\n" % [s["foliage_regions"], s["max_foliage"]]
		text += "2D / 3D eligible: %d / %d\n"%[s.fixed_cards,s.tree_candidates]
		text += "Queue grass/tree: %d / %d\n" % [s.get("grass_queue",0),s.get("tree_queue",0)]
		text += "Jobs (run/ready): %d / %d\n" % [s["inflight_jobs"], s["ready_jobs"]]
		text += "Active: %d | Sleep: %d\n" % [s.get("active_vehicle_bodies", 0), s.get("sleeping_vehicle_bodies", 0)]
		text += "Last Build: %.2f ms" % s["last_build_ms"]

	if DisplayServer.get_name()!="headless":
		var rid:=get_viewport().get_viewport_rid()
		var gpu:=RenderingServer.viewport_get_measured_render_time_gpu(rid)
		var cpu:=RenderingServer.viewport_get_measured_render_time_cpu(rid)
		text+="\nRender CPU/GPU ms: %s / %s" % ["%.2f"%cpu if cpu>0 else "—","%.2f"%gpu if gpu>0 else "—"]
	text+="\nSpike %d | son %.1f ms"%[_spikes,_last_spike]
	_label.text = text

var _next_thermal:=0
var _requested := -1
var _paused618 := false
var _unfocused618 := false
var _refresh_at := 0
var _policy: Object
var _missing_policy := false
var _confirm_at := 0
var _retry_at := 0
var _attempts := 0
func _notification(what: int) -> void:
	if what == NOTIFICATION_APPLICATION_PAUSED:
		_paused618 = true
		if _step>=0: _stop_run(false)
	if what == NOTIFICATION_APPLICATION_FOCUS_OUT: _unfocused618 = true
	if what == NOTIFICATION_APPLICATION_FOCUS_IN: _unfocused618 = false
	if what == NOTIFICATION_APPLICATION_RESUMED: _paused618 = false
	if what in [NOTIFICATION_APPLICATION_PAUSED, NOTIFICATION_APPLICATION_RESUMED, NOTIFICATION_APPLICATION_FOCUS_OUT, NOTIFICATION_APPLICATION_FOCUS_IN] and OS.has_feature("android"):
		record610("SURFACE618 event=%d vs=%d hz=%.1f"%( [what,DisplayServer.window_get_vsync_mode(),DisplayServer.screen_get_refresh_rate()] ))
	if what == NOTIFICATION_APPLICATION_RESUMED or what == NOTIFICATION_APPLICATION_FOCUS_IN:
		_previous_us=0
		_requested = -1
		_times.clear()
		_cursor = 0
		_last_tick = 0
		_refresh_at = Time.get_ticks_msec()+350

func _update_android_rate() -> void:
	if _paused618 or _unfocused618: return
	if Time.get_ticks_msec() < _refresh_at:
		return
	_refresh_at = Time.get_ticks_msec()+500
	var fps := int(Engine.get_meta("requested_fps",-1))
	if fps < 0 or _missing_policy:
		return
	if _policy and Time.get_ticks_msec()>=_next_thermal:
		_next_thermal=Time.get_ticks_msec()+5000
		_policy.sample(Engine.get_singleton("AndroidRuntime").getActivity())
		Engine.set_meta("game_mode615",_policy.getMode())
	if fps != _requested:
		_confirm_at = Time.get_ticks_msec()+1800
		_attempts=0
		_retry_at=Time.get_ticks_msec()+5000
	elif _confirm_at > 0 and Time.get_ticks_msec() >= _confirm_at:
		_confirm_at = 0
	elif _attempts<3 and Time.get_ticks_msec()>_retry_at and _policy and (not _policy.wasDelivered() or DisplayServer.screen_get_refresh_rate()+1.<(_policy.getMaxRate() if fps==0 else minf(fps,_policy.getMaxRate()))):
		_attempts+=1
		_retry_at=Time.get_ticks_msec()+10000
	else:
		return
	_requested = fps
	if not Engine.has_singleton("AndroidRuntime") or not Engine.has_singleton("JavaClassWrapper"):
		return
	if not _policy:
		_policy = Engine.get_singleton("JavaClassWrapper").call("wrap","org.ensemble.FramePolicy")
	if not _policy:
		_missing_policy = true
		return
	if _policy:
		var runtime = Engine.get_singleton("AndroidRuntime")
		_policy.request(runtime.getActivity(),fps)

# Retain only recent events. No synchronous disk writes while driving.
var _previous_us:=0
var _baseline_ms:=0.
var _next_event:=0
var _events:=PackedStringArray()
var _heap:=0.
var _spikes:=0
var _last_spike:=0.
func record610(event:String)->void:
	if _events.size()>=96: _events.remove_at(0)
	_events.append("%d %s"%[Time.get_ticks_msec(),event])
	print(event)

var _stall_next:=0
var _plateau:=0
var _period:=0.
var _last_vote:=0
func _capture610(now:int)->void:
	var ms:=(now-_previous_us)*.001
	_previous_us=now
	if ms>2000. or _baseline_ms==0. or now<1000000:
		_plateau=0
		_baseline_ms=clampf(ms,8.,33.)
		return
	var request:=int(Engine.get_meta("requested_fps",0))
	if ms>=22. and ms<95. and (request==0 or ms>1250./request):
		_plateau=(_plateau+1) if absf(ms-_period)<2. else 1
		_period=ms
		if _plateau>=15 and now-_last_vote>12000000:
			var rid613:=get_viewport().get_viewport_rid()
			var cpu613:=RenderingServer.viewport_get_measured_render_time_cpu(rid613)
			var gpu613:=RenderingServer.viewport_get_measured_render_time_gpu(rid613)
			var physics613:=Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS)*1000.
			record610("PACE613 cpu=%.2f gpu=%.2f physics=%.2f cap=%d thermal=%s"%[cpu613,gpu613,physics613,Engine.max_fps,_policy.getThermal() if _policy else -1])
			_last_vote=now
			record610("PACE612 stable_ms=%.2f requested=%d actual_hz=%.1f vs=%d"%[ms,request,DisplayServer.screen_get_refresh_rate(),DisplayServer.window_get_vsync_mode()])
			# Missing timers are not proof of spare GPU time. Avoid repeated
			# refresh votes while throttled or actively filling the frame budget.
			var thermal := int(_policy.getThermal()) if _policy else -1
			if OS.has_feature("android") and thermal >= 0 and thermal < 3 and gpu613 > 0. and maxf(physics613, maxf(cpu613, gpu613)) < ms * .82:
				_requested=-1
				if Engine.max_fps>0 and (request==0 or Engine.max_fps<request): Engine.max_fps=request
	else: _plateau=0
	var spike:=ms>maxf(19.,_baseline_ms*1.55)
	_baseline_ms=lerpf(_baseline_ms,minf(ms,_baseline_ms*1.25),.065)
	if not spike or now<_next_event or not _open_world or not _open_world.has_method("get_perf_stats"): return
	_next_event=now+240000
	var stats:Dictionary=_open_world.call("get_perf_stats")
	if stats.stream_ms>8. or Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS)>.008:
		record610("STREAM618 us phys/mesh/region/scan/green "+str(stats.get("stream_parts_us",[])))
		record610("DETAIL618 us focus/center/schedule/models/switch/grass "+str(stats.get("detail_us",[])))
	var rid:=get_viewport().get_viewport_rid()
	var cpu:=RenderingServer.viewport_get_measured_render_time_cpu(rid)
	var gpu:=RenderingServer.viewport_get_measured_render_time_gpu(rid)
	var cam:=get_viewport().get_camera_3d()
	var heap:=Performance.get_monitor(Performance.MEMORY_STATIC)
	_spikes+=1
	_last_spike=ms
	record610("SPIKE618 ms=%.2f cpu=%.2f gpu=%.2f physics=%.2f stream=%.2f lod=%d/%d ready=%d bodies=%d draws=%d memMB=%.1f deltaKB=%.1f req=%d cap=%d vs=%d hz=%.1f cam=%s"%[
		ms,cpu,gpu,Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS)*1000.,
		stats.stream_ms,stats.grass_queue,stats.tree_queue,stats.ready_jobs,stats.active_vehicle_bodies,
		Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME),heap/1048576.,(heap-_heap)/1024. if _heap>0 else 0.,
		Engine.get_meta("requested_fps",-1),Engine.max_fps,DisplayServer.window_get_vsync_mode(),DisplayServer.screen_get_refresh_rate(),
		str(cam.global_position) if cam else "-"])
	_heap=heap

func _copy610()->void:
	DisplayServer.clipboard_set("FORMNIX Dev6.18\n"+_report+"\n"+"\n".join(_events))

# One changed factor per sample, with repeated baseline to expose drift.
const PHASES=["base","lod","trees","grass","shadow","shade","water","terrain","repeat"]
func _exit_tree()->void:
	if _step>=0 and is_instance_valid(_open_world): _stop_run(false)

var _test:Button
var _step:=-1
var _since:=0
var _stamp:=0
var _frames:=PackedFloat32Array()
var _report:=""
var _sums:=PackedFloat64Array()
var _saved:Array[bool]=[]
var _source_camera:Camera3D
var _test_camera:Camera3D
var _camera:Transform3D
var _moved:=false

func _toggle_run()->void:
	if _step>=0:
		_stop_run(false)
		return
	var camera:=get_viewport().get_camera_3d()
	if not camera or _buttons.size()!=4: return
	_camera=camera.global_transform
	_source_camera=camera
	_test_camera=Camera3D.new()
	for prop in ["projection","keep_aspect","near","far","size","fov","frustum_offset","h_offset","v_offset","cull_mask","environment","attributes","compositor"]:
		_test_camera.set(prop,camera.get(prop))
	_test_camera.transform=_camera
	add_child(_test_camera)
	_test_camera.make_current()
	_saved.clear()
	for b in _buttons:
		_saved.append(b.button_pressed)
		b.button_pressed=true
		b.disabled=true
	_report="viewport=%s scale3d=%.3f hz=%.1f physics=%d cap=%d camera=%s\n"%[get_viewport().get_visible_rect().size,get_viewport().scaling_3d_scale,DisplayServer.screen_get_refresh_rate(),Engine.physics_ticks_per_second,Engine.max_fps,_camera]
	_report+="phase,n,fps,p50_ms,p95_ms,p99_ms,cpu_ms,gpu_ms,phys_ms,draws,prims,stream_ms,thermal,moved,queue\n"
	_step=0
	_begin_sample()

func _set_phase(active:bool)->void:
	var kind:String=PHASES[_step]
	if kind not in ["base","repeat"]: _probe(active,kind)

func _begin_sample()->void:
	_set_phase(false)
	_since=Time.get_ticks_usec()
	_stamp=0
	_frames.clear()
	_sums=PackedFloat64Array([0.,0.,0.,0.,0.,0.])
	_moved=false
	if _policy: _policy.markPhase(_step+1)
	_test.text="Durdur %d/9"%(_step+1)

func _measure_run()->void:
	var now:=Time.get_ticks_usec()
	if not is_instance_valid(_source_camera) or get_viewport().get_camera_3d()!=_test_camera:
		_stop_run(false)
		return
	var elapsed:=now-_since
	if elapsed<2000000: return
	if _stamp==0:
		var state:Dictionary=_open_world.call("get_perf_stats")
		if (state.tree_queue+state.grass_queue+state.inflight_jobs)>0 and elapsed<7000000: return
		_stamp=now
		_since=now-2000000
		return
	_frames.append((now-_stamp)*.001)
	_stamp=now
	var cam:=get_viewport().get_camera_3d()
	if not cam or not cam.global_transform.is_equal_approx(_camera): _moved=true
	var rid:=get_viewport().get_viewport_rid()
	_sums[0]+=RenderingServer.viewport_get_measured_render_time_cpu(rid)
	_sums[1]+=RenderingServer.viewport_get_measured_render_time_gpu(rid)
	_sums[2]+=Performance.get_monitor(Performance.TIME_PHYSICS_PROCESS)*1000.
	_sums[3]+=Performance.get_monitor(Performance.RENDER_TOTAL_DRAW_CALLS_IN_FRAME)
	_sums[4]+=Performance.get_monitor(Performance.RENDER_TOTAL_PRIMITIVES_IN_FRAME)
	_sums[5]+=float(_open_world.get("_stream_last_us"))*.001
	if elapsed<6000000: return
	_frames.sort()
	var n:=_frames.size()
	var stats:Dictionary=_open_world.call("get_perf_stats")
	_report+="%s,%d,%.2f,%.2f,%.2f,%.2f,%.2f,%.2f,%.2f,%.0f,%.0f,%.3f,%d,%s,%d\n"%[PHASES[_step],n,n*1000000./(elapsed-2000000),_frames[ceili(n*.50)-1],_frames[ceili(n*.95)-1],_frames[ceili(n*.99)-1],_sums[0]/n,_sums[1]/n,_sums[2]/n,_sums[3]/n,_sums[4]/n,_sums[5]/n,_policy.getThermal() if _policy else -1,str(_moved),stats.tree_queue+stats.grass_queue+stats.inflight_jobs]
	if _step==PHASES.size()-1:
		_stop_run(true)
		return
	_set_phase(true)
	_step+=1
	_begin_sample()

func _stop_run(done:bool)->void:
	_set_phase(true)
	_step=-1
	if is_instance_valid(_test_camera):
		if _test_camera.current and is_instance_valid(_source_camera) and _source_camera.is_inside_tree():
			_source_camera.make_current()
		_test_camera.queue_free()
	_test_camera=null
	_source_camera=null
	_previous_us=0
	if _policy: _policy.markPhase(0)
	for i in _buttons.size():
		_buttons[i].disabled=false
		_buttons[i].button_pressed=_saved[i]
	_test.text="Bitti · tekrar" if done else "FPS testi"
	if done:
		var file:=FileAccess.open("user://FORMNIX-Dev6.18.csv",FileAccess.WRITE)
		if file:
			file.store_string(_report)
			file.close()
		_copy610()
