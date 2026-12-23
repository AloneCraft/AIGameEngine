// 同じメッシュを大勢まとめて描くための compute。thread の X が元のメッシュの頂点、Y が何人目かを表し、
// 全員分の頂点を1つの頂点バッファに書き出します。その後は Stage、shadow の各 pass が普通のメッシュとして描画します。
// 骨のあるメッシュは、姿勢の表から2つの姿勢を選んで混ぜてから置きます（行列の約束は Skinning.hlsl と同じ）。
// Root signature（host が所有する StageMeshInstancing）：b0 4 root constants、t0 rest vertices、t1 influences、t2 poses、t3 instances、u0 出力の頂点。
cbuffer InstancingCB : register(b0)
{
    uint4 Control; // x = 元の頂点の数、y = 置く数、z = 骨の数（0 なら骨なし）
};
struct Vertex
{
    float3 Position;
    float3 Normal;
    float4 Tangent;
    float2 Uv;
};
struct Influence
{
    uint4 Joints;
    uint4 Weights;
};
struct PoseMatrix
{
    float4 Row0;
    float4 Row1;
    float4 Row2;
    float4 Row3;
};
struct Instance
{
    float3 Position;
    float PoseBlend;
    float4 Rotation;
    float3 Scale;
    uint Pose;
    float2 UvOffset;
    uint NextPose;
    uint Padding;
};
StructuredBuffer<Vertex> RestVertices : register(t0);
StructuredBuffer<Influence> Influences : register(t1);
StructuredBuffer<PoseMatrix> Poses : register(t2);
StructuredBuffer<Instance> Instances : register(t3);
RWStructuredBuffer<Vertex> OutputVertices : register(u0);

void Accumulate(uint index, float weight, inout float4 row0, inout float4 row1, inout float4 row2, inout float4 row3)
{
    PoseMatrix m = Poses[index];
    row0 += m.Row0 * weight;
    row1 += m.Row1 * weight;
    row2 += m.Row2 * weight;
    row3 += m.Row3 * weight;
}

float3 Rotate(float3 value, float4 rotation)
{
    float3 twice = 2.0 * cross(rotation.xyz, value);
    return value + rotation.w * twice + cross(rotation.xyz, twice);
}

float3 NormalizeOr(float3 value, float3 fallback)
{
    float lengthSquared = dot(value, value);
    return lengthSquared > 1e-20 ? value * rsqrt(lengthSquared) : fallback;
}

[numthreads(64, 1, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (id.x >= Control.x || id.y >= Control.y)
    {
        return;
    }
    Vertex rest = RestVertices[id.x];
    Instance instance = Instances[id.y];
    float3 position = rest.Position;
    float3 normal = rest.Normal;
    float3 tangent = rest.Tangent.xyz;
    if (Control.z > 0)
    {
        Influence influence = Influences[id.x];
        float4 row0 = 0.0;
        float4 row1 = 0.0;
        float4 row2 = 0.0;
        float4 row3 = 0.0;
        uint first = instance.Pose * Control.z;
        uint second = instance.NextPose * Control.z;
        [unroll]
        for (uint slot = 0; slot < 8; ++slot)
        {
            uint shift = (slot & 1u) * 16u;
            uint joint = (influence.Joints[slot >> 1] >> shift) & 0xFFFFu;
            float weight = ((influence.Weights[slot >> 1] >> shift) & 0xFFFFu) / 65535.0;
            Accumulate(first + joint, weight * (1.0 - instance.PoseBlend), row0, row1, row2, row3);
            Accumulate(second + joint, weight * instance.PoseBlend, row0, row1, row2, row3);
        }
        position = rest.Position.x * row0.xyz + rest.Position.y * row1.xyz + rest.Position.z * row2.xyz + row3.xyz;
        normal = rest.Normal.x * row0.xyz + rest.Normal.y * row1.xyz + rest.Normal.z * row2.xyz;
        tangent = rest.Tangent.x * row0.xyz + rest.Tangent.y * row1.xyz + rest.Tangent.z * row2.xyz;
    }
    // 軸ごとに大きさが違うとき、法線は大きさの逆数で変わる。割り算の代わりに、ほかの2軸の積を掛ける。
    // この積は逆数に3軸の積を掛けたものなので、裏返し（3軸の積が負）では向きが逆になる。符号を戻す。
    float3 scale = instance.Scale;
    float facing = scale.x * scale.y * scale.z < 0.0 ? -1.0 : 1.0;
    Vertex placed;
    placed.Position = Rotate(position * scale, instance.Rotation) + instance.Position;
    placed.Normal = NormalizeOr(Rotate(normal * scale.yzx * scale.zxy * facing, instance.Rotation), rest.Normal);
    placed.Tangent = float4(NormalizeOr(Rotate(tangent * scale, instance.Rotation), rest.Tangent.xyz), rest.Tangent.w);
    placed.Uv = rest.Uv + instance.UvOffset;
    OutputVertices[id.y * Control.x + id.x] = placed;
}
