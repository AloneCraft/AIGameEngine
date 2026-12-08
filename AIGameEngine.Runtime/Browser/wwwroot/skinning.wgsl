@group(0) @binding(0) var<storage, read> rest: array<f32>;
@group(0) @binding(1) var<storage, read> palette: array<mat4x4f>;
@group(0) @binding(2) var<storage, read_write> vertices: array<f32>;
// 変形後の接線（xyz）と従法線の符号（w）。scene.wgsl の surfaceTangents として読む。
@group(0) @binding(3) var<storage, read_write> tangents: array<vec4f>;

@compute @workgroup_size(64)
fn deform(@builtin(global_invocation_id) invocation: vec3u, @builtin(num_workgroups) groups: vec3u) {
    let index = invocation.x + invocation.y * groups.x * 64u;
    if (index >= arrayLength(&vertices) / 6u) { return; }
    // rest は位置 3、法線 3、関節 8、重み 8、接線 4 の 26 個（PortableScene.CreateSkinSource）。
    let src = index * 26u;
    let dst = index * 6u;
    let p = vec3f(rest[src], rest[src + 1u], rest[src + 2u]);
    let n = vec3f(rest[src + 3u], rest[src + 4u], rest[src + 5u]);
    let t = vec4f(rest[src + 22u], rest[src + 23u], rest[src + 24u], rest[src + 25u]);
    var position = vec3f(0);
    var normal = vec3f(0);
    var tangent = vec3f(0);
    var total = 0.0;
    for (var i = 0u; i < 8u; i++) {
        let weight = rest[src + 14u + i];
        if (weight <= 0.0) { continue; }
        let transform = palette[u32(rest[src + 6u + i])];
        position += (transform * vec4f(p, 1)).xyz * weight;
        normal += (transform * vec4f(n, 0)).xyz * weight;
        tangent += (transform * vec4f(t.xyz, 0)).xyz * weight;
        total += weight;
    }
    if (total > 0.0) { position /= total; }
    else { position = p; }
    if (dot(normal, normal) > 1e-12) { normal = normalize(normal); }
    else { normal = n; }
    if (dot(tangent, tangent) > 1e-12) { tangent = normalize(tangent); }
    else { tangent = t.xyz; }
    tangents[index] = vec4f(tangent, t.w);
    vertices[dst] = position.x;
    vertices[dst + 1u] = position.y;
    vertices[dst + 2u] = position.z;
    vertices[dst + 3u] = normal.x;
    vertices[dst + 4u] = normal.y;
    vertices[dst + 5u] = normal.z;
}
