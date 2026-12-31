extends Node

func _enter_tree() -> void:
	# Keep the previous boot even if the process aborts before C# starts.
	var current := "user://boot_trace.txt"
	if FileAccess.file_exists(current):
		var previous := FileAccess.get_file_as_string(current)
		var old := FileAccess.open("user://boot_trace_previous.txt", FileAccess.WRITE)
		if old:
			old.store_string(previous)
			old.flush()
	var f := FileAccess.open(current, FileAccess.WRITE)
	if f:
		f.store_line(Time.get_datetime_string_from_system(true) + " GDScript autoload enter: " + OS.get_name() + " " + RenderingServer.get_current_rendering_method())
		f.flush()
	print("FORMNIX_BOOT GDScript autoload enter")
	if OS.has_feature("android") and Engine.has_singleton("JavaClassWrapper") and Engine.has_singleton("AndroidRuntime"):
		var bridge = Engine.get_singleton("JavaClassWrapper").call("wrap", "com.godot.game.BootTrace")
		if bridge:
			bridge.godotReady(Engine.get_singleton("AndroidRuntime").getActivity())
