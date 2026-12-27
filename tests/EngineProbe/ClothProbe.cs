using System.Diagnostics;
using System.Numerics;
using System.Text.Json.Nodes;
using CSharpGameEngine.Runtime.Deformable;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 点の多い服の速さ。二重のスカート（表と裏地）を脚で振り、粗くしない場合と、部品ごとの点の上限を置いた場合を、同じ端末で続けて測る。
/// 端末の速さによらず比べられるように、時間の比を返す。
/// </summary>
internal static class ClothProbe{
    private const int Budget=500;
    private const int Warm=10;
    private const int Frames=60;

    internal static JsonObject Speed(){
        var Full=Run(0);
        var Limited=Run(Budget);
        return new(){
            ["points"]=Full.Points,["fullSimulated"]=Full.Simulated,["limitedSimulated"]=Limited.Simulated,
            ["fullMilliseconds"]=Full.Milliseconds,["limitedMilliseconds"]=Limited.Milliseconds,["ratio"]=Limited.Milliseconds/Full.Milliseconds,
        };
    }
    private static (int Points,int Simulated,double Milliseconds) Run(int Limit){
        var Settings=new ClothSettings(0.1f,1f,1f,0.1f,2f,1f,0.008f,true,1f,Limit);
        Capsule[]Body=[new(new(-0.09f,0.86f,0f),new(-0.09f,0.3f,0f),0.07f,1),new(new(0.09f,0.86f,0f),new(0.09f,0.3f,0f),0.07f,2)];
        var Cloth=new CharacterCloth([Skirt(Settings,96,40,0f),Skirt(Settings,64,24,-0.025f)],Body);
        var Clock=new Stopwatch();
        for(var Frame=0;Frame<Warm+Frames;Frame++){
            var Swing=MathF.Sin(Frame/60f*MathF.Tau)*1.1f;
            Matrix4x4[]Pose=[Matrix4x4.Identity,Turn(-0.09f,Swing),Turn(0.09f,-Swing)];
            if(Frame==Warm){Clock.Start();}
            Cloth.Advance(Pose,Matrix4x4.Identity,new(0f,-9.8f,0f),1f/60f);
        }
        return (Cloth.PointCount,Cloth.SimulationPointCount,Clock.Elapsed.TotalMilliseconds/Frames);
    }
    private static Matrix4x4 Turn(float X,float Angle){
        var Pivot=new Vector3(X,0.9f,0f);
        return Matrix4x4.CreateTranslation(-Pivot)*Matrix4x4.CreateRotationX(Angle)*Matrix4x4.CreateTranslation(Pivot);
    }
    private static ClothPart Skirt(ClothSettings Settings,int Around,int Rows,float Radius){
        List<Vector3>Positions=[];List<Vector3>Normals=[];List<Vector4>Tangents=[];List<ushort>Joints=[];List<float>Weights=[];List<int>Indices=[];
        for(var Row=0;Row<Rows;Row++){
            var Fraction=Row/(float)(Rows-1);
            var Wide=0.18f+0.14f*Fraction+Radius;
            for(var Step=0;Step<Around;Step++){
                var Angle=Step*MathF.Tau/Around;
                Positions.Add(new(MathF.Cos(Angle)*Wide,1f-0.45f*Fraction,MathF.Sin(Angle)*Wide));
                Normals.Add(new(MathF.Cos(Angle),0f,MathF.Sin(Angle)));
                Tangents.Add(new(-MathF.Sin(Angle),0f,MathF.Cos(Angle),1f));
                var Follow=Fraction*0.3f;
                var Side=MathF.Cos(Angle)<0f?(ushort)1:(ushort)2;
                for(var Slot=0;Slot<8;Slot++){
                    Joints.Add(Slot==1?Side:(ushort)0);
                    Weights.Add(Slot==0?1f-Follow:Slot==1?Follow:0f);
                }
            }
        }
        for(var Row=0;Row<Rows-1;Row++){
            for(var Step=0;Step<Around;Step++){
                var A=Row*Around+Step;var B=Row*Around+(Step+1)%Around;
                Indices.AddRange([A,B,A+Around,B,B+Around,A+Around]);
            }
        }
        return new(Positions,Normals,Tangents,Indices,Joints,Weights,Settings);
    }
}
