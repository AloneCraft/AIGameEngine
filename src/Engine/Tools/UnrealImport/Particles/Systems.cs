using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Particles;
/// <summary>ゲームが用意した、データの口（NiagaraDataInterface…）のメソッドと、粒の周りの値の一覧。</summary>
internal sealed class Ready{
    /// <summary>粒の周りの値を持つ型。</summary>
    private const string Surroundings="粒の環境";
    private readonly HashSet<(string Class,string Method)> Methods=[];
    private readonly Dictionary<string,string> Parents=new(StringComparer.Ordinal);
    /// <summary>口が外へ見せている値の、名前と型。</summary>
    private readonly Dictionary<string,List<(string Name,string Type)>> Values=new(StringComparer.Ordinal);
    internal HashSet<string> Engine{get;}=new(StringComparer.Ordinal);
    internal HashSet<string> Structs{get;}=new(StringComparer.Ordinal);
    internal static Ready Read(string Folder){
        var Result=new Ready();
        if(!Directory.Exists(Folder)){return Result;}
        foreach(var File_ in Directory.EnumerateFiles(Folder,"粒*.cs")){
            var Root=Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(File.ReadAllText(File_)).GetRoot();
            foreach(var Type in Root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>()){
                var Name=Type.Identifier.ValueText;
                if(Type is Microsoft.CodeAnalysis.CSharp.Syntax.StructDeclarationSyntax){Result.Structs.Add(Name);}
                if(Type.BaseList?.Types.FirstOrDefault() is{} Parent){Result.Parents[Name]=Parent.Type.ToString();}
                foreach(var Method in Type.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.MethodDeclarationSyntax>()){Result.Methods.Add((Name,Method.Identifier.ValueText));}
                foreach(var Field in Type.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>().Where(static Item=>Item.Modifiers.Any(static Word=>Word.ValueText=="public"))){
                    if(!Result.Values.TryGetValue(Name,out var Open)){Result.Values[Name]=Open=[];}
                    foreach(var One in Field.Declaration.Variables){Open.Add((One.Identifier.ValueText,Field.Declaration.Type.ToString()));}
                }
                if(Name!=Surroundings){continue;}
                foreach(var Field in Type.Members.OfType<Microsoft.CodeAnalysis.CSharp.Syntax.FieldDeclarationSyntax>()){
                    foreach(var One in Field.Declaration.Variables){Result.Engine.Add(One.Identifier.ValueText);}
                }
            }
        }
        return Result;
    }
    internal bool Has(string Class,string Method){
        for(var Now=Class;Now is not null;Now=this.Parents.GetValueOrDefault(Now)){if(this.Methods.Contains((Now,Method))){return true;}}
        return false;
    }
    internal bool HasClass(string Class)=>this.Parents.ContainsKey(Class);
    /// <summary>口の始めの値のうち、クラスが同じ名前で見せている物を、C# の並びにする。</summary>
    internal string Start(string Class,JsonNode? Values){
        var Result=new List<string>();
        for(var Now=Class;Now is not null;Now=this.Parents.GetValueOrDefault(Now)){
            foreach(var (Name,Type) in this.Values.GetValueOrDefault(Now)??[]){
                if(Values?[Name] is{} Given&&Write(Type,Given) is{} Text){Result.Add(Name+"="+Text);}
            }
        }
        if(Result.Count==0){return "()";}
        return $"{{ {string.Join(',',Result)} }}";
    }
    private static string Real(JsonNode? Item){
        var Value=0f;
        if(Item?.GetValueKind()==JsonValueKind.Number){Value=(float)Item.GetValue<double>();}
        return Value.ToString("R",CultureInfo.InvariantCulture)+"f";
    }
    private static string? Write(string Type,JsonNode Given){
        string Parts(params string[] Names)=>string.Join(',',Names.Select(Name=>Real(Given[Name])));
        switch(Type){
            case "float":return Real(Given);
            case "int" when Given.GetValueKind()==JsonValueKind.Number:return ((int)Given.GetValue<double>()).ToString(CultureInfo.InvariantCulture);
            case "bool" when Given.GetValueKind() is JsonValueKind.True or JsonValueKind.False:return Given.ToJsonString();
            case "string" when Given.GetValueKind()==JsonValueKind.String:return JsonSerializer.Serialize(Given.GetValue<string>(),Plain);
            case "float[]" when Given is JsonArray List:return $"[{string.Join(',',List.Select(Real))}]";
            case "Vector2":return $"new({Parts("x","y")})";
            case "Vector3":return $"new({Parts("x","y","z")})";
            case "Vector4":return $"new({Parts("x","y","z","w")})";
            case "I3":return $"new({string.Join(',',((string[])["x","y","z"]).Select(Name=>((int)(Given[Name]?.GetValue<double>()??0)).ToString(CultureInfo.InvariantCulture)))})";
            case "I2":return $"new({string.Join(',',((string[])["x","y"]).Select(Name=>((int)(Given[Name]?.GetValue<double>()??0)).ToString(CultureInfo.InvariantCulture)))})";
            case "粒の相手":return $"new({(Given["bindingMode"]?.ToString()=="Self"?"true":"false")},{JsonSerializer.Serialize(Given["emitterName"]?.ToString()??"",Plain)})";
            case "Vector4[]" when Given is JsonArray List:return $"[{string.Join(',',List.Select(static Item=>$"new({Real(Item?["r"])},{Real(Item?["g"])},{Real(Item?["b"])},{Real(Item?["a"])})"))}]";
            case "Vector3[]" when Given is JsonArray List:return $"[{string.Join(',',List.Select(static Item=>$"new({Real(Item?["x"])},{Real(Item?["y"])},{Real(Item?["z"])})"))}]";
        }
        return null;
    }
    private static readonly JsonSerializerOptions Plain=new(){Encoder=System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
}
/// <summary>粒子の素材 1 つ（ContentExport が書いた <c>.niagara.json</c>）を、C# のクラス 1 つと、描き方の設定に直す。</summary>
internal sealed partial class ParticleSystem{
    /// <summary>計算の文が持つ、名前を付けた値の置き場（全体・放出元・粒）。</summary>
    private sealed record Kept(string Key,string Field,HlslType Type,string Name);
    private readonly JsonNode Source;
    private readonly Ready Ready;
    private readonly Looks Looks;
    private readonly string Class;
    private readonly List<Kept> Whole;
    /// <summary>口の本当の名前。同じ口に、いくつもの名前が付いていることがある。</summary>
    private readonly Dictionary<string,string> Aliases=new(StringComparer.Ordinal);
    /// <summary>口を作った計算の中だけの名前から、渡し先の名前へ。渡し先の名前が、別の口の、中だけの名前と同じことがある。</summary>
    private readonly Dictionary<string,string> Inner=new(StringComparer.Ordinal);
    private readonly HashSet<string> Given=new(StringComparer.Ordinal);
    private readonly Dictionary<string,(int Offset,HlslType Type)> Users=new(StringComparer.Ordinal);
    /// <summary>直せなかった物。</summary>
    internal SortedSet<string> Missing{get;}=new(StringComparer.Ordinal);
    internal ParticleSystem(JsonNode Source,string Class,Ready Ready,Looks Looks){
        (this.Source,this.Class,this.Ready,this.Looks)=(Source,Class,Ready,Looks);
        this.Whole=this.Attributes(this.Script("system","SystemUpdateScript")??this.Script("system","SystemSpawnScript"));
        foreach(var Item in this.Interfaces()){
            var (Name,Written)=(Text(Item["name"]),Text(Item["registeredParameterMapWrite"]));
            if(Written is "" or "None"){continue;}
            this.Given.Add(Written);
            if(Written==Name){continue;}
            if(Name.StartsWith("User.",StringComparison.Ordinal)){this.Aliases[Written]=Name;}else if(Text(Item["registeredParameterMapRead"]) is "" or "None"){this.Inner[Name]=Written;}else{this.Aliases[Name]=Written;}
        }
        foreach(var Script in Rows(Source["system"])){this.Notes(Text(Script["hlsl"]),"");}
        foreach(var Item in Rows(Source["emitters"])){
            foreach(var Script in Rows(Item["scripts"])){this.Notes(Text(Script["hlslGpu"])+Text(Script["hlsl"]),Text(Item["unique"]));}
        }
        var Offset=0;
        foreach(var Item in Rows(Source["user"])){
            if(Item["interface"] is not null||Item["object"] is not null){continue;}
            var Type=TypeOf(Text(Item["type"]));
            if(Type.IsStruct){continue;}
            this.Users[Key(Text(Item["name"]).Replace("User.","",StringComparison.Ordinal))]=(Offset,Type);
            Offset+=Math.Max(Type.Columns,1)*Math.Max(Type.Rows,1);
        }
    }
    /// <summary>口を作って、名前の付いた値へ入れる側か。</summary>
    private static bool Makes(JsonNode Item)=>Text(Item["registeredParameterMapWrite"]) is not("" or "None");
    /// <summary>全体と放出元の計算が使う口の設定。</summary>
    private IEnumerable<JsonNode> Interfaces()=>Rows(this.Source["system"]).Concat(Rows(this.Source["emitters"]).SelectMany(static Item=>Rows(Item["scripts"]))).SelectMany(static Script=>Rows(Script["interfaces"]));
    /// <summary>口の本当の名前。</summary>
    /// <param name="Own">口を作った計算の中での名前か。そうでなければ、渡し先の名前を先に見る。</param>
    private string Canonical(string Name,bool Own){
        if((Own||!this.Given.Contains(Name))&&this.Inner.TryGetValue(Name,out var To)){Name=To;}
        // 名前の付け替えは、続けて 2 回まで行われる。
        for(var Turn=0;Turn<4&&this.Aliases.TryGetValue(Name,out var Next);Turn++){Name=Next;}
        return Name;
    }
    // ---- 読み方
    private static IEnumerable<JsonNode> Rows(JsonNode? Item){
        if(Item is JsonArray List){return List.OfType<JsonNode>();}
        return [];
    }
    private static string Text(JsonNode? Item){
        if(Item?.GetValueKind()==JsonValueKind.String){return Item.GetValue<string>();}
        return Item?.ToJsonString()??"";
    }
    /// <summary>名前の文字と数字だけを残した物。書き出した名前と、計算の文の中の名前を結び付ける。</summary>
    internal static string Key(string Name)=>string.Concat(Name.Where(char.IsLetterOrDigit));
    private static string FieldName(string Name){
        var Made=string.Concat(Name.Select(static Letter=>{
            if(char.IsLetterOrDigit(Letter)){return Letter;}
            return '_';
        }));
        if(char.IsDigit(Made[0])){return "_"+Made;}
        return Made;
    }
    internal static HlslType TypeOf(string Name)=>Name switch{
        "NiagaraFloat" or "NiagaraHalf" or "float"=>HlslType.Float,"NiagaraInt32" or "int32"=>HlslType.Int,"NiagaraBool" or "bool"=>HlslType.Bool,
        "Vector2f" or "Vector2D" or "NiagaraHalfVector2"=>new("float",2),"Vector3f" or "NiagaraPosition" or "Vector" or "NiagaraHalfVector3"=>new("float",3),
        "Vector4f" or "LinearColor" or "Quat4f" or "Vector4" or "NiagaraHalfVector4"=>new("float",4),"NiagaraMatrix"=>new("float",4,4),
        // 残りは、UE が用意した構造体か、ゲームが作った列挙（中身は整数）。
        "MeshTriCoordinate"=>new(Name),_ when Name.StartsWith("Niagara",StringComparison.Ordinal)=>new(Name),_=>HlslType.Int,
    };
    private JsonNode? Script(string Owner,string Usage)=>Rows(this.Source[Owner]).FirstOrDefault(Item=>Text(Item["usage"])==Usage);
    private List<Kept> Attributes(JsonNode? Script){
        var Result=new List<Kept>();
        foreach(var Item in Rows(Script?["attributes"])){
            var Name=Text(Item["name"]);
            if(Result.Exists(Same=>Same.Key==Key(Name))){continue;}
            var Type=TypeOf(Text(Item["type"]));
            // 知らない名前は、ゲームが作った列挙か構造体。計算の文に宣言があれば構造体。
            if(Type==HlslType.Int&&(Text(Script?["hlsl"])+Text(Script?["hlslGpu"])).Contains("struct "+Text(Item["type"])+"\n",StringComparison.Ordinal)){Type=new(Text(Item["type"]));}
            Result.Add(new(Key(Name),FieldName(Name),Type,Name));
        }
        return Result;
    }
    /// <summary>書き出した値の並び（バイト）を、C# の値にする。</summary>
    internal static string? Value(HlslType Type,JsonNode? Data){
        byte[] Bytes=[.. Rows(Data).Select(static Item=>(byte)Item.GetValue<int>())];
        var Count=Math.Max(Type.Columns,1)*Math.Max(Type.Rows,1);
        if(Type.IsStruct||Bytes.Length<Count*4){return null;}
        var Parts=Enumerable.Range(0,Count).Select(Index=>{
            var Part=Bytes.AsSpan(Index*4,4);
            if(Type.Name=="float"){return Real(BinaryPrimitives.ReadSingleLittleEndian(Part));}
            var Number=BinaryPrimitives.ReadInt32LittleEndian(Part);
            if(Type.Name=="bool"){
                if(Number!=0){return "true";}
                return "false";
            }
            return Number.ToString(CultureInfo.InvariantCulture);
        }).ToArray();
        if(Count==1){return Parts[0];}
        return $"new {Writer.TypeName(Type)}({string.Join(',',Parts)})";
    }
    private static string Real(float Value){
        if(float.IsFinite(Value)){return Value.ToString("R",CultureInfo.InvariantCulture)+"f";}
        return "0f";
    }
    // ---- 1 つの計算（全体の始まり、全体の刻み、粒の生まれる段など）
    private sealed class Part{
        internal required string Text;
        internal required string Work;
        internal required List<string> Entries;
        /// <summary>粒が消えることのある計算か。</summary>
        internal bool Kills;
    }
    /// <summary>UE の土台の文にある、計算の外の決まり。</summary>
    private const string Head="struct NiagaraRandInfo{ int Seed1;int Seed2;int Seed3; };\nstruct NiagaraID{ int Index;int AcquireTag; };\n#define GetEngineOwnerLWCTile() Engine_Owner_LWCTile.xyz\nstatic const float PI=3.14159274;\nstatic const float TWO_PI=6.28318531;\nint3 GDispatchThreadId;\nint GLinearThreadId;\nstruct FViewTile{ float3 PreViewTranslation;float3 WorldCameraOrigin;float3 WorldViewOrigin; };\nstruct FViewInfo{ FViewTile TileOffset;float4x4 TranslatedWorldToClip;float4x4 WorldToClip;float3 WorldCameraOrigin;float3 WorldViewOrigin;float4 ScreenPositionScaleBias;float3 ViewForward;float3 ViewUp;float3 ViewRight;float4 ViewSizeAndInvSize;float4 BufferSizeAndInvSize;float NearPlane; };\n#define FLWCVector3 float3\n#define MakeLWCVector3(Tile,Offset) (Offset)\n#define LWCToFloat(Item) (Item)\n#define LWCAdd(First,Second) ((First)+(Second))\n#define length2(Item) dot((Item),(Item))\n#define DFDemote(Item) (Item)\n#define SMALL_NUMBER 1e-8\n#define MAX_DISTANCE 1e+38\nstatic const float UE_PI=3.14159274;\n";
    private static readonly string[] Replaced=["GetSpawnInterpolation","ExecIndex","InterpolateParameters","SimulateMain","SetupExecIndexForGPU"];
    /// <param name="Emitter">放出元の番号。全体の計算なら -1。</param>
    /// <param name="Gpu">GPU で動かす放出元なら、計算を HLSL のまま書く先。</param>
    private Part? Translate(string Hlsl,Dictionary<string,string> Defined,Func<HlslFile,IEnumerable<string>> Entries,string Prefix,int Emitter,IReadOnlyList<Kept> Particle,IEnumerable<JsonNode> Scripts,SortedDictionary<string,string> Mouths,GpuFile? Gpu=null){
        if(Hlsl.Length==0){return null;}
        var File_=HlslReader.Read(Head+Hlsl,Defined);
        foreach(var Name in Replaced){File_.Functions.Remove(Name);File_.Broken.Remove(Name);}
        var Starts=Entries(File_).ToList();
        if(Starts.Count==0){return null;}
        string EmitterName;
        if(Emitter<0){EmitterName="";}else{EmitterName=Text(Rows(this.Source["emitters"]).ElementAt(Emitter)["unique"]);}
        var Particles=Particle.ToDictionary(static Item=>Item.Key,StringComparer.Ordinal);
        var Known=this.Whole.ToDictionary(static Item=>Item.Key,StringComparer.Ordinal);
        var Data=new Dictionary<string,JsonNode>(StringComparer.Ordinal);
        foreach(var Script in Scripts){
            foreach(var Item in Rows(Script["tuned"]).Concat(Rows(Script["parameters"])).Concat(Rows(Script["baked"]))){Data.TryAdd(Key(Text(Item["name"])),Item);}
        }
        Outside Reach(string Field,string Kind,string Method,string[] Words){
            var Short=Kind.Replace("NiagaraDataInterface","",StringComparison.Ordinal);
            bool Known;
            if(Gpu is null){Known=this.Ready.Has(Kind,Method);}else{Known=GpuFile.Library.Contains(Short+"_"+Method);}
            return new("this."+Field,Method,Words,Known){Kind=Short};
        }
        // 口の関数。名前は「関数_口」に、見分ける言葉が続く。
        var Ways=new Dictionary<string,Outside>(StringComparer.Ordinal);
        var Lines=Mouths;
        var Doors=new Dictionary<string,(string Field,string Kind)>(StringComparer.Ordinal);
        foreach(var Script in Scripts){
            foreach(var Item in Rows(Script["dataInterfaceInfo"])){
                var Name=Text(Item["name"]);
                var Owner=Text(Item["type"]?["classStructOrEnum"]);
                var Kind=Owner[(Owner.LastIndexOf('.')+1)..].TrimEnd('\'');
                var Field=FieldName(Name.Replace(" ","",StringComparison.Ordinal));
                Doors.TryAdd(Key(Name),(Field,Kind));
                foreach(var Function in Rows(Item["registeredFunctions"])){
                    var Method=Text(Function["name"]);
                    var Words=(Function["functionSpecifiers"] as JsonObject)?.Select(static Pair=>(Pair.Key,Value:Text(Pair.Value))).ToArray()??[];
                    var Way=Reach(Field,Kind,Key(Method),[.. Words.Select(static Pair=>Pair.Value)]);
                    var Base=Key(Method)+Key(Name);
                    Ways.TryAdd(Base,Way);
                    Ways.TryAdd(Base+string.Concat(Words.Select(static Pair=>Key(Pair.Key)+Key(Pair.Value))),Way);
                }
                if(this.Ready.HasClass(Kind)){
                    var Full=Name;
                    if(Rows(Script["interfaces"]).FirstOrDefault(Row=>Text(Row["compileName"])==Name) is{} Row_){Full=Text(Row_["name"]);}else if(Emitter>=0&&Name.StartsWith("Emitter.",StringComparison.Ordinal)){Full=EmitterName+Name[7..];}
                    Full=this.Canonical(Full,Emitter<0);
                    var Call="this.組.";
                    if(Emitter<0){Call="this.";}
                    Lines[Field]=$"private {Kind} {Field}=>field??={Call}口<{Kind}>(\"{Full}\");";
                }
            }
        }
        Outside? Outside_(string Id){
            const string Fast="_FastPathLibrary";
            if(Id.EndsWith(Fast,StringComparison.Ordinal)){
                if(Gpu is null){return new("粒の関数",Id[..^Fast.Length],[],this.Ready.Has("粒の関数",Id[..^Fast.Length]));}
                return new("",Id[..^Fast.Length],[],GpuFile.Library.Contains(Id[..^Fast.Length]));
            }
            // 書く関数に付く UEImpureCall は、口の名前と値の名前の間にも来る。
            var Plain=Key(Id).Replace("UEImpureCall","",StringComparison.Ordinal).Replace("ASC47","",StringComparison.Ordinal);
            if(Ways.TryGetValue(Plain,out var Way)){return Way;}
            // 手書きの計算の文だけが呼ぶ関数は、控えの一覧に無い。口の名前を探して分ける。グラフの部品の関数（_Func で終わる）は、口の関数ではない。
            if((Id.StartsWith("CustomHlsl",StringComparison.Ordinal)||Id.EndsWith("_Func",StringComparison.Ordinal))&&File_.Functions.ContainsKey(Id)){return null;}
            var Door=Doors.Where(Pair=>Pair.Key.Length>4&&Plain.IndexOf(Pair.Key,StringComparison.Ordinal)>0).OrderByDescending(static Pair=>Pair.Key.Length).FirstOrDefault();
            if(Door.Key is null){return null;}
            var Split=Plain.IndexOf(Door.Key,StringComparison.Ordinal);
            var Rest=Plain[(Split+Door.Key.Length)..];
            if(Rest.StartsWith("Attribute",StringComparison.Ordinal)){Rest=Rest[9..];}
            string[] Given=[];
            if(Rest.Length>0){Given=[Rest];}
            return Reach(Door.Value.Field,Door.Value.Kind,Plain[..Split],Given);
        }
        var Work=new SortedDictionary<string,HlslType>(StringComparer.Ordinal);
        // 決まった置き場のある値。無ければ null。
        string? Named(string Path,HlslType Type,bool Changes){
            var Plain=Key(Path);
            if(Emitter>=0&&Plain.StartsWith("Particles",StringComparison.Ordinal)&&Particles.TryGetValue(Plain[9..],out var Own)){return "p."+Own.Field;}
            switch(Path){
                case "Engine_DeltaTime":case "Engine_InverseDeltaTime":case "Engine_ExecIndex":case "Engine_Owner_Position":case "Engine_ExecutionCount":return "c."+Path[7..];
                case "DataInstance_Alive":return "c.Alive";
                case "Emitter_SpawnInterval":case "Emitter_InterpSpawnStartDt":case "Emitter_SpawnGroup":return "c."+Path[8..];
                case "Emitter_RandomSeed" when Emitter>=0:return "this.RandomSeed";
                case "Engine_Emitter_NumParticles":case "Engine_Emitter_TotalSpawnedParticles":case "Engine_Emitter_InstanceSeed":case "Engine_Emitter_SpawnCountScale" when Emitter>=0:return "this."+Path[15..];
                case "Engine_Emitter_ID":return "this.ID";
            }
            if(Path.StartsWith("Interpolation_InterpSpawn_",StringComparison.Ordinal)||Path=="Interpolation_SpawnInterp"){return "c."+Path[14..];}
            if(Path.StartsWith("Engine_",StringComparison.Ordinal)){
                if(this.Ready.Engine.Contains(Path[7..])){return "c.E."+Path[7..];}
                var Index=0;
                foreach(var Item in Rows(this.Source["emitters"])){
                    var Own_=Key(Text(Item["unique"]));
                    if(Plain.StartsWith("Engine"+Own_,StringComparison.Ordinal)&&Plain[(6+Own_.Length)..] is "NumParticles" or "TotalSpawnedParticles" or "SpawnCountScale" or "InstanceSeed"){return $"this.元({Index}).{Plain[(6+Own_.Length)..]}";}
                    if(Plain=="Engine"+Own_+"ID"){return $"this.元({Index}).ID";}
                    Index++;
                }
                this.Missing.Add(T("周りの値：","Environment value: ","Valor del entorno: ","环境值：","주변 값: ")+Path);
                if(Type==HlslType.Void){return null;}
                return $"default({Writer.TypeName(Type)})";
            }
            if(Path.StartsWith("User_",StringComparison.Ordinal)){
                if(this.Users.TryGetValue(Plain[4..],out var User)){
                    var Getter=User.Type.Name switch{"bool"=>"B","int"=>"I",_=>"F"};
                    if(User.Type.IsMatrix){Getter+="44";}else if(User.Type.Columns>1){Getter+=User.Type.Columns.ToString(CultureInfo.InvariantCulture);}
                    return $"c.E.User.{Getter}({User.Offset})";
                }
                // 一覧に無い名前は、消した後も計算の文に残った物。UE でも、渡す値が無いので 0 になる。
                if(Rows(this.Source["user"]).Any(Item=>Key(Text(Item["name"]))==Plain)){this.Missing.Add(T("外から渡る値：","External parameter: ","Parámetro externo: ","外部传入的值：","외부에서 전달되는 값: ")+Path);}
                return $"default({Writer.TypeName(Type)})";
            }
            var Shared=Plain;
            if(Emitter>=0&&Path.StartsWith("Emitter_",StringComparison.Ordinal)){Shared=Key(EmitterName)+Plain[7..];}
            if(Known.TryGetValue(Shared,out var Field)){
                if(Emitter<0){return "this.S."+Field.Field;}
                return "this.組.S."+Field.Field;
            }
            if(Emitter>=0&&Path.StartsWith("Constants_Emitter_",StringComparison.Ordinal)){Shared="Constants"+Key(EmitterName)+Plain[16..];}
            // 名前の中の記号は「ASC番号」に、型と同じ名前は大文字に変えてある。
            if(!Data.ContainsKey(Shared)&&(Path.Contains("ASC",StringComparison.Ordinal)||Path.EndsWith("_VAR",StringComparison.Ordinal))){
                var Clean=Regex.Replace(Shared,"ASC[0-9]{2}","");
                if(Path.EndsWith("_VAR",StringComparison.Ordinal)){Clean=Clean[..^3];}
                Shared=Data.Keys.FirstOrDefault(Item=>Item.Equals(Clean,StringComparison.OrdinalIgnoreCase))??Shared;
            }
            // 計算の中で書き換える値（格子の升の値など）は、始めの値が決まっていても、定数にしない。
            if(!Changes&&Data.TryGetValue(Shared,out var Given)&&Value(Type,Given["data"]) is{} Constant){return Constant;}
            return null;
        }
        HashSet<(string Map,string Path)> Written=[];
        string Place(Slot One){
            if(Named(One.Path,One.Type,Written.Contains((One.Map,One.Path))) is{} Text_){
                if(Gpu is null){return Text_;}
                return Gpu.Values.Name(Text_,One.Type);
            }
            var Name=One.Path;
            // 粒の計算の中では、生まれる段と刻みの段で、同じ名前の置き場を分けて使わない。
            if(Work.TryGetValue(Name,out var Same)&&Same!=One.Type){Name=One.Map+"_"+Name;}
            Work[Name]=One.Type;
            if(Gpu is null){return "w."+Writer.Safe(Name);}
            return "WorkNow."+Name;
        }
        var Tidy=new Tidy(File_,Starts,One=>{
            var Plain=Key(One.Path);
            if(One.Path=="DataInstance_Alive"){return true;}
            if(Emitter>=0){return Plain.StartsWith("Particles",StringComparison.Ordinal)&&Particles.ContainsKey(Plain[9..]);}
            return Known.ContainsKey(Plain);
        },Id=>Outside_(Id) is not null);
        foreach(var Start in Starts){if(!Tidy.Functions.ContainsKey(Start)){this.Missing.Add($"{Prefix}{Start}{T("：",": ",": ","：",": ")}{File_.Broken.GetValueOrDefault(Start)??T("計算が見つかりません","Script not found","No se encuentra el script","找不到脚本","계산을 찾을 수 없습니다")}");}}
        var Area=Prefix+"計";
        Written=Tidy.Written();
        if(Gpu is not null){
            var Plain_=new GpuWriter(File_,Tidy,Place,(Path,Type)=>{
                if(Named(Path,Type,false) is{} Text_){return Gpu.Values.Name(Text_,Type);}
                return null;
            },Outside_,Gpu.Values);
            var Made=Plain_.Write();
            foreach(var Item in Plain_.Missing){Gpu.Missing.Add(Item);}
            Gpu.Structs(File_,Plain_.UsedStructs.Concat(Work.Values.Where(static Item=>Item.IsStruct).Select(static Item=>Item.Name)));
            string Fields_;
            if(Work.Count==0){Fields_="int Empty; ";}else{Fields_=string.Concat(Work.Select(static Pair=>$"{GpuWriter.TypeName(Pair.Value)} {Pair.Key}; "));}
            return new(){Text=$"struct Work{{ {Fields_}}};\nstatic Work WorkNow=(Work)0;\n{Made}",Work="Work",Entries=[.. Starts.Select(Plain_.Named)],Kills=Written.Any(static Item=>Item.Path=="DataInstance_Alive")};
        }
        var (Given,Taken)=("ref p,ref w,c",$"ref 粒 p,ref {Area} w,刻 c");
        if(Emitter<0){(Given,Taken)=("ref w,c",$"ref {Area} w,刻 c");}
        var Writer_=new Writer(File_,Tidy,Place,(Path,Type)=>Named(Path,Type,false),Outside_){Prefix=Prefix,Given=Given};
        var Body=Writer_.Write(1,Taken);
        foreach(var Item in Writer_.Missing){this.Missing.Add(Item);}
        var Result=new StringBuilder();
        foreach(var Name in Writer_.Structs.Where(Item=>!this.Ready.Structs.Contains(Item)).ToArray()){this.Extra.TryAdd(Name,File_.Structs[Name]);}
        foreach(var (Name,(Type,Start)) in Writer_.Globals){
            if(!this.Declared.Add((Emitter,Name))){continue;}
            // ファイルの中の変数は、始めの値が 1 つの数なら、そのまま持つ。
            var First="";
            if(Start is Literal One){
                First="="+One.Text;
                if(Type.Name=="float"){First="="+Writer.Real(One.Text);}
            }
            Result.Append($"    private {Writer.TypeName(Type)} {Name}{First};\n");
        }
        Result.Append($"    private struct {Area}{{\n");
        foreach(var (Name,Type) in Work){Result.Append($"        public {Writer.TypeName(Type)} {Writer.Safe(Name)};\n");}
        Result.Append("    }\n").Append(Body);
        return new(){Text=Result.ToString(),Work=Area,Entries=[.. Starts.Select(Writer_.Method)]};
    }
    /// <summary>もう書いた、ファイルの中の変数。同じ放出元の計算どうしで 1 つを使う。</summary>
    private readonly HashSet<(int Emitter,string Name)> Declared=[];
    /// <summary>組み立てるときに決まる値（UE の静的な変数）。計算の文の始めの注記に、名前と値が並ぶ。</summary>
    private readonly Dictionary<string,string> Fixed=new(StringComparer.Ordinal);
    private void Notes(string Hlsl,string Emitter){
        const string Mark="//\tVariable: ";
        foreach(var Line in Hlsl.Split('\n')){
            if(!Line.StartsWith(Mark,StringComparison.Ordinal)||Line.LastIndexOf('(') is not(>0 and var Open)){continue;}
            var Name=Line[Mark.Length..Open];
            if(Name.StartsWith("Emitter.",StringComparison.Ordinal)){Name=Emitter+Name[7..];}
            this.Fixed.TryAdd(Key(Name),Line[(Open+1)..].TrimEnd().TrimEnd(')'));
        }
    }
    private readonly SortedDictionary<string,IReadOnlyList<Field>> Extra=new(StringComparer.Ordinal);
    /// <param name="Shape">升を回る向きの数。UE の NIAGARA_DISPATCH_TYPE。</param>
    private static string Flag(bool Value){
        if(Value){return "1";}
        return "0";
    }
    private static Dictionary<string,string> Defines(bool Gpu,int Stage,string Shape="0")=>new(StringComparer.Ordinal){
        ["NIAGARA_DISPATCH_TYPE"]=Shape,["GPU_SIMULATION"]=Flag(Gpu),["SimulationStageIndex"]=Stage.ToString(CultureInfo.InvariantCulture),["NIAGARA_DISPATCH_TYPE_ONE_D"]="0",["NIAGARA_DISPATCH_TYPE_TWO_D"]="1",["NIAGARA_DISPATCH_TYPE_THREE_D"]="2",["NIAGARA_DISPATCH_TYPE_CUSTOM"]="3",
    };
    private static string Indent(string Text)=>string.Concat(Text.Split('\n').Where(static Line=>Line.Length>0).Select(static Line=>"    "+Line+"\n"));
    private static void Fields(StringBuilder To,string Name,IEnumerable<Kept> Items,string Space){
        To.Append($"{Space}internal struct {Name}{{\n");
        foreach(var Item in Items){To.Append($"{Space}    public {Writer.TypeName(Item.Type)} {Writer.Safe(Item.Field)};\n");}
        To.Append($"{Space}}}\n");
    }
    /// <summary>名前で値を取り出す（描く側が使う）。</summary>
    private static void Lookup(StringBuilder To,IReadOnlyList<Kept> Items,string From,string Head,string Space){
        To.Append($"{Space}internal override string[] 名前=>値の名前;\n{Space}private static readonly string[] 値の名前=[{string.Join(',',Items.Select(static Item=>"\""+Item.Name+"\""))}];\n");
        To.Append($"{Space}{Head}\n");
        for(var Index=0;Index<Items.Count;Index++){
            if(Items[Index].Type is{IsStruct:false,IsMatrix:false} or{Name:"NiagaraID"}){To.Append($"{Space}        case {Index}: return 四({From}{Writer.Safe(Items[Index].Field)});\n");}
        }
        To.Append($"{Space}        default: return default;\n{Space}    }}\n{Space}}}\n");
    }
    internal string Write(string Package,string Namespace){
        var Text_=new StringBuilder();
        var Emitters=Rows(this.Source["emitters"]).ToList();
        var Mouths=new SortedDictionary<string,string>(StringComparer.Ordinal);
        JsonNode[] System_=[.. Rows(this.Source["system"])];
        Text_.Append($"    internal 全体 S;\n");
        Fields(Text_,"全体",this.Whole,"    ");
        Lookup(Text_,this.Whole,"this.S.","internal override Vector4 値(int 番){\n            switch(番){".Replace("            ","        ",StringComparison.Ordinal),"    ");
        foreach(var (Usage,Prefix,Method) in ((string,string,string)[])[("SystemSpawnScript","始_","始める"),("SystemUpdateScript","","進める")]){
            if(this.Script("system",Usage) is not{} Script){continue;}
            var Part=this.Translate(Text(Script["hlsl"]),Defines(false,0),static File=>File.Functions.ContainsKey("Simulate")?["Simulate"]:[],Prefix,-1,[],System_,Mouths);
            if(Part is null){continue;}
            Text_.Append(Part.Text).Append($"    protected override void {Method}(刻 c){{\n        {Part.Work} w=default;\n        this.{Part.Entries[0]}(ref w,c);\n    }}\n");
        }
        this.Outer(Text_);
        // 放出元ごとの、粒を出す指図と、動きの様子。
        var Spawns=new StringBuilder();
        for(var Index=0;Index<Emitters.Count;Index++){
            var Own=Key(Text(Emitters[Index]["unique"]));
            var Infos=this.Whole.Where(Item=>Item.Type.Name=="NiagaraSpawnInfo"&&Item.Key.StartsWith(Own,StringComparison.Ordinal)).ToArray();
            if(Infos.Length>0){Spawns.Append($"            case {Index}: {string.Concat(Infos.Select(static Item=>$"先.Add(this.S.{Item.Field});"))}break;\n");}
        }
        if(Spawns.Length>0){Text_.Append("    protected override void 出す物(int 元,List<NiagaraSpawnInfo> 先){\n        switch(元){\n").Append(Spawns).Append("        }\n    }\n");}
        var State=this.Whole.Find(static Item=>Item.Key=="SystemExecutionState");
        Text_.Append($"    internal override int 様子(int 元)=>元 switch{{ ");
        for(var Index=0;Index<Emitters.Count;Index++){
            if(this.Whole.Find(Item=>Item.Key==Key(Text(Emitters[Index]["unique"]))+"ExecutionState") is{} Own){Text_.Append($"{Index}=>this.S.{Own.Field},");}
        }
        if(State is null){Text_.Append("_=>0 };\n");}else{Text_.Append($"_=>this.S.{State.Field} }};\n");}
        foreach(var Line in Mouths.Values){Text_.Append("    ").Append(Line).Append('\n');}
        var Made=new List<string>();
        var Machines=this.OnGpu(Emitters);
        for(var Index=0;Index<Emitters.Count;Index++){
            var Look=this.Looks.Write(Emitters[Index],Name=>this.Canonical(Name,false),this.Missing);
            if(Emitters[Index]["light"] is JsonObject){
                Made.Add(new LightEmitter(Emitters[Index],this.Missing).Write(Look));
                continue;
            }
            var Name="";
            if(Machines.Contains(Index)){Name=this.GpuEmitter(Text_,Emitters[Index],Index);}else{Name=this.Emitter(Text_,Emitters[Index],Index);}
            if(Name.Length==0){Made.Add("new 空の放出元()");}else{Made.Add($"new {Name}{{ {this.Setup(Emitters[Index],Emitters[Index]["gpu"]?.GetValue<bool>()==true,Look)} }}");}
        }
        Text_.Append($"    protected override 放出元[] 作る()=>[{string.Join(',',Made)}];\n");
        var Order=this.Order(Emitters);
        if(!Order.SequenceEqual(Enumerable.Range(0,Emitters.Count))){Text_.Append($"    protected override int[] 順=>動かす順;\n    private static readonly int[] 動かす順=[{string.Join(',',Order)}];\n");}
        foreach(var (Name,Fields_) in this.Extra){
            Text_.Append($"    internal struct {Name}{{\n");
            foreach(var Item in Fields_){Text_.Append($"        public {Writer.TypeName(Item.Type)} {Writer.Safe(Item.Id)};\n");}
            Text_.Append("    }\n");
        }
        return $"// tools/UnrealImport が作った。手で直さない。元は {Package} の計算。\n#nullable enable\nusing System.Numerics;\nusing {Namespace[..Namespace.IndexOf('.')]}.UE;\nusing static {Namespace[..Namespace.IndexOf('.')]}.UE.粒の関数;\nnamespace {Namespace};\ninternal sealed class {this.Class}:粒の組{{\n{Text_}}}\n";
    }
    /// <summary>外から変えられる値、口の始めの値、始める前に進めておく時間。</summary>
    private void Outer(StringBuilder To){
        var (Names,Starts)=(new List<string>(),new List<string>());
        foreach(var Item in Rows(this.Source["user"])){
            var Name=Text(Item["name"]).Replace("User.","",StringComparison.Ordinal);
            if(!this.Users.TryGetValue(Key(Name),out var Where)||Item["interface"] is not null||Item["object"] is not null){continue;}
            var Count=Math.Max(Where.Type.Columns,1)*Math.Max(Where.Type.Rows,1);
            byte[] Bytes=[.. Rows(Item["data"]).Select(static One=>(byte)One.GetValue<int>())];
            Array.Resize(ref Bytes,Count*4);
            Names.Add($"new(\"{Name}\",{Where.Offset},{Count},{(Where.Type.Name=="float"?"false":"true")})");
            for(var Index=0;Index<Count;Index++){
                var Part=Bytes.AsSpan(Index*4,4);
                if(Where.Type.Name=="float"){Starts.Add(Real(BinaryPrimitives.ReadSingleLittleEndian(Part)));}else{Starts.Add($"BitConverter.Int32BitsToSingle({BinaryPrimitives.ReadInt32LittleEndian(Part)})");}
            }
        }
        if(Names.Count>0){
            To.Append($"    private static readonly 粒の外の値[] 一覧=[{string.Join(',',Names)}];\n    internal override 粒の外の値[] 外の値=>一覧;\n");
            To.Append($"    protected override float[] 外の値の始め=>[{string.Join(',',Starts)}];\n");
        }
        var Mouths=new SortedDictionary<string,string>(StringComparer.Ordinal);
        var Sees=Rows(this.Source["emitters"]).SelectMany(static Item=>Rows(Item["scripts"])).Any(static Script=>Text(Script["hlslGpu"]).Contains("QuerySceneDepthGPU_",StringComparison.Ordinal));
        void Mouth(string Name,bool Own,string Class,JsonNode? Values){
            this.Looks.Collect(Values);
            if(Sees&&Class=="NiagaraDataInterfaceCollisionQuery"){
                // 画面の奥行きを読むときだけ、ゲームに見える面を描かせる。
                Values=Values?.DeepClone()??new JsonObject();
                Values["奥行きを読む"]=true;
            }
            if(this.Ready.HasClass(Class)){Mouths.TryAdd(this.Canonical(Name,Own),$"new {Class}{this.Ready.Start(Class,Values)}");}
        }
        foreach(var Item in Rows(this.Source["user"])){if(Item["interface"] is{} Own){Mouth(Text(Item["name"]),false,Text(Own["class"]),Own["values"]);}}
        // 設定は、口を名前に入れた側の物が正しい。読む側の物は、入れた側が無いときだけ使う。
        foreach(var Item in this.Interfaces().OrderBy(static Row=>!Makes(Row))){Mouth(Text(Item["name"]),Makes(Item),Text(Item["class"]),Item["values"]);}
        if(Mouths.Count>0){
            To.Append("    protected override 粒の口? 口を作る(string 名)=>名 switch{\n");
            foreach(var (Name,Start) in Mouths){To.Append($"        \"{Name}\"=>{Start},\n");}
            To.Append("        _=>null,\n    };\n");
        }
        var Settings=this.Source["settings"];
        float Number(string Name)=>(float)(Settings?[Name]?.GetValue<double>()??0);
        if(Number("warmupTime")>0){To.Append($"    protected override (float 秒,float 刻み) 予熱=>({Real(Number("warmupTime"))},{Real(Number("warmupTickDelta"))});\n");}
        if(Settings?["bFixedTickDelta"]?.GetValue<bool>()==true){To.Append($"    protected override float 決まった刻み=>{Real(Number("fixedTickDeltaTime"))};\n");}
    }
    /// <summary>放出元の動かし方の設定。</summary>
    private string Setup(JsonNode Item,bool Gpu,string Look){
        var Settings=Item["settings"];
        bool Flag(string Name)=>Settings?[Name]?.GetValue<bool>()==true;
        var Parts=new List<string>{$"名=\"{Text(Item["name"])}\"",$"別名=\"{Text(Item["unique"])}\"","組=this"};
        if(Gpu){Parts.Add("GPU=true");}
        if(this.Readers(Item).Contains(Text(Item["unique"]))){Parts.Add("自分を読む=true");}
        if(Flag("bLocalSpace")){Parts.Add("持ち主の座標=true");}
        if(Flag("bRequiresPersistentIds")){Parts.Add("札あり=true");}
        if(Settings?["randomSeed"]?.GetValue<int>() is{} Seed and not 0){Parts.Add($"RandomSeed={Seed}");}
        var Between=Text(Settings?["interpolatedSpawnMode"]);
        if(Between=="NoInterpolation"&&!(Gpu&&Flag("bGpuAlwaysRunParticleUpdateScript"))){Parts.Add("補間=粒の補間.なし");}else if(Between!="Interpolation"){Parts.Add("補間=粒の補間.全部");}
        if(Look.Length>0){Parts.Add(Look);}
        return string.Join(',',Parts);
    }
    /// <summary>放出元の計算が、粒か格子を読みに行く放出元の名前。</summary>
    private HashSet<string> Readers(JsonNode Item){
        var Result=new HashSet<string>(StringComparer.Ordinal);
        var Own=Text(Item["unique"]);
        string Unique(string Name)=>Text(Rows(this.Source["emitters"]).FirstOrDefault(One=>Text(One["unique"])==Name||Text(One["name"])==Name)?["unique"]);
        foreach(var Row in Rows(Item["scripts"]).SelectMany(static Script=>Rows(Script["interfaces"]))){
            var Name=this.Canonical(Text(Row["name"]),Makes(Row));
            // 設定は、口を名前に入れた側の物を見る。
            var Given=this.Interfaces().Where(One=>this.Canonical(Text(One["name"]),Makes(One))==Name).OrderBy(static One=>!Makes(One)).First()["values"];
            switch(Text(Row["class"])){
                case "NiagaraDataInterfaceParticleRead":
                    if(Text(Given?["emitterBinding"]?["bindingMode"])=="Self"){Result.Add(Name[..Math.Max(Name.IndexOf('.'),0)]);}else{Result.Add(Unique(Text(Given?["emitterBinding"]?["emitterName"])));}
                    break;
                case "NiagaraDataInterfaceGrid3DCollectionReader":Result.Add(Unique(Text(Given?["emitterName"])));break;
            }
        }
        Result.Remove("");
        return Result;
    }
    /// <summary>読まれる放出元が先になる順。互いに読み合うときは、元の順のまま。</summary>
    private List<int> Order(List<JsonNode> Emitters){
        var Result=new List<int>();
        var Names=Emitters.Select(static Item=>Text(Item["unique"])).ToList();
        var Seen=new HashSet<int>();
        void Visit(int Index){
            if(!Seen.Add(Index)){return;}
            foreach(var Name in this.Readers(Emitters[Index])){if(Names.IndexOf(Name) is var At and >=0){Visit(At);}}
            Result.Add(Index);
        }
        for(var Index=0;Index<Emitters.Count;Index++){Visit(Index);}
        return Result;
    }
    /// <summary>名前で結び付けた値を、放出元の中の C# の式にする。</summary>
    private string? Bound(JsonNode? Name,JsonNode[] Scripts,string Word){
        var Path=Text(Name);
        if(Path is "" or "None"){return null;}
        string Cast(string Text_,HlslType Type){
            if(Type.Name==Word){return Text_;}
            if(Word=="bool"){return $"{Text_}!=0";}
            return $"I({Text_})";
        }
        if(this.Fixed.TryGetValue(Key(Path),out var Known)){
            if(Word=="bool"){
                if(Known is "True" or "true" or "1"){return "true";}
                return "false";
            }
            if(float.TryParse(Known,NumberStyles.Float,CultureInfo.InvariantCulture,out var Number)){return ((int)Number).ToString(CultureInfo.InvariantCulture);}
        }
        if(this.Whole.Find(Item=>Item.Key==Key(Path)) is{} Own){return Cast("this.組.S."+Writer.Safe(Own.Field),Own.Type);}
        if(Path.StartsWith("User.",StringComparison.Ordinal)&&this.Users.TryGetValue(Key(Path[5..]),out var User)){
            return Cast($"this.組.今.User.{(User.Type.Name switch{ "bool"=>"B","int"=>"I",_=>"F" })}({User.Offset})",User.Type);
        }
        foreach(var Item in Scripts.Concat(Rows(this.Source["system"])).SelectMany(static Script=>Rows(Script["tuned"]).Concat(Rows(Script["parameters"])).Concat(Rows(Script["baked"])))){
            var Given=Text(Item["name"]);
            if(Key(Given)!=Key(Path)&&!(Given.StartsWith("Emitter.",StringComparison.Ordinal)&&Path.EndsWith(Given[7..],StringComparison.Ordinal))){continue;}
            var Type=TypeOf(Text(Item["type"]));
            if(Value(Type,Item["data"]) is{} Constant){return Cast(Constant,Type);}
        }
        // 回数は、結び付けた値が無ければ、段に書いてある数を使う。
        if(Word=="bool"){this.Missing.Add(T("段の結び付け：","Simulation stage binding: ","Enlace de etapa de simulación: ","模拟阶段绑定：","시뮬레이션 단계 바인딩: ")+Path);}
        return null;
    }
    /// <summary>段の計算と、その前に格子から値を読む関数、後で格子へ書き戻す関数。</summary>
    private static IEnumerable<string> Around(HlslFile File,string Id)=>((string[])["SetupFromIterationSource_"+Id[8..],Id,"TeardownFromIterationSource_"+Id[8..]]).Where(File.Functions.ContainsKey);
    /// <summary>粒の計算の後に続く段を、段の一覧と、段ごとの計算に直す。</summary>
    private void Stages(StringBuilder Body,JsonNode Spawn,string Hlsl,int Index,IReadOnlyList<Kept> Particle,JsonNode[] Scripts,SortedDictionary<string,string> Mouths){
        var List=Rows(Spawn["simulationStageMetaData"]).ToList();
        if(List.Count<2&&Rows(List.FirstOrDefault()?["outputDestinations"]).FirstOrDefault() is null){return;}
        var (Table,States,Calls)=(new StringBuilder(),new StringBuilder(),new StringBuilder());
        for(var Number=0;Number<List.Count;Number++){
            var Item=List[Number];
            string Names(string Member)=>string.Join(',',Rows(Item[Member]).Select(One=>$"\"{this.Canonical(Text(One),false)}\""));
            var Shape=Text(Item["gpuDispatchType"]) switch{"TwoD"=>2,"ThreeD"=>3,_=>1};
            var Over=Text(Item["iterationSourceType"]) switch{"DataInterface"=>"口","DirectSet"=>"数",_=>"粒"};
            var When=Text(Item["executeBehavior"]) switch{"OnSimulationReset"=>"始めだけ","NotOnSimulationReset"=>"始めのほか",_=>"いつも"};
            Table.Append($"        new(\"{Text(Item["simulationStageName"])}\",段の相手.{Over},段の時.{When},{(Item["bWritesParticles"]?.GetValue<bool>()==true?"true":"false")},{Shape},\"{this.Canonical(Text(Item["iterationDataInterface"]),false)}\",[{Names("inputDataInterfaces")}],[{Names("outputDestinations")}]),\n");
            if(Number==0){continue;}
            var Enabled=this.Bound(Item["enabledBinding"],Scripts,"bool")??"true";
            var Times=this.Bound(Item["numIterationsBinding"],Scripts,"int")??Text(Item["numIterations"]);
            string Side(string Axis)=>this.Bound(Item[$"elementCount{Axis}Binding"],Scripts,"int")??Math.Max(Item["elementCount"]?[Axis.ToLowerInvariant()]?.GetValue<int>()??0,1).ToString(CultureInfo.InvariantCulture);
            var Size="default";
            if(Over=="数"){Size=$"new({Side("X")},{Side("Y")},{Side("Z")})";}
            if(Enabled!="true"||Times!="1"||Size!="default"){States.Append($"        {Number}=>new({Enabled},{Times},{Size}),\n");}
            // 組み立てるときに切ってある段は、計算を書かない。
            if(Enabled=="false"){continue;}
            var Prefix=$"段{Number}_";
            if(Text(Item["gpuDirectDispatchElementType"])=="NumGroups"){
                // 組ごとにまとめて行う計算（高速フーリエ変換）は、まだ直せない。使われたときに知らせる。
                Calls.Append($"            case {Number}: c.未対応(\"段：{Text(Item["simulationStageName"])}\");break;\n");
                continue;
            }
            var Start=$"SimulateMapSimStage{Number}_";
            var Part=this.Translate(Hlsl,Defines(true,Number,(Shape-1).ToString(CultureInfo.InvariantCulture)),File=>File.Functions.Keys.Where(Id=>Id.StartsWith(Start,StringComparison.Ordinal)).Take(1).SelectMany(Id=>Around(File,Id)),Prefix,Index,Particle,Scripts,Mouths);
            if(Part is null){this.Missing.Add(T($"段「{Text(Item["simulationStageName"])}」の計算がありません。",$"There is no script for stage \"{Text(Item["simulationStageName"])}\".",$"No hay script para la etapa «{Text(Item["simulationStageName"])}».",$"阶段“{Text(Item["simulationStageName"])}”没有脚本。",$"'{Text(Item["simulationStageName"])}' 단계의 계산이 없습니다."));continue;}
            Body.Append(Part.Text);
            Calls.Append($"            case {Number}: this.{Prefix}行う(ref p,c);break;\n");
            Body.Append($"    private void {Prefix}行う(ref 粒 p,刻 c){{\n        {Part.Work} w=default;\n{string.Concat(Part.Entries.Select(static One=>$"        this.{One}(ref p,ref w,c);\n"))}    }}\n");
        }
        Body.Append($"    protected override 粒の段[] 段=>段の表;\n    private static readonly 粒の段[] 段の表=[\n{Table}    ];\n");
        if(States.Length>0){Body.Append($"    protected override 段の様子 段の今(int 番)=>番 switch{{\n{States}        _=>new(true,1,default),\n    }};\n");}
        if(Calls.Length>0){Body.Append($"    protected override void 段を行う(int 番,ref 粒 p,刻 c){{\n        switch(番){{\n{Calls}        }}\n    }}\n");}
    }
    /// <summary>1 コマ前の値（Previous の付いた値）へ、今の値を写す文。</summary>
    private static string Previous(IReadOnlyList<Kept> Particle,string Own){
        const string Mark="Previous.";
        var Result=new StringBuilder();
        foreach(var Item in Particle){
            var At=Item.Name.LastIndexOf(Mark,StringComparison.Ordinal);
            if(At<0||At>0&&Item.Name[At-1]!='.'){continue;}
            var From=Item.Name.Remove(At,Mark.Length);
            if(Particle.FirstOrDefault(One=>One.Name==From&&One.Type.Name==Item.Type.Name) is{} Now){Result.Append($"{Own}{Writer.Safe(Item.Field)}={Own.Trim()}{Writer.Safe(Now.Field)};\n");}
        }
        return Result.ToString();
    }
    private string Emitter(StringBuilder To,JsonNode Item,int Index){
        if(Item["enabled"]?.GetValue<bool>()==false){return "";}
        var Gpu=Item["gpu"]?.GetValue<bool>()==true;
        JsonNode[] Scripts=[.. Rows(Item["scripts"])];
        JsonNode? Find(params string[] Usages)=>Scripts.FirstOrDefault(One=>Usages.Contains(Text(One["usage"])));
        JsonNode? Spawn;
        if(Gpu){Spawn=Find("ParticleGPUComputeScript");}else{Spawn=Find("ParticleSpawnScriptInterpolated","ParticleSpawnScript");}
        if(Spawn is null){this.Missing.Add(T($"放出元「{Text(Item["name"])}」に計算がありません。",$"Emitter \"{Text(Item["name"])}\" has no script.",$"El emisor «{Text(Item["name"])}» no tiene script.",$"发射器“{Text(Item["name"])}”没有脚本。",$"이미터 '{Text(Item["name"])}'에 계산이 없습니다."));return "";}
        var Particle=this.Attributes(Spawn);
        var Name="元"+Index.ToString(CultureInfo.InvariantCulture)+"_"+FieldName(Text(Item["unique"]));
        var Body=new StringBuilder();
        var Mouths=new SortedDictionary<string,string>(StringComparer.Ordinal);
        Fields(Body,"粒",Particle,"    ");
        Lookup(Body,Particle,"p.","internal override Vector4 値(int 粒の番,int 番){\n        ref var p=ref this.見る[粒の番];\n        switch(番){","    ");
        if(Particle.Exists(static One=>One is{Key:"ID",Type.Name:"NiagaraID"})){Body.Append("    protected override void 番号を付ける(ref 粒 p,NiagaraID 札)=>p.ID=札;\n    protected override NiagaraID 札(ref 粒 p)=>p.ID;\n");}
        if(Particle.Exists(static One=>One.Key=="UniqueID")){Body.Append("    protected override void 通し番号を付ける(ref 粒 p,int 番号)=>p.UniqueID=番号;\n");}
        void Run(Part? Part,string Method,int Entry){
            if(Part is null||Entry>=Part.Entries.Count){return;}
            // UE は、動かす計算の前に、「前の値」へ今の値を写す。読み込みの中にある文なので、ここで書く。
            var Before="";
            if(Method=="動く"){Before=Previous(Particle,"        p.");}
            Body.Append($"    protected override void {Method}(ref 粒 p,刻 c){{\n{Before}        {Part.Work} w=default;\n        this.{Part.Entries[Entry]}(ref p,ref w,c);\n    }}\n");
        }
        var Which="hlsl";
        if(Gpu){Which="hlslGpu";}
        var Hlsl=Text(Spawn[Which]);
        // 生まれる段と刻みの段は、1 つの文に入っていることが多い。
        var Both=Hlsl.Contains("void SimulateMapSpawn(",StringComparison.Ordinal);
        if(Both){
            var Part=this.Translate(Hlsl,Defines(Gpu,0),static File=>((string[])["SimulateMapSpawn","SimulateMapUpdate"]).Where(File.Functions.ContainsKey),"",Index,Particle,Scripts,Mouths);
            if(Part is not null){Body.Append(Part.Text);}
            Run(Part,"生まれる",0);
            Run(Part,"動く",1);
        }else{
            var First=this.Translate(Hlsl,Defines(Gpu,0),static File=>((string[])["Simulate"]).Where(File.Functions.ContainsKey),"生_",Index,Particle,Scripts,Mouths);
            if(First is not null){Body.Append(First.Text);}
            Run(First,"生まれる",0);
            if(Find("ParticleUpdateScript") is{} Update){
                var Next=this.Translate(Text(Update["hlsl"]),Defines(false,0),static File=>((string[])["Simulate"]).Where(File.Functions.ContainsKey),"",Index,Particle,Scripts,Mouths);
                if(Next is not null){Body.Append(Next.Text);}
                Run(Next,"動く",0);
            }
        }
        if(Gpu){this.Stages(Body,Spawn,Hlsl,Index,Particle,Scripts,Mouths);}
        foreach(var Line in Mouths.Values){Body.Append("    ").Append(Line).Append('\n');}
        To.Append($"    private sealed class {Name}:放出元<{Name}.粒>{{\n        internal required {this.Class} 組;\n").Append(Indent(Body.ToString())).Append("    }\n");
        return Name;
    }
}
