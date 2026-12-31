shader_type spatial;
render_mode cull_disabled, diffuse_lambert;
uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_disable;
void vertex(){
	vec3 to_eye = CAMERA_POSITION_WORLD - MODEL_MATRIX[3].xyz;
	vec3 facing = normalize(vec3(to_eye.x,0.,to_eye.z+0.0001));
	vec3 side = vec3(facing.z,0.,-facing.x);
	vec3 local_dir = transpose(mat3(MODEL_MATRIX))*facing;
	float frame = mod(floor(atan(local_dir.x,local_dir.z)*1.27323954+0.5),8.);
	UV = (vec2(mod(frame,4.),floor(frame/4.))+mix(vec2(0.006),vec2(0.994),UV))/vec2(4.,2.);
	vec3 wp = MODEL_MATRIX[3].xyz + side*VERTEX.x*length(MODEL_MATRIX[0].xyz) + MODEL_MATRIX[1].xyz*VERTEX.y;
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(wp,1.);
	NORMAL = vec3(0.,1.,0.);
}
void fragment(){
	vec4 tex = texture(atlas,UV);
	ALBEDO = tex.rgb;
	ALPHA = tex.a;
	ALPHA_SCISSOR_THRESHOLD = .36;
	ROUGHNESS = 1.;
}
