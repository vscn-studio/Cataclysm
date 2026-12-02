#version 330 core
uniform sampler2D opaqueScene;
uniform float time;
uniform float strength;
in vec2 uv;
#include oit.fsh
void main() {
    vec2 p = uv * 2.0 - 1.0;
    float air = max(0.0,1.0-dot(p,p)) * strength;
    if (air < .025) discard;
    vec2 size = vec2(textureSize(opaqueScene,0));
    vec2 offset = vec2(sin(uv.y*29.0-time*6.0)+.45*cos(uv.x*23.0+time*2.0),
                       .4*sin(uv.x*24.0-time*3.0)) * 2.8 * air;
    vec3 color = texture(opaqueScene,clamp((gl_FragCoord.xy+offset)/size,0.001,0.999)).rgb;
    OIT(vec4(color,.76*air),0.0);
}
