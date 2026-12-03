#version 330 core
layout(location = 0) in vec3 vertex;
out vec2 ndc;
void main() {
    ndc=vertex.xy;
    gl_Position=vec4(ndc,-1.0,1.0);
}
