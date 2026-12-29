
StructuredBuffer<float4> ProgramRows : register(t30);
struct VertexExtraData
{
    float4 Color;
    float2 Uv1;
    float2 Uv2;
    float2 Uv3;
    uint VertexCount;       // 最初の 1 件だけに入っている。まとめて描く形では、頂点の番号が人数分くり返す。1 個ごとの値では、色などが渡されていれば 1
    float Random;           // 0～1。1 個ごとの値
    float4 Values;          // 1 個ごとの値
};
StructuredBuffer<VertexExtraData> VertexExtras : register(t31);
static const uint DrawFlagVertexExtras = 2u;
static const uint DrawFlagVertexPieces = 4u;    // 頂点の追加の値に、1 個ごとの値も入っている（1 個ずつ頂点を作る粒など）
static const uint DrawFlagInstancePieces = 8u;  // 頂点の分の後ろに、まとめて描く 1 個ごとの、値、置き方、残りの値が 1 件ずつ並んでいる
static const uint DrawFlagMorePieceValues = 16u; // 頂点の分の後ろに、頂点ごとの残りの値（2～4 組目）が並んでいる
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
    bool HasPiece;          // 1 個ごとの値が渡されているか。無ければ、下の 3 つは白、0、0.5
    bool PieceInVertices;   // その値が、まとめて描く 1 個ごとではなく、頂点ごとの物か
    float4 PieceColor;
    float4 PieceValues;
    int PieceValueSets;     // 渡されている値の組の数。無ければ 0、PieceValues だけなら 1、PieceMore もあれば 4
#if PROGRAM_PIECE_MORE > 0
    float4 PieceMore[PROGRAM_PIECE_MORE];   // 2 組目からの値
#endif
    float PieceRandom;
    float2 Uv0;
    float2 Uv1;
    float2 Uv2;
    float2 Uv3;
    float4x4 World;         // 形の座標を描画の座標へ直す行列（行ベクトル）。まとめて描く形では、1 個ごとに違う
    float4x4 ObjectWorld;   // 物体の座標を描画の座標へ直す行列。まとめて描く形では、群れ全体で同じ。それ以外では World と同じ
#if PROGRAM_INTERPOLANTS > 0
    float4 Interpolated[PROGRAM_INTERPOLANTS];  // MaterialInterpolate が頂点で決めた値。面の中では、なめらかにつないである
#endif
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
    float3 Extinction;      // 体積（Volume）だけ。1 m 進む間に光を失う量
};
