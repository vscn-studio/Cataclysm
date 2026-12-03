#version 330 core
uniform mat4 inverseViewProjection;
uniform sampler2D opaqueDepth;
uniform sampler2D lattice;
uniform vec3 origin;
uniform vec4 bends;
uniform vec3 shape;
uniform vec3 sunDirection;
uniform vec3 soilColor;
uniform vec3 bolt;
uniform vec4 fogColor;
uniform float height;
uniform float width;
uniform float seconds;
uniform float seed;
uniform float spin;
uniform float touchdown;
uniform float strength;
uniform float daylight;
uniform float fogDensity;
uniform float flash;
uniform int samples;
in vec2 ndc;
#include oit.fsh

// Each texel stores two adjacent Z slices. Hardware interpolates X and Y.
float noise3(vec3 p) {
    vec3 cell=floor(p), f=fract(p);
    f=f*f*(3.0-2.0*f);
    vec2 uv=cell.xy+vec2(37.0,17.0)*cell.z+f.xy+.5;
    vec2 pair=textureLod(lattice,uv/256.0,0.0).rg;
    return mix(pair.x,pair.y,f.z);
}
mat2 turn(float a) { float c=cos(a), s=sin(a); return mat2(c,s,-s,c); }
vec2 axis(float t) { return bends.xy*(4.0*t*(1.0-t))+bends.zw*t*t; }
vec3 unproject(float z) {
    vec4 p=inverseViewProjection*vec4(ndc,z,1.0);
    return p.xyz/p.w;
}
float columnRadius(float t) {
    float waist=1.0-shape.y*.64*exp(-45.0*(t-.46)*(t-.46));
    return width*shape.x*waist*(.115+.28*t+.48*t*t*t);
}

// Evaluate condensation, dust and an asymmetric lowered wall cloud in world space.
vec3 density(vec3 p) {
    float t=clamp(p.y/height,0.0,1.0);
    vec2 q=(p.xz-axis(t))/width;
    float r=length(q);
    float phase=spin*(seconds*.33+4.8*t+.75*sin(seconds*.21+t*7.0)-1.4*min(r,2.0));
    vec2 spiral=turn(-phase)*q;
    vec3 flow=vec3(spiral.x,t*1.65-seconds*.037,spiral.y)+seed;
    float broad=noise3(flow*2.7), lumps=noise3(flow*7.3+13.2);
    float fine=noise3(flow*18.1+vec3(lumps,broad,lumps)*1.5);
    float billows=.55*broad+.30*lumps+.15*fine;
    float ell=length(q*vec2(.88,1.12));
    float edge=1.0-ell*width/columnRadius(t)+1.55*(billows-.5);
    // Filaments wind around the parent vortex and intermittently detach.
    float a=atan(q.y,q.x);
    float ribs=sin(3.0*(a-phase)+5.0*broad+1.5*lumps);
    float fringe=.26*smoothstep(.22,.96,ribs)*smoothstep(.34,.72,lumps);
    float shaft=smoothstep(-.19,.53,edge+fringe)*(.50+.75*billows);
    shaft*=smoothstep((1.0-touchdown)*height-3.0,(1.0-touchdown)*height+7.0,p.y);
    shaft*=1.0-smoothstep(.96,1.12,p.y/height);

    vec2 foot=p.xz/width;
    vec2 dustFlow=turn(-spin*(seconds*.23-2.7*length(foot)))*foot;
    float rolling=noise3(vec3(dustFlow*3.0+seed,p.y/width*3.0-seconds*.19));
    float grit=noise3(vec3(dustFlow*9.2,p.y/width*5.0-seconds*.31)+rolling);
    float ring=length(foot*vec2(1.0,.89))-(.45+.19*rolling)*shape.z;
    float rim=exp(-ring*ring*13.0);
    float dustTop=width*(.030+.105*rim+.105*rolling)*(.68+.42*grit);
    float dust=(1.0-smoothstep(dustTop*.35,dustTop+2.0,p.y))*
        (1.0-smoothstep(.44*shape.z,shape.z*(.8+.43*rolling),length(foot)))*
        (.24+.76*rim)*(.26+.75*rolling+.35*grit)*smoothstep(.82,1.0,touchdown);
    dust*=smoothstep(-2.0,1.3,p.y);

    vec2 overhead=(p.xz-bends.zw)/width;
    vec2 cap=turn(-spin*(seconds*.048-.72*length(overhead)))*overhead;
    float banks=noise3(vec3(cap*.91+seed,seconds*.031));
    float rolls=noise3(vec3(cap*2.4+banks,seconds*.068+19.0));
    float mass=1.0-smoothstep(.26,2.30,length(cap*vec2(.85,1.18))+.53*(.5-banks));
    float base=height-width*(.02+(.08+.17*touchdown)*mass+.13*(banks-.48)+.11*rolls);
    float deck=mass*smoothstep(base-4.0,base+width*.15,p.y)*
        (1.0-smoothstep(height+width*.05,height+width*.48,p.y))*(.36+.65*banks+.25*rolls);
    return vec3(shaft, dust, deck)*strength;
}

void main() {
    vec3 ray=normalize(unproject(.96));
    vec3 ro=-origin;
    vec3 inv=1.0/(sign(ray)*max(abs(ray),vec3(.00001))+vec3(.0000001));
    float radius=width*3.05+length(bends.zw);
    vec3 a=(vec3(-radius,-2.0,-radius)-ro)*inv;
    vec3 b=(vec3(radius,height+width*.50,radius)-ro)*inv;
    vec3 near3=min(a,b), far3=max(a,b);
    float near=max(0.0,max(near3.x,max(near3.y,near3.z)));
    float far=min(far3.x,min(far3.y,far3.z));
    if (near>=far) discard;
    float z=texture(opaqueDepth,ndc*.5+.5).r;
    far=min(far,length(unproject(z*2.0-1.0)));
    if (far<=near) discard;

    float stepLen=max(1.4,(far-near)/float(samples));
    float jitter=fract(dot(gl_FragCoord.xy,vec2(.06711056,.00583715))*52.9829);
    float at=near+stepLen*(.18+.63*jitter);
    float trans=1.0, weightedDepth=0.0, glow=0.0;
    vec3 light=vec3(0);
    for (int i=0;i<80;i++) {
        if (at>=far || trans<.022 || i>=samples) break;
        vec3 p=ro+ray*at;
        float t=clamp(p.y/height,0.0,1.0);
        // Skip empty space between the three volumes before sampling their turbulence.
        float shaftGap=length(p.xz-axis(t))-columnRadius(t)*1.95;
        float dustGap=max(length(p.xz)-width*shape.z*1.32,p.y-width*.48);
        float deckGap=max(length(p.xz-bends.zw)-width*2.95,height-width*.65-p.y);
        float gap=min(shaftGap,min(dustGap,deckGap));
        if (gap>stepLen) { at+=max(stepLen,gap*.78); continue; }
        vec3 d=density(p);
        float extinction=dot(d,vec3(.016,.017,.013));
        float ds=min(stepLen,far-at);
        if (extinction>.0006) {
            float alpha=1.0-exp(-extinction*ds);
            vec3 towardLight=density(p+sunDirection*(5.0+width*.065));
            float shade=exp(-dot(towardLight,vec3(1.55,1.15,1.85)));
            float skyLight=.82+.18*t;
            vec3 cloud=mix(vec3(.115,.135,.15),vec3(.43,.48,.50),shade)*skyLight;
            vec3 dirt=mix(soilColor*.47,soilColor*1.26+vec3(.065),shade);
            vec3 color=mix(cloud,dirt,d.y/max(.001,d.x+d.y+d.z))*(.19+.81*daylight);
            float pulse=flash*exp(-length(p-bolt)/(width*1.35+15.0))*(.35+.65*t);
            color+=vec3(.56,.65,.82)*pulse;
            float w=trans*alpha;
            light+=w*color; glow+=w*pulse; weightedDepth+=w*at;
            trans*=1.0-alpha;
        }
        at+=stepLen;
    }
    float alpha=1.0-trans;
    if (alpha<.012) discard;
    float dist=weightedDepth/alpha;
    float fog=1.0-exp(-dist*fogDensity*.27);
    float depth=dist>500.0 ? dist-250.0 : dist*dist*dist*(1.0-.5*dist/500.0)/250000.0;
    OIT(vec4(mix(light/alpha,fogColor.rgb,fog),alpha),glow*.035,depth);
}
