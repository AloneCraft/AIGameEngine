using System.Numerics;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Rendering.Pipeline;
/// <summary>指向性（太陽）シャドウのカスケード1つ（ADR-0069）。</summary>
public readonly record struct DirectionalShadowCascade(
    Matrix4x4 ViewProjection,Vector3 Center,float Radius,float DepthRangeMeters,ShadowAtlasTile Tile,float NearDistance,float FarDistance);
/// <summary>
/// カメラの視錐台を <see cref="Count"/> 個の範囲に分け、各範囲に安定した正射影シャドウを合わせる。分割距離には Unreal Engine のカスケード分布指数を使う。カメラの回転で
/// 投影サイズが変化しないよう、各範囲を境界球で囲む。カメラ移動で影がちらつかないよう、球の中心をシャドウマップのテクセルに合わせる。既定の細かさでは、4つのカスケードで、指向性シャドウアトラスのタイルを2×2の区画として
/// 共有する。細かさを上げると、アトラスを下へ伸ばした所に置く。ほかの光のタイルの位置は変えない。
/// </summary>
public static class DirectionalShadowCascades{
    public const int Count=4;
    public const float DefaultMaxDistanceMeters=200f;
    public const float DistributionExponent=3f;
    /// <summary>1 段の縦と横の画素の数の既定値。</summary>
    public const int ResolutionPixels=PhysicalShadowAtlasPlan.TileSizePixels/2;
    /// <summary>各範囲の手前に加える深度。範囲の手前にある画面外の物体も遮光物として影を落とせるようにする。</summary>
    public const float CasterMarginMeters=200f;
    /// <summary>1 段の細かさに選べる値か。</summary>
    public static bool IsResolution(int Resolution)=>Resolution is ResolutionPixels or 2*ResolutionPixels or 4*ResolutionPixels;
    /// <summary>1 段の細かさ <paramref name="Resolution"/> のときの、シャドウアトラスの高さ（ピクセル）。幅はいつも <see cref="PhysicalShadowAtlasPlan.AtlasSizePixels"/>。</summary>
    public static int AtlasHeightPixels(int Resolution){
        if(Resolution==ResolutionPixels){return PhysicalShadowAtlasPlan.AtlasSizePixels;}
        var Columns=PhysicalShadowAtlasPlan.AtlasSizePixels/Resolution;
        return PhysicalShadowAtlasPlan.AtlasSizePixels+(Count+Columns-1)/Columns*Resolution;
    }
    public static ShadowAtlasTile TileFor(int Cascade,int Resolution=ResolutionPixels){
        ArgumentOutOfRangeException.ThrowIfNegative(Cascade);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(Cascade,Count);
        if(!IsResolution(Resolution)){throw new ArgumentOutOfRangeException(nameof(Resolution),Resolution,T("1 段の細かさは 512、1024、2048 のどれかです。","The resolution per cascade must be 512, 1024 or 2048.","La resolución por cascada debe ser 512, 1024 o 2048.","每级的分辨率只能是 512、1024、2048 之一。","한 단의 해상도는 512, 1024, 2048 중 하나여야 합니다."));}
        var Parent=ShadowAtlasTile.FromIndex(PhysicalShadowAtlasPlan.DirectionalTileIndex);
        if(Resolution!=ResolutionPixels){
            var Columns=PhysicalShadowAtlasPlan.AtlasSizePixels/Resolution;
            return new ShadowAtlasTile(Parent.Index,Cascade%Columns*Resolution,PhysicalShadowAtlasPlan.AtlasSizePixels+Cascade/Columns*Resolution,Resolution,Resolution);
        }
        return new ShadowAtlasTile(Parent.Index,Parent.X+(Cascade%2)*ResolutionPixels,Parent.Y+(Cascade/2)*ResolutionPixels,ResolutionPixels,ResolutionPixels);
    }
    /// <summary>ビュー方向に測った、<paramref name="Cascade"/> カスケードの終端距離。</summary>
    public static float SplitDistance(int Cascade,float Near,float Far){
        var Fraction=(MathF.Pow(DistributionExponent,Cascade+1)-1f)/(MathF.Pow(DistributionExponent,Count)-1f);
        return Near+(Far-Near)*Fraction;
    }
    public static DirectionalShadowCascade[]Build(Matrix4x4 ViewProjection,Vector3 CameraPosition,Vector3 DirectionTowardLight,float MaxDistanceMeters=DefaultMaxDistanceMeters){
        var Result=new DirectionalShadowCascade[Count];
        BuildInto(ViewProjection,CameraPosition,DirectionTowardLight,Result,MaxDistanceMeters);
        return Result;
    }
    /// <summary><see cref="Build"/> と同じカスケードを、呼び出し側の入れ物（長さ <see cref="Count"/> 以上）へ書く。毎フレームの割り当てをしない。</summary>
    public static void BuildInto(Matrix4x4 ViewProjection,Vector3 CameraPosition,Vector3 DirectionTowardLight,Span<DirectionalShadowCascade>Result,float MaxDistanceMeters=DefaultMaxDistanceMeters,VirtualShadowAnchor Anchor=default,int Resolution=ResolutionPixels){
        if(Result.Length<Count){throw new ArgumentException("The destination must hold every cascade.",nameof(Result));}
        if(!Matrix4x4.Invert(ViewProjection,out var Inverse)){
            Inverse=Matrix4x4.Identity;
        }
        Span<Vector3>NearCorners=stackalloc Vector3[4];
        Span<Vector3>FarCorners=stackalloc Vector3[4];
        for(var Corner=0;Corner<4;Corner++){
            var X=Corner%2==0?-1f:1f;
            var Y=Corner/2==0?-1f:1f;
            NearCorners[Corner]=Unproject(Inverse,X,Y,0f);
            FarCorners[Corner]=Unproject(Inverse,X,Y,1f);
        }
        var NearCenter=(NearCorners[0]+NearCorners[1]+NearCorners[2]+NearCorners[3])/4f;
        var FarCenter=(FarCorners[0]+FarCorners[1]+FarCorners[2]+FarCorners[3])/4f;
        var Forward=SafeNormalize(FarCenter-NearCenter,Vector3.UnitZ);
        var Near=MathF.Max(Vector3.Dot(NearCenter-CameraPosition,Forward),0.01f);
        var Far=MathF.Max(MathF.Min(Vector3.Dot(FarCenter-CameraPosition,Forward),MaxDistanceMeters),Near+1f);
        var Toward=SafeNormalize(DirectionTowardLight,Vector3.UnitY);
        var Up=MathF.Abs(Toward.Y)>0.99f?Vector3.UnitZ:Vector3.UnitY;
        var LightRotation=Matrix4x4.CreateLookAt(Vector3.Zero,-Toward,Up);
        Matrix4x4.Invert(LightRotation,out var InverseLightRotation);
        // 描画空間の原点（実行時はカメラ）が世界のどこかを、光の向きの平面で表す。影の升目を世界に固定し、カメラが動いても影の境目を変えないため。
        // 仮想シャドウと同じく、1,024 m の区画の中の位置を使う。区画をまたぐときだけ、升目が 1 度ずれる。
        var Origin=Vector3.Transform(Anchor.DrawingOriginOffset,LightRotation);
        // 正投影では光線がカメラを通らないので、近い面の角を奥へ平行に動かす。
        var Parallel=ViewProjection.M14==0f&&ViewProjection.M24==0f&&ViewProjection.M34==0f;
        var SliceNear=Near;
        Span<Vector3>SliceCorners=stackalloc Vector3[8];
        for(var Cascade=0;Cascade<Count;Cascade++){
            var SliceFar=SplitDistance(Cascade,Near,Far);
            for(var Corner=0;Corner<4;Corner++){
                if(Parallel){
                    SliceCorners[Corner]=NearCorners[Corner]+Forward*(SliceNear-Near);
                    SliceCorners[Corner+4]=NearCorners[Corner]+Forward*(SliceFar-Near);
                    continue;
                }
                var Ray=FarCorners[Corner]-CameraPosition;
                var RayDepth=MathF.Max(Vector3.Dot(Ray,Forward),1e-4f);
                SliceCorners[Corner]=CameraPosition+Ray*(SliceNear/RayDepth);
                SliceCorners[Corner+4]=CameraPosition+Ray*(SliceFar/RayDepth);
            }
            var Center=Vector3.Zero;
            foreach(var Point in SliceCorners){
                Center+=Point;
            }
            Center/=8f;
            var Radius=0f;
            foreach(var Point in SliceCorners){
                Radius=MathF.Max(Radius,Vector3.Distance(Point,Center));
            }
            Radius=MathF.Ceiling(Radius*16f)/16f;
            var TexelSize=2f*Radius/Resolution;
            var LightSpaceCenter=Vector3.Transform(Center,LightRotation);
            LightSpaceCenter.X=SnapToWorldTexel(LightSpaceCenter.X,Origin.X,TexelSize);
            LightSpaceCenter.Y=SnapToWorldTexel(LightSpaceCenter.Y,Origin.Y,TexelSize);
            var SnappedCenter=Vector3.Transform(LightSpaceCenter,InverseLightRotation);
            var DepthRange=2f*Radius+CasterMarginMeters;
            var Eye=SnappedCenter+Toward*(Radius+CasterMarginMeters);
            var View=Matrix4x4.CreateLookAt(Eye,SnappedCenter,Up);
            var Projection=Matrix4x4.CreateOrthographic(2f*Radius,2f*Radius,0f,DepthRange);
            Result[Cascade]=new DirectionalShadowCascade(View*Projection,SnappedCenter,Radius,DepthRange,TileFor(Cascade,Resolution),SliceNear,SliceFar);
            SliceNear=SliceFar;
        }
    }
    /// <summary>描画空間の位置 <paramref name="Local"/> を、世界に固定した升目の角へ切り下げる。<paramref name="Origin"/> は描画空間の原点の区画の中の位置。</summary>
    private static float SnapToWorldTexel(float Local,float Origin,float Texel){
        var Phase=Origin-MathF.Floor(Origin/Texel)*Texel;
        return MathF.Floor((Local+Phase)/Texel)*Texel-Phase;
    }
    private static Vector3 Unproject(Matrix4x4 Inverse,float X,float Y,float Z){
        var Point=Vector4.Transform(new Vector4(X,Y,Z,1f),Inverse);
        return new Vector3(Point.X,Point.Y,Point.Z)/Point.W;
    }
    private static Vector3 SafeNormalize(Vector3 Value,Vector3 Fallback){
        var Length=Value.Length();
        return Length>1e-6f&&float.IsFinite(Length)?Value/Length:Fallback;
    }
}
