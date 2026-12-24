// GPU の粒子（StageGpuParticles）。1 つの計算を、Control.x の値で切り替えて使う。
//   0 粒子を進める  1 奥からの距離を書く  2 並べ替えの 1 段  3 描く値を書く
// 粒子の場所は、組ごとの固定点から測った m。景色との衝突は、このフレームに描いた距離の絵で調べる（カメラに写っていない所では、ぶつからない）。
// Root signature：b0 組の値、b1 4 つの定数、u0 粒子、u1 元の粒子、u2 並び、u3 描く値、t0 距離の絵。
struct Particle
{
    float3 Position;
    float Age;
    float3 Velocity;
    float Life; // 0 なら、いない。
    uint Seed;
    uint Died;  // この計算で消えたら 1。元にする組が読む。
    uint2 Unused;
};
struct Sprite
{
    float3 Center;
    float Size;
    float4 Color;
    float3 Stretch;
    float Angle;
};
cbuffer FieldCB : register(b0)
{
    float4 Clock;
    float4 RightAndShape;
    float4 UpAndSpeed;
    float4 ForwardAndSpeedJitter;
    float4 OriginAndSpread;
    float4 AreaAndLifetime;
    float4 LifeJitterGravityDragInherit;
    float4 WindAndTurbulence;
    float4 TurbulenceVortexAttract;
    float4 AttractAndSlide;
    float4 AnchorAndCollide;
    float4 SizesStretchFade;
    float4 StartColor;
    float4 EndColor;
    float4 Shift;
    row_major float4x4 ViewProjection;
    row_major float4x4 InverseViewProjection;
    float4 CameraPosition; // w = 1 なら距離の絵を使える。
    uint4 Birth;           // 最初の番号、数、乱数の種、生まれ方。
    uint4 Count;           // 粒子の数、元の粒子の数、並べ替えの数（2 のべき）、作った直後なら 1。
};
cbuffer StepCB : register(b1)
{
    uint4 Control;
};
RWStructuredBuffer<Particle> Particles : register(u0);
RWStructuredBuffer<Particle> Parents : register(u1);
RWStructuredBuffer<uint2> Order : register(u2);
RWStructuredBuffer<Sprite> Sprites : register(u3);
Texture2D<float> SceneDistance : register(t0);

uint Next(inout uint state)
{
    state = state * 747796405u + 2891336453u;
    uint word = ((state >> ((state >> 28u) + 4u)) ^ state) * 277803737u;
    return (word >> 22u) ^ word;
}
float Unit(inout uint state)
{
    return float(Next(state) >> 8u) / 16777216.0;
}
float Signed(inout uint state)
{
    return Unit(state) * 2.0 - 1.0;
}
float3 OnSphere(inout uint state)
{
    float height = Signed(state);
    float around = Unit(state) * 6.2831853;
    float radius = sqrt(saturate(1.0 - height * height));
    return float3(cos(around) * radius, height, sin(around) * radius);
}

float3 Lattice(int3 cell)
{
    uint state = uint(cell.x) * 73856093u ^ uint(cell.y) * 19349663u ^ uint(cell.z) * 83492791u;
    Next(state);
    return float3(Signed(state), Signed(state), Signed(state));
}
float3 SmoothNoise(float3 at)
{
    int3 cell = int3(floor(at));
    float3 f = at - floor(at);
    f = f * f * (3.0 - 2.0 * f);
    float3 sum = 0.0;
    for (int corner = 0; corner < 8; corner++)
    {
        int3 side = int3(corner & 1, (corner >> 1) & 1, corner >> 2);
        float3 weight = lerp(1.0 - f, f, float3(side));
        sum += Lattice(cell + side) * weight.x * weight.y * weight.z;
    }
    return sum;
}
// 湧き出しの無い乱れ。粒子が 1 か所に固まらない。
float3 Curl(float3 at)
{
    const float e = 0.15;
    float3 dx = SmoothNoise(at + float3(e, 0, 0)) - SmoothNoise(at - float3(e, 0, 0));
    float3 dy = SmoothNoise(at + float3(0, e, 0)) - SmoothNoise(at - float3(0, e, 0));
    float3 dz = SmoothNoise(at + float3(0, 0, e)) - SmoothNoise(at - float3(0, 0, e));
    return float3(dy.z - dz.y, dz.x - dx.z, dx.y - dy.x) / (2.0 * e);
}

float3 AlongPixel(float2 uv)
{
    float4 middle = mul(float4(uv.x * 2.0 - 1.0, 1.0 - uv.y * 2.0, 0.5, 1.0), InverseViewProjection);
    return normalize(middle.xyz / middle.w - CameraPosition.xyz);
}
// 画面のその画素に見えている面の位置。何も無ければ w = 0。
float4 SurfaceAt(int2 pixel, uint2 size)
{
    pixel = clamp(pixel, int2(0, 0), int2(size) - 1);
    float reach = SceneDistance.Load(int3(pixel, 0));
    return float4(CameraPosition.xyz + AlongPixel((float2(pixel) + 0.5) / float2(size)) * reach, reach > 0.0 ? 1.0 : 0.0);
}
void Collide(inout Particle particle, float3 before, float radius)
{
    float3 position = particle.Position + AnchorAndCollide.xyz;
    float4 clip = mul(float4(position, 1.0), ViewProjection);
    if (clip.w <= 0.0 || any(abs(clip.xy) >= clip.w))
    {
        return;
    }
    uint2 size;
    SceneDistance.GetDimensions(size.x, size.y);
    int2 pixel = int2((clip.xy / clip.w * float2(0.5, -0.5) + 0.5) * float2(size));
    float4 surface = SurfaceAt(pixel, size);
    float reach = distance(position, CameraPosition.xyz);
    float behind = reach + radius - distance(surface.xyz, CameraPosition.xyz);
    // 面より大きく奥にいる粒子は、手前の物の後ろを通っているだけ。
    float thickness = max(0.3, length(particle.Velocity) * Clock.x * 2.0 + radius * 2.0);
    if (surface.w == 0.0 || behind <= 0.0 || behind > thickness)
    {
        return;
    }
    float4 right = SurfaceAt(pixel + int2(1, 0), size);
    float4 left = SurfaceAt(pixel - int2(1, 0), size);
    float4 down = SurfaceAt(pixel + int2(0, 1), size);
    float4 up = SurfaceAt(pixel - int2(0, 1), size);
    float3 a = distance(right.xyz, surface.xyz) < distance(left.xyz, surface.xyz) ? right.xyz - surface.xyz : surface.xyz - left.xyz;
    float3 b = distance(down.xyz, surface.xyz) < distance(up.xyz, surface.xyz) ? down.xyz - surface.xyz : surface.xyz - up.xyz;
    float3 normal = cross(a, b);
    float squared = dot(normal, normal);
    if (squared < 1e-20)
    {
        return;
    }
    normal *= rsqrt(squared);
    normal = dot(normal, CameraPosition.xyz - surface.xyz) < 0.0 ? -normal : normal;
    float into = dot(particle.Velocity, normal);
    if (into < 0.0)
    {
        float3 slide = (particle.Velocity - normal * into) * AttractAndSlide.w;
        particle.Velocity = slide - normal * into * AnchorAndCollide.w;
    }
    float sunk = dot(surface.xyz + normal * radius - position, normal);
    particle.Position += normal * clamp(sunk, 0.0, thickness);
}

float LifeOf(inout uint state)
{
    return max(AreaAndLifetime.w * (1.0 - LifeJitterGravityDragInherit.x * Unit(state)), 1e-3);
}
void Advance(uint index)
{
    Particle particle = Particles[index];
    if (Count.w != 0u)
    {
        particle = (Particle)0;
    }
    particle.Died = 0u;
    bool born = false;
    float3 start = 0.0;
    float3 carried = 0.0;
    uint state = Birth.z ^ (index * 2654435769u) ^ asuint(Clock.y) * 1664525u;
    Next(state);
    if (Birth.w == 0u)
    {
        born = (index + Count.x - Birth.x) % Count.x < Birth.y;
    }
    else
    {
        uint each = max(uint(Clock.w), 1u);
        uint parent = index / each;
        if (parent < Count.y)
        {
            Particle source = Parents[parent];
            uint slot = index % each;
            born = Birth.w == 1u ? source.Died != 0u : source.Life > 0.0 && (slot + each - Birth.x) % each < Birth.y;
            // 通った所にむらなく置く。
            start = source.Position - source.Velocity * Clock.x * (Birth.w == 2u ? Unit(state) : 0.0);
            carried = source.Velocity * LifeJitterGravityDragInherit.w;
        }
    }
    float gone = 0.0;
    if (born)
    {
        float3 spread;
        float3 direction;
        if (Birth.w == 0u)
        {
            float3 local = RightAndShape.w > 0.5 ? OnSphere(state) * pow(Unit(state), 1.0 / 3.0) : float3(Signed(state), Signed(state), Signed(state));
            local *= AreaAndLifetime.xyz;
            start = OriginAndSpread.xyz + RightAndShape.xyz * local.x + UpAndSpeed.xyz * local.y + ForwardAndSpeedJitter.xyz * local.z;
            float around = Unit(state) * 6.2831853;
            float out_ = sqrt(Unit(state)) * OriginAndSpread.w;
            direction = normalize(UpAndSpeed.xyz + (RightAndShape.xyz * cos(around) + ForwardAndSpeedJitter.xyz * sin(around)) * out_);
            direction = Shift.w > 0.0 ? normalize(lerp(direction, OnSphere(state), Shift.w) + float3(0.0, 1e-5, 0.0)) : direction;
            // 1 フレームにたくさん出るとき、出た時刻をずらして、かたまりに見えないようにする。
            gone = Unit(state) * Clock.x;
        }
        else
        {
            direction = OnSphere(state);
            start += direction * AreaAndLifetime.x * Unit(state);
        }
        particle.Velocity = carried + direction * UpAndSpeed.w * (1.0 + ForwardAndSpeedJitter.w * Signed(state));
        particle.Position = start + particle.Velocity * gone;
        particle.Life = LifeOf(state);
        particle.Age = gone;
        particle.Seed = Next(state);
        Particles[index] = particle;
        return;
    }
    if (particle.Life <= 0.0)
    {
        Particles[index] = particle;
        return;
    }
    particle.Position += Shift.xyz;
    particle.Age += Clock.x;
    if (particle.Age >= particle.Life)
    {
        particle.Died = 1u;
        particle.Life = 0.0;
        Particles[index] = particle;
        return;
    }
    float3 acceleration = float3(0.0, -LifeJitterGravityDragInherit.y, 0.0);
    float3 air = WindAndTurbulence.xyz;
    if (WindAndTurbulence.w != 0.0)
    {
        air += Curl(particle.Position * TurbulenceVortexAttract.x + float3(0.0, Clock.y * TurbulenceVortexAttract.y, 0.0)) * WindAndTurbulence.w;
    }
    float3 toCenter = AttractAndSlide.xyz - particle.Position;
    float away = max(length(toCenter), 0.1);
    acceleration += toCenter / away * TurbulenceVortexAttract.w;
    acceleration += cross(UpAndSpeed.xyz, -toCenter) / away * TurbulenceVortexAttract.z;
    particle.Velocity += acceleration * Clock.x;
    // 空気の流れへ、抵抗の強さで近づく。
    particle.Velocity = lerp(air, particle.Velocity, exp(-LifeJitterGravityDragInherit.z * Clock.x));
    float3 before = particle.Position;
    particle.Position += particle.Velocity * Clock.x;
    if (AnchorAndCollide.w >= 0.0 && CameraPosition.w > 0.5)
    {
        Collide(particle, before, lerp(SizesStretchFade.x, SizesStretchFade.y, particle.Age / particle.Life) * 0.35);
    }
    Particles[index] = particle;
}

void WriteKey(uint index)
{
    uint2 entry = uint2(0u, 0xffffffffu);
    if (index < Count.x && Particles[index].Life > 0.0)
    {
        entry = uint2(asuint(distance(Particles[index].Position + AnchorAndCollide.xyz, CameraPosition.xyz)), index);
    }
    Order[index] = entry;
}
// 遠い順。正の小数は、ビット列のまま比べても大小が変わらない。
void Exchange(uint index)
{
    uint size = Control.y;
    uint gap = Control.z;
    uint low = (index / gap) * gap * 2u + index % gap;
    uint high = low + gap;
    if (high >= Count.z)
    {
        return;
    }
    bool far = (low & size) == 0u;
    uint2 a = Order[low];
    uint2 b = Order[high];
    if ((a.x < b.x) == far && a.x != b.x)
    {
        Order[low] = b;
        Order[high] = a;
    }
}

void WriteSprite(uint index)
{
    uint from = Control.y != 0u ? Order[index].y : index;
    Sprite sprite = (Sprite)0;
    if (from != 0xffffffffu && Particles[from].Life > 0.0)
    {
        Particle particle = Particles[from];
        uint state = particle.Seed;
        float t = saturate(particle.Age / particle.Life);
        sprite.Center = particle.Position + AnchorAndCollide.xyz;
        sprite.Size = lerp(SizesStretchFade.x, SizesStretchFade.y, t) * (0.75 + 0.5 * Unit(state));
        sprite.Color = lerp(StartColor, EndColor, t);
        sprite.Color.a *= saturate(t / max(SizesStretchFade.w, 1e-4)) * smoothstep(1.0, 0.8, t);
        sprite.Stretch = particle.Velocity * SizesStretchFade.z;
        sprite.Angle = Unit(state) * 6.2831853 + (Unit(state) - 0.5) * particle.Age;
    }
    Sprites[index] = sprite;
}

[numthreads(64, 1, 1)]
void CSMain(uint3 id : SV_DispatchThreadID)
{
    if (Control.x == 0u && id.x < Count.x)
    {
        Advance(id.x);
    }
    else if (Control.x == 1u && id.x < Count.z)
    {
        WriteKey(id.x);
    }
    else if (Control.x == 2u && id.x < Count.z / 2u)
    {
        Exchange(id.x);
    }
    else if (Control.x == 3u && id.x < Count.x)
    {
        WriteSprite(id.x);
    }
}
