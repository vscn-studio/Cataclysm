#version 330 core
uniform sampler2D smokeTex;
uniform vec4 fogColor;
uniform float fogDensity;
uniform float daylight;
uniform float material;
in vec2 uv;
in float density, shade, distanceToEye;
#include oit.fsh

void main() {
    vec4 smoke = texture(smokeTex,uv);
    vec2 p = 2.0 * uv - 1.0;
    float alpha = smoke.a * density * (1.0 - smoothstep(.70,1.03,length(p)));
    if (material > 1.5) alpha *= .25;
    if (alpha < .014) discard;
    vec3 color = material < .5 ? vec3(.96,.92,.87) : material < 1.5 ? vec3(.69,.48,.30) : vec3(.88,.86,.64);
    color *= (shade + .15 * smoke.r + .12 * max(0.0, p.y)) * (.34 + .66 * daylight);
    float haze = 1.0 - exp(-distanceToEye * fogDensity * .62);
    OIT(vec4(mix(color,fogColor.rgb,haze),alpha),0.0);
}
