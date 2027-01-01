extends Control

var expanded:=false
var target:=Vector2.INF
var pos:=Vector2.ZERO
var heading:=Vector2.UP
var wait:=0.
var world:Node3D
var routes:Array[Dictionary]=[]
var river:=PackedVector2Array()
var last_size:=Vector2.ZERO
var side:=142.

func _ready():
	mouse_filter=MOUSE_FILTER_STOP
	clip_contents=true
	visibility_changed.connect(func():
		if not is_visible_in_tree(): expanded=false; last_size=Vector2.ZERO)
	for road in WorldData.get_roads():
		var points:=PackedVector2Array(road.points)
		if road.kind!="dirt":
			routes.append({"points":points,"color":Color("dfe6e1")})
			continue
		for i in range(1,points.size()):
			var x:float=(points[i-1].x+points[i].x)*.5
			var tint:=Color("b57b56") if x>550. else Color("b4aca0") if x< -650. else Color("cc9e64")
			routes.append({"points":PackedVector2Array([points[i-1],points[i]]),"color":tint})
	var track:=PackedVector2Array()
	for z in range(-505,276,5): track.append(Vector2(WorldData.trail_x(z),z))
	routes.append({"points":track,"color":Color("aa8158")})
	for z in range(-1080,1361,24): river.append(Vector2(WorldData._river_center_x(z),z))

func _process(dt:float):
	if not is_visible_in_tree(): return
	wait-=dt
	if wait>0: return
	wait=.1
	var cam:=get_viewport().get_camera_3d()
	if not is_instance_valid(world):
		world=get_tree().get_first_node_in_group("footstep_surface") as Node3D
	if not world or not cam:
		size=Vector2.ZERO
		last_size=Vector2.ZERO
		target=Vector2.INF
		return
	var refpos:=world.to_local(cam.global_position)
	pos=Vector2(refpos.x,refpos.z)
	var forward:=-cam.global_basis.z
	heading=Vector2(forward.x,forward.z).normalized()
	var outer:=get_parent_control().size
	if last_size!=outer:
		last_size=outer
		side=minf(outer.y-98.,outer.x-96.) if expanded else 138.
		size=outer if expanded else Vector2.ONE*side
		position=Vector2.ZERO if expanded else Vector2(outer.x-165.,109.)
	queue_redraw()

func _gui_input(event):
	if not (event is InputEventScreenTouch or event is InputEventMouseButton): return
	accept_event()
	if not event.pressed: return
	if not expanded: expanded=true
	else:
		var p:Vector2=(event.position-size*.5)*3000./side
		if maxf(absf(p.x),absf(p.y))<=1500:
			target=Vector2.INF if target.distance_to(p)<75. else p
		expanded=false
	last_size=Vector2.ZERO
	wait=0.

func _draw():
	if not is_instance_valid(world):return
	var center:=size*.5
	var scale_m:=side/(3000. if expanded else 750.)
	var base:=center if expanded else center-pos*scale_m
	if expanded: draw_rect(Rect2(Vector2.ZERO,size),Color("071218ed"))
	var area:=Rect2(center-Vector2.ONE*side*.5,Vector2.ONE*side)
	draw_rect(area,Color("182d2dda"))
	var transform:=Transform2D(0.,Vector2.ONE*scale_m,0.,base)
	draw_set_transform_matrix(transform)
	draw_rect(Rect2(-1500,-1500,3000,3000),Color("344c42"))
	draw_rect(Rect2(-200,-200,400,400),Color("778183"))
	draw_rect(Rect2(WorldData.INDUSTRIAL_CENTER-WorldData.INDUSTRIAL_HALF,WorldData.INDUSTRIAL_HALF*2),Color("756454"))
	draw_circle(WorldData.LAKE_CENTER,WorldData.LAKE_RADIUS,Color("238da8"))
	draw_polyline(river,Color("238da8"),maxf(34.,2./scale_m),true)
	for r in routes:
		draw_polyline(r.points,r.color,(2.2 if expanded else 1.5)/scale_m,true)
	draw_set_transform_matrix(Transform2D.IDENTITY)
	draw_rect(area,Color("98c7c3"),false,1.5)
	if expanded:
		draw_string(ThemeDB.fallback_font,Vector2(0,32),"HARİTA    /    Hedef için dokun   •   Kapatmak için harita dışına dokun",HORIZONTAL_ALIGNMENT_CENTER,size.x,20)
		var labels:={"Merkez":Vector2.ZERO,"Sanayi":WorldData.INDUSTRIAL_CENTER,"Göl":WorldData.LAKE_CENTER,"Zirve":Vector2(-160,-1250),"Kanyon":Vector2(-800,850),"Orman":Vector2(940,-600)}
		for label in labels:
			var at:Vector2=transform*labels[label]+Vector2(-55.,6.)
			draw_string_outline(ThemeDB.fallback_font,at,label,HORIZONTAL_ALIGNMENT_CENTER,110.,17,4,Color.BLACK)
			draw_string(ThemeDB.fallback_font,at,label,HORIZONTAL_ALIGNMENT_CENTER,110.,17)
	if target.is_finite():
		var marker:Vector2=transform*target
		if not expanded: marker=center+(marker-center).limit_length(side*.44)
		draw_line(transform*pos,marker,Color("ffb456"),2.,true)
		draw_circle(marker,6.,Color("ffae3f"))
		draw_string(ThemeDB.fallback_font,Vector2(0,size.y-9),"%d m"%roundi(pos.distance_to(target)),HORIZONTAL_ALIGNMENT_CENTER,size.x,18)
	var point:=transform*pos
	draw_circle(point,9,Color("0a1f27"))
	draw_colored_polygon(PackedVector2Array([point+heading*12,point-heading*6+heading.orthogonal()*7,point-heading*6-heading.orthogonal()*7]),Color("40fff0"))
