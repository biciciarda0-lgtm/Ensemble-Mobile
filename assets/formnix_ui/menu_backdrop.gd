extends SubViewportContainer
## The actual game must supply a real background-only scene and camera path.
## Do not load a live multiplayer session or controls in the menu viewport.
@export var backdrop_scene: PackedScene
@export var camera_path: NodePath
@export_range(0.5, 1.0) var render_scale: float = 1.0
@export var orbit_target_path: NodePath
@export_range(0.0, 5.0) var degrees_per_second: float = 0.5
@onready var view: SubViewport = $SubViewport
var _camera: Camera3D
var _target: Node3D
var _scene: Node

func _ready() -> void:
	mouse_filter = Control.MOUSE_FILTER_IGNORE
	if OS.has_feature("android"):
		view.render_target_update_mode = SubViewport.UPDATE_DISABLED
		hide()
		return
	view.own_world_3d = true
	view.audio_listener_enable_3d = false
	stretch = true
	stretch_shrink = 1
	view.disable_3d = false
	view.scaling_3d_scale = render_scale
	if not backdrop_scene:
		backdrop_scene=load("res://assets/formnix_ui/lookout.tscn")
		camera_path=^"Camera"
		orbit_target_path=^"Focus"
	if backdrop_scene != null:
		configure(backdrop_scene, camera_path, orbit_target_path)

func configure(scene: PackedScene, camera_node: NodePath, target_node: NodePath = NodePath()) -> void:
	if not is_node_ready():
		await ready
	view.render_target_update_mode = SubViewport.UPDATE_DISABLED
	_camera = null
	_target = null
	if is_instance_valid(_scene):
		view.remove_child(_scene)
		_scene.queue_free()
	_scene = scene.instantiate()
	view.add_child(_scene)
	_camera = _scene.get_node_or_null(camera_node) as Camera3D
	if _camera == null:
		push_warning("FORMNIX: assign a camera in the menu backdrop scene.")
		return
	if not target_node.is_empty():
		_target = _scene.get_node_or_null(target_node) as Node3D
	_camera.make_current()
	view.render_target_update_mode = SubViewport.UPDATE_WHEN_VISIBLE

var elapsed:=0.
func _process(delta: float) -> void:
	if not is_visible_in_tree() or not is_instance_valid(_camera) or not is_instance_valid(_target):
		return
	elapsed+=delta
	var center := _target.global_position
	var offset := _camera.global_position - center
	if offset.length_squared() < 0.001:
		return
	_camera.global_position = center + offset.rotated(Vector3.UP, deg_to_rad(degrees_per_second) * delta * cos(elapsed*.11))
	_camera.look_at(center, Vector3.UP)
