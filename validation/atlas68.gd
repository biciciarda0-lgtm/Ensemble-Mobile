extends SceneTree
func _initialize():
	for kind in ["pine","broad"]:
		var atlas:=Image.create(1024,512,false,Image.FORMAT_RGBA8)
		for i in 8:
			var src:=Image.load_from_file(ProjectSettings.globalize_path("res://../"+kind+str(i)+".png"))
			assert(src!=null and src.get_width()==256)
			src.convert(Image.FORMAT_RGBA8)
			atlas.blit_rect(src,Rect2i(0,0,256,256),Vector2i(i%4,i/4)*256)
		atlas.fix_alpha_edges()
		assert(atlas.save_png("res://assets/dev68/"+kind+".png")==OK)
	quit()
