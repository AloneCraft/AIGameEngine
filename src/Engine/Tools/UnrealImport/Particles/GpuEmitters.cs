using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>GPU で動かす放出元 1 つの、計算の素材（.cgecompute）の中身。</summary>
internal sealed class GpuFile{
    /// <summary>粒子.hlsl が用意している関数の名前。</summary>
    internal static readonly HashSet<string> Library=ReadLibrary();
    internal GpuValues Values{get;}=new();
    internal SortedSet<string> Missing{get;}=new(StringComparer.Ordinal);
    internal StringBuilder Body{get;}=new();
    internal List<string> Kernels{get;}=[];
    private readonly Dictionary<string,string> Known=new(StringComparer.Ordinal);
    private readonly StringBuilder Declared=new();
    internal static string Shared(string Name){
        using var Reader=new StreamReader(typeof(GpuFile).Assembly.GetManifestResourceStream(Name)!,Encoding.UTF8);
        return Reader.ReadToEnd();
    }
    private static HashSet<string> ReadLibrary(){
        var Result=new HashSet<string>(StringComparer.Ordinal);
        var Macro=new Dictionary<string,List<string>>(StringComparer.Ordinal);
        var Open="";
        foreach(var Line in Shared("粒子.hlsl").Split('\n')){
            if(Regex.Match(Line,"^#define (SOLID_\\w+)\\(Kind\\)( (SOLID_\\w+)\\(Kind\\))?") is{Success:true} Start){
                Open=Start.Groups[1].Value;
                Macro[Open]=[];
                if(Start.Groups[3].Success){Macro[Open]=[.. Macro[Start.Groups[3].Value]];}
            }
            if(Open.Length>0){
                foreach(Match Item in Regex.Matches(Line,"void Kind##(_\\w+)\\(")){Macro[Open].Add(Item.Groups[1].Value);}
                if(!Line.TrimEnd().EndsWith('\\')){Open="";}
                continue;
            }
            if(Regex.Match(Line,"^(SOLID_\\w+)\\((\\w+)\\)") is{Success:true} Use){foreach(var Item in Macro[Use.Groups[1].Value]){Result.Add(Use.Groups[2].Value+Item);}}
            if(Regex.Match(Line,"^\\w+ (\\w+)\\(") is{Success:true} Made){Result.Add(Made.Groups[1].Value);}
        }
        return Result;
    }
    /// <summary>使った構造体の宣言を足す。同じ名前は 1 度だけ書く。</summary>
    internal void Structs(HlslFile File,IEnumerable<string> Names){
        foreach(var Line in GpuWriter.Declare(File,Names).Split('\n',StringSplitOptions.RemoveEmptyEntries)){
            var Name=Line.Split(' ','{')[1];
            if(!this.Known.TryGetValue(Name,out var Same)){
                this.Known[Name]=Line;
                this.Declared.Append(Line).Append('\n');
            }else if(Same!=Line){throw new FormatException(T($"構造体「{Name}」の形が、計算ごとに違います。",$"Struct \"{Name}\" has a different shape in different scripts.",$"La estructura «{Name}» tiene una forma distinta según el script.",$"结构体“{Name}”的形状在不同脚本中不一致。",$"구조체 '{Name}'의 형태가 스크립트마다 다릅니다."));}
        }
    }
    internal void Kernel(string Name,string Text,string Head,string Lines){
        this.Kernels.Add(Name);
        this.Body.Append($"#if KERNEL_{Name}\n{Text}{Head}{{\n{Lines}}}\n#endif\n");
    }
    internal string Write(string Particle)=>$"// tools/UnrealImport が作った。手で直さない。\n{string.Concat(this.Kernels.Select(static Name=>$"//@kernel {Name}\n"))}#include \"Assets/粒子.hlsl\"\n{this.Declared}{Particle}{this.Values.Declare()}{this.Body}";
}
internal sealed partial class ParticleSystem{
    /// <summary>計算の素材。場所から中身へ。</summary>
    internal SortedDictionary<string,string> Computes{get;}=new(StringComparer.Ordinal);
    private static readonly (string Head,string Groups)[] Shapes=[("[numthreads(64,1,1)] ","64,1,1"),("[numthreads(8,8,1)] ","8,8,1"),("[numthreads(4,4,4)] ","4,4,4")];
    private const string Arguments="(uint3 Id:SV_DispatchThreadID,uint3 Group:SV_GroupID,uint3 InGroup:SV_GroupThreadID,uint InGroupIndex:SV_GroupIndex)";
    /// <summary>
    /// GPU で動かす放出元の番号。粒や升の 1 つごとに、ほかの多くの粒や形を調べる計算が当たる。
    /// 格子の升を回る計算は、升の数だけ回るので、CPU では間に合わない。どれか 1 つでも GPU の計算に直せなければ、全部を CPU で動かして知らせる。
    /// 近くの粒を探す計算、面までの距離をたどる計算、画面に見える面の値を読む計算は、直せれば GPU で動かす。
    /// </summary>
    private HashSet<int> OnGpu(List<JsonNode> Emitters){
        var (Cells,Near)=(new HashSet<int>(),new HashSet<int>());
        for(var Index=0;Index<Emitters.Count;Index++){
            var Spawn=Rows(Emitters[Index]["scripts"]).FirstOrDefault(static One=>Text(One["usage"])=="ParticleGPUComputeScript");
            if(!Able(Emitters[Index])||Spawn is null){continue;}
            if(Rows(Spawn["simulationStageMetaData"]).Skip(1).Any(static Item=>Text(Item["iterationSourceType"])!="Particles")){Cells.Add(Index);}
            if(Rows(Spawn["interfaces"]).Any(static Item=>Text(Item["class"]) is "NiagaraDataInterfaceNeighborGrid3D" or "NiagaraDataInterfaceGBuffer")||Text(Spawn["hlslGpu"]).Contains("QueryMeshDistanceFieldGPU_",StringComparison.Ordinal)){Near.Add(Index);}
        }
        if(Near.Except(Cells).Any()){
            var Known=this.Missing.ToHashSet(StringComparer.Ordinal);
            var Both=this.OnGpu(Emitters,[.. Cells,.. Near]);
            if(Both.Count>0){return Both;}
            // 近くを探すだけの計算は CPU でも動く。直せなかった理由は、足りない物に数えない。
            foreach(var Item in this.Missing.Where(Item=>!Known.Contains(Item)).ToArray()){this.Missing.Remove(Item);}
        }
        return this.OnGpu(Emitters,Cells);
    }
    private static bool Able(JsonNode Item)=>Item["gpu"]?.GetValue<bool>()==true&&Item["enabled"]?.GetValue<bool>()!=false&&Item["light"] is not JsonObject;
    private HashSet<int> OnGpu(List<JsonNode> Emitters,HashSet<int> Result){
        if(Result.Count==0){return Result;}
        for(var More=true;More;){
            More=false;
            var Names=Result.Select(Index=>Text(Emitters[Index]["unique"])).ToHashSet(StringComparer.Ordinal);
            for(var Index=0;Index<Emitters.Count;Index++){
                if(Result.Contains(Index)||Emitters[Index]["enabled"]?.GetValue<bool>()==false||!this.Readers(Emitters[Index]).Overlaps(Names)){continue;}
                if(!Able(Emitters[Index])){
                    this.Missing.Add(T($"GPU の計算を読む CPU の放出元：{Text(Emitters[Index]["name"])}",$"CPU emitter that reads a GPU simulation: {Text(Emitters[Index]["name"])}",$"Emisor de CPU que lee una simulación de GPU: {Text(Emitters[Index]["name"])}",$"读取 GPU 计算结果的 CPU 发射器：{Text(Emitters[Index]["name"])}",$"GPU 계산을 읽는 CPU 이미터: {Text(Emitters[Index]["name"])}"));
                    return [];
                }
                More|=Result.Add(Index);
            }
        }
        var Lacks=new SortedSet<string>(StringComparer.Ordinal);
        foreach(var Index in Result){
            this.GpuEmitter(new(),Emitters[Index],Index,Lacks);
        }
        if(Lacks.Count==0){return Result;}
        foreach(var Item in Lacks){this.Missing.Add(T("GPU の計算：","GPU simulation: ","Simulación de GPU: ","GPU 计算：","GPU 계산: ")+Item);}
        this.Computes.Clear();
        return [];
    }
    /// <summary>粒 1 つを、成分ごとに分けた並びから読み書きする関数。</summary>
    private static (string Text,List<(int From,int Count,string Kind)> Places,int Parts) Layout(IReadOnlyList<Kept> Particle,HlslFile? File){
        var (Load,Store,Fields_)=(new StringBuilder(),new StringBuilder(),new StringBuilder());
        var Places=new List<(int,int,string)>();
        var Next=0;
        void Leaf(string Path,HlslType Type){
            var Count=Math.Max(Type.Columns,1)*Math.Max(Type.Rows,1);
            for(var Part=0;Part<Count;Part++){
                var One=Path;
                if(Type.IsMatrix){One+=$"[{Part/Type.Columns}][{Part%Type.Columns}]";}else if(Count>1){One+="."+"xyzw"[Part];}
                var Slot=$"Storage[Face+{Next}*CAPACITY+At]";
                Load.Append(Type.Name switch{"float"=>$"    Made.{One}=asfloat({Slot});\n","bool"=>$"    Made.{One}={Slot}!=0;\n",_=>$"    Made.{One}={Slot};\n"});
                if(Type.Name=="float"){Store.Append($"    {Slot}=asint(ParticleNow.{One});\n");}else{Store.Append($"    {Slot}=(int)ParticleNow.{One};\n");}
                Next++;
            }
        }
        void Any(string Path,HlslType Type){
            if(!Type.IsStruct){Leaf(Path,Type);return;}
            IReadOnlyList<Field> Inside=Type.Name switch{
                "NiagaraID"=>[new(HlslType.Int,"Index",1),new(HlslType.Int,"AcquireTag",1)],"MeshTriCoordinate"=>[new(HlslType.Int,"Tri",1),new(new("float",3),"BaryCoord",1)],
                _=>File?.Structs.GetValueOrDefault(Type.Name)??throw new FormatException(T($"構造体「{Type.Name}」の形が分かりません。",$"The shape of struct \"{Type.Name}\" is unknown.",$"Se desconoce la forma de la estructura «{Type.Name}».",$"无法确定结构体“{Type.Name}”的形状。",$"구조체 '{Type.Name}'의 형태를 알 수 없습니다.")),
            };
            foreach(var Item in Inside){Any(Path+"."+Item.Id,Item.Type);}
        }
        foreach(var Item in Particle){
            Fields_.Append($"{GpuWriter.TypeName(Item.Type)} {Item.Field}; ");
            var From=Next;
            Any(Item.Field,Item.Type);
            Places.Add((From,Next-From,Item.Type.Name switch{"float"=>"小数","bool"=>"真偽",_=>"整数"}));
        }
        if(Next==0){Fields_.Append("int Empty; ");}
        return ($"struct Particle{{ {Fields_}}};\nstatic Particle ParticleNow=(Particle)0;\nParticle LoadParticle(uint Face,uint At){{\n    Particle Made=(Particle)0;\n{Load}    return Made;\n}}\nvoid StoreParticle(uint Face,uint At){{\n{Store}}}\n",Places,Next);
    }
    /// <summary>GPU で動かす放出元。計算は HLSL のまま素材に書き、C# には、渡す値と段の並びだけを書く。</summary>
    private string GpuEmitter(StringBuilder To,JsonNode Item,int Index,SortedSet<string>? Lacks=null){
        JsonNode[] Scripts=[.. Rows(Item["scripts"])];
        var Spawn=Scripts.First(static One=>Text(One["usage"])=="ParticleGPUComputeScript");
        var Particle=this.Attributes(Spawn);
        var Name="元"+Index.ToString(CultureInfo.InvariantCulture)+"_"+FieldName(Text(Item["unique"]));
        var Hlsl=Text(Spawn["hlslGpu"]);
        var File=new GpuFile();
        var Mouths=new SortedDictionary<string,string>(StringComparer.Ordinal);
        var Kinds=HlslReader.Read(Head+Hlsl,Defines(true,0));
        File.Structs(Kinds,Particle.Where(static One=>One.Type.IsStruct).Select(static One=>One.Type.Name));
        var (Kept,Places,Parts)=Layout(Particle,Kinds);
        string Take(string Usage,Dictionary<string,string> Defined,Func<HlslFile,IEnumerable<string>> Entries,out Part? Made){
            Made=this.Translate(Hlsl,Defined,Entries,"",Index,Particle,Scripts,Mouths,File);
            if(Made is null){throw new FormatException(T($"「{Usage}」の計算がありません。",$"There is no \"{Usage}\" script.",$"No hay script «{Usage}».",$"没有“{Usage}”脚本。",$"'{Usage}' 계산이 없습니다."));}
            return Made.Text;
        }
        // 生まれる計算と動く計算。
        var Group=Defines(true,0);
        Threads(Group,64,1,1);
        var Before=Previous(Particle,"    ParticleNow.").Replace("@","",StringComparison.Ordinal);
        var Both=Hlsl.Contains("void SimulateMapSpawn(",StringComparison.Ordinal);
        if(!Both){throw new FormatException(T("生まれる計算と動く計算が、1 つの文に入っていません。","The spawn and update scripts are not in a single source.","Los scripts de generación y actualización no están en un mismo código fuente.","生成脚本与更新脚本不在同一段代码中。","생성 계산과 갱신 계산이 하나의 소스에 들어 있지 않습니다."));}
        var Step=Take(T("動く","Update","Actualización","更新","갱신"),Group,static One=>((string[])["SimulateMapUpdate"]).Where(One.Functions.ContainsKey),out var Moves);
        File.Kernel("Step",Step,Shapes[0].Head+"void Step"+Arguments,$"    if(!BeginParticle(Id.x)){{ return; }}\n    LoadValues(1);\n    ParticleNow=LoadParticle(READ_PARTICLES,Id.x);\n{Before}    {Moves!.Entries[0]}();\n    if(!C_Alive){{ return; }}\n    int At;\n    InterlockedAdd(Storage[COUNTS+1],1,At);\n    StoreParticle(WRITE_PARTICLES,At);\n");
        var Birth=Take(T("生まれる","Spawn","Generación","生成","생성"),Group,static One=>((string[])["SimulateMapSpawn","SimulateMapUpdate"]).Where(One.Functions.ContainsKey),out var Born);
        var Marks=new StringBuilder();
        if(Particle.Exists(static One=>One is{Key:"ID",Type.Name:"NiagaraID"})){Marks.Append("    if(ID_CAPACITY>0){ ParticleNow.ID=TakeID(Id.x); }\n");}
        if(Particle.Exists(static One=>One.Key=="UniqueID")){Marks.Append("    ParticleNow.UniqueID=(int)(SPAWNED+Id.x);\n");}
        File.Kernel("Spawn",Birth,Shapes[0].Head+"void Spawn"+Arguments,$"    if(!BeginSpawn(Id.x)){{ return; }}\n    LoadValues(SPAWN_MODE==1?C_SpawnInterp:1);\n    ParticleNow=(Particle)0;\n{Marks}    bool Taken=C_Alive;\n    {Born!.Entries[0]}();\n    C_Alive=C_Alive&&Taken;\n    if(SPAWN_MODE!=0){{\n        WorkNow=(Work)0;\n        LoadValues(1);\n        if(SPAWN_MODE==1){{ C_DeltaTime=C_InterpSpawn_UpdateTime; C_InverseDeltaTime=C_InterpSpawn_InvUpdateTime; }}\n    {Before}        {Born.Entries[^1]}();\n    }}\n    if(!C_Alive){{ return; }}\n    int At;\n    InterlockedAdd(Storage[COUNTS+1],1,At);\n    if((uint)At<CAPACITY){{ StoreParticle(WRITE_PARTICLES,At); }}\n");
        var (Table,States,Forms)=(new StringBuilder(),new StringBuilder(),new StringBuilder());
        var List=Rows(Spawn["simulationStageMetaData"]).ToList();
        for(var Number=0;Number<List.Count;Number++){
            var Row=List[Number];
            string Names(string Member)=>string.Join(',',Rows(Row[Member]).Select(One=>$"\"{this.Canonical(Text(One),false)}\""));
            var Shape=Text(Row["gpuDispatchType"]) switch{"TwoD"=>2,"ThreeD"=>3,_=>1};
            var Over=Text(Row["iterationSourceType"]) switch{"DataInterface"=>"口","DirectSet"=>"数",_=>"粒"};
            var When=Text(Row["executeBehavior"]) switch{"OnSimulationReset"=>"始めだけ","NotOnSimulationReset"=>"始めのほか",_=>"いつも"};
            var Writes=Row["bWritesParticles"]?.GetValue<bool>()==true;
            var Bunch=Text(Row["gpuDirectDispatchElementType"])=="NumGroups"&&Over=="数";
            var (X,Y,Z)=Shape switch{2=>(8,8,1),3=>(4,4,4),_=>(64,1,1)};
            if(Bunch){
                int Threads_(string Axis)=>Math.Max(Row["gpuDispatchNumThreads"]?[Axis]?.GetValue<int>()??1,1);
                (X,Y,Z)=(Threads_("x"),Threads_("y"),Threads_("z"));
            }
            Table.Append($"        new(\"{Text(Row["simulationStageName"])}\",段の相手.{Over},段の時.{When},{(Writes?"true":"false")},{Shape},\"{this.Canonical(Text(Row["iterationDataInterface"]),false)}\",[{Names("inputDataInterfaces")}],[{Names("outputDestinations")}]),\n");
            if(Number==0){
                Forms.Append("        new(64,1,1,false,true),\n");
                continue;
            }
            var Enabled=this.Bound(Row["enabledBinding"],Scripts,"bool")??"true";
            var Times=this.Bound(Row["numIterationsBinding"],Scripts,"int")??Text(Row["numIterations"]);
            string Side(string Axis)=>this.Bound(Row[$"elementCount{Axis}Binding"],Scripts,"int")??Math.Max(Row["elementCount"]?[Axis.ToLowerInvariant()]?.GetValue<int>()??0,1).ToString(CultureInfo.InvariantCulture);
            var Size="default";
            if(Over=="数"){Size=$"new({Side("X")},{Side("Y")},{Side("Z")})";}
            if(Enabled!="true"||Times!="1"||Size!="default"){States.Append($"        {Number}=>new({Enabled},{Times},{Size}),\n");}
            if(Enabled=="false"){
                Forms.Append($"        new({X},{Y},{Z},{(Bunch?"true":"false")},false),\n");
                continue;
            }
            var Start=$"SimulateMapSimStage{Number}_";
            var Turn=(Shape-1).ToString(CultureInfo.InvariantCulture);
            if(Bunch){Turn="3";}
            var Defined=Defines(true,Number,Turn);
            Threads(Defined,X,Y,Z);
            var Body=Take(Text(Row["simulationStageName"]),Defined,One=>One.Functions.Keys.Where(Id=>Id.StartsWith(Start,StringComparison.Ordinal)).Take(1).SelectMany(Id=>Around(One,Id)),out var Made);
            var Calls=string.Concat(Made!.Entries.Select(static One=>$"    {One}();\n"));
            if(Bunch&&Body.Contains("FFTGroupShared",StringComparison.Ordinal)){Body=$"groupshared float2 FFTGroupShared[{2*X*Y*Z}];\n"+Body;}
            var Kills=Writes&&Made.Kills;
            var Lines=$"    if(!BeginCells(Id,Group,InGroup,false)){{ return; }}\n    GGroupIndex=(int)InGroupIndex;\n    LoadValues(1);\n{Calls}";
            if(Over=="粒"){
                var Put="";
                if(Kills){Put="    if(!C_Alive){ return; }\n    int At;\n    InterlockedAdd(Storage[COUNTS+1],1,At);\n    StoreParticle(WRITE_PARTICLES,At);\n";}else if(Writes){Put="    StoreParticle(WRITE_PARTICLES,Id.x);\n";}
                Lines=$"    if(!BeginParticle(Id.x)){{ return; }}\n    LoadValues(1);\n    ParticleNow=LoadParticle(READ_PARTICLES,Id.x);\n{Calls}{Put}";
            }
            File.Kernel("Stage"+Number,Body,$"[numthreads({X},{Y},{Z})] void Stage{Number}{Arguments}",Lines);
            Forms.Append($"        new({X},{Y},{Z},{(Bunch?"true":"false")},{(Kills?"true":"false")}),\n");
        }
        if(File.Missing.Count>0){
            foreach(var One in File.Missing){(Lacks??this.Missing).Add(One);}
            return "";
        }
        var Asset=$"Assets/粒子の計算/{this.Class}_{Index}.cgecompute";
        this.Computes[Asset]=File.Write(Kept);
        if(Lacks is not null){return "";}
        var Text_=new StringBuilder();
        Text_.Append($"    internal required {this.Class} 組;\n    protected override string 素材=>\"{Asset}\";\n    protected override int 成分の数=>{Parts};\n    protected override int 値の行=>{File.Values.Rows};\n");
        Text_.Append($"    internal override string[] 名前=>値の名前;\n    private static readonly string[] 値の名前=[{string.Join(',',Particle.Select(static One=>"\""+One.Name+"\""))}];\n");
        Text_.Append($"    protected override 値の場所[] 場所の表=>値の場所たち;\n    private static readonly 値の場所[] 値の場所たち=[{string.Join(',',Places.Select(static One=>$"new({One.From},{One.Count},値の種類.{One.Kind})"))}];\n");
        Text_.Append($"    protected override 粒の段[] 段=>段の表;\n    private static readonly 粒の段[] 段の表=[\n{Table}    ];\n    protected override 段の形[] 形=>段の形たち;\n    private static readonly 段の形[] 段の形たち=[\n{Forms}    ];\n");
        if(States.Length>0){Text_.Append($"    protected override 段の様子 段の今(int 番)=>番 switch{{\n{States}        _=>new(true,1,default),\n    }};\n");}
        Text_.Append($"    protected override 粒の口[] 使う口=>[{string.Join(',',File.Values.Mouths.Select(static One=>"this."+One))}];\n");
        Text_.Append($"    protected override void 渡す(int[] 先,刻 c,粒の環境 前){{\n{File.Values.Send("        ")}{File.Values.SendDoors("        ")}    }}\n");
        foreach(var Line in Mouths.Where(One=>File.Values.Mouths.Contains(One.Key)||Text_.ToString().Contains("this."+One.Key+".",StringComparison.Ordinal)).Select(static One=>One.Value)){Text_.Append("    ").Append(Line).Append('\n');}
        To.Append($"    private sealed class {Name}:計算元{{\n").Append(Indent(Text_.ToString())).Append("    }\n");
        return Name;
    }
    private static void Threads(Dictionary<string,string> Defined,int X,int Y,int Z){
        (Defined["THREADGROUP_SIZE_X"],Defined["THREADGROUP_SIZE_Y"],Defined["THREADGROUP_SIZE_Z"])=($"{X}",$"{Y}",$"{Z}");
        Defined["THREADGROUP_SIZE"]=$"{X*Y*Z}";
    }
}
