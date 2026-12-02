#version 330 core
layout(location = 0) in vec3 vertex;
layout(location = 1) in vec2 texcoord;
uniform mat4 projection;
uniform mat4 view;
uniform vec3 origin;
uniform float scale;
out vec2 uv;
void main() {
    vec4 eye = view * vec4(origin, 1.0);
    eye.xy += vertex.xy * vec2(9.0,7.0) * scale;
    uv = texcoord;
    gl_Position = projection * eye;
}
