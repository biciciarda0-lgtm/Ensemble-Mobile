shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx, depth_draw_opaque;

uniform sampler2D surface_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool is_dirt_road = false;
uniform bool has_center_line = true;
uniform bool has_edge_lines = true;
uniform float tex_scale = 0.18;
uniform float dash_length = 6.0;
uniform float line_width = 0.04;
uniform vec3 edge_line_color : source_color = vec3(0.90, 0.90, 0.88);
uniform vec3 center_line_color : source_color = vec3(0.93, 0.72, 0.20);

varying vec3 v_world_pos;

void vertex() {
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	// UV.x = across road [0..1], UV.y = distance along road in meters
	vec2 tuv = vec2(UV.x * 6.0, UV.y * tex_scale);
	vec3 col = texture(surface_tex, tuv).rgb;

	if (!is_dirt_road) {
		// Subtle wheel-track wear darkening near lane centers
		float wear = exp(-pow((UV.x - 0.28) * 6.5, 2.0)) + exp(-pow((UV.x - 0.72) * 6.5, 2.0));
		col *= mix(1.0, 0.86, clamp(wear, 0.0, 1.0));

		// Soft asphalt shoulder blending
		if (has_edge_lines) {
			float left_edge = smoothstep(0.06, 0.075, UV.x) * (1.0 - smoothstep(0.075 + line_width * 0.7, 0.09 + line_width * 0.7, UV.x));
			float right_edge = smoothstep(0.91 - line_width * 0.7, 0.925 - line_width * 0.7, UV.x) * (1.0 - smoothstep(0.925, 0.94, UV.x));
			col = mix(col, edge_line_color, clamp(left_edge + right_edge, 0.0, 1.0) * 0.88);
		}
		if (has_center_line) {
			float center = 1.0 - smoothstep(line_width * 0.45, line_width * 0.75, abs(UV.x - 0.5));
			float dash = step(0.42, fract(UV.y / dash_length));
			col = mix(col, center_line_color, center * dash * 0.92);
		}
		ROUGHNESS = 0.84;
	} else {
		// Soft dirt road edge darkening into meadow
		float edge_fade = smoothstep(0.0, 0.14, UV.x) * smoothstep(0.0, 0.14, 1.0 - UV.x);
		col *= mix(0.88, 1.04, edge_fade);
		ROUGHNESS = 0.96;
	}

	ALBEDO = col;
	METALLIC = 0.0;
	SPECULAR = 0.12;
}
