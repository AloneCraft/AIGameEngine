using System.Globalization;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport.Surfaces;
/// <summary>図の線 1 本。どの式の、何番目の出力の、どの成分か。</summary>
internal sealed record Link(string Expression,int Output,string Channels){
    /// <summary>線の先が無ければ null。</summary>
    internal static Link? Read(string? Text){
        var Parts=UnrealText.Struct(Text);
        if(!Parts.TryGetValue("Expression",out var Target)||Name(Target) is not{ }Found){ return null; }
        var Channels="";
        if(Parts.GetValueOrDefault("Mask")=="1"){
            foreach(var Channel in "RGBA"){
                if(Parts.GetValueOrDefault("Mask"+Channel)=="1"){ Channels+=char.ToLowerInvariant(Channel); }
            }
        }
        return new(Found,(int)UnrealText.Number(Parts.GetValueOrDefault("OutputIndex"),0),Channels);
    }
    /// <summary><c>"/Script/Engine.MaterialExpressionAdd'M:MaterialExpressionAdd_5'"</c> から、式の名前を取り出す。</summary>
    internal static string? Name(string? Text){
        if(UnrealText.Reference(Text) is not{ }Path){ return null; }
        return Path[(Path.LastIndexOfAny([':','.'])+1)..];
    }
}
/// <summary>材質、材質の関数、材質の値の変え方（インスタンス）、共通の値の集まりのどれか 1 つ。</summary>
internal sealed class MaterialFile{
    internal string Package { get; }
    internal string Class { get; }
    internal UnrealObject Main { get; }
    /// <summary>Material の出力の線を持つ物。関数では中身が無い。</summary>
    internal UnrealObject Outputs { get; }
    private readonly Dictionary<string,UnrealObject> Expressions=new(StringComparer.Ordinal);
    private MaterialFile(string Package,UnrealObject Main){
        this.Package=Package;
        this.Main=Main;
        this.Class=ShortClass(Main.Class);
        this.Outputs=Main;
        foreach(var Child in Main.All().Skip(1)){
            var Class=ShortClass(Child.Class);
            if(Class=="MaterialEditorOnlyData"){ this.Outputs=Child; }
            if(Class.StartsWith("MaterialExpression",StringComparison.Ordinal)){ this.Expressions[Child.Name]=Child; }
        }
    }
    internal static string ShortClass(string Path)=>Path[(Path.LastIndexOf('.')+1)..];
    internal UnrealObject? Find(string Name)=>this.Expressions.GetValueOrDefault(Name);
    internal IEnumerable<UnrealObject> All(string Class)=>this.Expressions.Values.Where(Item=>ShortClass(Item.Class)==Class);
    /// <summary>地形の層の名前。頂点の色のどの成分に入れるかを、この並びで決める。</summary>
    internal List<string> Layers()=>[.. this.All("MaterialExpressionLandscapeLayerBlend").SelectMany(static Node=>Node.Rows("Layers")).Select(static Row=>UnrealText.Struct(Row.Text).GetValueOrDefault("LayerName"))
        .Concat(this.All("MaterialExpressionLandscapeLayerSample").Select(static Node=>Node.Get("ParameterName"))).Concat(this.All("MaterialExpressionLandscapeLayerWeight").Select(static Node=>Node.Get("ParameterName")))
        .Where(static Name=>Name is not null).Select(static Name=>UnrealText.Unquote(Name!)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    internal static MaterialFile? Load(Source Source,string Package){
        var Path=Source.File(Package,".t3d");
        if(!File.Exists(Path)){ return null; }
        var Main=UnrealText.Parse(UnrealText.ReadFile(Path)).Children.FirstOrDefault();
        if(Main is null){ return null; }
        return new(Package,Main);
    }
}
/// <summary>書き出した材質のファイル。同じ物は 1 度だけ読む。</summary>
internal sealed class MaterialFiles(Source Source){
    private readonly Dictionary<string,MaterialFile?> Known=new(StringComparer.Ordinal);
    internal Source Source { get; }=Source;
    internal MaterialFile? Load(string? Path){
        if(Path is null){ return null; }
        var Package=UnrealImport.Source.Package(Path);
        if(!this.Known.TryGetValue(Package,out var Found)){ this.Known.Add(Package,Found=MaterialFile.Load(this.Source,Package)); }
        return Found;
    }
}
/// <summary>図を直すときに外から決まる値。材質のインスタンスと、関数のインスタンスが持つ。</summary>
internal sealed class Overrides{
    internal Dictionary<string,string> Numbers { get; }=new(StringComparer.OrdinalIgnoreCase);
    internal Dictionary<string,string> Textures { get; }=new(StringComparer.OrdinalIgnoreCase);
    internal SortedDictionary<string,bool> Switches { get; }=new(StringComparer.OrdinalIgnoreCase);
    internal SortedDictionary<string,string> Masks { get; }=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>重ね方など、材質の設定の変更。</summary>
    internal SortedDictionary<string,string> Settings { get; }=new(StringComparer.Ordinal);
    /// <summary>元の側から順に呼ぶ。後から呼んだ物が優先される。</summary>
    internal void Take(UnrealObject Main){
        foreach(var Item in Main.All()){
            foreach(var (Key,Value) in Item.Properties){
                var Name=Key.Split('(')[0];
                if(Name is "ScalarParameterValues" or "VectorParameterValues" or "TextureParameterValues"){
                    var Row=UnrealText.Struct(Value);
                    if(ParameterName(Row) is not{ }Parameter||!Row.TryGetValue("ParameterValue",out var Text)){ continue; }
                    if(Name=="TextureParameterValues"){ this.Textures[Parameter]=Text; } else { this.Numbers[Parameter]=Text; }
                }
                if(Name is "StaticParametersRuntime" or "StaticParameters"){
                    var Parts=UnrealText.Struct(Value);
                    foreach(var Row in Rows(Parts,"StaticSwitchParameters")){
                        if(ParameterName(Row) is{ }Switch&&UnrealText.Bool(Row.GetValueOrDefault("bOverride"),false)){ this.Switches[Switch]=UnrealText.Bool(Row.GetValueOrDefault("Value"),false); }
                    }
                    foreach(var Row in Rows(Parts,"StaticComponentMaskParameters")){
                        if(ParameterName(Row) is{ }Mask){ this.Masks[Mask]=string.Concat("RGBA".Where(Channel=>UnrealText.Bool(Row.GetValueOrDefault(Channel.ToString()),false))).ToLowerInvariant(); }
                    }
                }
                if(Name=="BasePropertyOverrides"){
                    var Parts=UnrealText.Struct(Value);
                    foreach(var Setting in (string[])["BlendMode","TwoSided","OpacityMaskClipValue","ShadingModel"]){
                        if(UnrealText.Bool(Parts.GetValueOrDefault("bOverride_"+Setting),false)){ this.Settings[Setting]=Parts.GetValueOrDefault(Setting)??""; }
                    }
                }
            }
        }
    }
    /// <summary>書き出しの記録（.material.json）に残した、材質の値。</summary>
    internal void Take(JsonNode Record){
        foreach(var (Name,Value) in Record["scalar"]!.AsObject()){ this.Numbers[Name]=Value!.ToJsonString(); }
        foreach(var (Name,Value) in Record["vector"]!.AsObject()){
            var Row=Value!.AsArray();
            this.Numbers[Name]=$"(R={Row[0]!.ToJsonString()},G={Row[1]!.ToJsonString()},B={Row[2]!.ToJsonString()},A={Row[3]!.ToJsonString()})";
        }
        foreach(var (Name,Value) in Record["texture"]!.AsObject()){
            if(Value is not null){ this.Textures[Name]=$"/Script/Engine.Texture'{Value.GetValue<string>()}'"; }
        }
    }
    private static string? ParameterName(Dictionary<string,string> Row){
        if(UnrealText.Struct(Row.GetValueOrDefault("ParameterInfo")).TryGetValue("Name",out var Name)){ return UnrealText.Unquote(Name); }
        return null;
    }
    private static IEnumerable<Dictionary<string,string>> Rows(Dictionary<string,string> Parts,string Name)=>UnrealText.Struct(Parts.GetValueOrDefault(Name)).Values.Select(UnrealText.Struct);
}
internal static class ArrayText{
    /// <summary><c>Name(0)</c>、<c>Name(1)</c> と並ぶ項目。UE は既定と同じ項目を書かないので、番号は飛ぶことがある。</summary>
    internal static IEnumerable<(int Index,string Text)> Rows(this UnrealObject Object,string Name)=>Object.Properties
        .Where(Item=>Item.Key.StartsWith(Name+"(",StringComparison.Ordinal))
        .Select(Item=>((int)UnrealText.Number(Item.Key[(Name.Length+1)..^1],0),Item.Value)).OrderBy(static Item=>Item.Item1);
}
internal static class Numbers{
    internal static string Text(double Value){
        if(!double.IsFinite(Value)){ return "0.0"; }
        var Text=((float)Value).ToString("R",CultureInfo.InvariantCulture);
        if(Text.IndexOfAny(['.','E'])<0){ Text+=".0"; }
        if(Text[0]=='-'){ return "("+Text+")"; }
        return Text;
    }
    /// <summary><c>(R=1,G=0.5)</c> や <c>(X=1,Y=2)</c> の成分。書いていない成分は 0。</summary>
    internal static double[] Vector(string? Text,string Names="RGBA",double Fallback=0){
        var Parts=UnrealText.Struct(Text);
        return [.. Names.Select(Name=>UnrealText.Number(Parts.GetValueOrDefault(Name.ToString()),Fallback))];
    }
}
