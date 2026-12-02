#version 330 core
uniform sampler2D smokeTex;
uniform vec4 fogColor;
uniform float fogDensity;
uniform float daylight;
uniform float steam;
uniform float stormFlash;
uniform float ventGlow;
in vec2 uv;
in float density,shade,distanceToEye;
in float altitude;
#include oit.fsh

void main() {
    vec4 sampleColor = texture(smokeTex,uv);
    vec2 p = uv * 2.0 - 1.0;
    float rim = 1.0-smoothstep(.72,1.08,length(p));
    float alpha = sampleColor.a * rim * density * .83;
    if (alpha < .012) discard;
    float relief = .12*sampleColor.r + .14*max(0.0,dot(p,vec2(-.55,.70)));
    vec3 ash = mix(vec3(.94,.90,.87)*(shade + relief),vec3(.73,.74,.73),steam*(1.0-.48*altitude));
    ash *= .24+.76*daylight;
    ash += vec3(.42,.10,.015)*exp(-altitude*15.0)*ventGlow*(1.18-.72*daylight);
    float flash = stormFlash * smoothstep(.32,.85,altitude);
    ash += vec3(.19,.24,.35)*flash;
    // Elevated ash is viewed through less near-surface haze than the valley floor.
    float haze = 1.0-exp(-distanceToEye*fogDensity*.28);
    // Vanilla clouds compress their transparency depth. Use the same curve so a
    // foreground column remains visible where it crosses the weather cloud deck.
    float z = max(0.0,(gl_FragCoord.z*2.0-1.0)/gl_FragCoord.w);
    float depth = z>500.0 ? z-250.0 : z*z*z*(1.0-.5*z/500.0)/250000.0;
    OIT(vec4(mix(ash,fogColor.rgb,haze),alpha),.016*flash,depth);
}
