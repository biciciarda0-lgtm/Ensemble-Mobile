extends RefCounted

# Dev6.11 map frame [77,140]–[1047,1111]. Hand traced from the marked map.
const REGIONS = [
[77,140,245,140,297,164,284,228,133,376,148,650,125,728,77,724],
[320,210,325,140,1047,140,1047,1111,470,1111,464,987,483,836,532,818,611,920,703,968,793,971,849,942,907,824,880,729,940,684,979,602,970,533,894,471,866,386,779,309,690,326,646,250,468,179],
[304,320,423,243,482,243,569,282,507,290,464,329,467,371,558,418,473,412,385,430],
[198,455,234,421,277,420,315,445,343,536,320,599,262,604,201,530],
[197,720,221,676,259,654,352,655,373,684,346,713,295,726],
[656,457,700,405,748,373,806,399,830,454,796,515,753,571,719,504],
[847,597,871,541,928,582,879,612],
[749,739,772,649,830,681,820,754]]
var areas:Array[PackedVector2Array]=[]
func _init():
	for ring in REGIONS:
		var poly:=PackedVector2Array()
		for i in range(0,ring.size(),2):
			poly.append(Vector2(ring[i],ring[i+1]))
		areas.append(poly)
func marked(p:Vector3)->bool:
	var uv:=Vector2(77,140)+Vector2(p.x+1500,p.z+1500)*Vector2(970,971)/3000.
	for poly in areas:
		if Geometry2D.is_point_in_polygon(uv,poly): return true
	return false
