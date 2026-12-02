#version 330 core
layout(location = 0) in vec3 vertex;
layout(location = 1) in vec2 texcoord;
uniform mat4 projection;
uniform mat4 view;
uniform vec3 origin;
uniform vec2 heading;
uniform float age;
uniform float seed;
uniform float material;
out vec2 uv;
out float density, shade, distanceToEye;

void main() {
    float i = vertex.z;
    float k = i * 2.40 + seed;
    float roll = k + age * .65;
    float hot = float(material < .5);
    float dustAge = clamp(age / 7.0, 0.0, 1.0);
    float height = (i < 3.0 ? .8 : 2.5 + 2.8 * sin(k) * sin(k)) * (.42 + .58 * hot);
    float width = (5.5 + hot * 6.5) + 1.3 * i + 5.0 * dustAge;
    vec3 center = origin;
    center.y += height + (1.0 + hot * 2.2) * dustAge;
    // The long axis follows the sampled ground. Only the head rolls outward.
    center.xz += heading * (1.0 + age * .65 - .9 * i)
               + vec2(-heading.y, heading.x) * (2.3 + hot * 1.2) * sin(roll);
    vec4 eye = view * vec4(center,1.0);
    vec2 offset = vertex.xy * width;
    offset.y *= .54 + hot * .19;
    eye.xy += offset;
    gl_Position = projection * eye;
    distanceToEye = length(eye.xyz);
    density = (1.0 - smoothstep(.25,1.0,dustAge)) * (.78 - .034 * i);
    shade = .20 + .025 * i + .04 * sin(roll);
    uv = texcoord;
}
