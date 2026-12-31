extends Control
## Connect this signal to the existing game navigation; no game services are duplicated.
signal action_requested(action: StringName)
@onready var backdrop: SubViewportContainer = $FormnixMenuBackdrop

func _ready() -> void:
	for child: Node in $Menu/Margin/VBox.get_children():
		if child is Button and child.has_meta("action"):
			var action := StringName(child.get_meta("action"))
			child.pressed.connect(func() -> void: action_requested.emit(action))

func set_live_backdrop(scene: PackedScene, camera_node: NodePath, target_node: NodePath = NodePath()) -> void:
	backdrop.configure(scene, camera_node, target_node)
