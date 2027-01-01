shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled, diffuse_burley, specular_schlick_ggx, shadows_disabled;

uniform vec3 shallow_color : source_color = vec3(0.18, 0.56, 0.64);
uniform vec3 deep_color : source_color = vec3(0.08, 0.24, 0.42);
uniform vec3 sky_tint : source_color = vec3(0.62, 0.80, 0.96);
uniform vec3 foam_color : source_color = vec3(0.88, 0.94, 0.98);
uniform float wave_speed : hint_range(0.05, 1.5) = 0.35;
uniform float wave_scale : hint_range(0.01, 0.2) = 0.065;
uniform float foam_width : hint_range(0.0, 1.0) = 0.22;
uniform float quality_level : hint_range(0.0, 1.0) = 0.5;
uniform float water_alpha : hint_range(0.5, 1.0) = 0.86;

varying vec3 v_world_pos;

void vertex() {
	vec4 wp = MODEL_MATRIX * vec4(VERTEX, 1.0);
	float t = TIME * wave_speed;
	float ripple = (sin(wp.x * wave_scale + t) * cos(wp.z * wave_scale * 0.9 + t * 0.7)) * 0.12 * quality_level;
	VERTEX.y += ripple*weather69.z;
	v_world_pos = (MODEL_MATRIX * vec4(VERTEX, 1.0)).xyz;
}

void fragment() {
	float t = TIME * wave_speed;
	vec2 p = v_world_pos.xz * wave_scale;
	float w1 = 0.;
	float w2 = 0.;
	if (length(VERTEX)<220.) {
	w1 = sin(p.x * 1.7 + t * 1.3 + sin(p.y * 1.1 - t * 0.6) * 0.9);
	w2 = cos(p.y * 2.1 - t * 1.1 + cos(p.x * 1.3 + t * 0.8) * 0.8);
	}
	float wave = 0.5 + 0.25 * (w1 + w2);

	// Cheap Fresnel sky reflection tint (no expensive screen/depth texture passes on mobile)
	float fresnel = pow(1.0 - clamp(dot(NORMAL, VIEW), 0.0, 1.0), 3.0);
	float edge_mask = clamp(COLOR.r, 0.0, 1.0); // Red channel encodes shoreline proximity (0=deep, 1=shore)

	vec3 base = mix(deep_color, shallow_color, smoothstep(0.1, 0.85, edge_mask));
	base = mix(base, base * 1.15, wave * 0.45 * (0.35 + 0.65 * quality_level));
	base = mix(base, sky_tint, fresnel * (0.30 + 0.35 * quality_level));

	float foam = smoothstep(1.0 - foam_width, 1.0, edge_mask + (wave - 0.5) * 0.18 * quality_level);
	base = mix(base, foam_color, foam * (0.45 + 0.45 * quality_level));

	// Perturb normal subtly for specular sun glint
	if (quality_level > 0.2) {
		NORMAL = normalize(NORMAL + vec3(w1 * 0.04, 0.0, w2 * 0.04) * quality_level);
	}

	float ripple_weight = 1.0-smoothstep(32.,110.,length(VERTEX));
	if (quality_level > .7 && ripple_weight>0.) {
		vec2 ripples = vec2(sin(p.x*27.0+p.y*9.0+t*4.0),cos(p.y*31.0-p.x*4.0-t*3.0));
		if (quality_level > .99) ripples += .55*vec2(cos(p.y*57.+t*6.),sin(p.x*63.-t*5.));
		NORMAL = normalize(NORMAL + mat3(VIEW_MATRIX)*vec3(ripples.x,0.,ripples.y)*(.036*ripple_weight));
	}
	if (!FRONT_FACING) {
		NORMAL = -NORMAL;
		float beams = pow(max(0.,wave),4.);
		base = mix(vec3(.028,.17,.24),vec3(.19,.68,.70),beams*.7);
	}
	if (weather69.w>.01 && ripple_weight>0. && quality_level>.7) {
		vec2 cell=v_world_pos.xz*1.8;
		float age=fract(TIME*1.7+dot(floor(cell),vec2(.717,.213)));
		float ring=1.-smoothstep(.012,.057,abs(length(fract(cell)-.5)-age*.48));
		base+=vec3(.09)*ring*(1.-age)*weather69.w*ripple_weight;
	}
	ALBEDO = base;
	ROUGHNESS = mix(0.14, 0.26, edge_mask);
	SPECULAR = .75 * smoothstep(.16,1.,quality_level);
	METALLIC = 0.0;
	ALPHA = mix(water_alpha, 0.42, smoothstep(0.75, 1.0, edge_mask));
}
