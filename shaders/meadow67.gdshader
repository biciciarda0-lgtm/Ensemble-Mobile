shader_type spatial;
render_mode cull_disabled, diffuse_lambert, specular_disabled;
uniform float reach = 218.;
uniform float breeze = 0.02;
varying vec3 blade;
void vertex() {
	vec3 center = MODEL_MATRIX[3].xyz;
	float d = distance(center,CAMERA_POSITION_WORLD);
	float fade = smoothstep(reach*.49,reach,d);
	float tip = VERTEX.y;
	float phase = dot(center.xz,vec2(.21,.47));
	float tint = fract(phase);
	blade = mix(vec3(.085,.091,.028),vec3(.27,.288,.098),min(tip*1.53,1.));
	blade *= .83 + tint*.29;
	blade = mix(blade,vec3(.139,.145,.061),fade);
	if (d < 36.) {
		VERTEX.x += sin(TIME*1.7+phase)*tip*breeze*(1.-smoothstep(20.,36.,d));
	}
	VERTEX.y *= 1.-fade;
}
void fragment() {
	ALBEDO = OUTPUT_IS_SRGB ? sqrt(blade) : blade;
	ROUGHNESS = 1.;
}
