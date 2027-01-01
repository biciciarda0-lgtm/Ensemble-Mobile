shader_type spatial;
global uniform vec4 weather69;
render_mode cull_back, diffuse_burley, specular_schlick_ggx, depth_draw_opaque;

uniform sampler2D surface_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform sampler2D apron_tex : source_color, filter_linear_mipmap_anisotropic, repeat_enable;
uniform bool relief;
uniform sampler2D road_pbr : repeat_enable, filter_linear_mipmap;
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
		// Continuous world UVs hide unrelated road ribbon origins at intersections.
		float join = smoothstep(.02,.98,COLOR.g);
		float apron = smoothstep(.0,.93,COLOR.b);
		float marks = smoothstep(.12,.92,COLOR.r)*join*smoothstep(.37,1.,apron);
		vec2 world_uv = v_world_pos.xz*.18;
		col = mix(texture(surface_tex,world_uv).rgb,col,join);
		float chips = .09*sin(world_uv.x*14.+sin(world_uv.y*31.))+.055*sin(world_uv.y*23.);
		float transition = smoothstep(.0,1.,apron+chips*4.*apron*(1.-apron));
		col = mix(texture(apron_tex,v_world_pos.xz*.1785).rgb,col,transition);
		float wear = exp(-42.25*(UV.x-.28)*(UV.x-.28)) + exp(-42.25*(UV.x-.72)*(UV.x-.72));
		col *= mix(1.0, 0.86, marks*clamp(wear, 0.0, 1.0));

		// Soft asphalt shoulder blending
		if (has_edge_lines) {
			float left_edge = smoothstep(0.06, 0.075, UV.x) * (1.0 - smoothstep(0.075 + line_width * 0.7, 0.09 + line_width * 0.7, UV.x));
			float right_edge = smoothstep(0.91 - line_width * 0.7, 0.925 - line_width * 0.7, UV.x) * (1.0 - smoothstep(0.925, 0.94, UV.x));
			col = mix(col, edge_line_color, clamp(left_edge + right_edge, 0.0, 1.0) * 0.88*marks);
		}
		if (has_center_line) {
			float center = 1.0 - smoothstep(line_width * 0.45, line_width * 0.75, abs(UV.x - 0.5));
			float dash = step(0.42, fract(UV.y / dash_length));
			col = mix(col, center_line_color, center * dash * 0.92*marks);
		}
		ROUGHNESS = 0.84;
	} else {
		// Soft dirt road edge darkening into meadow
		float edge_fade = smoothstep(0.0, 0.14, UV.x) * smoothstep(0.0, 0.14, 1.0 - UV.x);
		// Keep the baked ribbon and its collision grade. Blend local material bands.
		vec2 location = v_world_pos.xz;
		float forest = smoothstep(150., 550., location.x);
		float gravel = 1. - smoothstep(-735., -565., location.x);
		float variation = sin(location.x*.091 + sin(location.y*.22)) * sin(location.y*.13);
		float tracks = 1. - smoothstep(.048, .088, abs(abs(UV.x-.5)-.23 + variation*.015));
		float center_grass = (1.-smoothstep(.04,.155,abs(UV.x-.5))) * smoothstep(.06,.65,variation);
		vec3 soil = col * mix(vec3(.94,.67,.44), vec3(.54,.35,.22), forest);
		soil = mix(soil, col * vec3(.91,.87,.80), gravel);
		soil *= 1. - tracks * (.19 + .22 * weather69.y);
		col = mix(soil, vec3(.091,.13,.045), center_grass * .68 * (1.-gravel));
		col *= mix(.82, 1.04, edge_fade);
		ROUGHNESS = 0.96;
	}

	if (relief) {
		vec4 info = texture(road_pbr,tuv);
		vec3 du = dFdx(VERTEX);
		vec3 dv = dFdy(VERTEX);
		vec3 axis = du*dFdy(tuv.y)-dv*dFdx(tuv.y);
		vec3 t = axis*inversesqrt(max(dot(axis,axis),1e-8));
		NORMAL = normalize(NORMAL + (is_dirt_road ? .45 : .45*COLOR.g*COLOR.b)*((info.x-.5)*t + (info.y-.5)*cross(NORMAL,t)));
		ROUGHNESS = mix(ROUGHNESS,info.a,.7);
		AO = info.b;
	}
	vec2 p = v_world_pos.xz;
	float pool = smoothstep(.65,1.65,sin(p.x*.83+p.y*.23)+sin(p.y*1.36+sin(p.x)));
	float wet = weather69.y * (is_dirt_road ? .6 : 1.);
	if (relief && !is_dirt_road && length(VERTEX)<50.) {
		float seam=abs(fract((p.y+.09*sin(p.x*4.)+.03*sin(p.x*15.))*.091)-.5);
		float aa=max(fwidth(seam),.0008);
		col *= 1.-.42*(1.-smoothstep(.0004,.0004+aa,seam))*smoothstep(.3,.85,sin(p.x*.81+p.y*.05))*(1.-smoothstep(22.,50.,length(VERTEX)));
	}
	ROUGHNESS = mix(ROUGHNESS,mix(.39,.105,pool),wet);
	ALBEDO = col*(1.-wet*(.21+.09*pool));
	METALLIC = 0.0;
	SPECULAR = .12+wet*(.28+.3*pool);
}
