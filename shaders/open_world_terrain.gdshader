shader_type spatial;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform sampler2D grass_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D detail_map : hint_default_white, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D micro_map : repeat_enable, filter_linear_mipmap;
uniform float quality_level : hint_range(0.0, 1.0) = 0.5;
uniform float tile_scale : hint_range(0.01, 0.25) = 0.055;
uniform float macro_scale : hint_range(0.001, 0.05) = 0.008;
uniform float detail_fade_start : hint_range(20.0, 400.0) = 90.0;
uniform float detail_fade_end : hint_range(80.0, 800.0) = 320.0;
uniform float snow_start_height : hint_range(40.0, 140.0) = 78.0;
uniform float snow_full_height : hint_range(50.0, 180.0) = 108.0;
uniform float rock_slope_start : hint_range(0.1, 0.8) = 0.24;
uniform float rock_slope_end : hint_range(0.2, 1.0) = 0.48;

varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying float v_cam_dist;

void vertex() {
	vec4 wp = MODEL_MATRIX * vec4(VERTEX, 1.0);
	v_world_pos = wp.xyz;
	v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	v_cam_dist = length(CAMERA_POSITION_WORLD - wp.xyz);
}

void fragment() {
	// Vertex color encodes biome weights:
	// R = dirt/roadbed, G = sand/desert, B = rock/canyon, A = concrete/hub flat
	vec4 w = COLOR;

	vec2 uv_near = v_world_pos.xz * tile_scale;
	vec2 uv_far = v_world_pos.xz * (tile_scale * 0.23) + vec2(0.37, 0.61);

	float detail_t = 1.0 - smoothstep(detail_fade_start, detail_fade_end, v_cam_dist);
	float macro = 0.5 + 0.5 * sin(v_world_pos.x * macro_scale + cos(v_world_pos.z * macro_scale * 1.13) * 1.4);
	float macro2 = 0.5 + 0.5 * cos(v_world_pos.z * macro_scale * 0.77 - sin(v_world_pos.x * macro_scale * 0.63) * 1.2);
	bool use_dual_sample = (quality_level >= 0.45 && v_cam_dist < detail_fade_end);

	// On Low/Medium far pixels, use a single texture sample per active biome to reduce mobile bandwidth
	vec3 grass_col = use_dual_sample
		? mix(texture(grass_tex, uv_far).rgb, texture(grass_tex, uv_near).rgb, mix(0.34, 0.78, detail_t))
		: texture(grass_tex, uv_near * 0.48).rgb;
	grass_col *= mix(vec3(0.86, 0.96, 0.78), vec3(1.06, 1.01, 0.84), macro2);

	vec3 col = grass_col;

	// Conditional biome sampling: skip texture fetches for biomes with near-zero weight
	if (w.g > 0.02) {
		vec3 sand_col = use_dual_sample
			? mix(texture(sand_tex, uv_far).rgb, texture(sand_tex, uv_near).rgb, mix(0.35, 0.80, detail_t))
			: texture(sand_tex, uv_near * 0.5).rgb;
		col = mix(col, sand_col, clamp(w.g, 0.0, 1.0));
	}

	if (w.r > 0.02) {
		vec3 dirt_col = use_dual_sample
			? mix(texture(dirt_tex, uv_far).rgb, texture(dirt_tex, uv_near).rgb, mix(0.35, 0.80, detail_t))
			: texture(dirt_tex, uv_near * 0.5).rgb;
		col = mix(col, dirt_col, clamp(w.r, 0.0, 1.0));
	}

	float slope = 1.0 - clamp(v_world_normal.y, 0.0, 1.0);
	float slope_rock = smoothstep(rock_slope_start, rock_slope_end, slope) * (1.0 - clamp(w.a, 0.0, 1.0));
	float rock_mix = max(clamp(w.b, 0.0, 1.0), slope_rock);
	if (rock_mix > 0.02) {
		vec3 rock_col = use_dual_sample
			? mix(texture(rock_tex, uv_far * 0.8).rgb, texture(rock_tex, uv_near * 0.7).rgb, mix(0.32, 0.75, detail_t))
			: texture(rock_tex, uv_near * 0.38).rgb;
		// Warm terracotta rock tint in desert canyon region
		vec3 canyon_rock = rock_col * vec3(1.18, 0.74, 0.50);
		rock_col = mix(rock_col, canyon_rock, clamp(w.g * 1.15, 0.0, 1.0));
		col = mix(col, rock_col, rock_mix);
	}

	float rel_y = v_world_pos.y - 80.4;
	float snow_mask = smoothstep(snow_start_height, snow_full_height, rel_y) * (1.0 - smoothstep(0.45, 0.75, slope));
	if (snow_mask > 0.01) {
		vec3 snow_col = vec3(0.91, 0.94, 0.98) * mix(0.94, 1.02, macro);
		col = mix(col, snow_col, snow_mask * (1.0 - clamp(w.g, 0.0, 1.0)));
	}

	if (w.a > 0.02) {
		vec3 concrete_col = texture(concrete_tex, uv_near * 0.85).rgb;
		col = mix(col, concrete_col, clamp(w.a, 0.0, 1.0));
	}

	ALBEDO = col;
	ROUGHNESS = mix(0.92, 0.68, snow_mask * 0.6);
	AO = 1.0;
	if (quality_level > 0.7 && v_cam_dist < 40.0) {
		float fade = (1.0 - smoothstep(6.0, 40.0, v_cam_dist)) * quality_level;
		vec4 micro = texture(micro_map, v_world_pos.xz * 0.45);
		vec3 bump = mat3(VIEW_MATRIX) * vec3(micro.r - 0.5, 0.0, micro.g - 0.5);
		NORMAL = normalize(NORMAL + bump * (0.29 * fade));
		ROUGHNESS = mix(ROUGHNESS, micro.a, fade);
		AO = mix(1.0, micro.b, fade);
		ALBEDO *= AO;
	}
	if (quality_level > .99 && v_cam_dist < 100.0) {
		float fine = texture(detail_map, v_world_pos.xz / 9.0).r - .5;
		float fade_detail = 1.0-smoothstep(14.0,100.0,v_cam_dist);
		ALBEDO *= 1.0+fine*.32*fade_detail;
		ROUGHNESS = clamp(ROUGHNESS+fine*.18*fade_detail,.32,1.);
		AO *= 1.0+min(fine,0.)*.36*fade_detail;
	}
	METALLIC = 0.0;
	SPECULAR = 0.12;
}
