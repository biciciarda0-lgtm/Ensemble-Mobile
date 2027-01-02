shader_type spatial;
global uniform vec4 weather69;
render_mode cull_back, diffuse_burley, specular_schlick_ggx;

uniform bool canopy_shade=true;
uniform sampler2D shade_map : filter_linear_mipmap, repeat_disable;
uniform sampler2D canopy_map : filter_linear, repeat_disable;
uniform sampler2D forest_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D mud_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D earth_tex : source_color, filter_linear_mipmap, repeat_enable;
uniform sampler2D grass_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D dirt_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D sand_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D rock_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D concrete_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;

uniform sampler2D detail_map : hint_default_white, repeat_enable, filter_linear_mipmap_anisotropic;
uniform sampler2D grass_pbr : repeat_enable, filter_linear_mipmap;
uniform sampler2D dirt_pbr : repeat_enable, filter_linear_mipmap;
uniform sampler2D sand_pbr : repeat_enable, filter_linear_mipmap;
uniform sampler2D rock_pbr : repeat_enable, filter_linear_mipmap;
uniform sampler2D concrete_pbr : repeat_enable, filter_linear_mipmap;
uniform float quality_level : hint_range(0.0, 1.0) = 0.5;
uniform float tile_scale : hint_range(0.01, 0.25) = 0.21;
uniform float macro_scale : hint_range(0.001, 0.05) = 0.008;
uniform float detail_fade_start : hint_range(20.0, 400.0) = 90.0;
uniform float detail_fade_end : hint_range(80.0, 800.0) = 320.0;
uniform float snow_start_height : hint_range(40.0, 140.0) = 78.0;
uniform float snow_full_height : hint_range(50.0, 180.0) = 108.0;
uniform float rock_slope_start : hint_range(0.1, 0.8) = 0.24;
uniform float rock_slope_end : hint_range(0.2, 1.0) = 0.48;

varying vec2 v_local;
varying float macro;
varying float macro2;
varying vec3 v_world_pos;
varying vec3 v_world_normal;
varying float v_cam_dist;

void vertex() {
	v_local = VERTEX.xz;
	vec4 wp = MODEL_MATRIX * vec4(VERTEX, 1.0);
	v_world_pos = wp.xyz;
	v_world_normal = normalize((MODEL_MATRIX * vec4(NORMAL, 0.0)).xyz);
	macro = 0.5 + 0.5 * sin(v_world_pos.x * macro_scale + cos(v_world_pos.z * macro_scale * 1.13) * 1.4);
	macro2 = 0.5 + 0.5 * cos(v_world_pos.z * macro_scale * 0.77 - sin(v_world_pos.x * macro_scale * 0.63) * 1.2);
	v_cam_dist = length(CAMERA_POSITION_WORLD - wp.xyz);
}

void fragment() {
	// Vertex color encodes biome weights:
	// R = dirt/roadbed, G = sand/desert, B = rock/canyon, A = concrete/hub flat
	vec4 w = COLOR;

	vec2 uv_near = v_world_pos.xz * tile_scale;
	vec2 uv_far = v_world_pos.xz * (tile_scale * 0.23) + vec2(0.37, 0.61);

	float detail_t = 1.0 - smoothstep(detail_fade_start, detail_fade_end, v_cam_dist);
	bool use_dual_sample = (quality_level >= 0.45 && v_cam_dist < detail_fade_end);

	// On Low/Medium far pixels, use a single texture sample per active biome to reduce mobile bandwidth
	vec3 grass_col = vec3(0.);
	if (w.a < .999) grass_col = use_dual_sample
		? mix(texture(grass_tex, uv_far, 0.55).rgb, texture(grass_tex, uv_near, 0.85).rgb, mix(0.34, 0.78, detail_t))
		: texture(grass_tex, uv_near * 0.48, 0.7).rgb;
	grass_col *= mix(vec3(0.86, 0.96, 0.78), vec3(1.06, 1.01, 0.84), macro2);

	vec3 col = grass_col;
	float canopy=0.;
	if (quality_level>.6) canopy=texture(canopy_map,(v_local+1500.)/3000.).r;
	if(canopy>.01 && quality_level>.6) {
		vec3 litter = texture(forest_tex, uv_near * .53).rgb;
		vec3 rotated_litter = texture(forest_tex, vec2(-uv_far.y, uv_far.x) * 1.73).rgb;
		litter = mix(litter, rotated_litter, .18 + .36 * macro2);
		litter *= mix(vec3(.79,.72,.57), vec3(.63,.81,.54), macro);
		col=mix(col,mix(litter,grass_col*vec3(.48,.65,.37),.18+.22*macro),canopy);
	}
	if (quality_level>.7 && v_cam_dist<65. && w.a<.98) {
		float h = texture(grass_pbr,uv_near).b-.8;
		float k = 1.-smoothstep(15.,65.,v_cam_dist);
		w.rgb = clamp(w.rgb-2.*h*k*w.rgb*(1.-w.rgb),vec3(0.),vec3(1.));
		// Single-step near relief: no displacement of collision vertices.
		vec2 offset = (mat3(INV_VIEW_MATRIX)*VIEW).xz*h*k*.039;
		col = mix(col,texture(grass_tex,uv_near+offset).rgb,.38*k);
	}
	if (quality_level>.7 && v_cam_dist<180.0 && w.a<.2) {
		float near_mask = 1.0-smoothstep(75.,180.,v_cam_dist);
		float woodland = smoothstep(320.,560.,v_local.x)*(1.-smoothstep(260.,460.,v_local.y));
		if (woodland>.01) col = mix(col,texture(forest_tex,uv_near*.7).rgb,woodland*near_mask*(.24+.35*macro));
	}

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
		if (quality_level>.7 && v_cam_dist<110.) {
			vec3 track = mix(texture(earth_tex,uv_near).rgb, texture(mud_tex,uv_near*.65).rgb,smoothstep(.3,.9,w.r));
			dirt_col = mix(dirt_col,track,.72*(1.-smoothstep(50.,110.,v_cam_dist)));
		}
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
	float snow_mask = (1.-smoothstep(-680.,-340.,v_local.y))*smoothstep(snow_start_height, snow_full_height, rel_y + (macro2 - .5) * 9.) * (1.0 - smoothstep(0.45, 0.75, slope));
	if (snow_mask > 0.01) {
		vec3 snow_col = vec3(0.91, 0.94, 0.98) * mix(0.94, 1.02, macro);
		col = mix(col, snow_col, snow_mask * (1.0 - clamp(w.g, 0.0, 1.0)));
	}

	if (w.a > 0.02) {
		vec3 concrete_col = texture(concrete_tex, uv_near * 0.85).rgb;
		col = mix(col, concrete_col, clamp(w.a, 0.0, 1.0));
	}

	if (v_local.x>1070. && v_local.x<1190. && v_local.y>=-505. && v_local.y<=275.) {
		float center=1130.+33.*sin(v_local.y*.021)+12.*sin(v_local.y*.048);
		float stripe=1.-smoothstep(1.08,1.9,abs(v_local.x-center));
		if (stripe>0.) col=mix(col,texture(earth_tex,uv_near*.71).rgb,stripe*.89);
	}
	float shade=0.;
	if (canopy_shade && w.a<.99) shade = texture(shade_map,(v_local+1500.)/3000.).r;
	ALBEDO = col*(1.-shade*mix(.09,.24,weather69.x));
	ROUGHNESS = mix(0.92, 0.68, snow_mask * 0.6);
	AO = 1.0;
	if (quality_level > 0.2 && v_cam_dist < 48.0) {
		float fade = (1.0 - smoothstep(6.0, 48.0, v_cam_dist)) * quality_level * (1.0-snow_mask);
		vec4 micro = texture(grass_pbr, uv_near);
		vec4 neutral = vec4(.5,.5,1.,.91);
		if (w.g > .02) micro = mix(micro, quality_level>.7 ? texture(sand_pbr,uv_near) : neutral,w.g);
		if (w.r > .02) micro = mix(micro, quality_level>.7 ? texture(dirt_pbr,uv_near) : neutral,w.r);
		if (rock_mix > .02) micro = mix(micro, quality_level>.7 ? texture(rock_pbr,uv_near*.7) : neutral,rock_mix);
		if (w.a > .02) micro = mix(micro,texture(concrete_pbr,uv_near*.85),w.a);
		vec3 bump = mat3(VIEW_MATRIX) * vec3(micro.r-.5,0.,.5-micro.g);
		NORMAL = normalize(NORMAL + bump * (.88 * fade));
		ROUGHNESS = mix(ROUGHNESS,clamp(micro.a,.34,1.),fade);
		AO = mix(1.,micro.b,fade);
	}
	if (quality_level > .99 && v_cam_dist < 72.0) {
		float fine = texture(detail_map, v_world_pos.xz / 9.0).r - .5;
		float fade_detail = 1.0-smoothstep(14.0,72.0,v_cam_dist);
		ALBEDO *= 1.0+fine*.32*fade_detail;
		ROUGHNESS = clamp(ROUGHNESS+fine*.18*fade_detail,.32,1.);
		AO *= 1.0+min(fine,0.)*.36*fade_detail;
	}
	METALLIC = 0.0;
	float wet=weather69.y*(1.-snow_mask);
	float pool=smoothstep(.62,.94,macro2)*(1.-smoothstep(.001,.04,slope));
	ALBEDO *= 1.-wet*(.16+pool*.11);
	ROUGHNESS=mix(ROUGHNESS,.54-.39*pool,wet);
	SPECULAR=.12+wet*(.19+.27*pool);
}
