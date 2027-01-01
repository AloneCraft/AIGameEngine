using System.Numerics;
using AIGameEngine.Contracts;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 頭の形に沿って垂れる毛筋。顔には生やさず、額から横と後ろへ流す。座標は、頭の真ん中から見た値で、向きは体と同じ。
/// </summary>
public static class DccHairShape{
    private const int Points=12;
    public const int StrandCount=3600;

    public static HairStrands Build(DccSpringBoneChain Chain,DccBodyMeasure Body,string Headgear){
        ArgumentNullException.ThrowIfNull(Chain);
        ArgumentNullException.ThrowIfNull(Body);
        var Size=Body.HeadSize;
        var Length=Chain.SegmentCount*0.065f*Body.Height/1.7f;
        var Roots=new List<Vector3>();
        const int Tried=9000;
        for(var Index=0;Index<Tried;Index++){
            var Height=1f-(Index+0.5f)/Tried*1.5f;
            var (Sin,Cos)=MathF.SinCos(Index*2.39996323f);
            var Radius=MathF.Sqrt(1f-Height*Height);
            var Way=new Vector3(Cos*Radius,Height,Sin*Radius);
            if(Grows(Way,Headgear)){Roots.Add(Way);}
        }
        // 始めの何本を取っても、頭の全体に散るように並べる。
        var Random=new DccRandom((uint)Fnv1aHash64.ComputeString("hair"),7u);
        for(var Index=Roots.Count-1;Index>0;Index--){
            var Other=Math.Min(Index,(int)(Random.NextUnit()*(Index+1)));
            (Roots[Index],Roots[Other])=(Roots[Other],Roots[Index]);
        }
        float Unit()=>(float)Random.NextUnit();
        Vector3 Jitter()=>new(Unit()-0.5f,Unit()-0.5f,Unit()-0.5f);
        var Places=new Vector3[StrandCount*Points];
        for(var Strand=0;Strand<StrandCount;Strand++){
            var Way=Vector3.Normalize(Roots[Strand%Roots.Count]+Jitter()*0.05f);
            var Side=Way.X>=0f?1f:-1f;
            // 前髪は横へ、ほかは下へ流す。
            var Front=Math.Clamp(Way.Z*1.6f+0.25f,0f,1f)*Math.Clamp(Way.Y+0.3f,0f,1f);
            var Flow=Vector3.Normalize(new Vector3(Side*(0.15f+Front*1.5f),-1f+Front*0.5f,-0.25f-Front*0.9f)+Jitter()*0.16f);
            var Piece=Length*(0.72f+Unit()*0.28f)/(Points-1);
            var Lift=1.02f+Unit()*0.09f;
            var Place=Way*Size*0.97f;
            for(var Point=0;Point<Points;Point++){
                Places[Strand*Points+Point]=Place;
                var Fall=Math.Clamp(Point/3f,0f,1f);
                var Down=Vector3.Normalize(Vector3.Lerp(Flow,new Vector3(Way.X*0.12f,-1f,Math.Min(0f,Way.Z)*0.12f),Math.Clamp((Point-4)/5f,0f,1f)));
                Place+=Vector3.Normalize(Vector3.Lerp(Way,Down,0.35f+Fall*0.65f))*Piece;
                // 頭の中へ入らないように、外へ出す。
                var Inside=(Place/Size).Length();
                if(Inside<Lift){Place*=Lift/Inside;}
            }
        }
        return new(Points,Places);
    }

    /// <summary>毛の生える所。<paramref name="Way"/> は、頭の真ん中から見た向き。</summary>
    private static bool Grows(Vector3 Way,string Headgear){
        // フードの口から、顔の横だけを出す。
        if(Headgear=="Hood"){return Way.Y is >-0.2f and <0.2f&&Way.Z is >0.3f and <0.7f;}
        // 額の生え際は高く、耳の前を通って、首の後ろまで下がる。
        var Line=Way.Z>0.1f?0.52f+Math.Clamp((Way.Z-0.1f)*0.25f,0f,0.2f)-Math.Clamp(MathF.Abs(Way.X)-0.55f,0f,1f)*1.4f:-0.3f;
        if(Way.Y<Line){return false;}
        return Headgear!="PointedHat"||Way.Y<0.42f;
    }

    /// <summary>髪の部品の値。休みの形はもう垂れているので、重力は弱く効かせる。</summary>
    public static Hair Settings(DccSpringBoneChain Chain,string Asset,int Strands=StrandCount)=>new(){
        Asset=Asset,Strands=Strands,Guides=220,RootWidth=0.0034f,TipWidth=0.001f,Curl=0f,
        Stiffness=Math.Clamp(Chain.Stiffness/60f,0.02f,0.99f),Damping=Math.Clamp((1f-Chain.Damping)*0.7f,0f,1f),Gravity=Chain.GravityScale*0.2f
    };
}
