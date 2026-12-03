#version 330 core
uniform sampler2D atlas;
uniform int material;
uniform float flash;
uniform float daylight;
uniform float fogDensity;
uniform vec4 fogColor;
in vec2 uv;
in float opacity,shade,dist;
#include oit.fsh
void main() {
    vec4 texel=texture(atlas,uv);
    float alpha=opacity*(material==5 ? .47 : texel.a);
    if (alpha<.028) discard;
    vec3 color=material==5 ? vec3(.59,.68,.72) : texel.rgb;
    if (material<=1) color*=vec3(.60,.71,.38);
    color=color*shade*(.23+.77*daylight)+vec3(.32,.38,.48)*flash;
    OIT(vec4(mix(color,fogColor.rgb,1.0-exp(-dist*fogDensity*.62)),alpha),0.0);
}
