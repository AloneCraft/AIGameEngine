using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>つまみを形で見せる物（ControlRigControlActor）の、形と色の表を作る。使う図の分だけを書く。</summary>
internal sealed class ControlShapes(Source Source,Names Names,Action<string> Miss){
    /// <summary>骨組みの書き出しの中で、形の一覧を指す行。</summary>
    internal const string LibraryRow="LIBRARY";
    private sealed record Shape(string Mesh,string Material,string Parameter,string Place);
    private readonly SortedDictionary<string,string> Rigs=new(StringComparer.Ordinal);
    /// <summary>図が組み立てのときに作るつまみの、形の表。</summary>
    private readonly SortedDictionary<string,string> Made=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Dictionary<string,Shape>> Libraries=new(StringComparer.Ordinal);
    /// <summary>置いた物に付ける値。相手か図が無ければ、何も見せない物なので空。</summary>
    internal JsonObject? Of(UnrealObject Item){
        var Rig=Source.Package(UnrealText.Reference(UnrealText.Struct(Item.Get("ControlRigAssetReference")).GetValueOrDefault("BlueprintRigClass"))??UnrealText.Reference(Item.Get("ControlRigClass"))??"");
        if(UnrealText.Reference(Item.Get("ActorToTrack")) is not {Length:>0} Target||Rig.Length==0){return null;}
        if(!this.Rigs.ContainsKey(Rig)){this.Rigs.Add(Rig,this.Read(Rig,Item));}
        return new(){["相手"]=Names.ObjectName(Target),["図"]=Rig,["動かす"]=UnrealText.Bool(Item.Get("bRefreshOnTick"),true),["影"]=UnrealText.Bool(Item.Get("bCastShadows"),false)};
    }
    private string Read(string Rig,UnrealObject Item){
        if(Item.Get("MaterialOverride") is not null){Miss(T("つまみの形：置いた物ごとの材質","Control shape: per-object material overrides","Forma de control: material propio de cada objeto colocado","控制器形状：按放置对象区分的材质","컨트롤 모양: 배치한 객체별 머티리얼"));}
        var Path_=Source.File(Rig,".rig.json");
        if(!File.Exists(Path_)){
            Miss(T("操る図の骨組みの書き出しが無い：","No export for the Control Rig skeleton: ","Falta la exportación del esqueleto del Control Rig: ","缺少控制绑定图骨架的导出：","컨트롤 릭 뼈대의 내보내기가 없음: ")+Rig);
            return "[]";
        }
        using var Json=JsonDocument.Parse(File.ReadAllBytes(Path_));
        var Rows=Json.RootElement.EnumerateArray().ToArray();
        // 後から足した一覧が優先される。無い名前は、先頭の一覧の既定の形になる。
        string[] Known=[.. Rows.Where(static Row=>Row.GetProperty("type").GetString()==LibraryRow).Select(static Row=>UnrealImport.Source.Package(Row.GetProperty("name").GetString()!))];
        if(Known.Length==0){
            Miss(T("つまみの形の一覧が無い：","No control shape library: ","Falta la biblioteca de formas de control: ","缺少控制器形状库：","컨트롤 모양 목록이 없음: ")+Rig);
            return "[]";
        }
        this.ReadMade(Rig,Known);
        var Text=new StringBuilder("[\n");
        foreach(var Row in Rows){
            if(Row.GetProperty("type").GetString()!="CONTROL"){continue;}
            var Settings=UnrealText.Struct(Row.GetProperty("settings").GetString());
            string Word(string Name)=>Names.Enum(UnrealText.Unquote(Settings.GetValueOrDefault(Name,"")));
            if(Word("AnimationType")=="AnimationChannel"||Word("ControlType")=="Bool"){continue;}
            var Name_=UnrealText.Unquote(Settings.GetValueOrDefault("ShapeName",""));
            Shape? Found=null;
            foreach(var Library in Known.Reverse()){Found??=this.Shapes(Library).GetValueOrDefault(Name_[(Name_.LastIndexOf('.')+1)..].ToLowerInvariant());}
            Found??=this.Shapes(Known[0]).GetValueOrDefault("");
            if(Found is null){
                Miss(T("つまみの形：","Control shape: ","Forma de control: ","控制器形状：","컨트롤 모양: ")+Name_);
                continue;
            }
            Names.Assets.Add(Source.Package(Found.Mesh));
            Names.Assets.Add(Source.Package(Found.Material));
            Text.Append("            new(").Append(string.Join(",",Names.Quote(Row.GetProperty("name").GetString()!),Names.Quote(Found.Mesh),Names.Quote(Found.Material),Names.Quote(Found.Parameter),Found.Place,
                Place(Values(Row,"location",0),Values(Row,"rotation",0),Values(Row,"scale",1)),
                Names.Literal(new("struct","/Script/CoreUObject.LinearColor"),Settings.GetValueOrDefault("ShapeColor","")),
                Flag(UnrealText.Bool(Settings.GetValueOrDefault("bShapeVisible"),true)),Flag(Word("AnimationType")=="ProxyControl"&&Word("ShapeVisibility")=="BasedOnSelection"))).Append("),\n");
        }
        return Text.Append("        ]").ToString();
    }
    /// <summary>図がつまみを作るときは、図に書いてある名前の形と、既定の形を表にする。</summary>
    private void ReadMade(string Rig,string[] Known){
        var File_=Source.File(Rig,".t3d");
        if(!File.Exists(File_)){return;}
        var Graph=UnrealText.ReadFile(File_);
        if(!Graph.Contains("RigUnit_HierarchyAddControl",StringComparison.Ordinal)){return;}
        var Text=new StringBuilder("new(StringComparer.Ordinal){\n");
        var Written=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Library in Known.Reverse()){
            foreach(var (Name,Found) in this.Shapes(Library)){
                // 名前の無い形は、先頭の一覧の物だけを使う。
                if(Name.Length==0){
                    if(Library!=Known[0]){continue;}
                }else if(!Graph.Contains("DefaultValue=\""+Name+"\"",StringComparison.OrdinalIgnoreCase)){continue;}
                if(!Written.Add(Name)){continue;}
                Names.Assets.Add(Source.Package(Found.Mesh));
                Names.Assets.Add(Source.Package(Found.Material));
                Text.Append("            [").Append(Names.Quote(Name)).Append("]=new(\"\",").Append(string.Join(",",Names.Quote(Found.Mesh),Names.Quote(Found.Material),Names.Quote(Found.Parameter),Found.Place)).Append(",置き.無,default,true,false),\n");
            }
        }
        this.Made.Add(Rig,Text.Append("        }").ToString());
    }
    private static float[] Values(JsonElement Row,string Part,float Default){
        if(Row.TryGetProperty("shape",out var Shape_)){return [.. Shape_.GetProperty(Part).EnumerateArray().Select(static Item=>(float)Item.GetDouble())];}
        if(Part=="rotation"){return [0,0,0,1];}
        return [Default,Default,Default];
    }
    private static string Flag(bool Value){
        if(Value){return "true";}
        return "false";
    }
    private static string Place(float[] Location,float[] Rotation,float[] Scale){
        static string Join(float[] Row)=>string.Join(',',Row.Select(static Item=>Item.ToString("R",CultureInfo.InvariantCulture)+"f"));
        return "new(new("+Join(Location)+"),new("+Join(Rotation)+"),new("+Join(Scale)+"))";
    }
    /// <summary>形の一覧 1 つ。名前は小文字にして引く。空の名前は、既定の形。</summary>
    private Dictionary<string,Shape> Shapes(string Library){
        if(this.Libraries.TryGetValue(Library,out var Ready)){return Ready;}
        var Result=new Dictionary<string,Shape>(StringComparer.Ordinal);
        this.Libraries.Add(Library,Result);
        var File_=Source.File(Library,".t3d");
        if(!File.Exists(File_)){
            Miss(T("つまみの形の一覧の書き出しが無い：","No export for the control shape library: ","Falta la exportación de la biblioteca de formas de control: ","缺少控制器形状库的导出：","컨트롤 모양 목록의 내보내기가 없음: ")+Library);
            return Result;
        }
        var Item=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
        var (Material,Parameter)=(UnrealText.Reference(Item.Get("DefaultMaterial"))??"",UnrealText.Unquote(Item.Get("MaterialColorParameter")??""));
        void Add(string Name,string Text){
            var Row=UnrealText.Struct(Text);
            if(UnrealText.Reference(Row.GetValueOrDefault("ShapeProxy")) is not {} Mesh){return;}
            var At=UnrealText.Struct(Row.GetValueOrDefault("Transform"));
            float[] Numbers(string Part,string Axes,float Default){
                var Given=UnrealText.Struct(At.GetValueOrDefault(Part));
                return [.. Axes.Select(Axis=>{
                    var Missing=Default;
                    if(Axis=='W'){Missing=1;}
                    return (float)UnrealText.Number(Given.GetValueOrDefault(Axis.ToString()),Missing);
                })];
            }
            Result.TryAdd(Name,new(Mesh,Material,Parameter,Place(Numbers("Translation","XYZ",0),Numbers("Rotation","XYZW",0),Numbers("Scale3D","XYZ",1))));
        }
        foreach(var (_,Row) in Item.Rows("Shapes")){Add(UnrealText.Unquote(UnrealText.Struct(Row).GetValueOrDefault("ShapeName","")).ToLowerInvariant(),Row);}
        if(Item.Get("DefaultShape") is {} Plain){
            Add(UnrealText.Unquote(UnrealText.Struct(Plain).GetValueOrDefault("ShapeName","")).ToLowerInvariant(),Plain);
            Add("",Plain);
        }
        return Result;
    }
    internal void Write(StringBuilder Text){
        Text.Append("internal static class 操りの印の表{\n    internal static readonly Dictionary<string,つまみの形[]> 全部=new(StringComparer.Ordinal){\n");
        foreach(var (Rig,Rows) in this.Rigs){Text.Append("        [").Append(Names.Quote(Rig)).Append("]=").Append(Rows).Append(",\n");}
        Text.Append("    };\n    /// <summary>図が作るつまみの、形の名前（小文字）と形。</summary>\n    internal static readonly Dictionary<string,Dictionary<string,つまみの形>> 作る形=new(StringComparer.Ordinal){\n");
        foreach(var (Rig,Rows) in this.Made){Text.Append("        [").Append(Names.Quote(Rig)).Append("]=").Append(Rows).Append(",\n");}
        Text.Append("    };\n}\n");
    }
}
