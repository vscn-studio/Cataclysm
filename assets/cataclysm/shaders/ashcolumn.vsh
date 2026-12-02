#version 330 core
layout(location = 0) in vec3 vertex;
layout(location = 1) in vec2 texcoord;
uniform mat4 projection;
uniform mat4 view;
uniform vec3 origin;
uniform vec3 shape;
uniform vec2 wind;
uniform float time;
uniform float seed;
uniform float layer;
out vec2 uv;
out float density, shade, distanceToEye;
out float altitude;

void main() {
    float i = vertex.z;
    float key = i * 2.39996 + layer * 1.79 + seed;
    float cycle = time * (.047 + .006 * layer);
    vec3 center = origin;
    float width;
    if (i < 16.0) {
        float t = fract((i + layer * .33) / 16.0 + cycle);
        altitude = t;
        float angle = key + 3.2*t;
        center.y += t * shape.x;
        center.xz += wind * shape.x * .20*t*t + vec2(cos(angle),sin(angle)) * (1.2 + shape.y*.24*t*t);
        width = 5.0 + shape.x*(.065 + .34*t + .12*t*t);
        density = smoothstep(0.0,.085,t) * (1.0-smoothstep(.86,1.0,t));
        shade = .12 + .20*t + .045*sin(key);
    } else {
        float age = fract((i-16.0)/8.0 + layer*.31 + cycle*.60);
        altitude = .96;
        float angle = key + age*.8;
        center.xz += wind*(shape.x*.20 + shape.y*age*.86) + vec2(cos(angle), sin(angle))*shape.y*age;
        center.y += shape.x*(.88+.08*sin(age*3.14)) - shape.y*.09*age;
        width = shape.y*(.95+.56*age)+12.0;
        density = smoothstep(0.0,.14,age) * (1.0-smoothstep(.72,1.0,age));
        shade = .23 + .11*age + .045*cos(key);
    }
    vec4 eye = view * vec4(center,1);
    float roll = key + time*.045;
    eye.xy += mat2(cos(roll),sin(roll),-sin(roll),cos(roll))*vertex.xy*width;
    distanceToEye = length(eye.xyz);
    density *= min(1.0,shape.z*1.9);
    uv = texcoord;
    gl_Position = projection*eye;
}
