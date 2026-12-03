#version 330 core
uniform sampler2D lattice;
uniform sampler2D smokeTex;
uniform vec4 fogColor;
uniform float fogDensity;
uniform float daylight;
uniform float flash;
in vec2 uv;
in vec3 noisePos;
in float dist,density,shade,altitude,groundDust;
#include oit.fsh
float noise3(vec3 p) {
    vec3 i=floor(p),f=fract(p);
    f=f*f*(3.0-2.0*f);
    vec2 rg=textureLod(lattice,(i.xy+vec2(37,17)*i.z+f.xy+.5)/256.0,0.0).rg;
    return mix(rg.x,rg.y,f.z);
}
void main() {
    vec2 p=uv*2.0-1.0;
    float billow=noise3(noisePos+vec3(p*2.1,0));
    float detail=noise3(noisePos*3.1+vec3(p*4.8,billow));
    vec2 flow=vec2(billow-.5,detail-.5);
    vec4 smoke=texture(smokeTex,clamp(uv+flow*.10,.01,.99));
    float r=length(p)+.16*(billow-.5)+.07*(detail-.5);
    float alpha=(1.0-smoothstep(.22,1.02,r))*mix(.36,.89,smoke.a)*density;
    if(alpha<.006) discard;
    float relief=clamp(.085+.56*shade+.29*billow+.15*detail+.065*smoke.r+.095*dot(p,vec2(-.5,.7)),0.0,1.0);
    vec3 color=mix(vec3(.095,.115,.132),vec3(.57,.60,.61),relief*relief);
    color=mix(color,mix(vec3(.22,.185,.15),vec3(.47,.41,.33),relief),max(groundDust,.52*(1.0-smoothstep(.04,.23,altitude))));
    color*=.28+.72*daylight;
    color+=vec3(.27,.34,.45)*flash*smoothstep(.20,.94,altitude);
    float z=max(0.0,(gl_FragCoord.z*2.0-1.0)/gl_FragCoord.w);
    float depth=z>500.0?z-250.0:z*z*z*(1.0-.5*z/500.0)/250000.0;
    OIT(vec4(mix(color,fogColor.rgb,1.0-exp(-dist*fogDensity*.27)),alpha),flash*.008,depth);
}
