using System.Numerics;

namespace CSharpGameEngine.Effects;

/// <summary>場面の表面のうち、ある場所にいちばん近い所。</summary>
public struct SurfacePoint {
    /// <summary>表面までの長さ（m）。中に入っていれば負。近くに何もなければ、調べられる長さの上限。</summary>
    public float Distance;
    /// <summary>表面から外への向き。</summary>
    public Vector3 Normal;
    /// <summary>その物の動く速さ（m/s）。</summary>
    public Vector3 Velocity;
}

/// <summary>
/// 粒がぶつかる場面の形。物理の当たりと地形を、置いた物の近くだけ集める。描画の深度を使わないので、カメラの外でも、物の裏側でもぶつかる。
/// </summary>
public readonly struct SceneSurface(EffectTable Table):IEffectSource {
    private readonly EffectTable Table=Table;

    public static uint[]Gather(EffectScene Scene,in EffectNear Near,uint[]Last)=>SceneShapes.Gather(Scene,in Near,Last);

    /// <summary>粒の場所にいちばん近い表面。集めた範囲の外では「近くに何もない」になる。</summary>
    public readonly SurfacePoint At(Vector3 Position){
        var Nearest=new SurfacePoint{ Distance=0f,Normal=Vector3.UnitY };
        if(this.Table.IsEmpty()){
            Nearest.Distance=SceneShapes.Nothing;
            return Nearest;
        }
        var Margin=this.Table.Number(SceneShapes.MarginWord);
        Nearest.Distance=Margin;
        var Inside=(Position-this.Table.Vector(SceneShapes.CornerWord))*this.Table.Number(SceneShapes.PerCellWord);
        const float Side=SceneShapes.Side;
        if(!(Inside.X>=0f&&Inside.Y>=0f&&Inside.Z>=0f&&Inside.X<Side&&Inside.Y<Side&&Inside.Z<Side)){ return Nearest; }
        if(this.Table.Word(SceneShapes.HasGroundWord)!=0u){ this.Ground(Position,ref Nearest); }
        var Cell=(uint)Inside.X+SceneShapes.Side*((uint)Inside.Y+SceneShapes.Side*(uint)Inside.Z);
        var First=this.Table.Word(SceneShapes.ListsWord+Cell);
        var Count=this.Table.Word(SceneShapes.ListsWord+Cell+1u)-First;
        // 板だけの形は、いちばん近い板の裏か表かで、中と外を決める。角では、まっすぐ向いた板を選ぶ。
        var Open=Margin;
        var OpenFacing=0f;
        var OpenNormal=Vector3.UnitY;
        var OpenInside=false;
        for(var Item=0u;Item<Math.Min(Count,SceneShapes.MaximumPieces);Item++){
            var At=this.Table.Word(First+Item);
            var Kind=this.Table.Word(At);
            if(Kind==SceneShapes.Triangle){
                var A=this.Table.Vector(At+1u);
                var Across=Vector3.Cross(this.Table.Vector(At+4u)-A,this.Table.Vector(At+7u)-A);
                Across=Across*(1f/MathF.Max(Across.Length(),1e-20f));
                var Away=Position-SceneShapes.ClosestOnTriangle(Position,A,this.Table.Vector(At+4u),this.Table.Vector(At+7u));
                var Length=Away.Length();
                var Height=Vector3.Dot(Away,Across);
                var Facing=1f;
                if(Length>1e-6f){ Facing=MathF.Abs(Height)/Length; }
                if(Length<Open-1e-5f||Length<Open+1e-5f&&Facing>OpenFacing){
                    Open=Length;
                    OpenFacing=Facing;
                    OpenNormal=Across;
                    OpenInside=Height<0f;
                    // 縁では、板の向きではなく、近い点からの向きへ押し出す。
                    if(!OpenInside&&Length>1e-6f){ OpenNormal=Away*(1f/Length); }
                }
            }else{
                var Solid=this.Solid(Position,At,Kind);
                if(Solid.Distance<Nearest.Distance){ Nearest=Solid; }
            }
        }
        if(OpenInside){ Open=-Open; }
        if(Open<Nearest.Distance){
            Nearest.Distance=Open;
            Nearest.Normal=OpenNormal;
            Nearest.Velocity=Vector3.Zero;
        }
        return Nearest;
    }

    private readonly void Ground(Vector3 Position,ref SurfacePoint Nearest){
        var Corner=this.Table.Vector(SceneShapes.CornerWord);
        var PerStep=this.Table.Number(SceneShapes.PerStepWord);
        var X=MathF.Min((Position.X-Corner.X)*PerStep,SceneShapes.GroundSteps-0.001f);
        var Z=MathF.Min((Position.Z-Corner.Z)*PerStep,SceneShapes.GroundSteps-0.001f);
        var At=SceneShapes.GroundWord+(uint)X+(uint)Z*(SceneShapes.GroundSteps+1u);
        var Right=X-MathF.Floor(X);
        var Front=Z-MathF.Floor(Z);
        var A=this.Table.Number(At);
        var B=this.Table.Number(At+1u);
        var C=this.Table.Number(At+SceneShapes.GroundSteps+1u);
        var D=this.Table.Number(At+SceneShapes.GroundSteps+2u);
        // 地形のない所には、低すぎる値が入っている。
        if(MathF.Min(MathF.Min(A,B),MathF.Min(C,D))<=SceneShapes.NoGround){ return; }
        var Height=(A*(1f-Right)+B*Right)*(1f-Front)+(C*(1f-Right)+D*Right)*Front;
        var SlopeX=((B-A)*(1f-Front)+(D-C)*Front)*PerStep;
        var SlopeZ=((C-A)*(1f-Right)+(D-B)*Right)*PerStep;
        var Normal=Vector3.Normalize(new Vector3(-SlopeX,1f,-SlopeZ));
        var Distance=(Position.Y-Height)*Normal.Y;
        if(Distance<Nearest.Distance&&Distance>-this.Table.Number(SceneShapes.MarginWord)){
            Nearest.Distance=Distance;
            Nearest.Normal=Normal;
            Nearest.Velocity=Vector3.Zero;
        }
    }

    private readonly SurfacePoint Solid(Vector3 Position,uint At,uint Kind){
        var Axis=this.Table.Vector(At+4u);
        var W=this.Table.Number(At+7u);
        var Size=this.Table.Vector(At+8u);
        var Local=SceneShapes.Turn(Position-this.Table.Vector(At+1u),-Axis,W);
        var Result=new SurfacePoint{ Velocity=this.Table.Vector(At+11u) };
        if(Kind==SceneShapes.Box){
            var Out=Vector3.Abs(Local)-Size;
            var Beyond=Vector3.Max(Out,Vector3.Zero);
            var Length=Beyond.Length();
            var Sides=new Vector3(SceneShapes.SignOf(Local.X),SceneShapes.SignOf(Local.Y),SceneShapes.SignOf(Local.Z));
            if(Length>0f){
                Result.Distance=Length;
                Result.Normal=Beyond*Sides*(1f/Length);
            }else{
                Result.Distance=MathF.Max(Out.X,MathF.Max(Out.Y,Out.Z));
                if(Result.Distance==Out.X){
                    Result.Normal=new Vector3(Sides.X,0f,0f);
                }else if(Result.Distance==Out.Y){
                    Result.Normal=new Vector3(0f,Sides.Y,0f);
                }else{
                    Result.Normal=new Vector3(0f,0f,Sides.Z);
                }
            }
        }else{
            // 球は、筒の長さが 0 のカプセル。
            Local.Y-=Math.Clamp(Local.Y,-Size.Y,Size.Y);
            var Length=Local.Length();
            Result.Distance=Length-Size.X;
            Result.Normal=Vector3.UnitY;
            if(Length>1e-6f){ Result.Normal=Local*(1f/Length); }
        }
        Result.Normal=SceneShapes.Turn(Result.Normal,Axis,W);
        return Result;
    }
}
