extends SceneTree
func _initialize():
 var s=load("res://assets/dev611/stands.res")
 var f=FileAccess.open("res://points",FileAccess.WRITE)
 for x in 15:
  for z in 15:
   var a=bytes_to_var(s.get_meta("cell_%d_%d"%[x,z]))
   for t in a.pines+a.broads:
    var p=t.origin
    var r=WorldData._get_road_info_raw(p.x,p.z)
    f.store_line(str(15*x+z," ",p.x," ",p.z," ",r.x-.5*r.y," ",t.basis.y.length()))
 quit()
