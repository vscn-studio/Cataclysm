#version 330 core
layout(location=0) in vec3 vertex;
layout(location=1) in vec2 texcoord;
uniform mat4 projection;
uniform mat4 view;
uniform vec3 origin;
uniform vec4 bends;
uniform vec3 shape;
uniform vec4 rect;
uniform float width;
uniform float height;
uniform float seconds;
uniform float spin;
uniform float seed;
uniform float touchdown;
uniform float strength;
uniform int material;
out vec2 uv;
out float opacity,shade,dist;
float hash(float n) { return fract(sin(mod(n,8191.0)*12.9898)*4375.541); }
mat2 turn(float a) { return mat2(cos(a),sin(a),-sin(a),cos(a)); }
void main() {
    float i=float(gl_InstanceID)+seed+float(material)*321.0;
    float s=hash(i+1.0), w=hash(i+3.0), k=hash(i+13.0);
    vec3 local=vertex, p;
    if (material==5) {
        vec2 center=-origin.xz;
        float distance=length(center);
        float gust=clamp(1.0-distance/(width*3.5),0.0,1.0);
        float age=fract(seconds*(1.12+.4*w)+k);
        vec2 tangent=vec2(-center.y,center.x)*spin/max(distance,1.0);
        vec2 drift=(tangent*gust*.81-center/max(distance,1.0)*.32+vec2(.24,.08))*(.85+.28*sin(seconds*1.6+i));
        p=vec3((s-.5)*36.0,(1.0-age)*20.0-6.0,(w-.5)*36.0)-origin;
        p.xz+=drift*(age-.5)*15.0;
        local*=vec3(.025,.55+.85*gust,.025);
        local.xz-=drift*local.y;
        opacity=.50*strength*gust*smoothstep(.0,.13,age)*(1.0-smoothstep(.87,1.0,age));
        shade=.85;
    } else {
        bool heavy=material==2 || material==3 || material==4;
        float cycles=seconds*(heavy ? .038+.028*w : .070+.045*w)+s;
        float age=fract(cycles), lifeKey=i+floor(cycles)*.81;
        float lane=hash(lifeKey+7.0);
        float release=step(.73,hash(lifeKey+21.0))*smoothstep(.48,.90,age);
        float t=pow(age,1.25)*(heavy ? .30+.48*k : .60+.40*k);
        t-=release*age*.19;
        float r=mix((.50+.67*w)*shape.z,.10+.44*lane,smoothstep(.0,.43,age))+.35*t*t+.92*release;
        r*=shape.x*(1.0-.45*shape.y*exp(-45.0*(t-.46)*(t-.46)));
        // Integrate a slow outer approach followed by a much faster inner orbit.
        float a=spin*(i*2.39996+age*(4.0+2.0*w)+age*age*(16.0-10.0*lane)*(heavy?.78:1.28));
        a+=.24*sin(9.0*age+i)+.18*sin(seconds*.7+i);
        vec2 direction=vec2(cos(a),sin(a));
        vec2 axis=bends.xy*4.0*t*(1.0-t)+bends.zw*t*t;
        p.xz=axis+direction*width*(r+.062*sin(age*12.0+i));
        p.y=max(.3,t*height+width*.035*sin(a*2.0+i));
        vec3 scale=material==0 ? vec3(.24,.026,.13) : material==1 ? vec3(.047,.018,.34) :
            material==2 ? vec3(.085,.12,.89) : material==3 ? vec3(.32,.09,1.2) : vec3(.14,.11,.17);
        local*=scale*(.48+1.3*k);
        local.xy=turn(a*1.6+i)*local.xy;
        local.yz=turn(a*.96+seconds*(heavy?1.7:4.6))*local.yz;
        opacity=smoothstep(.83,1.0,touchdown)*smoothstep(.0,.045,age)*(1.0-smoothstep(.78,1.0,age))*(1.0-smoothstep(.76,.98,t));
        shade=.64+.34*abs(cos(a+i));
    }
    uv=mix(rect.xy,rect.zw,vec2(.21+.22*s,.16+.22*k)+texcoord*.49);
    vec4 eye=view*vec4(origin+p+local,1.0);
    dist=length(eye.xyz);
    gl_Position=projection*eye;
}
