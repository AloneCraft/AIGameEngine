using System.Numerics;
namespace AIGameEngine.Engine.Rendering;
/// <summary>非正規化ビュー光線上で、可視な最前面までの軸方向の距離を返す。</summary>
public delegate bool VirtualShadowDepthProbe(Vector3 ViewRay,float NearZ,float FarZ,out float DepthZ);
public static class VirtualShadowReceiverPixels{
    /// <summary>描画先の中央に最も近い標本の受影点と、隣接画素の光平面上の足跡を求める。奥行き範囲は描画と同じ軸方向の near と球状の far。</summary>
    public static bool TrySelect(int Width,int Height,float Aspect,float FovY,float NearZ,float FarZ,Vector3 TowardLight,
        VirtualShadowDepthProbe Probe,out Vector3 Position,out float Footprint,out int Level,bool PositiveForward=true){
        Position=default;
        Footprint=0;
        Level=0;
        if(Width<=0||Height<=0||!float.IsFinite(Aspect)||Aspect<=0||!float.IsFinite(FovY)||FovY<=0||FovY>=MathF.PI
            ||!float.IsFinite(NearZ)||!float.IsFinite(FarZ)||NearZ<=0||FarZ<=NearZ
            ||!float.IsFinite(TowardLight.LengthSquared())||TowardLight.LengthSquared()<1e-12f){return false;}
        var Light=Vector3.Normalize(TowardLight);
        var Tan=MathF.Tan(FovY*.5f);
        ReadOnlySpan<(float X,float Y)>Samples=[(.5f,.5f),(.25f,.5f),(.75f,.5f),(.5f,.25f),(.5f,.75f),
            (.25f,.25f),(.75f,.25f),(.25f,.75f),(.75f,.75f)];
        foreach(var Sample in Samples){
            var X=(int)(Sample.X*Width);
            var Y=(int)(Sample.Y*Height);
            if(!TryPosition(X,Y,out var Center)){continue;}
            var Dx=NearestDelta(X,Y,1,0,Center);
            var Dy=NearestDelta(X,Y,0,1,Center);
            Position=Center;
            Footprint=VirtualShadowMapPlanner.Footprint(Dx?.Length()??float.PositiveInfinity,Dy?.Length()??float.PositiveInfinity,Center.Length()*Tan/Height);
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
            float 前の値=(2*((X+.5f)/Width)-1)*Tan*Aspect;
            float 前の値2=(1-2*((Y+.5f)/Height))*Tan;
            float 選んだ値;
            if(PositiveForward){
                選んだ値=1;
            }else{
                選んだ値=-1;
            }
            var Ray=new Vector3(前の値,前の値2,選んだ値);
            var Limit=FarZ/Ray.Length();
            if(!Probe(Ray,NearZ,Limit,out var Depth)||!float.IsFinite(Depth)||Depth<NearZ||Depth>Limit){return false;}
            Point=Ray*Depth;
            return true;
        }
        Vector3?NearestDelta(int X,int Y,int StepX,int StepY,Vector3 Center){
            Vector3?Forward;
            if(TryPosition(X+StepX,Y+StepY,out var Next)){
                Forward=Vector3.Cross(Next-Center,Light);
            }else{
                Forward=null;
            }
            if(!TryPosition(X-StepX,Y-StepY,out var Previous)){return Forward;}
            var Backward=Vector3.Cross(Center-Previous,Light);
            if(Forward is{}Candidate&&Candidate.LengthSquared()<Backward.LengthSquared()){
                return Candidate;
            }else{
                return Backward;
            }
        }
    }
}
