// 煙と炎の箱（StageGasVolumes）。格子に入れた空気の速さ・煙・熱を進める。1 つの計算を Control.x の値で切り替える。
//   0 流れに運ばせ、煙と力を足す  1 渦を戻す  2 湧き出しを求める  3 圧力をならす（市松の片方ずつ）  4 圧力で流れを直す  5 光を届かせ、描く値を書く
// 速さは箱の座標（R・U・F）の m/s、場所はマスの数で表す。圧力は、箱の外を 0（空気が出入りできる）とし、床だけを閉じる。
// Root signature：b0 箱の値、b1 4 つの定数、u0・u1 速さと圧力、u2・u3 煙と熱、u4 湧き出しと圧力、u5 描く値。
struct Source
{
    float4 PositionAndRadius;
    float4 Amounts;
    float4 Velocity;
};
cbuffer VolumeCB : register(b0)
{
    uint4 Cells;      // w = 足す球の数。
    float4 SizeAndStep;
    float4 Motion;    // 浮き上がる力、煙の重さ、渦、煙が消える速さ。
    float4 LookColor; // w = 1 m あたりの濃さ。
    float4 Fire;      // 明るさ、冷める速さ、風 R、風 F。
    float4 Sun;       // 箱の座標での太陽の向き。
    float4 Clock;     // x = 時刻、y = 作った直後なら 1。
    Source Sources[16];
};
cbuffer StepCB : register(b1)
{
    uint4 Control;
};
RWStructuredBuffer<float4> VelocityIn : register(u0);
RWStructuredBuffer<float4> VelocityOut : register(u1);
RWStructuredBuffer<float2> GasIn : register(u2);
RWStructuredBuffer<float2> GasOut : register(u3);
RWStructuredBuffer<float2> Pressure : register(u4); // x = 圧力、y = 湧き出し。
RWStructuredBuffer<uint2> Shown : register(u5);

uint At(int3 cell)
{
    uint3 c = uint3(clamp(cell, int3(0, 0, 0), int3(Cells.xyz) - 1));
    return c.x + Cells.x * (c.y + Cells.y * c.z);
}
bool Inside(int3 cell)
{
    return all(cell >= 0) && all(cell < int3(Cells.xyz));
}
float3 CellMeters()
{
    return SizeAndStep.xyz / float3(Cells.xyz);
}
void Corners(float3 at, out int3 cell, out float3 f)
{
    at = clamp(at, 0.0, float3(Cells.xyz) - 1.0);
    cell = int3(floor(at));
    f = at - float3(cell);
}
float4 SampleVelocity(float3 at)
{
    int3 cell;
    float3 f;
    Corners(at, cell, f);
    float4 sum = 0.0;
    for (int corner = 0; corner < 8; corner++)
    {
        int3 side = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        float3 weight = lerp(1.0 - f, f, float3(side));
        sum += VelocityIn[At(cell + side)] * (weight.x * weight.y * weight.z);
    }
    return sum;
}
float2 SampleGas(float3 at)
{
    int3 cell;
    float3 f;
    Corners(at, cell, f);
    float2 sum = 0.0;
    for (int corner = 0; corner < 8; corner++)
    {
        int3 side = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        float3 weight = lerp(1.0 - f, f, float3(side));
        sum += GasIn[At(cell + side)] * (weight.x * weight.y * weight.z);
    }
    return sum;
}
float Hash(uint3 cell, uint tick)
{
    uint state = cell.x * 73856093u ^ cell.y * 19349663u ^ cell.z * 83492791u ^ tick * 2654435769u;
    state = state * 747796405u + 2891336453u;
    state = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return float((state >> 22u) ^ state) / 4294967296.0;
}
void Advect(int3 cell)
{
    uint here = At(cell);
    if (Clock.y > 0.5)
    {
        VelocityOut[here] = 0.0;
        GasOut[here] = 0.0;
        Pressure[here] = 0.0;
        return;
    }
    float step = SizeAndStep.w;
    float3 meters = CellMeters();
    // 半歩戻って流れを調べ直すと、渦がつぶれにくい。
    float3 middle = float3(cell) - VelocityIn[here].xyz * step * 0.5 / meters;
    float3 back = float3(cell) - SampleVelocity(middle).xyz * step / meters;
    float3 velocity = SampleVelocity(back).xyz;
    float2 gas = SampleGas(back);
    if (any(back < -0.5) || any(back > float3(Cells.xyz) - 0.5))
    {
        gas = 0.0;
    }
    gas.x *= exp(-Motion.w * step);
    gas.y *= exp(-Fire.y * step);
    float wall = 0.0;
    float3 place = (float3(cell) + 0.5) * meters;
    for (uint index = 0; index < Cells.w; index++)
    {
        Source source = Sources[index];
        float reach = distance(place, source.PositionAndRadius.xyz * SizeAndStep.xyz);
        float radius = source.PositionAndRadius.w * SizeAndStep.y;
        float amount = smoothstep(radius, radius * 0.6, reach);
        if (source.Amounts.z > 0.5)
        {
            // 物の中には煙が入らず、空気は物と一緒に動く。
            wall = max(wall, amount);
            velocity = lerp(velocity, source.Velocity.xyz, amount);
            gas *= 1.0 - amount;
        }
        else if (amount > 0.0)
        {
            float flicker = 0.6 + 0.8 * Hash(uint3(cell) / 2u, uint(Clock.x * 12.0));
            gas += source.Amounts.xy * amount * flicker * step;
            velocity = lerp(velocity, source.Velocity.xyz, saturate(amount * step * 12.0));
        }
    }
    velocity.y += (gas.y * Motion.x - gas.x * Motion.y) * step;
    float3 wind = float3(Fire.z, 0.0, Fire.w);
    velocity = lerp(velocity, float3(wind.x, velocity.y, wind.z), 1.0 - exp(-step * 0.7 * saturate(length(wind))));
    VelocityOut[here] = float4(velocity, wall);
    GasOut[here] = min(gas, float2(8.0, 8.0));
}
float3 CurlAt(int3 cell)
{
    float3 meters = CellMeters() * 2.0;
    float3 dx = (VelocityIn[At(cell + int3(1, 0, 0))].xyz - VelocityIn[At(cell - int3(1, 0, 0))].xyz) / meters.x;
    float3 dy = (VelocityIn[At(cell + int3(0, 1, 0))].xyz - VelocityIn[At(cell - int3(0, 1, 0))].xyz) / meters.y;
    float3 dz = (VelocityIn[At(cell + int3(0, 0, 1))].xyz - VelocityIn[At(cell - int3(0, 0, 1))].xyz) / meters.z;
    return float3(dy.z - dz.y, dz.x - dx.z, dx.y - dy.x);
}
void Swirl(int3 cell)
{
    uint here = At(cell);
    float4 velocity = VelocityIn[here];
    float3 curl = CurlAt(cell);
    float3 slope = float3(
        length(CurlAt(cell + int3(1, 0, 0))) - length(CurlAt(cell - int3(1, 0, 0))),
        length(CurlAt(cell + int3(0, 1, 0))) - length(CurlAt(cell - int3(0, 1, 0))),
        length(CurlAt(cell + int3(0, 0, 1))) - length(CurlAt(cell - int3(0, 0, 1))));
    float steep = length(slope);
    if (steep > 1e-4 && velocity.w < 0.5)
    {
        float3 push = cross(slope / steep, curl) * Motion.z * CellMeters().y;
        velocity.xyz += clamp(push, -20.0, 20.0) * SizeAndStep.w;
    }
    VelocityOut[here] = velocity;
}
float3 FlowAt(int3 cell, float3 own)
{
    // 床は空気を通さない。ほかの面は、外と同じ流れが続く。
    if (cell.y < 0)
    {
        return float3(own.x, -own.y, own.z);
    }
    return VelocityIn[At(cell)].xyz;
}
void Divergence(int3 cell)
{
    uint here = At(cell);
    float3 own = VelocityIn[here].xyz;
    float3 meters = CellMeters() * 2.0;
    float sum = (FlowAt(cell + int3(1, 0, 0), own).x - FlowAt(cell - int3(1, 0, 0), own).x) / meters.x
        + (FlowAt(cell + int3(0, 1, 0), own).y - FlowAt(cell - int3(0, 1, 0), own).y) / meters.y
        + (FlowAt(cell + int3(0, 0, 1), own).z - FlowAt(cell - int3(0, 0, 1), own).z) / meters.z;
    // 前のフレームの圧力から始めると、少ない回数で落ち着く。
    Pressure[here] = float2(Pressure[here].x * 0.8, sum);
}
float PressureAt(int3 cell, float own)
{
    if (cell.y < 0)
    {
        return own;
    }
    return Inside(cell) ? Pressure[At(cell)].x : 0.0;
}
void Relax(int3 cell)
{
    if (((cell.x + cell.y + cell.z) & 1) != int(Control.y))
    {
        return;
    }
    uint here = At(cell);
    float2 own = Pressure[here];
    float3 inverse = 1.0 / (CellMeters() * CellMeters());
    float sum = (PressureAt(cell + int3(1, 0, 0), own.x) + PressureAt(cell - int3(1, 0, 0), own.x)) * inverse.x
        + (PressureAt(cell + int3(0, 1, 0), own.x) + PressureAt(cell - int3(0, 1, 0), own.x)) * inverse.y
        + (PressureAt(cell + int3(0, 0, 1), own.x) + PressureAt(cell - int3(0, 0, 1), own.x)) * inverse.z;
    float next = (sum - own.y) / (2.0 * (inverse.x + inverse.y + inverse.z));
    Pressure[here].x = lerp(own.x, next, 1.7);
}
void Project(int3 cell)
{
    uint here = At(cell);
    float4 velocity = VelocityIn[here];
    float own = Pressure[here].x;
    float3 meters = CellMeters() * 2.0;
    velocity.x -= (PressureAt(cell + int3(1, 0, 0), own) - PressureAt(cell - int3(1, 0, 0), own)) / meters.x;
    velocity.y -= (PressureAt(cell + int3(0, 1, 0), own) - PressureAt(cell - int3(0, 1, 0), own)) / meters.y;
    velocity.z -= (PressureAt(cell + int3(0, 0, 1), own) - PressureAt(cell - int3(0, 0, 1), own)) / meters.z;
    velocity.xyz = clamp(velocity.xyz, -30.0, 30.0);
    VelocityOut[here] = velocity;
}
void Light(int3 cell)
{
    uint here = At(cell);
    float2 gas = GasIn[here];
    float optical = 0.0;
    float3 cells = float3(Cells.xyz);
    float stride = SizeAndStep.y * 0.04;
    float3 at = float3(cell);
    float3 move = Sun.xyz * stride / CellMeters();
    for (int index = 1; index <= 16; index++)
    {
        at += move * (1.0 + index * 0.1);
        if (any(at < 0.0) || any(at > cells - 1.0))
        {
            break;
        }
        optical += GasIn[At(int3(at + 0.5))].x * stride * (1.0 + index * 0.1);
    }
    float light = exp(-optical * LookColor.w * 0.6);
    Shown[here] = uint2(f32tof16(gas.x) | (f32tof16(gas.y) << 16), f32tof16(light));
}

[numthreads(4, 4, 4)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (any(id >= Cells.xyz))
    {
        return;
    }
    int3 cell = int3(id);
    if (Control.x == 0u)
    {
        Advect(cell);
    }
    else if (Control.x == 1u)
    {
        Swirl(cell);
    }
    else if (Control.x == 2u)
    {
        Divergence(cell);
    }
    else if (Control.x == 3u)
    {
        Relax(cell);
    }
    else if (Control.x == 4u)
    {
        Project(cell);
    }
    else
    {
        Light(cell);
    }
}
