using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using CSharpGameEngine.Effects;

namespace AIGameEngine.UnrealImport.Tests;

/// <summary>粒の素材の取り込み。途中の値を捨てずに、寿命の間の曲線として移す。</summary>
public sealed class NiagaraSpec {
    /// <summary>曲線の点。結び方は L（直線）、K（一定）、C（3 次）。</summary>
    private readonly record struct Key(double Time,double Value,char Mode='L',double Arrive=0,double Leave=0);
    /// <summary>UE の答え。3 次は、端の値と傾きから作るエルミートの式で、取り込みの側とは別に書く。</summary>
    private static double Unreal(Key[]Keys,double T){
        if(T<=Keys[0].Time){ return Keys[0].Value; }
        for(var Index=1;Index<Keys.Length;Index++){
            var (A,B)=(Keys[Index-1],Keys[Index]);
            if(T>=B.Time){ continue; }
            var Wide=B.Time-A.Time;
            var U=(T-A.Time)/Wide;
            if(A.Mode=='K'){ return A.Value; }
            if(A.Mode=='L'){ return A.Value+(B.Value-A.Value)*U; }
            var (U2,U3)=(U*U,U*U*U);
            return (2*U3-3*U2+1)*A.Value+(U3-2*U2+U)*Wide*A.Leave+(3*U2-2*U3)*B.Value+(U3-U2)*Wide*B.Arrive;
        }
        return Keys[^1].Value;
    }
    private static string Text(Key[]Keys)=>"(Keys=("+string.Join(",",Keys.Select(static Item=>string.Create(CultureInfo.InvariantCulture,
        $"(InterpMode={Item.Mode switch{ 'K'=>"RCIM_Constant",'C'=>"RCIM_Cubic",_=>"RCIM_Linear" }},Time={Item.Time:0.######},Value={Item.Value:0.######},ArriveTangent={Item.Arrive:0.######},LeaveTangent={Item.Leave:0.######})")))+"))";
    private static string Curve(params Key[][]Channels)=>"(Mode=NonUniformCurve,ChannelCurves=("+string.Join(",",Channels.Select(Text))+"))";

    private static JsonObject Import(string Modules,bool AsEffect){
        var Folder=Directory.CreateTempSubdirectory("niagara-").FullName;
        try{
            Directory.CreateDirectory(Path.Combine(Folder,"from","Game"));
            File.WriteAllText(Path.Combine(Folder,"from","Game","NS_Spark.t3d"),$"""
                Begin Object Class=/Script/Niagara.NiagaraSystem Name="NS_Spark"
                   Begin Object Class=/Script/Niagara.NiagaraStatelessEmitter Name="Sparks"
                      Begin Object Class=/Script/Niagara.NiagaraSpriteRendererProperties Name="Sprite"
                      End Object
                      {Modules}
                      SpawnInfos(0)=(Type=Rate,Rate=(Mode=UniformConstant,Min=120.0,Max=120.0))
                   End Object
                   EmitterHandles(0)=(Name="Sparks",EmitterMode=Stateless,StatelessEmitter="/Script/Niagara.NiagaraStatelessEmitter'Sparks'")
                End Object

                """);
            var Source=new Source(Path.Combine(Folder,"from"),Path.Combine(Folder,"game"),"試し");
            string?Mode=null;
            if(AsEffect){ Mode="effect"; }
            Environment.SetEnvironmentVariable("UE_PARTICLES",Mode);
            var Niagara=new Niagara(Source,new(Source,new(Source)));
            Niagara.Write("/Game/NS_Spark");
            Niagara.WriteTable();
            Assert.Equal(AsEffect,File.Exists(Path.Combine(Folder,"game","画面","変換","UnrealGlow.cs")));
            var Scene=JsonNode.Parse(File.ReadAllText(Path.Combine(Folder,"game","Scenes","粒子","NS_Spark.json")))!;
            return Scene["root"]!["children"]![0]!["components"]!.AsArray().Select(static Item=>Item!.AsObject()).Single(static Item=>(string)Item["type"]! is "UnrealParticles.UnrealGlow" or "UnrealParticles.UnrealSmoke" or "CSharpGameEngine.Runtime.Windows.GpuParticles");
        }finally{
            Environment.SetEnvironmentVariable("UE_PARTICLES",null);
            Directory.Delete(Folder,true);
        }
    }
    private static string Module(string Name,string Lines)=>$"Begin Object Class=/Script/Niagara.NiagaraStatelessModule_{Name} Name=\"{Name}\"\n{Lines}\nEnd Object\n";
    private static readonly JsonSerializerOptions Fields=new(){ IncludeFields=true };

    [Fact]public void Write(){
        // ふくらんで縮む大きさ、急に変わる色、なめらかな濃さ。始めと終わりの 2 点だけでは、どれも表せない。
        Key[]Size=[new(0,0.2,'C',0,3),new(0.35,1.5,'C',0.5,0.5),new(1,0,'L',-1)];
        Key[]Red=[new(0,8),new(0.25,2),new(1,0.5)],Green=[new(0,1,'K'),new(0.5,3,'K'),new(1,3)],Blue=[new(0,0),new(1,4)];
        Key[]Alpha=[new(0,0,'C',0,2.5),new(0.4,0.9,'C'),new(1,0,'C')];
        var Modules=Module("InitializeParticle","LifetimeDistribution=(Mode=UniformRange,Min=1.0,Max=2.0)\nSpriteSizeDistribution=(Mode=UniformRange,Min=20.0,Max=40.0)")+
            Module("ScaleColor","ScaleDistribution="+Curve(Red,Green,Blue,Alpha))+Module("ScaleSpriteSize","ScaleDistribution="+Curve(Size));
        {
            //途中の値が、UE の曲線と合う。大きさは幅（cm）から、さし渡し（m）になる
            var Members=Import(Modules,true)["members"]!;
            var Grow=Members["Size"].Deserialize<OverLife>(Fields);
            var Color=Members["Color"].Deserialize<OverLife3>(Fields);
            var Opacity=Members["Opacity"].Deserialize<OverLife>(Fields);
            for(var Step=0;Step<=200;Step++){
                var T=Step/200.0;
                foreach(var Share in new[]{ 0.0,0.3,1.0 }){ Near((0.2+0.2*Share)*Unreal(Size,T),Grow.At((float)T,(float)Share),0.4*1.6,"大きさ",T); }
                var Found=Color.At((float)T,0.5f);
                Near(Unreal(Red,T),Found.X,8,"赤",T);
                Near(Unreal(Blue,T),Found.Z,8,"青",T);
                Near(Math.Clamp(Unreal(Alpha,T),0,1),Opacity.At((float)T,0.5f),1,"濃さ",T);
                // 段の所は、表の 1 刻みの間だけ斜めになる。
                if(Math.Abs(T-0.5)>1.0/64){ Near(Unreal(Green,T),Found.Y,8,"緑",T); }
            }
            Assert.Equal(120,(double)Members["Rate"]!);
            Assert.Equal(2,(double)Members["Life"]!);
            Assert.Equal(0.5,(double)Members["LifeJitter"]!);
        }
        {
            //変わらない値は、点を並べずに数 1 つで書く
            var Members=Import(Module("InitializeParticle","SpriteSizeDistribution=(Mode=UniformConstant,Min=30.0,Max=30.0)"),true)["members"]!;
            Assert.Equal("{\"Keys\":\"0.3\"}",Members["Size"]!.ToJsonString());
            Assert.Equal("{\"Keys\":\"1 1 1\"}",Members["Color"]!.ToJsonString());
        }
        {
            //頼まなければ、これまでと同じ GpuParticles のまま
            var Piece=Import(Modules,false);
            Assert.Equal("CSharpGameEngine.Runtime.Windows.GpuParticles",(string)Piece["type"]!);
            Assert.False(Piece["members"]!.AsObject().ContainsKey("Color"));
        }
        // 点を減らす分（0.2%）、64 等分の表の分、文字の桁の分。
        static void Near(double Wanted,double Found,double Range,string Name,double T)=>Assert.True(Math.Abs(Wanted-Found)<=Range*0.004,$"{Name}（寿命の {T:0.000}）: UE は {Wanted}、取り込んだ値は {Found}");
    }
}
