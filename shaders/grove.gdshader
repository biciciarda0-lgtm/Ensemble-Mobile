shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled;
uniform sampler2D leaf : source_color, filter_linear_mipmap, repeat_enable;
uniform bool card = false;
uniform bool neutral = false;
uniform bool bark = false;
uniform float wind;
varying float exposure;
uniform float split = 0.;
varying float cover69;
varying float frost;
varying float lower_shade;
void vertex() {
	vec3 local_pos=MODEL_MATRIX[3].xyz-vec3(460.,80.4,-736.);
	frost = smoothstep(78.,108.,local_pos.y)*(1.-smoothstep(-680.,-340.,local_pos.z));
	lower_shade = neutral ? 0. : (1.-smoothstep(0.,7.,VERTEX.y));
	cover69 = split<=0. ? 0. : smoothstep(split-8.,split+8.,distance(MAIN_CAM_INV_VIEW_MATRIX[3].xyz,MODEL_MATRIX[3].xyz));

	// A fully hidden instance becomes degenerate before rasterization.
	if (split>0. && (card ? cover69<=0. : cover69>=1.)) VERTEX=vec3(0.);
	exposure = abs(normalize(MODEL_NORMAL_MATRIX * NORMAL).y);
	float phase = dot(MODEL_MATRIX[3].xz,vec2(.17,.23));
	float tip = max(VERTEX.y,0.);
	if (wind>0. && tip>0.) VERTEX.x += tip * wind * weather69.z * (sin(TIME*1.65+phase+tip*.32)+.27*sin(TIME*3.0+phase));
}
void fragment() {
	if (split>0. && cover69>0. && cover69<1.) {
	float noise69 = fract(52.982 * fract(dot(floor(FRAGCOORD.xy), vec2(.06711056,.00583715))));
	if (card ? cover69 <= noise69 : cover69 > noise69) discard;
	}
	vec4 texel = texture(leaf, UV);
	if (!bark && texel.a < .42) discard;
	SPECULAR = .06;
	vec3 pigment = texel.rgb;
	if (!card && !neutral) pigment *= mix(1.,clamp(COLOR.r,.84,1.),.45+.55*weather69.x);
	if (bark && !neutral) pigment *= vec3(.76, .56, .41);
	if (!bark && !neutral) {
		pigment = mix(pigment, vec3(dot(pigment, vec3(.21,.72,.07))), .22) * vec3(.82,.90,.76);
	}
	float dust = frost * (bark ? .12*exposure : (.34+.61*exposure));
	ALBEDO = mix(pigment,vec3(.77,.84,.91),dust)*(1.-lower_shade*mix(.055,.18,weather69.x));
	ROUGHNESS = .87-.18*weather69.y;
	EMISSION = ALBEDO * mix(vec3(.022,.032,.047),vec3(.025,.034,.012),weather69.x);
	BACKLIGHT = ALBEDO * (bark ? 0. : .12);
	if (!FRONT_FACING) { NORMAL = -NORMAL; }
}
