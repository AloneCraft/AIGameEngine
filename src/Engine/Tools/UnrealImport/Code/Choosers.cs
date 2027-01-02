using System.Globalization;
using System.Text;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Code;
/// <summary>選び表（ChooserTable）と、代わりの表（ProxyTable）を、C# の表に直す。</summary>
internal sealed class Choosers(Names Names,Action<string> Miss){
    private readonly SortedDictionary<string,UnrealObject> Tables=new(StringComparer.Ordinal);
    private readonly SortedDictionary<string,UnrealObject> Proxies=new(StringComparer.Ordinal);
    internal void Add(string Package,string File_)=>this.Tables[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    internal void AddProxies(string Package,string File_)=>this.Proxies[Package]=UnrealText.Parse(UnrealText.ReadFile(File_)).Children[0];
    /// <summary>選び表に渡す物（物か構造体）の、クラスの名前の並び。</summary>
    internal List<string> Contexts(string Package){
        if(!this.Tables.TryGetValue(Package,out var Table)){return [];}
        return [.. Rows(Table,"ContextData").Select(static Item=>{
            var Values=Inside(Item);
            return Last(Values.GetValueOrDefault("Class")??Values.GetValueOrDefault("Struct")??"");
        })];
    }
    internal void Write(StringBuilder Text){
        Text.Append("internal static class 選び表の表{\n    internal static readonly Dictionary<string,選び表> 全部=new(StringComparer.Ordinal){\n");
        foreach(var (Package,Table) in this.Tables){
            var Off=Rows(Table,"DisabledRows").Select(static Item=>UnrealText.Bool(Item,false)).ToArray();
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=new([\n");
            foreach(var Column in Rows(Table,"ColumnsStructs")){
                if(this.Column(Column) is {} Written){Text.Append("            ").Append(Written).Append(",\n");}
            }
            Text.Append("        ],[").Append(string.Join(",",Rows(Table,"ResultsStructs").Select((Item,Index)=>{
                if(Index<Off.Length&&Off[Index]){return "null";}
                return this.Result(Item);
            }))).Append(']');
            if(Table.Get("FallbackResult") is {Length:>0} Fallback){Text.Append(',').Append(this.Result(Fallback));}
            Text.Append("),\n");
        }
        Text.Append("    };\n    internal static readonly Dictionary<string,Dictionary<string,代わり>> 代わり=new(StringComparer.Ordinal){\n");
        foreach(var (Package,Table) in this.Proxies){
            Text.Append("        [").Append(Names.Quote(Package)).Append("]=new(StringComparer.Ordinal){\n");
            foreach(var Row in Rows(Table,"RuntimeValues").Select(static Item=>UnrealText.Struct(Item))){
                if(UnrealText.Reference(Row.GetValueOrDefault("ProxyAsset")) is not {} Asset){continue;}
                var Outputs=UnrealText.Struct(Row.GetValueOrDefault("OutputStructData")).Values.SelectMany(this.Outputs);
                Text.Append("            [").Append(Names.Quote(Source.Package(Asset))).Append("]=new(").Append(this.Result(Row.GetValueOrDefault("Value",""))).Append(",[").Append(string.Join(",",Outputs)).Append("]),\n");
            }
            Text.Append("        },\n");
        }
        Text.Append("    };\n}\n");
    }
    private static IEnumerable<string> Rows(UnrealObject Item,string Name)=>Item.Properties.Where(Entry=>Entry.Key.StartsWith(Name+"(",StringComparison.Ordinal))
        .OrderBy(Entry=>int.Parse(Entry.Key.AsSpan()[(Name.Length+1)..^1],CultureInfo.InvariantCulture)).Select(static Entry=>Entry.Value);
    /// <summary><c>/Script/Chooser.BoolColumn(…)</c> の <c>BoolColumn</c>。</summary>
    private static string Kind(string Text){
        var Open=Text.IndexOf('(',StringComparison.Ordinal);
        if(Open<0){return Last(Text);}
        return Last(Text[..Open]);
    }
    private static Dictionary<string,string> Inside(string Text){
        var Open=Text.IndexOf('(',StringComparison.Ordinal);
        if(Open<0){return [];}
        return UnrealText.Struct(Text[Open..]);
    }
    private static string Last(string Reference){
        var Path=UnrealText.Reference(Reference)??Reference;
        return Path[(Path.LastIndexOfAny(['.',':'])+1)..];
    }
    /// <summary>値を読み書きする変数。「何番目の物か,変数の名前の道」。</summary>
    private static string Bound(Dictionary<string,string> Binding){
        var Path=UnrealText.Struct(Binding.GetValueOrDefault("PropertyBindingChain")).Values.Select(static Item=>Names.Quote(Names.Identifier(UnrealText.Unquote(Item)).TrimStart('@')));
        return Whole(Binding,"ContextIndex",-1)+",["+string.Join(",",Path)+"]";
    }
    private static string Whole(Dictionary<string,string> Values,string Name,int Fallback=0)=>((int)UnrealText.Number(Values.GetValueOrDefault(Name),Fallback)).ToString(CultureInfo.InvariantCulture);
    private static string Real(Dictionary<string,string> Values,string Name,double Fallback=0)=>Names.Number(UnrealText.Number(Values.GetValueOrDefault(Name),Fallback));
    private static string Bool(Dictionary<string,string> Values,string Name){
        if(UnrealText.Bool(Values.GetValueOrDefault(Name),false)){return "true";}
        return "false";
    }
    private static string Compare(Dictionary<string,string> Values,string Fallback)=>Names.Quote(Values.GetValueOrDefault("Comparison",Fallback));
    /// <summary>素材の場所。無ければ空。</summary>
    private string Asset(string? Text){
        var Path=UnrealText.Reference(Text)??UnrealText.Unquote(Text??"");
        if(Path is "None" or ""){return "\"\"";}
        Names.Assets.Add(Source.Package(Path));
        return Names.Quote(Path);
    }
    internal string Result(string Text){
        var Values=Inside(Text);
        switch(Kind(Text)){
            case "AssetChooser":return "new(\"素材\","+this.Asset(Values.GetValueOrDefault("Asset"))+")";
            case "ClassChooser":return "new(\"素材\","+this.Asset(Values.GetValueOrDefault("Class"))+")";
            case "EvaluateChooser":return "new(\"表\","+this.Asset(Values.GetValueOrDefault("Chooser"))+")";
            case "LookupProxy":return "new(\"代わり\","+this.Asset(Values.GetValueOrDefault("Proxy"))+","+Bound(UnrealText.Struct(Inside(Values.GetValueOrDefault("ProxyTable","")).GetValueOrDefault("Binding")))+")";
        }
        if(Text.Length>0){Miss(T("選び表の結果：","Chooser table result: ","Resultado de la tabla de selección: ","选择表的结果：","선택 표의 결과: ")+Kind(Text));}
        return "null";
    }
    private string? Column(string Text){
        var Values=Inside(Text);
        if(UnrealText.Bool(Values.GetValueOrDefault("bDisabled"),false)){return null;}
        var Binding=UnrealText.Struct(Inside(Values.GetValueOrDefault("InputValue","")).GetValueOrDefault("Binding"));
        var Where=Bound(Binding);
        var Cells=UnrealText.Struct(Values.GetValueOrDefault("RowValues")).Values.ToArray();
        string Each(Func<Dictionary<string,string>,string> Write)=>",["+string.Join(",",Cells.Select(Item=>Write(UnrealText.Struct(Item))))+"]";
        switch(Kind(Text)){
            case "BoolColumn":return "new 真偽の列("+Where+",["+string.Join(",",UnrealText.Struct(Values.GetValueOrDefault("RowValuesWithAny")).Values.Select(static Item=>Names.Quote(Item)))+"])";
            case "FloatRangeColumn":return "new 範囲の列("+Where+","+Bool(Values,"bWrapInput")+","+Real(Values,"MinValue")+","+Real(Values,"MaxValue")+Each(static Row=>"("+Real(Row,"Min")+","+Real(Row,"Max")+","+Bool(Row,"bNoMin")+","+Bool(Row,"bNoMax")+")")+")";
            case "FloatDistanceColumn":
                return "new 近さの列("+Where+","+Bool(Values,"bWrapInput")+","+Real(Values,"MinValue")+","+Real(Values,"MaxValue")+","+Real(Values,"MaxDistance",1)+","+Real(Values,"CostMultiplier",1)+","+Bool(Values,"bFilterOverMaxDistance")+Each(static Row=>Real(Row,"Value"))+")";
            case "EnumColumn":return "new 列挙の列("+Where+","+EnumOf(Binding)+Each(static Row=>"("+Compare(Row,"MatchEqual")+","+Whole(Row,"Value")+")")+")";
            case "MultiEnumColumn":return "new 列挙の集まりの列("+Where+","+EnumOf(Binding)+Each(static Row=>Whole(Row,"Value"))+")";
            case "GameplayTagColumn":
                return "new 札の列("+Where+","+Names.Quote(Values.GetValueOrDefault("TagMatchType","Any"))+","+Names.Quote(Values.GetValueOrDefault("TagMatchDirection","RowValueInInput"))+","+Bool(Values,"bMatchExact")+","+Bool(Values,"bInvertMatchingLogic")
                    +Each(static Row=>"["+string.Join(",",UnrealText.Struct(Row.GetValueOrDefault("GameplayTags")).Values.Select(static Item=>Names.Quote(UnrealText.Unquote(UnrealText.Struct(Item).GetValueOrDefault("TagName","")))))+"]")+")";
            case "ObjectColumn":return "new 物の列("+Where+Each(Row=>"("+Compare(Row,"MatchEqual")+","+this.Asset(Row.GetValueOrDefault("Value"))+")")+")";
            case "ObjectClassColumn":return "new クラスの列("+Where+Each(Row=>"("+Compare(Row,"Equal")+","+this.Asset(Row.GetValueOrDefault("Value"))+")")+")";
            case "RandomizeColumn":
                return "new 乱数の列("+Where+",["+string.Join(",",UnrealText.Struct(Values.GetValueOrDefault("RepeatProbabilityMultipliers")).Values.Select(static Item=>Names.Number(UnrealText.Number(Item,1))))+"],"+Real(Values,"EqualCostThreshold")
                    +",["+string.Join(",",Cells.Select(static Item=>Names.Number(UnrealText.Number(Item,1))))+"])";
            case "OutputBoolColumn":return this.Output(Where,new("bool"),Cells,Values.GetValueOrDefault("bFallbackValue"));
            case "OutputFloatColumn":return this.Output(Where,new("real"),Cells,Values.GetValueOrDefault("FallbackValue"));
            case "OutputEnumColumn":{
                var Listed=EnumOf(Binding);
                string Name(string Item)=>"選ぶ列.列挙の名("+Listed+","+Whole(UnrealText.Struct(Item),"Value")+")";
                return "new 出す列("+Where+",["+string.Join(",",Cells.Select(Name))+"],"+Name(Values.GetValueOrDefault("FallbackValue",""))+")";
            }
            case "OutputStructColumn":{
                var Type=new GraphType("struct",UnrealText.Reference(Binding.GetValueOrDefault("StructType"))??"");
                string? Fallback=null;
                if(Values.GetValueOrDefault("FallbackValue") is {} Written&&Written.Contains('(',StringComparison.Ordinal)){Fallback=Written[Written.IndexOf('(',StringComparison.Ordinal)..];}
                return this.Output(Where,Type,[.. Cells.Select(static Item=>Item[Math.Max(Item.IndexOf('(',StringComparison.Ordinal),0)..])],Fallback);
            }
            case "OutputObjectColumn":{
                string Picked(string Item){
                    var Chosen=UnrealText.Struct(Item).GetValueOrDefault("Value","");
                    if(Kind(Chosen) is "AssetChooser" or "ClassChooser"){return "物.素材("+this.Asset(Inside(Chosen).Values.FirstOrDefault())+")";}
                    if(Chosen is not("" or "None")){Miss(T("選び表が出す物：","Object output by the chooser table: ","Objeto que devuelve la tabla de selección: ","选择表输出的对象：","선택 표가 내놓는 객체: ")+Kind(Chosen));}
                    return "default(物)";
                }
                return "new 出す列("+Where+",["+string.Join(",",Cells.Select(Picked))+"],"+Picked(Values.GetValueOrDefault("FallbackValue",""))+")";
            }
        }
        Miss(T("選び表の列：","Chooser table column: ","Columna de la tabla de selección: ","选择表的列：","선택 표의 열: ")+Kind(Text));
        return null;
    }
    private string Output(string Where,GraphType Type,string[] Cells,string? Fallback){
        var Last="null";
        if(Fallback is not null){Last=Names.Literal(Type,Fallback);}
        return "new 出す列("+Where+",["+string.Join(",",Cells.Select(Item=>Names.Literal(Type,Item)))+"],"+Last+")";
    }
    private static string EnumOf(Dictionary<string,string> Binding)=>Names.Quote(Source.Package(UnrealText.Reference(Binding.GetValueOrDefault("Enum"))??""));
    /// <summary>代わりの表が、素材と合わせて出す構造体。項目ごとに書く。</summary>
    private IEnumerable<string> Outputs(string Text){
        var Row=UnrealText.Struct(Text);
        var Binding=UnrealText.Struct(Inside(Row.GetValueOrDefault("OutputBinding","")).GetValueOrDefault("Binding"));
        var Type=new GraphType("struct",UnrealText.Reference(Binding.GetValueOrDefault("StructType"))??"");
        var Members=Names.Members(Type);
        foreach(var (Name,Value) in Inside(Row.GetValueOrDefault("Value",""))){
            var Member=Members.Find(Item=>Names.Identifier(Item.Name)==Names.Identifier(Name));
            if(Member.Name is null){continue;}
            yield return "("+Whole(Binding,"ContextIndex")+","+Names.Quote(Names.Identifier(Name).TrimStart('@'))+","+Names.Literal(Member.Type,Value)+")";
        }
    }
}
