shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled, unshaded;
uniform sampler2D atlas : source_color, filter_linear_mipmap, repeat_disable;
uniform float split = 0.;
varying float cover69;
varying float frost;
varying float canopy_height;
void vertex(){
	frost = smoothstep(78.,108.,MODEL_MATRIX[3].y-80.4);
	cover69 = split < 1. ? 1. : smoothstep(split-5.,split+5.,distance(CAMERA_POSITION_WORLD,MODEL_MATRIX[3].xyz));

	canopy_height=1.-UV.y;
	vec3 to_eye = CAMERA_POSITION_WORLD - MODEL_MATRIX[3].xyz;
	vec3 facing = normalize(vec3(to_eye.x,0.,to_eye.z+0.0001));
	vec3 side = vec3(facing.z,0.,-facing.x);
	vec3 local_dir = transpose(mat3(MODEL_MATRIX))*facing;
	float frame = mod(floor(atan(local_dir.x,local_dir.z)*1.27323954+0.5),8.);
	UV = (vec2(mod(frame,4.),floor(frame/4.))+mix(vec2(0.006),vec2(0.994),UV))/vec2(4.,2.);
	float tilt = smoothstep(.62,.98,abs(normalize(to_eye).y));
	vec3 up = mix(vec3(0.,1.,0.),normalize(cross(normalize(to_eye),side)),tilt);
	vec3 wp = MODEL_MATRIX[3].xyz + side*VERTEX.x*length(MODEL_MATRIX[0].xyz)
		+ (up*(VERTEX.y-4.5)+vec3(0.,4.5,0.))*length(MODEL_MATRIX[1].xyz);
	POSITION = PROJECTION_MATRIX * VIEW_MATRIX * vec4(wp,1.);
	NORMAL = vec3(0.,1.,0.);
}
void fragment() {
	float noise69 = fract(52.982 * fract(dot(floor(FRAGCOORD.xy), vec2(.06711056,.00583715))));
	if (cover69 <= noise69) discard;
	vec4 tex = texture(atlas,UV);
	// Atlas already includes the baked key light. Retain depth fog, avoid relighting it.
	// The baked atlas has very dark linear midtones. Lift only foliage
	// interiors, retain silhouette alpha and roll off the bright sky-facing tips.
	vec3 raw = max(tex.rgb,vec3(0.));
	float canopy = smoothstep(.06,.30,canopy_height);
	vec3 lifted = (raw*.68+sqrt(raw)*.22)*mix(vec3(1.),vec3(.71,1.,.6),canopy);
	vec3 floor_color = mix(vec3(.048,.033,.021),vec3(.057,.092,.034),canopy);
	vec3 base = min(max(lifted,floor_color),vec3(.17,.27,.105));
	base = mix(base,vec3(.70,.77,.86),frost*canopy*(.43+.38*smoothstep(.04,.22,raw.g)));
	vec3 night = base*vec3(.29,.34,.51)+vec3(.011,.019,.026);
	ALBEDO = mix(night,base*(1.-.27*weather69.w),weather69.x);
	if (tex.a < .36) discard;
	ROUGHNESS = 1.;
}
