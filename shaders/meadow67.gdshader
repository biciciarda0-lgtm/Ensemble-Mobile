shader_type spatial;
global uniform vec4 weather69;
render_mode cull_disabled, diffuse_lambert, specular_disabled;
uniform sampler2D leaf : source_color, filter_linear_mipmap, repeat_enable;
uniform float reach = 96.;
uniform float breeze = 0.05;
varying float tint;
varying float edge;
void vertex(){
 vec3 center=MODEL_MATRIX[3].xyz;
 float d=distance(center,MAIN_CAM_INV_VIEW_MATRIX[3].xyz);
 float phase=dot(center.xz,vec2(.21,.47));
 float fade=smoothstep(reach*.64,reach,d);
 tint=.82+.24*fract(phase);
 edge=.42-.12*smoothstep(12.,75.,d);
 if(d<42.) VERTEX.x+=sin(TIME*1.7+phase)*VERTEX.y*breeze*weather69.z*(1.-smoothstep(22.,42.,d));
 VERTEX*=1.-fade;
}
void fragment(){
 vec4 sample_leaf=texture(leaf,UV,.48);
 if(sample_leaf.a<edge) discard;
 ALBEDO=sample_leaf.rgb*tint*vec3(.86,.94,.76);
 ROUGHNESS=.96;
}
