shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled, diffuse_lambert, specular_disabled;
uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform float half_height;
uniform float split = 0.;
varying float cover69;
varying float frost;
varying float canopy_height;
void vertex(){
	frost = smoothstep(78.,108.,MODEL_MATRIX[3].y-80.4);
	cover69 = split < 1. ? 1. : smoothstep(split-19.,split+19.,distance(MAIN_CAM_INV_VIEW_MATRIX[3].xyz,MODEL_MATRIX[3].xyz));

	canopy_height=1.-UV.y;
	vec3 to_eye = CAMERA_POSITION_WORLD - MODEL_MATRIX[3].xyz;
	vec3 facing = normalize(vec3(to_eye.x,0.,to_eye.z+0.0001));
	vec3 side = vec3(facing.z,0.,-facing.x);
	vec3 local_dir = transpose(mat3(MODEL_MATRIX))*facing;
	float yaw=atan(local_dir.x,local_dir.z);
	vec3 ray=normalize(to_eye);
	float frame=mod(floor(yaw*2.54647909+.5),16.);
	if(ray.y>.38) frame=16.+mod(floor(yaw*1.27323954+.5),8.);
	if(ray.y>.92) {
		frame=24.;
		side=normalize(MODEL_MATRIX[0].xyz);
	}
	UV=(vec2(mod(frame,5.),floor(frame/5.))+mix(vec2(.002),vec2(.998),UV))/5.;
	vec3 up=normalize(mix(vec3(0.,1.,0.),cross(ray,side),smoothstep(.22,.72,ray.y)));
	vec3 wp=MODEL_MATRIX[3].xyz+side*VERTEX.x*length(MODEL_MATRIX[0].xyz)
		+(up*(VERTEX.y-half_height)+vec3(0.,half_height,0.))*length(MODEL_MATRIX[1].xyz);
	POSITION=PROJECTION_MATRIX*VIEW_MATRIX*vec4(wp,1.);
	NORMAL=vec3(0.,1.,0.);
}
void fragment() {
	float noise69 = fract(52.982 * fract(dot(floor(FRAGCOORD.xy), vec2(.06711056,.00583715))));
	if (cover69 <= noise69) discard;
	vec4 tex = texture(atlas,UV);
	if(tex.a<.32) discard;
	ALBEDO=mix(tex.rgb,vec3(.77,.84,.91),frost*.65*smoothstep(.06,.3,canopy_height));
	EMISSION=ALBEDO*mix(vec3(.048,.068,.11),vec3(.025,.034,.012),weather69.x);
	ROUGHNESS=.94;
}
