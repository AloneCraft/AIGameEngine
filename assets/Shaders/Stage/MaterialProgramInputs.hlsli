
StructuredBuffer<float4> ProgramRows : register(t30);
struct VertexExtraData
{
   float4 Color;
   float2 Uv1;
   float2 Uv2;
   float2 Uv3;
   uint VertexCount;       // 最初の 1 件だけに入っている。まとめて描く形では、頂点の番号が人数分くり返す
   float Padding;
};
StructuredBuffer<VertexExtraData> VertexExtras : register(t31);
static const uint DrawFlagVertexExtras = 2u;
static uint ProgramRowBase;
struct MaterialInputs
{
   float3 Position;        // 描画の座標[m]
   float3 WorldPosition;   // ゲームの世界の座標[m]
   float3 LocalPosition;   // 形の中の座標[m]
   float3 VertexNormal;    // 面の向き（世界）。裏から見ていれば裏返してある
   float3 Tangent;
   float3 Bitangent;
   float3 Normal;          // MaterialNormal の結果。頂点を動かす計算と MaterialNormal の中では VertexNormal と同じ
   float3 View;            // 見る人への向き
   float3 CameraPosition;  // 世界の座標[m]
   float3 CameraForward;
   float4 Color;
   float2 Uv0;
   float2 Uv1;
   float2 Uv2;
   float2 Uv3;
   float4x4 World;         // 形の座標を描画の座標へ直す行列（行ベクトル）
   float3 Origin;          // 描画の原点の、世界の座標
   float Time;             // 始まってからの秒
   float DeltaTime;
   bool FrontFace;
   float2 Pixel;
   float2 ScreenUv;
   float Depth;            // カメラの前方向への距離[m]
   float SceneDepth;       // 奥の絵の、同じ向きの距離[m]。重ねる材質だけで使える
};
struct MaterialOutputs
{
   float3 BaseColor;
   float Metallic;
   float Specular;
   float Roughness;
   float3 Emissive;
   float Opacity;
   float OpacityMask;
   float Occlusion;
   float3 Subsurface;
   float ClearCoat;
   float ClearCoatRoughness;
   float Refraction;       // 奥の絵をずらす強さ[m]
};