using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// 音の図（MetaSound、Sound Cue）を C# に直す。節 1 つが <c>UE見本.UE.音の節</c> の型 1 つになり、
/// 図は「節を、つながりの順に動かす」C# になる。書く場所は <c>画面/変換/音の図.g.cs</c>。
/// </summary>
internal sealed partial class Sounds(Source Source){
    [GeneratedRegex("[^A-Za-z0-9]+")]private static partial Regex Symbols();
    /// <summary>図の中で使う波形。</summary>
    internal SortedSet<string> Used { get; }=new(StringComparer.Ordinal);
    internal int Count { get; private set; }
    /// <summary>図で作る音か。</summary>
    internal static bool Is(string File_){
        if(!File.Exists(File_)){ return false; }
        using var Reader=new StreamReader(File_,true);
        var Line=Reader.ReadLine()??"";
        return Line.Contains("Class=/Script/MetasoundEngine.MetaSoundSource ",StringComparison.Ordinal)||Line.Contains("Class=/Script/Engine.SoundCue ",StringComparison.Ordinal);
    }
    private static bool IsBank(string File_){
        using var Reader=new StreamReader(File_,true);
        return (Reader.ReadLine()??"").Contains("Class=/Script/WaveTable.WaveTableBank ",StringComparison.Ordinal);
    }
    internal void Write(IEnumerable<string> Packages){
        var Classes=new StringBuilder();
        var Table=new StringBuilder();
        var Banks=new StringBuilder();
        var Names=new HashSet<string>(StringComparer.Ordinal);
        foreach(var Package in Packages.Order(StringComparer.Ordinal)){
            var File_=Source.File(Package,".t3d");
            if(IsBank(File_)){
                this.Bank(Package,Banks);
                continue;
            }
            if(!Is(File_)){ continue; }
            var Item=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
            this.Count++;
            if(Item.Class.EndsWith(".SoundCue",StringComparison.Ordinal)){
                Table.Append("        [").Append(Quote(Package)).Append("]=static ()=>").Append(this.Cue(Item)).Append(",\n");
                continue;
            }
            var Name=Identifier(Package[(Package.LastIndexOf('/')+1)..]);
            while(!Names.Add(Name)){ Name+="_"; }
            this.Graph(Package,Name,Item,Classes);
            Table.Append("        [").Append(Quote(Package)).Append("]=static ()=>new ").Append(Name).Append("(),\n");
        }
        var Text=new StringBuilder("// tools/UnrealImport が作った。手で直さない。\n");
        Text.Append("using ").Append(Source.Root).Append(".UE;\nusing ").Append(Source.Root).Append(".UE.音の節;\nnamespace ").Append(Source.Root).Append(".変換;\ninternal static class 音の図の表{\n");
        Text.Append("    internal static readonly Dictionary<string,Func<音の図>> 全部=new(StringComparer.Ordinal){\n").Append(Table).Append("    };\n");
        Text.Append("    internal static readonly Dictionary<string,float[][]> 波の表=new(StringComparer.Ordinal){\n").Append(Banks).Append("    };\n}\n").Append(Classes);
        UnrealImport.Source.Write(Path.Combine(Source.Game,"画面","変換","音の図.g.cs"),Text.ToString());
    }
    private static string Quote(string Text)=>"\""+Text.Replace("\\","\\\\",StringComparison.Ordinal).Replace("\"","\\\"",StringComparison.Ordinal)+"\"";
    private static string Unquote(string? Text)=>(Text??"").Trim().Trim('"');
    private static string Identifier(string Name){
        var Result=Symbols().Replace(Name,"_").Trim('_');
        if(Result.Length==0||char.IsAsciiDigit(Result[0])){ Result="_"+Result; }
        return Result;
    }
    private static string Real(string? Text)=>UnrealText.Number(Text,0).ToString("0.######",CultureInfo.InvariantCulture)+"f";
    private static List<Dictionary<string,string>> Rows(string? Text)=>[.. UnrealText.Struct(Text).Values.Select(UnrealText.Struct)];
    // ── 波の表 ──
    private void Bank(string Package,StringBuilder Text){
        var Item=UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d"))).Children[0];
        Text.Append("        [").Append(Quote(Package)).Append("]=[\n");
        foreach(var Entry in Item.Properties.Where(static Row=>Row.Key.StartsWith("Entries(",StringComparison.Ordinal))){
            var Data=UnrealText.Struct(UnrealText.Struct(UnrealText.Struct(Entry.Value).GetValueOrDefault("Transform")).GetValueOrDefault("TableData")).GetValueOrDefault("Data")??"()";
            var Bytes=Data.Trim('(',')').Split(',',StringSplitOptions.RemoveEmptyEntries).Select(static Value=>byte.Parse(Value,CultureInfo.InvariantCulture)).ToArray();
            Text.Append("            [");
            for(var Index=0;Index+1<Bytes.Length;Index+=2){
                if(Index>0){ Text.Append(','); }
                Text.Append(((short)(Bytes[Index]|Bytes[Index+1]<<8)/32767f).ToString("0.#####",CultureInfo.InvariantCulture)).Append('f');
            }
            Text.Append("],\n");
        }
        Text.Append("        ],\n");
    }
    // ── Sound Cue ──
    private string Cue(UnrealObject Item){
        var Root=Item.Get("FirstNode");
        return $"new 音のキュー({Real(Item.Get("VolumeMultiplier")??"0.75")},{Real(Item.Get("PitchMultiplier")??"1")},{this.Branch(Item,Root)})";
    }
    private string Branch(UnrealObject Cue,string? Reference){
        var Path_=UnrealText.Reference(Reference);
        var Name=Path_?[(Path_.LastIndexOfAny([':','.','/'])+1)..];
        var Node=Cue.Children.Find(Child=>Child.Name==Name);
        if(Node is null){ return "new 混ぜる枝()"; }
        var Children=Node.Properties.Where(static Row=>Row.Key.StartsWith("ChildNodes(",StringComparison.Ordinal)).Select(static Row=>Row.Value).ToList();
        string Weighted(string Class,string Key){
            var Parts=Children.Select((Child,Index)=>$"({Real(Node.Get($"{Key}({Index})")??"1")},{this.Branch(Cue,Child)})");
            return $"new {Class}({string.Join(',',Parts)})";
        }
        switch(Node.Class[(Node.Class.LastIndexOf('.')+1)..]){
            case "SoundNodeWavePlayer":
                var Wave=UnrealImport.Source.Package(UnrealText.Reference(Node.Get("SoundWaveAssetPtr"))??"");
                this.Used.Add(Wave);
                var Loop="false";
                if(UnrealText.Bool(Node.Get("bLooping"),false)){ Loop="true"; }
                return $"new 波の枝({Quote(Wave)},{Loop})";
            case "SoundNodeMixer":return Weighted("混ぜる枝","InputVolume");
            case "SoundNodeRandom":return Weighted("どれかの枝","Weights");
            case "SoundNodeModulator":
                return $"new 揺らす枝({Real(Node.Get("VolumeMin")??"0.95")},{Real(Node.Get("VolumeMax")??"1.05")},{Real(Node.Get("PitchMin")??"0.95")},{Real(Node.Get("PitchMax")??"1.05")},{this.Branch(Cue,Children.FirstOrDefault())})";
            case "SoundNodeAttenuation":return this.Branch(Cue,Children.FirstOrDefault());
            default:
                Source.Miss("音のキューの節："+Node.Class);
                return this.Branch(Cue,Children.FirstOrDefault());
        }
    }
    // ── MetaSound ──
    /// <summary>図の節 1 つ。</summary>
    private sealed class Node{
        internal required string Id { get; init; }
        /// <summary>Input、Output、External、Template、Variable、VariableAccessor。</summary>
        internal required string Kind { get; init; }
        internal required string Class { get; init; }
        internal required string Name { get; init; }
        internal required string VariableNode { get; init; }
        internal List<(string Id,string Name,string Type,Dictionary<string,string>? Literal)> Inputs { get; }=[];
        internal List<(string Id,string Name,string Type)> Outputs { get; }=[];
        internal string Field { get; set; }="";
    }
    private void Graph(string Package,string Class,UnrealObject Item,StringBuilder Text){
        var Document=UnrealText.Struct(Item.Get("RootMetasoundDocument"));
        var Classes=Rows(Document.GetValueOrDefault("Dependencies")).ToDictionary(static Row=>Row["ID"],StringComparer.Ordinal);
        var Root=UnrealText.Struct(Document.GetValueOrDefault("RootGraph"));
        var Graph=Rows(Root.GetValueOrDefault("PagedGraphs")).FirstOrDefault()??UnrealText.Struct(Root.GetValueOrDefault("Graph"));
        var Nodes=Rows(Graph.GetValueOrDefault("Nodes")).Select(Row=>Read(Row,Classes)).ToList();
        var ById=Nodes.ToDictionary(static Node=>Node.Id,StringComparer.Ordinal);
        var Edges=new Dictionary<(string,string),(string Node,string Vertex)>();
        foreach(var Edge in Rows(Graph.GetValueOrDefault("Edges"))){ Edges[(Edge["ToNodeID"],Edge["ToVertexID"])]=(Edge["FromNodeID"],Edge["FromVertexID"]); }
        var Variables=Rows(Graph.GetValueOrDefault("Variables")).Where(static Row=>Row.ContainsKey("VariableNodeID")).ToDictionary(static Row=>Row["VariableNodeID"],StringComparer.Ordinal);
        var Defaults=Rows(UnrealText.Struct(Root.GetValueOrDefault("Interface")).GetValueOrDefault("Inputs"))
            .ToDictionary(static Row=>Row["NodeID"],static Row=>UnrealText.Struct(Rows(Row.GetValueOrDefault("Defaults")).FirstOrDefault()?.GetValueOrDefault("Literal")),StringComparer.Ordinal);
        var Constants=new StringBuilder();
        var Number=0;
        // 出口から元をたどって、値の式を作る。並びの値は、毎回作り直さないように項目へ出す。
        string? Expression(string NodeId,string Vertex){
            if(!ById.TryGetValue(NodeId,out var From)){ return null; }
            var Output=From.Outputs.Find(Pin=>Pin.Id==Vertex);
            switch(From.Kind){
                case "Input":
                    if(From.Name=="UE.Source.OnPlay"){ return "this.始まり"; }
                    var Value=this.Literal(Output.Type,Defaults.GetValueOrDefault(NodeId));
                    return Output.Type switch{
                        "Trigger"=>$"this.きっかけ({Quote(From.Name)})",
                        "Float" or "Time"=>$"this.実数({Quote(From.Name)},{Value??"0"})",
                        "Int32"=>$"this.整数({Quote(From.Name)},{Value??"0"})",
                        "Bool"=>$"this.真偽({Quote(From.Name)},{Value??"false"})",
                        _=>$"this.文字({Quote(From.Name)},{Value??"null"})",
                    };
                case "Template":
                    var Through=From.Inputs[0];
                    if(Edges.TryGetValue((NodeId,Through.Id),out var Before)){ return Expression(Before.Node,Before.Vertex); }
                    return this.Literal(Through.Type,Through.Literal);
                case "VariableAccessor" or "VariableDeferredAccessor" or "VariableMutator":
                    // 同じ変数を何度も読む節は、前の節の後ろにつながっている。
                    var Owner=(Node:NodeId,Vertex:From.Inputs[0].Id);
                    while(ById[Owner.Node] is { Kind:not "Variable" } Reader&&Edges.TryGetValue((Reader.Id,Reader.Inputs[0].Id),out var Next)){ Owner=Next; }
                    if(!Variables.TryGetValue(Owner.Node,out var Variable)){ return null; }
                    var Type=Variable["TypeName"].Trim('"');
                    var Written=this.Literal(Type,UnrealText.Struct(Variable.GetValueOrDefault("Literal")));
                    if(Written is null||!Type.EndsWith(":Array",StringComparison.Ordinal)){ return Written; }
                    var Known=$"private static readonly {TypeName(Type)} 変数_{Identifier(Variable["Name"].Trim('"'))}=";
                    if(!Constants.ToString().Contains(Known,StringComparison.Ordinal)){ Constants.Append("    ").Append(Known).Append(Written).Append(";\n"); }
                    return "変数_"+Identifier(Variable["Name"].Trim('"'));
                case "External":return $"this.{From.Field}.{Identifier(Output.Name)}";
                default:return null;
            }
        }
        // つながりの元が先に来る順に並べる。
        var Order=new List<Node>();
        var Seen=new HashSet<string>(StringComparer.Ordinal);
        void Visit(Node Now){
            if(!Seen.Add(Now.Id)){ return; }
            foreach(var Pin in Now.Inputs){
                if(Edges.TryGetValue((Now.Id,Pin.Id),out var From)&&ById.TryGetValue(From.Node,out var Before)){ Visit(Before); }
            }
            Order.Add(Now);
        }
        foreach(var Now in Nodes){ Visit(Now); }
        var Fields=new StringBuilder();
        var Body=new StringBuilder();
        var Channels=1;
        foreach(var Now in Order){
            if(Now.Kind=="Output"){
                var Pin=Now.Inputs[0];
                if(!Edges.TryGetValue((Now.Id,Pin.Id),out var From)||Expression(From.Node,From.Vertex) is not { } Value){ continue; }
                if(Now.Name=="UE.Source.OneShot.OnFinished"){ Body.Append($"        this.終える({Value});\n"); }
                var Audio=Now.Name.LastIndexOf(".Audio:",StringComparison.Ordinal);
                if(Audio<0){ continue; }
                var Side=int.Parse(Now.Name[(Audio+7)..],CultureInfo.InvariantCulture);
                Channels=Math.Max(Channels,Side+1);
                Body.Append($"        this.出す({Side},{Value});\n");
            }
            if(Now.Kind!="External"){ continue; }
            Now.Field="節"+(Number++).ToString(CultureInfo.InvariantCulture);
            var Arguments=new List<string>{ "this" };
            foreach(var Pin in Now.Inputs){
                string? Value;
                if(Edges.TryGetValue((Now.Id,Pin.Id),out var From)){ Value=Expression(From.Node,From.Vertex); } else{ Value=this.Literal(Pin.Type,Pin.Literal); }
                if(Value is not null){ Arguments.Add(Identifier(Pin.Name)+":"+Value); }
            }
            Fields.Append($"    private readonly {Now.Class} {Now.Field}=new();\n");
            Body.Append($"        this.{Now.Field}.動かす({string.Join(',',Arguments)});\n");
        }
        Text.Append($"/// <summary>{Package}</summary>\ninternal sealed class {Class}:音の図{{\n").Append(Constants).Append(Fields);
        Text.Append($"    public override int Channels=>{Channels};\n    protected override void 進める(){{\n").Append(Body).Append("    }\n}\n");
    }
    private static Node Read(Dictionary<string,string> Row,Dictionary<string,Dictionary<string,string>> Classes){
        var Kind="External";
        var Name="";
        var Known=Classes.GetValueOrDefault(Row["ClassID"]);
        var Metadata=UnrealText.Struct(Known?.GetValueOrDefault("Metadata"));
        if(Metadata.TryGetValue("Type",out var Type)){ Kind=Type; }
        var Parts=UnrealText.Struct(Metadata.GetValueOrDefault("ClassName"));
        var Space=Unquote(Parts.GetValueOrDefault("Namespace"));
        var Variant=Unquote(Parts.GetValueOrDefault("Variant")).Trim();
        var Title=Unquote(Parts.GetValueOrDefault("Name"));
        if(Space=="Array"||Space=="Print Log"){
            // 中身の型だけが違う節は、1 つの総称型で書く。
            Name=$"{Identifier(Space)}_{Identifier(Title)}<{TypeName(Variant.Replace(":Array","",StringComparison.Ordinal))}>";
        } else{
            if(Space is not "UE" and not ""){ Name=Identifier(Space)+"_"; }
            Name+=Identifier(Title);
            if(Variant.Length>0){ Name+="_"+Identifier(Variant); }
        }
        var Result=new Node{ Id=Row["ID"],Kind=Kind,Class=Name,Name=Unquote(Row.GetValueOrDefault("Name")),VariableNode="" };
        var Interface=UnrealText.Struct(Row.GetValueOrDefault("Interface"));
        var Own=Rows(Row.GetValueOrDefault("InputLiterals")).ToDictionary(static Item=>Item["VertexID"],static Item=>UnrealText.Struct(Item.GetValueOrDefault("Value")),StringComparer.Ordinal);
        var Base=new Dictionary<string,Dictionary<string,string>>(StringComparer.Ordinal);
        foreach(var Pin in Rows(UnrealText.Struct(Known?.GetValueOrDefault("Interface")).GetValueOrDefault("Inputs"))){
            if(Rows(Pin.GetValueOrDefault("Defaults")).FirstOrDefault()?.GetValueOrDefault("Literal") is { } Literal){ Base[Unquote(Pin.GetValueOrDefault("Name"))]=UnrealText.Struct(Literal); }
        }
        foreach(var Pin in Rows(Interface.GetValueOrDefault("Inputs"))){
            var Title_=Unquote(Pin.GetValueOrDefault("Name"));
            Result.Inputs.Add((Pin["VertexID"],Title_,Unquote(Pin.GetValueOrDefault("TypeName")),Own.GetValueOrDefault(Pin["VertexID"])??Base.GetValueOrDefault(Title_)));
        }
        foreach(var Pin in Rows(Interface.GetValueOrDefault("Outputs"))){ Result.Outputs.Add((Pin["VertexID"],Unquote(Pin.GetValueOrDefault("Name")),Unquote(Pin.GetValueOrDefault("TypeName")))); }
        return Result;
    }
    private static string TypeName(string Type){
        if(Type.EndsWith(":Array",StringComparison.Ordinal)){ return TypeName(Type[..^6])+"[]"; }
        return Type switch{ "Float" or "Time"=>"float","Int32"=>"int","Bool"=>"bool",_=>"string" };
    }
    /// <summary>図に書いてある値を C# にする。書いていなければ null（節の既定のまま）。</summary>
    private string? Literal(string Type,Dictionary<string,string>? Value){
        if(Value is null||Type is "Trigger" or "Audio" or "WaveTable"){ return null; }
        if(Type.EndsWith(":Array",StringComparison.Ordinal)){
            var Inner=Type[..^6];
            var Key=Value.Keys.FirstOrDefault(static Name=>Name.StartsWith("As",StringComparison.Ordinal)&&Name!="AsNumDefault");
            if(Key is null){ return null; }
            return "["+string.Join(',',UnrealText.Struct(Value[Key]).Values.Select(Item=>this.Single(Inner,Item)))+"]";
        }
        foreach(var (Name,Text) in Value){
            if(!Name.StartsWith("As",StringComparison.Ordinal)||Name=="AsNumDefault"){ continue; }
            var First=UnrealText.Struct(Text).Values.FirstOrDefault()??Text;
            return this.Single(Type,First);
        }
        return null;
    }
    private string Single(string Type,string Text){
        if(Type is "Float" or "Time"){ return Real(Text); }
        if(Type=="Int32"||Type.StartsWith("Enum:",StringComparison.Ordinal)){ return ((int)UnrealText.Number(Text,0)).ToString(CultureInfo.InvariantCulture); }
        if(Type=="Bool"){
            if(UnrealText.Bool(Text,false)){ return "true"; }
            return "false";
        }
        if(Type=="String"){ return Quote(Unquote(Text)); }
        if(UnrealText.Reference(Text) is not { } Path_){ return "null"; }
        var Package=UnrealImport.Source.Package(Path_);
        if(Type=="WaveAsset"){ this.Used.Add(Package); }
        return Quote(Package);
    }
}
