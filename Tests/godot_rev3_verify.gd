extends SceneTree
# Runnable Godot 4.8 headless physical geometry verification script for Alpha 0.5.2 Part 2 REV4.
# Run with:
#   godot --headless --script res://Tests/godot_rev3_verify.gd

const MOTOR_SCENES := [
	"res://build_assets/Mechanics/Hinges/Motor.tscn",
	"res://build_assets/Mechanics/Hinges/MotorMini.tscn",
	"res://build_assets/Mechanics/Hinges/MotorStandard.tscn",
	"res://build_assets/Mechanics/Hinges/MotorSport.tscn",
	"res://build_assets/Mechanics/Hinges/MotorOffroad.tscn",
	"res://build_assets/Mechanics/Hinges/MotorHeavyDiesel.tscn",
	"res://build_assets/Mechanics/Hinges/MotorIndustrial.tscn",
]

func _init() -> void:
	var failed := 0
	for path in MOTOR_SCENES:
		var packed := load(path) as PackedScene
		if packed == null:
			push_error("FAIL: Could not load " + path)
			failed += 1
			continue
		var inst := packed.instantiate()
		var base := inst.get_node_or_null("Base")
		var head := inst.get_node_or_null("Head")
		var hinge := inst.get_node_or_null("Hinge") as HingeJoint3D
		if base == null or head == null or hinge == null:
			push_error("FAIL: Missing Base/Head/Hinge in " + path)
			failed += 1
			inst.free()
			continue

		var base_col := base.get_node_or_null("Base Collider") as CollisionShape3D
		var head_col := head.get_node_or_null("Head Collider") as CollisionShape3D
		if base_col == null or head_col == null:
			push_error("FAIL: Missing colliders in " + path)
			failed += 1
			inst.free()
			continue

		var base_box := base_col.shape as BoxShape3D
		var head_cyl := head_col.shape as CylinderShape3D
		if base_box == null or head_cyl == null:
			push_error("FAIL: Unexpected collider shape types in " + path)
			failed += 1
			inst.free()
			continue

		var base_min := base_col.position.y - base_box.size.y * 0.5
		var base_max := base_col.position.y + base_box.size.y * 0.5
		var head_min := head_col.position.y - head_cyl.height * 0.5
		var head_max := head_col.position.y + head_cyl.height * 0.5
		var gap := head_min - base_max

		if absf(base_min - (-0.25)) > 0.005 or absf(head_max - 0.25) > 0.005:
			push_error("FAIL: Cell bounds mismatch in %s (base_min=%.4f, head_max=%.4f)" % [path, base_min, head_max])
			failed += 1
		elif gap < 0.015:
			push_error("FAIL: Insufficient Base/Head clearance gap in %s (gap=%.4f m)" % [path, gap])
			failed += 1
		else:
			print("OK: %s | Base=[%.3f, %.3f] gap=%.3fm Head=[%.3f, %.3f] Hinge=%.3f" % [
				path.get_file(), base_min, base_max, gap, head_min, head_max, hinge.position.y
			])
		inst.free()

	var seat_packed := load("res://build_assets/Mechanics/Seat.tscn") as PackedScene
	if seat_packed != null:
		var seat := seat_packed.instantiate()
		var props = seat.get("Properties")
		if props != null and props.has(&"controlGroupsJson"):
			print("OK: Seat.tscn carries controlGroupsJson property.")
		else:
			push_error("FAIL: Seat.tscn missing controlGroupsJson property.")
			failed += 1
		seat.free()
	else:
		push_error("FAIL: Could not load Seat.tscn")
		failed += 1

	if failed > 0:
		push_error("REV4 Godot verify finished with %d failure(s)." % failed)
		quit(1)
	else:
		print("REV4 Godot verify passed all physical geometry checks.")
		quit(0)
