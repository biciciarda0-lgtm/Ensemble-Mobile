class_name WorldPerfOverlay
extends CanvasLayer

## Optional, zero-overhead-when-hidden developer performance measurement overlay.
## Displays ONLY genuine real-time Godot Engine Performance monitors & OpenWorld stats.
## Toggle with F3 key or call toggle_overlay() from HUD settings.

@export var open_world_path: NodePath = NodePath("..")

var _panel: PanelContainer
var _label: Label
var _open_world: Node = null
var _update_timer := 0.0
var _enabled := false

func _ready() -> void:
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
	_panel.add_child(_label)
	add_child(_panel)

func _unhandled_input(event: InputEvent) -> void:
	if event is InputEventKey and event.pressed and not event.echo and event.keycode == KEY_F3:
		toggle_overlay()

func toggle_overlay() -> void:
	_enabled = not _enabled
	_times.clear()
	_cursor = 0
	_last_tick = 0
	_panel.visible = _enabled
	if _enabled:
		_refresh_metrics()

var _times := PackedFloat32Array()
var _last_tick := 0
var _cursor := 0

func _process(delta: float) -> void:
	if OS.has_feature("android"):
		_update_android_rate()
	# Zero measurement overhead when closed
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
		text += "RSS/PSS MB: %s | GPU est: %.0f MB\n" % [Engine.get_meta("process_mb", "-"), Performance.get_monitor(Performance.RENDER_VIDEO_MEM_USED) / 1048576.0]
	if _open_world and _open_world.has_method("get_perf_stats"):
		var s: Dictionary = _open_world.call("get_perf_stats")
		text += "Vis Chunks: %d / %d\n" % [s["vis_chunks"], s["max_vis_chunks"]]
		text += "Phys Tiles (1m): %d\n" % s["phys_tiles"]
		text += "Foliage Regions: %d / %d\n" % [s["foliage_regions"], s["max_foliage"]]
		text += "Jobs (run/ready): %d / %d\n" % [s["inflight_jobs"], s["ready_jobs"]]
		text += "Active: %d | Sleep: %d\n" % [s.get("active_vehicle_bodies", 0), s.get("sleeping_vehicle_bodies", 0)]
		text += "Last Build: %.2f ms" % s["last_build_ms"]

	_label.text = text

var _requested := -1
var _refresh_at := 0
var _policy: Object
func _notification(what: int) -> void:
	if what == NOTIFICATION_APPLICATION_RESUMED or what == NOTIFICATION_APPLICATION_FOCUS_IN:
		_requested = -1
		_refresh_at = Time.get_ticks_msec()+350

func _update_android_rate() -> void:
	if Time.get_ticks_msec() < _refresh_at:
		return
	_refresh_at = Time.get_ticks_msec()+500
	var fps := int(Engine.get_meta("requested_fps",-1))
	if fps == _requested or fps < 0:
		return
	_requested = fps
	if not Engine.has_singleton("AndroidRuntime") or not Engine.has_singleton("JavaClassWrapper"):
		return
	if not _policy:
		_policy = Engine.get_singleton("JavaClassWrapper").call("wrap","org.ensemble.FramePolicy")
	if _policy:
		var runtime = Engine.get_singleton("AndroidRuntime")
		_policy.request(runtime.getActivity(),fps)
