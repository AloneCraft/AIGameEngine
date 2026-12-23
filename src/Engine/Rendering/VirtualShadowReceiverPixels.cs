using System.Numerics;

namespace CSharpGameEngine.Rendering;

/// <summary>ビュー空間の <paramref name="ViewOrigin"/> から出る非正規化ビュー光線上で、可視な最前面までの軸方向の距離を返す。</summary>
public delegate bool VirtualShadowDepthProbe(Vector3 ViewOrigin,Vector3 ViewRay,float NearZ,float FarZ,out float DepthZ);

public static class VirtualShadowReceiverPixels {
    /// <summary>描画先の中央に最も近い標本の受影点と、隣接画素の光平面上の足跡を求める。奥行き範囲は描画と同じ軸方向の near と球状の far。<paramref name="OrthographicSize"/>（画面の縦に入る長さ、m）が 0 より大きければ正投影とし、光線を平行にして far も軸方向で測る。</summary>
    public static bool TrySelect(int Width,int Height,float Aspect,float FovY,float NearZ,float FarZ,Vector3 TowardLight,
        VirtualShadowDepthProbe Probe,out Vector3 Position,out float Footprint,out int Level,bool PositiveForward=true,float OrthographicSize=0){
        Position=default;
        Footprint=0;
        Level=0;
        if(Width<=0||Height<=0||!float.IsFinite(Aspect)||Aspect<=0||!float.IsFinite(OrthographicSize)||OrthographicSize<0||OrthographicSize==0&&!(FovY>0&&FovY<MathF.PI)
            ||!float.IsFinite(NearZ)||!float.IsFinite(FarZ)||NearZ<=0||FarZ<=NearZ
            ||!float.IsFinite(TowardLight.LengthSquared())||TowardLight.LengthSquared()<1e-12f){return false;}
        var Light=Vector3.Normalize(TowardLight);
        var Parallel=OrthographicSize>0;
        // 透視では 1 m 先の、正投影ではどこでも、画面の中央から上端までの長さ。
        var Tan=OrthographicSize*.5f;
        if(!Parallel){Tan=MathF.Tan(FovY*.5f);}
        ReadOnlySpan<(float X,float Y)> Samples=[(.5f,.5f),(.25f,.5f),(.75f,.5f),(.5f,.25f),(.5f,.75f),
            (.25f,.25f),(.75f,.25f),(.25f,.75f),(.75f,.75f)];
        foreach(var Sample in Samples){
            var X=(int)(Sample.X*Width);
            var Y=(int)(Sample.Y*Height);
            if(!TryPosition(X,Y,out var Center)){continue;}
            var Dx=NearestDelta(X,Y,1,0,Center);
            var Dy=NearestDelta(X,Y,0,1,Center);
            Position=Center;
            var PixelDepth=1f;
            if(!Parallel){PixelDepth=Center.Length();}
            Footprint=VirtualShadowMapPlanner.Footprint(Dx?.Length()??float.PositiveInfinity,Dy?.Length()??float.PositiveInfinity,PixelDepth*Tan/Height);
            Level=VirtualShadowMapPlanner.LevelForFootprint(Footprint);
            if(Dx is Vector3 Horizontal&&Dy is Vector3 Vertical&&Level+1<VirtualShadowMapPlanner.LevelCount){
                // 光平面ヤコビアンの最小特異値以上に細かいテクセルなら、どの向きでも1描画画素内に収まる。
                // このときだけ内窓を1段広げ、移動物体の投影が狭い窓からはみ出す範囲を抑える。
                var XX=Horizontal.LengthSquared();
                var YY=Vertical.LengthSquared();
                var XY=Vector3.Dot(Horizontal,Vertical);
                var LongAxis=MathF.Sqrt(.5f*(XX+YY+MathF.Sqrt((XX-YY)*(XX-YY)+4*XY*XY)));
                var Area=Vector3.Cross(Horizontal,Vertical).Length();
                var Texel=VirtualShadowMapPlanner.PageWidthMeters(Level+1)/VirtualShadowMapPlanner.PageTexels;
                if(float.IsFinite(Area)&&float.IsFinite(LongAxis)&&LongAxis>0&&Area>=Texel*LongAxis){Level++;}
            }
            return true;
        }
        return false;

        bool TryPosition(int X,int Y,out Vector3 Point){
            Point=default;
            if((uint)X>=(uint)Width||(uint)Y>=(uint)Height){return false;}
            var Forward=-1;
            if(PositiveForward){Forward=1;}
            var Origin=Vector3.Zero;
            var Ray=new Vector3((2*((X+.5f)/Width)-1)*Tan*Aspect,(1-2*((Y+.5f)/Height))*Tan,Forward);
            if(Parallel){
                Origin=new(Ray.X,Ray.Y,0);
                Ray=new(0,0,Forward);
            }
            var Limit=FarZ/Ray.Length();
            if(!Probe(Origin,Ray,NearZ,Limit,out var Depth)||!float.IsFinite(Depth)||Depth<NearZ||Depth>Limit){return false;}
            Point=Origin+Ray*Depth;
            return true;
        }
        Vector3? NearestDelta(int X,int Y,int StepX,int StepY,Vector3 Center){
            Vector3? Forward=TryPosition(X+StepX,Y+StepY,out var Next)?Vector3.Cross(Next-Center,Light):null;
            if(!TryPosition(X-StepX,Y-StepY,out var Previous)){return Forward;}
            var Backward=Vector3.Cross(Center-Previous,Light);
            return Forward is { } Candidate&&Candidate.LengthSquared()<Backward.LengthSquared()?Candidate:Backward;
        }
    }
}
