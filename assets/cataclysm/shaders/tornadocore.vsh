#version 330 core
layout(location=0) in vec3 vertex;
uniform mat4 projection;
uniform mat4 view;
uniform vec3 origin;
uniform vec4 bends;
uniform vec3 shape;
uniform vec3 sunDirection;
uniform float width;
uniform float height;
uniform float spin;
uniform float seconds;
uniform float seed;
uniform float touchdown;
uniform float strength;
out vec2 uv;
out vec3 noisePos;
out float dist, density, shade, altitude, groundDust;
float random(float n) { return fract(sin(mod(n,8191.0)*12.9898)*4375.541); }
mat2 turn(float a) { return mat2(cos(a),sin(a),-sin(a),cos(a)); }
void main() {
    float i=float(gl_InstanceID), key=i+13.0*seed;
    float s=random(key+1.0), lane=random(key+9.0), roll=random(key+31.0);
    float age=fract(s+seconds*(.038+.011*lane));
    float layer=mod(i,6.0), t=1.0-(1.0-age)*touchdown;
    float a=spin*(key*2.39996+seconds*(.24+.32*(1.0-lane)) + 6.1*t);
    a+=.36*sin(t*9.0+seed+seconds*.19)+.21*cos(age*7.0+key);
    vec2 dir=vec2(cos(a),sin(a));
    float r=width*shape.x*(.110+.24*t+.51*t*t*t)*(1.0-.58*shape.y*exp(-40.0*(t-.46)*(t-.46)));
    vec2 center=bends.xy*4.0*t*(1.0-t)+bends.zw*t*t;
    vec2 pos=center+dir*r*(.20+.73*sqrt(lane)+.14*sin(3.0*a-5.0*t+seed));
    float y=t*height, size=3.0+r*(.77+.68*roll), squash=.88+.16*s;
    density=.33+.22*s; groundDust=0.0;
    // Filling the core and its intermittent outer streamers with the same soft smoke avoids a mesh silhouette.
    if(layer<1.0) {
        float strand=floor(mod(i,3.0)+mod(floor(i/6.0),3.0));
        a=spin*(strand*2.02+seconds*.53+7.5*t+.39*sin(t*11.0+seconds*.27));
        dir=vec2(cos(a),sin(a));
        pos=center+dir*r*(1.04+.22*sin(t*11.0+key));
        size=r*(.45+.53*roll)+1.2;
        density*=.57+.32*sin(t*8.0+strand+seconds*.23);
    }
    if(layer>3.5 && layer<4.5) {
        float ageDust=fract(s+seconds*(.095+.035*lane));
        a=spin*(key+ageDust*(2.5+4.0*ageDust));
        dir=vec2(cos(a),sin(a));
        float distance=width*shape.z*(.87-.68*ageDust+.12*sin(2.0*a+seed));
        pos=dir*distance;
        y=width*(.015+.25*ageDust*ageDust+.035*roll);
        size=width*(.13+.16*ageDust+.13*roll);
        squash=.64+.17*s;
        density=.51*smoothstep(.83,1.0,touchdown)*smoothstep(0.0,.11,ageDust)*(1.0-smoothstep(.74,1.0,ageDust));
        groundDust=1.0;
    } else if(layer>4.5) {
        float radial=sqrt(s);
        a=spin*(key+seconds*.08-2.0*radial);
        dir=vec2(cos(a),sin(a));
        pos=bends.zw+dir*width*(.28+1.96*radial)*vec2(1.0,.76);
        y=height-width*(.018+.12*(1.0-radial)+.065*sin(a*2.0+seconds*.12));
        size=width*(.34+.42*roll);
        squash=.44+.17*lane;
        density=.17+.14*lane;
    } else {
        density*=smoothstep(0.0,.055,age)*(1.0-smoothstep(.88,1.0,age))*touchdown;
    }
    altitude=clamp(y/height,0.0,1.0);
    shade=.48+.27*dot(dir,sunDirection.xz)+.12*sin(a+1.7*t)+.12*roll;
    density*=strength;
    vec4 eye=view*vec4(origin+vec3(pos.x,y,pos.y),1.0);
    vec2 offset=turn(roll*6.28+.07*seconds*spin)*vertex.xy*size*.61;
    eye.xy+=vec2(offset.x,offset.y*squash);
    dist=length(eye.xyz);
    uv=vertex.xy*.5+.5;
    noisePos=vec3(dir*1.6+roll,age*3.0-seconds*.066)+seed;
    gl_Position=projection*eye;
}
