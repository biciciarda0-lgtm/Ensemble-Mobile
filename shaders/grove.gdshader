shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled;
uniform sampler2D leaf : source_color, filter_linear_mipmap, repeat_enable;
uniform float wind;
uniform float split = 0.;
varying float cover69;
void vertex() {
	cover69 = smoothstep(split-16.,split+16.,distance(CAMERA_POSITION_WORLD,MODEL_MATRIX[3].xyz));

	float phase = dot(MODEL_MATRIX[3].xz,vec2(.17,.23));
	float tip = max(VERTEX.y,0.);
	VERTEX.x += tip * wind * weather69.z * (sin(TIME*1.65+phase+tip*.32)+.27*sin(TIME*3.0+phase));
}
void fragment() {
	float noise69 = fract(52.982 * fract(dot(floor(FRAGCOORD.xy), vec2(.06711056,.00583715))));
	if (split>0. && cover69 > noise69) discard;
	vec4 texel = texture(leaf, UV);
	ALPHA = texel.a;
	ALPHA_SCISSOR_THRESHOLD = .42;
	ALBEDO = texel.rgb;
	ROUGHNESS = .87-.18*weather69.y;
	EMISSION = texel.rgb * mix(vec3(.048,.068,.11),vec3(.025,.034,.012),weather69.x);
	BACKLIGHT = texel.rgb * .28;
	if (!FRONT_FACING) { NORMAL = -NORMAL; }
}
