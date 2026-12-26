using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>粒子の素材（NiagaraSystem）1 つを、場面 1 つに直す。放出元 1 つが、根の下の物 1 つになる。</summary>
/// <remarks>
/// UE の粒子は図で動きを組む。ここでは、標準の部品（出す数、寿命、場所、速さ、重力、色、大きさなど）の値を読み、エンジンの粒子の値に直す。
/// 値が乱数や曲線のときは、線をたどって「寿命の割合 T と、乱数 R の関数」として求める。直せなかった部品は、記録に残す。
/// </remarks>
internal sealed class Niagara(Source Source,Convert Convert){
    private const string Windows="CSharpGameEngine.Runtime.Windows.";
    /// <summary>粒子の素材から、場面へ。</summary>
    internal SortedDictionary<string,string> Scenes { get; }=new(StringComparer.Ordinal);
    /// <summary>寿命の割合 T（0～1）と、乱数 R（0～1）から決まる値。</summary>
    internal delegate double[] Value(double T,double R);
    internal static bool Is(string File_){
        using var Stream=File.OpenRead(File_);
        Span<byte> Head=stackalloc byte[240];
        var Text=Head[..Stream.ReadAtLeast(Head,240,false)];
        var Line=Encoding.UTF8.GetString(Text);
        if(Text.Length>=2&&Text[0]==0xFF&&Text[1]==0xFE){ Line=Encoding.Unicode.GetString(Text[2..]); }
        return Line.Contains("Class=/Script/Niagara.NiagaraSystem ",StringComparison.Ordinal)||Line.Contains("Class=/Script/CascadeRuntime.ParticleSystem ",StringComparison.Ordinal);
    }
    internal void Write(string Package){
        var System_=UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d"))).Children.Find(static Item=>Item.Class.EndsWith(".NiagaraSystem",StringComparison.Ordinal)||Item.Class.EndsWith(".ParticleSystem",StringComparison.Ordinal));
        if(System_ is null){ return; }
        if(System_.Class.EndsWith(".ParticleSystem",StringComparison.Ordinal)){
            this.Finish(Package,[.. new Cascade(Source,this).Nodes(Package,System_)]);
            return;
        }
        var Users=Store(System_.Get("ExposedParameters"));
        var Children=new JsonArray();
        foreach(var (Name,Text) in System_.Properties.Where(static Pair=>Pair.Key.StartsWith("EmitterHandles(",StringComparison.Ordinal))){
            var Handle=UnrealText.Struct(Text);
            if(!UnrealText.Bool(Handle.GetValueOrDefault("bIsEnabled"),true)){ continue; }
            var Title=UnrealText.Unquote(Handle.GetValueOrDefault("Name",""));
            var Key="Emitter";
            var Holder=UnrealText.Struct(Handle.GetValueOrDefault("VersionedInstance"));
            var Light=Handle.GetValueOrDefault("EmitterMode")=="Stateless";
            if(Light){ (Key,Holder)=("StatelessEmitter",Handle); }
            if(UnrealText.Reference(Holder.GetValueOrDefault(Key)) is not { } Path||System_.Children.Find(Item=>Item.Name==Path) is not { } Object){ continue; }
            var Reader=new Reader(Source,System_,Object,Title,Users);
            var Plan=new Plan();
            if(Light){ Stateless.Read(Reader,Plan); } else { Reader.Read(Plan); }
            foreach(var Node in this.Nodes(Package,Title,Object,Reader,Plan)){ Children.Add(Node); }
        }
        this.Finish(Package,Children);
    }
    private void Finish(string Package,JsonArray Children){
        var Scene=Source.Root+".粒子."+Source.NameOf(Package);
        var Root=new JsonObject{ ["id"]=UnrealImport.Source.Id(Package+":粒子"),["name"]=Scene[(Scene.LastIndexOf('.')+1)..],
            ["components"]=new JsonArray(new JsonObject{ ["type"]=Convert.TransformType,["members"]=new JsonObject() }),["children"]=Children };
        Differences.WriteScene(Source,"粒子",Scene,Root,null);
        this.Scenes[Package]=Scene;
    }
    /// <summary>素材から場面を作る表。</summary>
    internal void WriteTable(){
        var Text=new StringBuilder("// tools/UnrealImport が作った。手で直さない。\nnamespace ").Append(Source.Root).Append(".変換;\nusing ").Append(Source.Root).Append(".UE;\ninternal static class 粒子の表{\n    internal static readonly Dictionary<string,Func<世界,CSharpGameEngine.Entities.Entity,CSharpGameEngine.Entities.SceneInstance>> 全部=new(){\n");
        foreach(var (Package,Scene) in this.Scenes){ Text.Append("        [\"").Append(Package).Append("\"]=static (世,親)=>世.粒子を作る<global::").Append(Scene).Append(">(親),\n"); }
        var To=Path.Combine(Source.Game,"画面","変換","粒子の表.g.cs");
        Directory.CreateDirectory(Path.GetDirectoryName(To)!);
        var Written=Text.Append("    };\n}\n").ToString();
        if(!File.Exists(To)||File.ReadAllText(To)!=Written){ File.WriteAllText(To,Written); }
        if(!EffectScenes.IsWanted){ return; }
        foreach(var (FileName,Code) in EffectScenes.Sources()){
            var File_=Path.Combine(Path.GetDirectoryName(To)!,FileName);
            // 作者が書き換えた効果は、上書きしない。
            if(!File.Exists(File_)){ File.WriteAllText(File_,Code); }
        }
    }
    /// <summary>値の入れ物（<c>SortedParameterOffsets</c> と <c>ParameterData</c>）を読む。</summary>
    internal static Dictionary<string,double[]> Store(string? Text){
        var Result=new Dictionary<string,double[]>(StringComparer.Ordinal);
        var Values=UnrealText.Struct(Text);
        if(!Values.TryGetValue("SortedParameterOffsets",out var Rows)||Rows.Length<3){ return Result; }
        byte[] Data=[.. UnrealText.Split(Values.GetValueOrDefault("ParameterData","()").Trim('(',')')).Where(static Item=>Item.Length>0).Select(static Item=>byte.Parse(Item,CultureInfo.InvariantCulture))];
        foreach(var Row in UnrealText.Split(Rows[1..^1])){
            var Item=UnrealText.Struct(Row);
            var Kind=UnrealText.Struct(Item.GetValueOrDefault("TypeDefHandle")).GetValueOrDefault("RegisteredTypeIndex","");
            var At=(int)UnrealText.Number(Item.GetValueOrDefault("Offset"),0);
            // 番号は UE 5.9 での並び。102 小数、104 整数、106～111 は小数の組、114 は真偽。
            var Count=Kind switch{ "102"=>1,"106"=>2,"107" or "110"=>3,"109" or "111"=>4,"104" or "114"=>-1,_=>0 };
            if(Count==0||At+Math.Abs(Count)*4>Data.Length){ continue; }
            var Name=UnrealText.Unquote(Item.GetValueOrDefault("Name",""));
            if(Count<0){
                Result[Name]=[BinaryPrimitives.ReadInt32LittleEndian(Data.AsSpan(At))];
                continue;
            }
            Result[Name]=[.. Enumerable.Range(0,Count).Select(Index=>(double)BinaryPrimitives.ReadSingleLittleEndian(Data.AsSpan(At+Index*4)))];
        }
        return Result;
    }
    /// <summary>放出元 1 つを、描き方ごとの物に直す。</summary>
    private IEnumerable<JsonObject> Nodes(string Package,string Title,UnrealObject Object,Reader Reader,Plan Plan){
        if(Plan.Gas is { } Size){
            yield return this.Gas(Package,Title,Size,Plan);
            yield break;
        }
        var Count=0;
        foreach(var Renderer in Reader.Renderers()){
            var Kind=Renderer.Class[(Renderer.Class.LastIndexOf('.')+1)..];
            // 見える番号が付いた描き方は、粒子が同じ番号を選んだときだけ出る。粒子の番号は、選ばなければ 0。
            if(!UnrealText.Bool(Renderer.Get("bIsEnabled"),true)||UnrealText.Number(Renderer.Get("RendererVisibility"),0)!=0){ continue; }
            string? Shape=null;
            if(Kind=="NiagaraMeshRendererProperties"){
                Shape=Mesh(Renderer);
                if(Shape is null){ continue; }
            } else if(Kind!="NiagaraSpriteRendererProperties"){
                Source.Miss("粒子の描き方："+Kind);
                continue;
            }
            if(this.Node(Package,Title,Count,Plan,UnrealText.Reference(Renderer.Get("Material")),Shape) is not{ }Node){ continue; }
            yield return Node;
            Count++;
        }
    }
    /// <summary>放出元 1 つの、描き方 1 つ。形の粒で、形の書き出しが無ければ null。</summary>
    internal JsonObject? Node(string Package,string Title,int Count,Plan Plan,string? Material,string? Shape){
        var Pieces=new Pieces();
        var (Turn,Half)=Plan.Aim();
        var Area=new JsonObject{ ["X"]=Round(Half[0]),["Y"]=Round(Half[1]),["Z"]=Round(Half[2]) };
        var Speed=Plan.Speed;
        if(Shape is null){
            var Unlit=this.Unlit(Material);
            var Members=new JsonObject{
                ["Capacity"]=Plan.Alive(1<<18),["Rate"]=Round(Plan.Rate),["Lifetime"]=Round(Plan.Life),["LifetimeJitter"]=Round(Plan.LifeJitter),["Speed"]=Round(Speed),["SpeedJitter"]=Round(Plan.SpeedJitter),
                ["Spread"]=Round(Plan.Spread),["Scatter"]=Round(Plan.Scatter),["Area"]=Area,["RoundArea"]=Plan.Round,["Gravity"]=Round(Plan.Gravity),["Drag"]=Round(Plan.Drag),["Turbulence"]=Round(Plan.Turbulence),
                ["TurbulenceDetail"]=Round(Plan.TurbulenceDetail),["Attraction"]=Round(Plan.Attraction),["Vortex"]=Round(Plan.Vortex),["Collides"]=Plan.Collides,["Bounce"]=Round(Plan.Bounce),
                ["StartSize"]=Round(Plan.Size(0)),["EndSize"]=Round(Plan.Size(1)),["Stretch"]=0,["FadeIn"]=Round(Plan.FadeIn),["StartColor"]=Triple(Plan.Color(0)),["EndColor"]=Triple(Plan.Color(1)),
                ["StartOpacity"]=Round(Plan.StartOpacity),["EndOpacity"]=Round(Math.Clamp(Plan.Color(1)[3],0,1)),["Brightness"]=1,["Seed"]=1+Count,["BurstCount"]=Plan.Burst,
            };
            if(EffectScenes.IsWanted){
                var Effect=EffectScenes.Name;
                if(!Unlit){ Effect=EffectScenes.SmokeName; }
                Pieces.Add(EffectScenes.Namespace+Effect,EffectScenes.Members(Plan,Half,Count));
            } else {
                if(!Unlit){ Members["Look"]="Smoke"; }
                Pieces.Add(Windows+"GpuParticles",Members);
            }
        } else if(Convert.Model(Shape) is { } Model){
            var Limit=1024/Math.Max(Plan.Life,0.01);
            Pieces.Add(Windows+"ParticleEmitter",new(){
                ["AssetPath"]=Model,["Rate"]=Round(Math.Min(Plan.Rate,Limit)),["Lifetime"]=Round(Plan.Life),["Speed"]=Round(Speed),["SpeedJitter"]=Round(Plan.SpeedJitter),["Spread"]=Round(Math.Min(Plan.Spread+Plan.Scatter*4,8)),
                ["Area"]=new JsonObject{ ["R"]=Round(Half[0]),["U"]=Round(Half[1]),["F"]=Round(Half[2]) },["Gravity"]=Round(Plan.Gravity),["StartScale"]=Round(Math.Max(Plan.MeshScale(0),0.0001)),["EndScale"]=Round(Plan.MeshScale(1)),["Seed"]=1+Count,
            });
        } else { return null; }
        Pieces.Add(Source.Root+".UE.UE粒の口",new(){
            ["名前"]=Title,["数"]=Plan.Burst,["遅れ"]=Round(Plan.Delay),["周期"]=Round(Plan.Period),["一度"]=Plan.Once,["通り道"]=Plan.Channel,["使う値"]=string.Join(';',Plan.Uses.Select(static Pair=>Pair.Key+"="+Pair.Value)),
        });
        var Place=Plan.Offset;
        Pieces.Items.Insert(0,(Convert.TransformType,UnrealImport.Place.Transform([Place[0]*0.01,Place[2]*0.01,-Place[1]*0.01],Turn,[1,1,1])));
        var Name=Title;
        if(Count>0){ Name+="_"+Count; }
        return new(){ ["id"]=UnrealImport.Source.Id(Package+":粒子:"+Title+":"+Count),["name"]=Name,["components"]=Pieces.ToJson(),["children"]=new JsonArray() };
    }
    private JsonObject Gas(string Package,string Title,double[] Size,Plan Plan){
        var Box=new Pieces();
        Box.Add(Windows+"GasVolume",new(){ ["Size"]=new JsonObject{ ["X"]=Round(Size[0]*0.01),["Y"]=Round(Size[2]*0.01),["Z"]=Round(Size[1]*0.01) },["Resolution"]=96,["FireBrightness"]=Plan.Fire });
        Box.Items.Insert(0,(Convert.TransformType,new()));
        var Mouth=new Pieces();
        var Low=Size[2]*0.01*-0.38;
        Mouth.Add(Windows+"GasEmitter",new(){ ["Radius"]=Round(Math.Min(Size[0],Size[2])*0.01*0.09),["Heat"]=Plan.Heat });
        Mouth.Items.Insert(0,(Convert.TransformType,UnrealImport.Place.Transform([0,Low,0],[0,0,0,1],[1,1,1])));
        return new(){ ["id"]=UnrealImport.Source.Id(Package+":粒子:"+Title),["name"]=Title,["components"]=Box.ToJson(),
            ["children"]=new JsonArray(new JsonObject{ ["id"]=UnrealImport.Source.Id(Package+":粒子:"+Title+":口"),["name"]="出る所",["components"]=Mouth.ToJson(),["children"]=new JsonArray() }) };
    }
    internal static JsonNode Round(double Value){
        if(!double.IsFinite(Value)){ return 0; }
        return UnrealImport.Place.Round(Value);
    }
    private static JsonObject Triple(double[] Color)=>new(){ ["X"]=Round(Math.Max(Color[0],0)),["Y"]=Round(Math.Max(Color[1],0)),["Z"]=Round(Math.Max(Color[2],0)) };
    private bool Unlit(string? Material){
        if(Material is null||Source.File(UnrealImport.Source.Package(Material),".material.json") is not { } Path||!File.Exists(Path)){ return true; }
        using var Document=JsonDocument.Parse(File.ReadAllText(Path));
        return !Document.RootElement.TryGetProperty("shading",out var Shading)||Shading.GetString()!.Contains("UNLIT",StringComparison.Ordinal);
    }
    private static string? Mesh(UnrealObject Renderer){
        foreach(var (Name,Text) in Renderer.Properties){
            if(Name.StartsWith("Meshes(",StringComparison.Ordinal)&&UnrealText.Reference(UnrealText.Struct(Text).GetValueOrDefault("Mesh")) is { } Path){ return Path; }
        }
        return null;
    }
    /// <summary>放出元の動きを、エンジンの粒子の値で表した物。長さは m。</summary>
    internal sealed class Plan{
        internal double Rate,Life=1,LifeJitter,SpeedJitter,Spread,Scatter,Gravity,Drag,Turbulence,TurbulenceDetail=0.7,Attraction,Vortex,Bounce=0.35,Delay,Period;
        internal int Burst;
        /// <summary>図が書いた行を受け取る通り道の場所。</summary>
        internal string Channel="";
        internal bool Once,Round,Collides;
        /// <summary>煙の箱の大きさ（cm）。</summary>
        internal double[]? Gas;
        internal double Fire=0,Heat=1.5;
        /// <summary>出る範囲の半分の大きさと、中心のずれ（cm、UE の軸）。</summary>
        internal double[] Half=[0,0,0],Offset=[0,0,0];
        /// <summary>速さの平均（cm/s、UE の軸）。</summary>
        internal double[] Velocity=[0,0,0];
        internal double Speed;
        internal Value Tint=static (T,R)=>[1,1,1,1],SpriteSize=static (T,R)=>[10,10],Scale=static (T,R)=>[1,1,1];
        /// <summary>利用者の値（<c>User.名前</c>）から、それを使っている項目へ。</summary>
        internal SortedDictionary<string,string> Uses { get; }=new(StringComparer.Ordinal);
        internal double[] Color(double T)=>this.Tint(this.Times(T),0.5);
        // 薄く始まる粒子は、いちばん濃い時刻の色で始める。薄さは FadeIn が受け持つ。
        private double Times(double T){
            if(T>0){ return T; }
            return Math.Min(this.FadeIn,0.99);
        }
        internal double FadeIn{
            get{
                var (Best,At)=(this.Tint(0,0.5)[3],0.0);
                for(var Step=1;Step<=20;Step++){
                    var Now=this.Tint(Step/20.0,0.5)[3];
                    if(Now>Best*1.02+1e-6){ (Best,At)=(Now,Step/20.0); }
                }
                return At;
            }
        }
        internal double StartOpacity=>Math.Clamp(this.Color(0)[3],0,1);
        /// <summary>UE の大きさは幅。エンジンは半分の大きさ。</summary>
        internal double Size(double T)=>Ends(this.SpriteSize,T)*0.5*0.01;
        internal double MeshScale(double T)=>Ends(this.Scale,T);
        /// <summary>始めと終わりの大きさ。途中でふくらむ曲線は、いちばん大きい時の値で始める。</summary>
        private static double Ends(Value Of,double T){
            double One(double Time){
                var Now=Of(Time,0.5);
                return Math.Abs(Now.Sum()/Now.Length);
            }
            var Most=Enumerable.Range(0,21).Max(Step=>One(Step/20.0));
            var End=One(T);
            if(T==0&&End<Most*0.4){ return Most; }
            return End;
        }
        internal int Alive(int Limit)=>(int)Math.Clamp(Math.Ceiling(this.Rate*Math.Min(this.Life,60)*1.1+this.Burst*2)+8,16,Limit);
        /// <summary>+U を出る向きへ向ける回転と、その向きから見た範囲の半分の大きさ（m）。</summary>
        internal (double[] Turn,double[] Half) Aim(){
            double[] To=[this.Velocity[0],this.Velocity[2],-this.Velocity[1]],Box=[this.Half[0]*0.01,this.Half[2]*0.01,this.Half[1]*0.01];
            var Length=Math.Sqrt(To.Sum(static Item=>Item*Item));
            if(Length<1e-6){ return ([0,0,0,1],Box); }
            To=[.. To.Select(Item=>Item/Length)];
            double[] Turn=[To[2],0,-To[0],1+To[1]];
            var Size=Math.Sqrt(Turn.Sum(static Item=>Item*Item));
            if(Size<1e-6){ return ([1,0,0,0],Box); }
            Turn=[.. Turn.Select(Item=>Item/Size)];
            double[] Result=[0,0,0];
            for(var Axis=0;Axis<3;Axis++){
                double[] Unit=[0,0,0];
                Unit[Axis]=1;
                var Turned=Rotate(Turn,Unit);
                Result[Axis]=Enumerable.Range(0,3).Sum(Index=>Math.Abs(Turned[Index])*Box[Index]);
            }
            return (Turn,Result);
        }
        private static double[] Rotate(double[] Q,double[] V){
            double[] C=[Q[1]*V[2]-Q[2]*V[1],Q[2]*V[0]-Q[0]*V[2],Q[0]*V[1]-Q[1]*V[0]];
            double[] D=[Q[1]*C[2]-Q[2]*C[1],Q[2]*C[0]-Q[0]*C[2],Q[0]*C[1]-Q[1]*C[0]];
            return [V[0]+2*(Q[3]*C[0]+D[0]),V[1]+2*(Q[3]*C[1]+D[1]),V[2]+2*(Q[3]*C[2]+D[2])];
        }
        /// <summary>まっすぐな速さを足す。ばらつきが平均より大きければ、四方へ散る。</summary>
        internal void Push(double[] Low,double[] High){
            var Wide=Math.Sqrt(Low.Zip(High,static (A,B)=>(B-A)*(B-A)/4).Sum());
            for(var Axis=0;Axis<3;Axis++){ this.Velocity[Axis]+=(Low[Axis]+High[Axis])/2; }
            var Mean=Math.Sqrt(this.Velocity.Sum(static Item=>Item*Item));
            this.Speed=Math.Max(Mean,Wide*0.6)*0.01;
            if(Mean<Wide*0.2){ (this.Scatter,this.SpeedJitter)=(1,0.6); } else {
                this.Spread=Math.Max(this.Spread,Math.Min(Wide/Mean,4));
                this.SpeedJitter=Math.Max(this.SpeedJitter,Math.Min(Wide/Mean*0.3,0.9));
            }
        }
        /// <summary>円すいの中へ出す。角度は全体（度）。</summary>
        internal void Cone(double[] Axis,double Angle,double Low,double High){
            var Mean=(Low+High)/2;
            var Length=Math.Max(Math.Sqrt(Axis.Sum(static Item=>Item*Item)),1e-6);
            for(var Index=0;Index<3;Index++){ this.Velocity[Index]+=Axis[Index]/Length*Mean; }
            this.Speed=Math.Abs(Mean)*0.01;
            this.SpeedJitter=Math.Clamp(Math.Abs(High-Low)/2/Math.Max(Math.Abs(Mean),1e-6),0,1);
            if(Angle>=300){ this.Scatter=1; } else { this.Spread=Math.Tan(Math.Min(Angle/2,80)*Math.PI/180); }
        }
        /// <summary>中心から外へ出す。</summary>
        internal void Burst_(double Low,double High){
            this.Speed=Math.Abs(Low+High)/2*0.01;
            this.SpeedJitter=Math.Clamp(Math.Abs(High-Low)/Math.Max(Math.Abs(Low+High),1e-6),0,1);
            this.Scatter=1;
        }
        internal void Life_(double Low,double High){
            this.Life=Math.Max(High,0.01);
            this.LifeJitter=Math.Clamp((High-Low)/this.Life,0,0.99);
        }
    }
}
