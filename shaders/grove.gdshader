shader_type spatial;
render_mode cull_disabled;
uniform sampler2D leaf : source_color, filter_linear_mipmap, repeat_enable;
uniform float wind;
void vertex() {
	float phase = dot(MODEL_MATRIX[3].xz,vec2(.17,.23));
	float tip = max(VERTEX.y,0.);
	VERTEX.x += tip * wind * (sin(TIME*1.65+phase+tip*.32)+.27*sin(TIME*3.0+phase));
}
void fragment() {
	vec4 texel = texture(leaf, UV);
	ALPHA = texel.a;
	ALPHA_SCISSOR_THRESHOLD = .42;
	ALBEDO = texel.rgb;
	ROUGHNESS = .87;
	if (!FRONT_FACING) { NORMAL = -NORMAL; }
}
