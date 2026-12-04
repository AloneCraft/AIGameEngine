@group(0) @binding(0) var<storage, read> rest: array<f32>;
@group(0) @binding(1) var<storage, read> palette: array<mat4x4f>;
@group(0) @binding(2) var<storage, read_write> vertices: array<f32>;

@compute @workgroup_size(64)
fn deform(@builtin(global_invocation_id) invocation: vec3u, @builtin(num_workgroups) groups: vec3u) {
    let index = invocation.x + invocation.y * groups.x * 64u;
    if (index >= arrayLength(&vertices) / 6u) { return; }
    let src = index * 22u;
    let dst = index * 6u;
    let p = vec3f(rest[src], rest[src + 1u], rest[src + 2u]);
    let n = vec3f(rest[src + 3u], rest[src + 4u], rest[src + 5u]);
    var position = vec3f(0);
    var normal = vec3f(0);
    var total = 0.0;
    for (var i = 0u; i < 8u; i++) {
        let weight = rest[src + 14u + i];
        if (weight <= 0.0) { continue; }
        let transform = palette[u32(rest[src + 6u + i])];
        position += (transform * vec4f(p, 1)).xyz * weight;
        normal += (transform * vec4f(n, 0)).xyz * weight;
        total += weight;
    }
    if (total > 0.0) { position /= total; }
    else { position = p; }
    if (dot(normal, normal) > 1e-12) { normal = normalize(normal); }
    else { normal = n; }
    vertices[dst] = position.x;
    vertices[dst + 1u] = position.y;
    vertices[dst + 2u] = position.z;
    vertices[dst + 3u] = normal.x;
    vertices[dst + 4u] = normal.y;
    vertices[dst + 5u] = normal.z;
}
