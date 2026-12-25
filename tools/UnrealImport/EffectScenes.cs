using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>放出元を、途中の曲線を捨てずに、C# で書いた効果の値へ直す。</summary>
/// <remarks>環境変数 <c>UE_PARTICLES</c> を <c>effect</c> にしたときだけ使う。ゲームの側のコードが <c>GpuParticles</c> の値を書き換えているゲームでは、使わない。</remarks>
internal static class EffectScenes{
    internal const string Name="UnrealGlow",SmokeName="UnrealSmoke",Namespace="UnrealParticles.";
    internal static bool IsWanted=>Environment.GetEnvironmentVariable("UE_PARTICLES")=="effect";
    /// <summary>曲線を表す値の数。エンジンが GPU へ渡す表の、寿命の刻みと同じ。これより細かい形は、表に残らない。</summary>
    internal const int Steps=64;
    /// <summary>効果の C#。光る粒と煙は、名前と描き方だけが違う。</summary>
    internal static (string File,string Text)[] Sources(){
        using var Reader=new StreamReader(typeof(EffectScenes).Assembly.GetManifestResourceStream("UnrealGlow.cs")!);
        var Glow=Reader.ReadToEnd().ReplaceLineEndings("\n");
        var Smoke=Glow.Replace(Name,SmokeName,StringComparison.Ordinal).Replace("[EffectDraw]","[EffectDraw(Look=EffectLook.Smoke)]",StringComparison.Ordinal).Replace("光を足す粒。","光を受け、後ろを隠す煙。",StringComparison.Ordinal);
        return [(Name+".cs",Glow),(SmokeName+".cs",Smoke)];
    }
    internal static JsonObject Members(Niagara.Plan Plan,double[] Half,int Count){
        // UE の大きさは幅で、効果のさし渡しと同じ。cm から m に直す。
        double[] Size(double T,double R){
            var Now=Plan.SpriteSize(T,R);
            return [Math.Abs(Now.Sum()/Now.Length)*0.01];
        }
        return new(){
            ["Rate"]=Niagara.Round(Plan.Rate),["Burst"]=Plan.Burst,["Seed"]=1+Count,["Life"]=Niagara.Round(Plan.Life),["LifeJitter"]=Niagara.Round(Plan.LifeJitter),
            ["Speed"]=Niagara.Round(Plan.Speed),["SpeedJitter"]=Niagara.Round(Plan.SpeedJitter),["Spread"]=Niagara.Round(Plan.Spread),["Scatter"]=Niagara.Round(Plan.Scatter),
            ["Area"]=new JsonObject{ ["X"]=Niagara.Round(Half[0]),["Y"]=Niagara.Round(Half[1]),["Z"]=Niagara.Round(Half[2]) },["RoundArea"]=Plan.Round,
            ["Gravity"]=Niagara.Round(Plan.Gravity),["Drag"]=Niagara.Round(Plan.Drag),["Turbulence"]=Niagara.Round(Plan.Turbulence),["TurbulenceDetail"]=Niagara.Round(Plan.TurbulenceDetail),
            ["Attraction"]=Niagara.Round(Plan.Attraction),["Vortex"]=Niagara.Round(Plan.Vortex),
            ["Size"]=Curve(Size),["Color"]=Curve((T,R)=>[.. Plan.Tint(T,R)[..3].Select(static Item=>Math.Max(Item,0))]),["Opacity"]=Curve((T,R)=>[Math.Clamp(Plan.Tint(T,R)[3],0,1)]),
        };
    }
    /// <summary>寿命の割合 T と乱数 R の関数を、下（R=0）と上（R=1）の曲線で書く。同じなら、上は書かない。</summary>
    internal static JsonObject Curve(Niagara.Value Value){
        var (Low,High)=(Keys(T=>Value(T,0)),Keys(T=>Value(T,1)));
        var Result=new JsonObject{ ["Keys"]=Low };
        if(High!=Low){ Result["High"]=High; }
        return Result;
    }
    /// <summary>元と 0.2% より違わない、いちばん少ない点。</summary>
    private static string Keys(Func<double,double[]> Value){
        var Samples=Enumerable.Range(0,Steps+1).Select(Step=>Value(Step/(double)Steps).Select(static Item=>{
            if(double.IsFinite(Item)){ return Item; }
            return 0;
        }).ToArray()).ToArray();
        var Limit=Math.Max(Samples.Max(static Item=>Item.Max(Math.Abs))*0.002,1e-9);
        if(Samples.All(Item=>Item.Zip(Samples[0],static (A,B)=>Math.Abs(A-B)).Max()<=Limit)){ return Text(Samples[0]); }
        var Kept=new SortedSet<int>{ 0,Steps };
        void Split(int From,int To){
            var (Worst,At)=(Limit,-1);
            for(var Index=From+1;Index<To;Index++){
                var Part=(Index-From)/(double)(To-From);
                for(var Item=0;Item<Samples[0].Length;Item++){
                    var Away=Math.Abs(Samples[From][Item]*(1-Part)+Samples[To][Item]*Part-Samples[Index][Item]);
                    if(Away>Worst){ (Worst,At)=(Away,Index); }
                }
            }
            if(At<0){ return; }
            Kept.Add(At);
            Split(From,At);
            Split(At,To);
        }
        Split(0,Steps);
        return string.Join(", ",Kept.Select(Index=>Text([Index/(double)Steps,.. Samples[Index]])));
    }
    private static string Text(IEnumerable<double> Values)=>string.Join(' ',Values.Select(static Item=>((float)Item).ToString("0.######",CultureInfo.InvariantCulture)));
}
