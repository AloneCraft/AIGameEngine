// 図の中に HLSL で書いてある式（Custom）が使う、UE の名前。使う材質だけが読み込む（tools/UnrealImport）。
#define DFHackToFloat(Value) (Value)
float4 UeScreenPosition(UeParameters p)
{
    float2 at = p.Input.ScreenUv * float2(2.0, -2.0) + float2(-1.0, 1.0);
    return float4(at, 0.0, 1.0) * max(p.PixelDepth, 1e-3);
}
float2 ScreenAlignedPosition(float4 at) { return at.xy / at.w * float2(0.5, -0.5) + 0.5; }
// 画面の場所と奥行き（横 × 奥行き、縦 × 奥行き、奥行き、1）から、世界の場所（cm）へ。
float4x4 UeScreenToWorld(UeParameters p)
{
    return float4x4(float4(View.ViewRight / View.CotanHalfFieldOfView.x, 0.0), float4(View.ViewUp / View.CotanHalfFieldOfView.y, 0.0), float4(View.ViewForward, 0.0), float4(p.CameraPosition, 1.0));
}
// 奥行きのある画像。断面を横に並べて折り返した 1 枚で持つ。Size は、横・縦・奥の升の数と、端で止めるか（1）繰り返すか（0）。
struct UeVolumeTexture
{
    Texture2D<float4> Image;
    float4 Size;
    float2 Grid()
    {
        float across = ceil(sqrt(Size.z) - 1e-4);
        return float2(across, ceil(Size.z / across));
    }
    float4 Slice(float2 uv, float index)
    {
        float2 grid = Grid();
        return Image.SampleLevel(LinearSampler, (float2(fmod(index, grid.x), floor(index / grid.x)) + uv) / grid, 0.0);
    }
    float4 SampleLevel(SamplerState given, float3 at, float mip)
    {
        at = Size.w > 0.5 ? saturate(at) : frac(at);
        float2 margin = 0.5 / Size.xy;
        float2 uv = clamp(at.xy, margin, 1.0 - margin);
        float z = at.z * Size.z - 0.5;
        float low = floor(z);
        float high = low + 1.0;
        if (Size.w > 0.5)
        {
            low = clamp(low, 0.0, Size.z - 1.0);
            high = clamp(high, 0.0, Size.z - 1.0);
        }
        else
        {
            low = low < 0.0 ? low + Size.z : low;
            high = high >= Size.z ? high - Size.z : high;
        }
        return lerp(Slice(uv, low), Slice(uv, high), saturate(z - floor(z)));
    }
    float4 Sample(SamplerState given, float3 at) { return SampleLevel(given, at, 0.0); }
    float4 Load(int4 at)
    {
        int3 size = int3(Size.xyz);
        if (any(at.xyz < 0) || any(at.xyz >= size))
        {
            return 0.0;
        }
        int across = int(Grid().x);
        return Image.Load(int3(at.x + (at.z % across) * size.x, at.y + (at.z / across) * size.y, 0));
    }
    void GetDimensions(out uint width, out uint height, out uint depth)
    {
        width = uint(Size.x);
        height = uint(Size.y);
        depth = uint(Size.z);
    }
    void GetDimensions(uint mip, out uint width, out uint height, out uint depth, out uint levels)
    {
        GetDimensions(width, height, depth);
        levels = 1;
    }
};
UeVolumeTexture UeMakeVolume(Texture2D<float4> image, float4 size)
{
    UeVolumeTexture made;
    made.Image = image;
    made.Size = max(size, float4(1.0, 1.0, 1.0, 0.0));
    return made;
}
