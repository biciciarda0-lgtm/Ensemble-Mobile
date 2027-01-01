shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled, diffuse_lambert, specular_disabled;
uniform bool extra_layer = false;
uniform float reach = 218.;
uniform float breeze = 0.02;
varying vec3 blade;
void vertex() {
	vec3 center = MODEL_MATRIX[3].xyz;
	float d = distance(center,CAMERA_POSITION_WORLD);
	float fade = smoothstep(reach*.49,reach,d);
	float tip = VERTEX.y;
	if (extra_layer) {
		float end_dist = min(85.,reach);
		float density = 1.-smoothstep(end_dist*.42,end_dist,d);
		VERTEX *= density;
	}
	float phase = dot(center.xz,vec2(.21,.47));
	float tint = fract(phase);
	blade = mix(vec3(.042,.073,.019),vec3(.19,.26,.071),min(tip*1.53,1.));
	blade *= .83 + tint*.29;
	blade = mix(blade,vec3(.139,.145,.061),fade);
	if (d < 36.) {
		VERTEX.x += sin(TIME*1.7+phase)*tip*breeze*weather69.z*(1.-smoothstep(20.,36.,d));
	}
	VERTEX.y *= 1.-fade;
	VERTEX.xz *= (1.-fade)*(1.+.28*fade);
}
void fragment() {
	ALBEDO = OUTPUT_IS_SRGB ? sqrt(blade) : blade;
	ROUGHNESS = 1.;
}
