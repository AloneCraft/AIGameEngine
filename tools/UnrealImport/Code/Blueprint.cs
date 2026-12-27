using System.Text.Json;
namespace AIGameEngine.UnrealImport.Code;
/// <param name="Context">状態木の節で、持ち主や操り手がひとりでに入る変数か。</param>
internal sealed record Variable(string Raw,string Name,GraphType Type,bool Context=false);
/// <summary>図の関数や出来事の形。</summary>
internal sealed record Signature(string Name,List<(string Name,GraphType Type)> Inputs,List<(string Name,GraphType Type)> Outputs){
    /// <summary>この線の名前だけで、関数の名前が決まる。</summary>
    internal string Method=>Names.Identifier(this.Name);
}
internal sealed record TimeLine(string Name,double Length,bool Loop,bool AutoPlay,bool FromEnd,List<(string Name,string Kind,List<string> Keys)> Tracks);
/// <summary>C# に直す Blueprint 1 つ。</summary>
internal sealed class BlueprintCode{
    internal required string Package { get; init; }
    /// <summary>C# のクラスの名前。変数を持つ ECS の部品も、同じ名前にする。</summary>
    internal required string Name { get; init; }
    internal required string ParentPath { get; init; }
    internal BlueprintCode? Parent { get; set; }
    internal bool Interface=>this.ParentPath.EndsWith(".Interface",StringComparison.Ordinal);
    internal List<Variable> Variables { get; }=[];
    /// <summary>部品の変数。値は部品の物なので、ECS には持たない。</summary>
    internal HashSet<string> Components { get; }=new(StringComparer.OrdinalIgnoreCase);
    internal List<Graph> Events { get; }=[];
    internal List<Graph> Functions { get; }=[];
    /// <summary>体の姿勢を作る図（AnimGraph）。</summary>
    internal Graph? Poses { get; private set; }
    internal Dictionary<string,UnrealObject> Macros { get; }=new(StringComparer.Ordinal);
    /// <summary>UE の名前は大文字と小文字を区別しない。</summary>
    internal Dictionary<string,Signature> Signatures { get; }=new(StringComparer.OrdinalIgnoreCase);
    internal List<string> Interfaces { get; }=[];
    internal List<TimeLine> TimeLines { get; }=[];
    /// <summary>画面の部品の値を、毎フレーム、関数か変数から読む結びつき。</summary>
    internal List<(string Part,string Property,string Function,string Variable)> Bindings { get; }=[];
    internal bool IsWidget { get; private set; }
    /// <summary>画面の動きの変数。値は動きの表の鍵なので、ECS には持たない。</summary>
    internal HashSet<string> Animations { get; }=new(StringComparer.Ordinal);
    internal UnrealObject? Defaults { get; private set; }
    internal IEnumerable<BlueprintCode> Chain(){
        for(var Item=this;Item is not null;Item=Item.Parent){ yield return Item; }
    }
    internal (BlueprintCode Owner,Variable Variable)? FindVariable(string Raw){
        foreach(var Item in this.Chain()){
            if(Item.Variables.Find(Entry=>Entry.Raw.Equals(Raw,StringComparison.OrdinalIgnoreCase)) is { } Found){ return (Item,Found); }
        }
        return null;
    }
    /// <summary>変数か部品の、宣言したとおりの名前。図の中では、大文字と小文字が違うことがある。</summary>
    internal string? Declared(string Raw){
        if(this.FindVariable(Raw) is { } Known){ return Known.Variable.Name; }
        foreach(var Item in this.Chain()){
            if(Item.Components.TryGetValue(Raw,out var Found)){ return Names.Identifier(Found); }
        }
        return null;
    }
    internal bool HasComponent(string Raw)=>this.Chain().Any(Item=>Item.Components.Contains(Raw));
    internal (BlueprintCode Owner,Signature Signature)? FindFunction(string Name){
        foreach(var Item in this.Chain()){
            if(Item.Signatures.TryGetValue(Name,out var Found)){ return (Item,Found); }
        }
        return null;
    }
    internal static BlueprintCode? Load(Source Source,string Package,string File_,string Name){
        var Root=UnrealText.Parse(UnrealText.ReadFile(File_)).Children.FirstOrDefault();
        if(Package.EndsWith(Conversion.DirectorSuffix,StringComparison.Ordinal)){ Root=Root?.Children.Find(static Item=>Item.Class=="/Script/Engine.Blueprint"); }
        if(Root is null){ return null; }
        var Result=new BlueprintCode{ Package=Package,Name=Name,ParentPath=UnrealText.Reference(Root.Get("ParentClass"))??"" };
        Result.Fill(Source,Root);
        return Result;
    }
    private UnrealObject? Root;
    private void Fill(Source Source,UnrealObject Root){
        this.Root=Root;
        foreach(var (Key,Value) in Root.Properties){
            if(Key.StartsWith("NewVariables(",StringComparison.Ordinal)){
                var Values=UnrealText.Struct(Value);
                var Raw=UnrealText.Unquote(Values.GetValueOrDefault("VarName",""));
                this.Variables.Add(new(Raw,Names.Identifier(Raw),GraphType.Read(UnrealText.Struct(Values.GetValueOrDefault("VarType")),""),Graph.LocalizedText(Values.GetValueOrDefault("Category",""))=="Context"));
            } else if(Key.StartsWith("MacroGraphs(",StringComparison.Ordinal)&&this.GraphOf(Value) is { } Macro){
                this.Macros[Macro.Name]=Macro;
            } else if(Key.StartsWith("Bindings(",StringComparison.Ordinal)){
                var Values=UnrealText.Struct(Value);
                string Get(string Name)=>UnrealText.Unquote(Values.GetValueOrDefault(Name,""));
                var (Function,Source_)=(Get("FunctionName"),"");
                if(Values.GetValueOrDefault("Kind")!="Function"){ (Function,Source_)=("",Get("SourceProperty")); }
                this.Bindings.Add((Get("ObjectName"),Get("PropertyName"),Function,Source_));
            } else if(Key.StartsWith("ImplementedInterfaces(",StringComparison.Ordinal)){
                this.Interfaces.Add(Source.Package(UnrealText.Reference(UnrealText.Struct(Value).GetValueOrDefault("Interface"))??""));
            }
        }
        this.ReadParts(Source);
        this.IsWidget=Root.Class==Widgets.BlueprintClass;
        if(this.IsWidget){
            this.Components.UnionWith(Widgets.Names(Root));
            this.Animations.UnionWith(Widgets.Animations(Root).Select(static Item=>Item.Name));
            this.Components.UnionWith(this.Animations);
        }
        this.ReadTimeLines(Source);
    }
    private UnrealObject? GraphOf(string Value){
        var Name=UnrealText.Reference(Value)??"";
        Name=Name[(Name.LastIndexOfAny([':','.'])+1)..];
        return this.Root!.Children.Find(Item=>Item.Class=="/Script/Engine.EdGraph"&&Item.Name==Name);
    }
    /// <summary>図を読む。ほかの Blueprint のマクロを使うので、全部を読み終えてから呼ぶ。</summary>
    internal void ReadGraphs(Func<string,UnrealObject?> Macro,Action<string> Miss){
        foreach(var (Key,Value) in this.Root!.Properties){
            if(Key.StartsWith("UbergraphPages(",StringComparison.Ordinal)&&this.GraphOf(Value) is { } Page){
                this.Events.Add(Graph.Read(Page,Macro,Miss));
            } else if(Key.StartsWith("FunctionGraphs(",StringComparison.Ordinal)&&this.GraphOf(Value) is { } Function){
                this.Functions.Add(Graph.Read(Function,Macro,Miss));
            } else if(Key.StartsWith("ImplementedInterfaces(",StringComparison.Ordinal)){
                foreach(var Item in UnrealText.Struct(UnrealText.Struct(Value).GetValueOrDefault("Graphs")).Values){
                    if(this.GraphOf(Item) is { } Inside){ this.Functions.Add(Graph.Read(Inside,Macro,Miss)); }
                }
            }
        }
        if(this.Root.Children.Find(static Item=>Item.Class=="/Script/AnimGraph.AnimationGraph"&&Item.Name=="AnimGraph") is { } Poses){ this.Poses=Graph.Read(Poses,Macro,Miss); }
        this.Root=null;
        foreach(var Graph_ in this.Functions){
            var Entry=Graph_.Nodes.Find(static Node=>Node.Kind=="K2Node_FunctionEntry");
            if(Entry is null){ continue; }
            var Outputs=Graph_.Nodes.Find(static Node=>Node.Kind=="K2Node_FunctionResult")?.DataIn??[];
            this.Signatures[Graph_.Name]=new(Graph_.Name,[.. Entry.DataOut.Select(static Pin=>(Pin.Name,Pin.Type))],[.. Outputs.Select(static Pin=>(Pin.Name,Pin.Type))]);
        }
        foreach(var Node in this.Events.SelectMany(static Item=>Item.Nodes)){
            var Name=EventName(Node);
            if(Name.Length>0){ this.Signatures.TryAdd(Name,new(Name,[.. Parameters(Node).Select(static Pin=>(Pin.Name,Pin.Type))],[])); }
        }
    }
    internal static IEnumerable<GraphPin> Parameters(GraphNode Event)=>Event.DataOut.Where(static Pin=>Pin.Name!="OutputDelegate");
    /// <summary>出来事の節が作るメソッドの名前。出来事でなければ空。</summary>
    internal static string EventName(GraphNode Node)=>Node.Kind switch{
        "K2Node_Event"=>Node.Member("EventReference").Name,
        "K2Node_CustomEvent"=>Node.Text("CustomFunctionName"),
        "K2Node_ComponentBoundEvent"=>Node.Text("ComponentPropertyName")+"_"+Node.Text("DelegatePropertyName"),
        "K2Node_ActorBoundEvent"=>Node.Text("DelegatePropertyName")+"_"+Node.Number,
        _=>"",
    };
    private void ReadParts(Source Source){
        var File_=Source.File(this.Package,".parts.json");
        if(this.Package.EndsWith(Conversion.DirectorSuffix,StringComparison.Ordinal)){ File_=Source.File(this.Package[..^Conversion.DirectorSuffix.Length],".director.json"); }
        if(!File.Exists(File_)){ return; }
        using var Document=JsonDocument.Parse(File.ReadAllText(File_));
        foreach(var Row in Document.RootElement.GetProperty("components").EnumerateArray()){ this.Components.Add(Row.GetProperty("name").GetString()!); }
        this.Defaults=UnrealText.Parse(Document.RootElement.GetProperty("defaults").GetString()!).Children.FirstOrDefault();
    }
    private void ReadTimeLines(Source Source){
        var File_=Source.File(this.Package,".timelines.json");
        if(this.Package.EndsWith(Conversion.LevelSuffix,StringComparison.Ordinal)){ File_=Source.File(this.Package[..^Conversion.LevelSuffix.Length],".level.timelines.json"); }
        if(!File.Exists(File_)){ return; }
        using var Document=JsonDocument.Parse(File.ReadAllText(File_));
        foreach(var Row in Document.RootElement.EnumerateArray()){
            var Values=UnrealText.Parse(Row.GetProperty("text").GetString()!).Children.FirstOrDefault();
            if(Values is null){ continue; }
            var Curves=new Dictionary<string,List<string>>(StringComparer.Ordinal);
            foreach(var Curve in Row.GetProperty("curves").EnumerateObject()){ Curves[Curve.Name]=Keys(Curve.Value.GetString()!); }
            var Tracks=new List<(string,string,List<string>)>();
            foreach(var (Key,Value) in Values.Properties){
                foreach(var (Kind,Property) in (ReadOnlySpan<(string,string)>)[("Float","CurveFloat"),("Vector","CurveVector"),("LinearColor","CurveLinearColor"),("Event","CurveKeys")]){
                    if(!Key.StartsWith(Kind+"Tracks(",StringComparison.Ordinal)){ continue; }
                    var Track=UnrealText.Struct(Value);
                    var Path=UnrealText.Reference(Track.GetValueOrDefault(Property))??"";
                    Tracks.Add((UnrealText.Unquote(Track.GetValueOrDefault("TrackName","")),Kind,Curves.GetValueOrDefault(Path)??[]));
                }
            }
            var Name=Row.GetProperty("name").GetString()!;
            if(Name.EndsWith("_Template",StringComparison.Ordinal)){ Name=Name[..^9]; }
            this.TimeLines.Add(new(Name,UnrealText.Number(Values.Get("TimelineLength"),5),UnrealText.Bool(Values.Get("bLoop"),false),UnrealText.Bool(Values.Get("bAutoPlay"),false),false,Tracks));
        }
    }
    /// <summary>曲線の点を「時刻,値,入る傾き,出る傾き,種類」の並びにする。色や位置の曲線は、成分ごとに 1 本。</summary>
    private static List<string> Keys(string Text)=>[.. Lines(Text).Select(static Line=>string.Join(",",Line.Select(static Item=>"new("+string.Join(",",Item[..4].Select(Names.Number))+","+(int)Item[4]+")")))];
    /// <summary>曲線の素材の点。1 つの点は、時刻、値、入る傾き、出る傾き、種類（0 が段、1 が直線、2 が滑らか）。</summary>
    internal static List<double[][]> Lines(string Text){
        var Result=new List<double[][]>();
        var Curve=UnrealText.Parse(Text).Children.FirstOrDefault();
        if(Curve is null){ return Result; }
        foreach(var (Key,Value) in Curve.Properties){
            if(!Key.StartsWith("FloatCurve",StringComparison.Ordinal)){ continue; }
            Result.Add([.. UnrealText.Struct(UnrealText.Struct(Value).GetValueOrDefault("Keys")).Values.Select(static Item=>{
                var Point=UnrealText.Struct(Item);
                double Read(string Name)=>UnrealText.Number(Point.GetValueOrDefault(Name),0);
                var Kind=Point.GetValueOrDefault("InterpMode","RCIM_Linear") switch{ "RCIM_Cubic"=>2,"RCIM_Constant"=>0,_=>1 };
                return new[]{ Read("Time"),Read("Value"),Read("ArriveTangent"),Read("LeaveTangent"),Kind };
            })]);
        }
        return Result;
    }
}
