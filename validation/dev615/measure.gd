extends SceneTree
const W=preload("res://scenes/world/world_data.gd")
const Prev=preload("res://scenes/world/forest614.gd")
func _initialize():
 var bank=load("res://assets/dev614/models.res")
 for id in bank.get_meta_list():
  var m=bank.get_meta(id)
  if m is ArrayMesh:
   var parts=[]
   for i in m.get_surface_count():
    var a=m.surface_get_arrays(i)
    parts.append([m.surface_get_name(i),a[0].size(),a[12].size()/3 if a[12]!=null else -1])
   print(id," ",parts)
 var s=load("res://assets/dev611/stands.res")
 var f=FileAccess.open("res://points",FileAccess.WRITE)
 for x in 15:
  for z in 15:
   var a=bytes_to_var(s.get_meta("cell_%d_%d"%[x,z]))
   var b=Prev.KEEP[x*15+z].hex_decode()
   var n=-1
   for t in a.pines+a.broads:
    n+=1
    if not (b[n>>3] & (1<<(n%8))):continue
    var p=t.origin
    var slope=Vector2(W.get_height(p.x+2,p.z)-W.get_height(p.x-2,p.z),W.get_height(p.x,p.z+2)-W.get_height(p.x,p.z-2)).length()/4.
    var r=W._get_road_info_raw(p.x,p.z)
    f.store_line(str(15*x+z," ",n," ",p.x," ",p.z," ",slope," ",r.x-.5*r.y," ",W.get_biome_weights(p.x,p.z).y))
 quit()
