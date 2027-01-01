extends SceneTree
func _initialize() -> void:
	call_deferred("check")
func check() -> void:
	assert(root.has_node("BootTrace"), "boot autoload missing")
	assert(FileAccess.file_exists("user://boot_trace.txt"), "boot trace not persisted")
	var log := FileAccess.get_file_as_string("user://boot_trace.txt")
	assert(log.contains("GDScript autoload enter"), "missing entry stage")
	assert(ProjectSettings.get_setting("application/config/version") == "0.610.0-alpha.1")
	print("DEV610_BOOT_OK")
	quit()
