using System.Text;
namespace AIGameEngine.UnrealImport.Surfaces;
internal enum ValueKind{ Number,Texture,Switch,Surface }
/// <summary>計算の途中の値。<paramref name="Code"/> は HLSL の式、<paramref name="Size"/> は成分の数。</summary>
internal sealed record Value(ValueKind Kind,string Code,int Size,string Sampler=""){
    internal static Value Number(string Code,int Size)=>new(ValueKind.Number,Code,Size);
    internal static Value Constant(double Value)=>Number(Numbers.Text(Value),1);
    internal static string Type(int Size){
        if(Size==1){ return "float"; }
        return "float"+Size;
    }
    internal Value Cast(int Size){
        if(this.Kind!=ValueKind.Number||this.Size==Size){ return this; }
        if(this.Size==1){ return Number($"(({Type(Size)})({this.Code}))",Size); }
        if(this.Size>Size){ return Number($"({this.Code}).{"xyzw"[..Size]}",Size); }
        return Number($"{Type(Size)}({this.Code}{string.Concat(Enumerable.Repeat(",0.0",Size-this.Size))})",Size);
    }
    internal Value Pick(string Channels){
        if(this.Kind!=ValueKind.Number||Channels.Length==0){ return this; }
        if(this.Size==1){ return this.Cast(Channels.Length); }
        // 元の値に無い成分は、最後の成分で代える。
        var Names=string.Concat(Channels.Select(Channel=>"xyzw"[Math.Min("rgba".IndexOf(Channel),this.Size-1)]));
        if(Names=="xyzw"[..this.Size]){ return this; }
        return Number($"({this.Code}).{Names}",Names.Length);
    }
}
/// <summary>式を探す場所。材質そのものか、呼び出した関数の中。</summary>
internal sealed class Scope(MaterialFile File,string Key,Scope? Parent,Overrides Overrides){
    internal MaterialFile File { get; }=File;
    /// <summary>呼び出しの道すじ。同じ関数を 2 回呼んでも、値を混ぜないため。</summary>
    internal string Key { get; }=Key;
    internal Scope? Parent { get; }=Parent;
    internal Overrides Overrides { get; }=Overrides;
    /// <summary>関数に渡した線。鍵は、関数の入口の番号（Id）と名前。</summary>
    internal Dictionary<string,Link?> Inputs { get; }=new(StringComparer.OrdinalIgnoreCase);
}
/// <summary>
/// UE の材質の図を、材質の計算（.cgesurface）の HLSL に直す。関数は、呼んだ所へ中身を展開する。
/// 頂点を動かす計算、面の向き、表面の色を、別々の関数として書く。要る式だけをたどる。
/// </summary>
internal sealed partial class SurfaceCompiler(MaterialFiles Files,MaterialFile Material,Overrides Overrides){
    /// <summary>材質の出力の並び。番号は、式の出力の番号と同じ。</summary>
    private static readonly (string Name,int Size)[] Properties=[
        ("BaseColor",3),("Metallic",1),("Specular",1),("Roughness",1),("Anisotropy",1),("EmissiveColor",3),("Opacity",1),("OpacityMask",1),("Normal",3),("Tangent",3),
        ("WorldPositionOffset",3),("SubsurfaceColor",3),("ClearCoat",1),("ClearCoatRoughness",1),("AmbientOcclusion",1),("Refraction",3),
        ("CustomizedUV0",2),("CustomizedUV1",2),("CustomizedUV2",2),("CustomizedUV3",2),("CustomizedUV4",2),("CustomizedUV5",2),("CustomizedUV6",2),("CustomizedUV7",2),("PixelDepthOffset",1),("ShadingModel",1)];
    private static readonly Dictionary<string,string> PropertyIds=new(StringComparer.OrdinalIgnoreCase){
        ["69B8D33616ED4D499AA497292F050F7A"]="BaseColor",["57C3A1617F064296B00B24A5A496F34C"]="Metallic",["9FDAB39925564CC98CD2D572C12C8FED"]="Specular",
        ["D1DD967C4CAD47D39E6346FB08ECF210"]="Roughness",["55E2B4FBC1C54DB29F11875F7231EB1E"]="Anisotropy",["B769B54DD08D4440ABC21BA6CD27D0E2"]="EmissiveColor",
        ["B8F50FBA2A754EC19EF672CFEB27BF51"]="Opacity",["679FFB172BB5422CAD520483166E0C75"]="OpacityMask",["0FA2821A200F4A4AB719B789C1259C64"]="Normal",
        ["D5F8E9CFCDC3468DB10E4465596A7BBA"]="Tangent",["F905F895D5814314916D24348C40CE9E"]="WorldPositionOffset",["5B8FC67951CE40829D777BEEF4F72C44"]="SubsurfaceColor",
        ["9E502E693C8F48FA94645CFD28E5428D"]="ClearCoat",["BE4F2FFD12FC4296B0124EEA12C28D92"]="ClearCoatRoughness",["E8EBD0ADB1654CBEB079C3A8B39B9F15"]="AmbientOcclusion",
        ["D0B0FA0314D74455A851BAC581A0788B"]="Refraction",["0AC97EC3E3D047BAB610167DC4D919FF"]="PixelDepthOffset",["D9423FFFD77E4D828FF9CF5E055D1255"]="ShadingModel",
        ["D30EC284E13A416087BB52302ED115DC"]="CustomizedUV0",["C67B093C2A5249AAABC97ADE4A1F49C5"]="CustomizedUV1",["85C15B24F3E047CA8585687201AE0F4F"]="CustomizedUV2",["777819DC31AE4676B864EF77B807E873"]="CustomizedUV3",
    };
    private enum Part{ Offset,Normal,Surface }
    private readonly Source Source=Files.Source;
    private readonly Scope Root=new(Material,"",null,Overrides);
    private readonly List<(string Id,string Name,string Default)> Values=[];
    private readonly List<(string Id,string Name,string Path,bool Srgb)> Textures=[];
    private readonly StringBuilder Functions=new();
    private readonly Dictionary<string,string> FunctionNames=new(StringComparer.Ordinal);
    private readonly HashSet<string> ShadingModels=new(StringComparer.Ordinal);
    private readonly Dictionary<string,Value> Known=new(StringComparer.Ordinal);
    private readonly HashSet<string> Running=new(StringComparer.Ordinal);
    private readonly SortedSet<string> Missing=new(StringComparer.Ordinal);
    private StringBuilder Body=new();
    private Part Current;
    private int Count;
    private bool ReadsScene;
    /// <summary>計算へ渡す値の名前。インスタンスが変えられる物だけが入る。</summary>
    internal IReadOnlyCollection<string> ValueNames=>[.. this.Values.Select(static Item=>Item.Name)];
    internal IReadOnlyCollection<string> TextureNames=>[.. this.Textures.Select(static Item=>Item.Name)];
    private readonly Dictionary<string,string> Samplers=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>画像の読み方。インスタンスが差し替えた画像が無いときの代わりを選ぶため。</summary>
    internal string SamplerOf(string Name)=>this.Samplers.GetValueOrDefault(Name)??"";
    /// <summary>直せなかった式。</summary>
    internal IReadOnlyCollection<string> Lacks=>this.Missing;
    private string? Setting(string Name){
        if(this.Root.Overrides.Settings.TryGetValue(Name,out var Changed)){ return Changed; }
        return this.Material.Main.Get(Name);
    }
    private MaterialFile Material { get; }=Material;
    internal bool TwoSided=>UnrealText.Bool(this.Setting("TwoSided"),false);
    /// <summary>画像へ描く入口を足し終えたか。</summary>
    internal bool Marked { get;set; }
    /// <summary>画像へ描くとき、0 より小さい値を残すか。</summary>
    internal bool Signed=>UnrealText.Bool(this.Setting("bAllowNegativeEmissiveColor"),false);
    internal double MaskThreshold=>UnrealText.Number(this.Setting("OpacityMaskClipValue"),0.3333);
    /// <summary>面に塗る材質か、貼る絵（デカール）か。画面全体の加工や霧の材質は、面の計算にできない。</summary>
    internal string? Unusable=>this.Material.Main.Get("MaterialDomain") switch{
        null or "MD_Surface" or "MD_DeferredDecal"=>null,
        var Domain=>Domain,
    };
    internal string Compile(){
        var Offset=this.Function(Part.Offset);
        var Normal=this.Function(Part.Normal);
        var Surface=this.Function(Part.Surface);
        var Text=new StringBuilder("// tools/UnrealImport が ").Append(this.Material.Package).Append(" から作った。手で直さない。\n");
        var Blend=(this.Setting("BlendMode")??"BLEND_Opaque") switch{
            "BLEND_Opaque"=>"Opaque","BLEND_Masked"=>"Masked","BLEND_Additive"=>"Additive","BLEND_Modulate" or "BLEND_ColoredTransmittanceOnly"=>"Modulate",
            "BLEND_AlphaComposite"=>"Premultiplied",_=>"Translucent",
        };
        if(this.Material.Main.Get("MaterialDomain")=="MD_DeferredDecal"){ Blend="Decal"; }
        Text.Append("//@blend ").Append(Blend).Append("\n//@lighting ").Append(this.Lighting()).Append('\n');
        if(this.TwoSided){ Text.Append("//@twosided\n"); }
        if(Offset is not null){ Text.Append("//@offset\n"); }
        if(Normal is not null){ Text.Append("//@normal\n"); }
        if(this.ReadsScene&&Blend is not("Opaque" or "Masked")){ Text.Append("//@readsscene\n"); }
        foreach(var (Id,Name,Default) in this.Values){ Text.Append("//@value ").Append(Id).Append(" \"").Append(Name).Append("\" = ").Append(Default).Append('\n'); }
        foreach(var (Id,Name,Path,Srgb) in this.Textures){
            Text.Append("//@texture ").Append(Id).Append(" \"").Append(Name).Append("\" = ").Append(Path);
            if(Srgb){ Text.Append(" srgb"); }
            Text.Append('\n');
        }
        Text.Append("#include \"Assets/UE.hlsl\"\n").Append(this.Functions);
        if(Offset is not null){ Text.Append("float3 MaterialOffset(MaterialInputs m)\n{\n").Append(Offset).Append("}\n"); }
        if(Normal is not null){ Text.Append("float3 MaterialNormal(MaterialInputs m)\n{\n").Append(Normal).Append("}\n"); }
        return Text.Append("void MaterialSurface(MaterialInputs m, inout MaterialOutputs o)\n{\n").Append(Surface).Append("}\n").ToString();
    }
    private string Shading(){
        var Model=this.Setting("ShadingModel")??"MSM_DefaultLit";
        if(Model=="MSM_FromMaterialExpression"||this.HasSubstrate){ return this.ShadingModels.FirstOrDefault(static Item=>Item!="MSM_DefaultLit")??"MSM_DefaultLit"; }
        return Model;
    }
    private string Lighting()=>this.Shading() switch{
        "MSM_Unlit"=>"Unlit",
        "MSM_Subsurface" or "MSM_PreintegratedSkin" or "MSM_SubsurfaceProfile" or "MSM_TwoSidedFoliage" or "MSM_Hair" or "MSM_Cloth" or "MSM_Eye"=>"Subsurface",
        _=>"Lit",
    };
    private bool HasSubstrate=>!this.UsesAttributes&&Link.Read(this.Material.Outputs.Get("FrontMaterial")) is not null;
    private bool UsesAttributes=>UnrealText.Bool(this.Material.Main.Get("bUseMaterialAttributes"),false);
    /// <summary>関数 1 つの中身。その出力がつながっていなければ null。</summary>
    private string? Function(Part Part){
        this.Current=Part;
        this.Known.Clear();
        this.Body=new("    UeParameters p = UeBegin(m);\n");
        if(Part==Part.Offset){
            if(this.Output("WorldPositionOffset") is not{ }Move){ return null; }
            return this.Body.Append("    return EngineAxis(").Append(Move.Cast(3).Code).Append(") * 0.01;\n").ToString();
        }
        if(Part==Part.Normal){
            if(this.Output("Normal") is not{ }Direction){ return null; }
            var Code=Direction.Cast(3).Code;
            if(UnrealText.Bool(this.Material.Main.Get("bTangentSpaceNormal"),true)){ Code=$"UeTangentToWorld(p, {Code})"; }
            return this.Body.Append("    return EngineAxis(").Append(Code).Append(");\n").ToString();
        }
        foreach(var (From,To) in ((string,string)[])[("BaseColor","BaseColor"),("Metallic","Metallic"),("Specular","Specular"),("Roughness","Roughness"),("EmissiveColor","Emissive"),("Opacity","Opacity"),
            ("OpacityMask","OpacityMask"),("AmbientOcclusion","Occlusion"),("SubsurfaceColor","Subsurface")]){
            if(this.Output(From) is{ }Found){ this.Body.Append("    o.").Append(To).Append(" = ").Append(Found.Cast(Properties.First(Item=>Item.Name==From).Size).Code).Append(";\n"); }
        }
        this.Output("ShadingModel");
        if(this.Shading() is "MSM_ClearCoat"||this.HasSubstrate){
            if(!this.HasSubstrate){ this.Body.Append("    o.ClearCoat = 1.0;\n"); }
            if(this.Output("ClearCoat") is{ }Coat){ this.Body.Append("    o.ClearCoat = ").Append(Coat.Cast(1).Code).Append(";\n"); }
            if(this.Output("ClearCoatRoughness") is{ }Rough){ this.Body.Append("    o.ClearCoatRoughness = ").Append(Rough.Cast(1).Code).Append(";\n"); }
        }
        if(this.Shading() is "MSM_SubsurfaceProfile" or "MSM_PreintegratedSkin" or "MSM_Eye" or "MSM_Hair"){ this.Body.Append("    o.Subsurface = o.BaseColor;\n"); }
        var Method=this.Material.Main.Get("RefractionMethod")??"RM_IndexOfRefraction";
        if(Method=="RM_IndexOfRefraction"&&this.Output("Refraction") is{ }Bend){
            this.ReadsScene=true;
            this.Body.Append("    o.Refraction = (").Append(Bend.Cast(1).Code).Append(" - 1.0) * 0.5;\n");
        }
        return this.Body.ToString();
    }
    /// <summary>材質の出力 1 つ。つながっていなければ null。</summary>
    private Value? Output(string Property){
        var Outputs=this.Material.Outputs;
        if(this.UsesAttributes){ return this.Attribute(this.Root,Link.Read(Outputs.Get("MaterialAttributes")),Property); }
        if(this.HasSubstrate&&Property!="WorldPositionOffset"&&!Property.StartsWith("CustomizedUV",StringComparison.Ordinal)){
            var Surface=this.Evaluate(this.Root,Link.Read(Outputs.Get("FrontMaterial")));
            if(Surface is not{ Kind:ValueKind.Surface }||Property=="ShadingModel"){ return null; }
            return Value.Number(Surface.Code+"."+Property,Properties.First(Item=>Item.Name==Property).Size);
        }
        var Key=Property switch{ "ShadingModel"=>"ShadingModelFromMaterialExpression",_=>Property };
        if(Property.StartsWith("CustomizedUV",StringComparison.Ordinal)){ Key=$"CustomizedUVs({Property[^1]})"; }
        var Text=Outputs.Get(Key);
        if(Link.Read(Text) is{ }Found){ return this.Evaluate(this.Root,Found); }
        var Parts=UnrealText.Struct(Text);
        if(!UnrealText.Bool(Parts.GetValueOrDefault("UseConstant"),false)||!Parts.TryGetValue("Constant",out var Constant)){ return null; }
        if(!Constant.StartsWith('(')){ return Value.Constant(UnrealText.Number(Constant,0)); }
        var Names="RGB";
        if(!Constant.Contains("R=",StringComparison.Ordinal)){ Names="XYZ"; }
        return this.Vector(Numbers.Vector(Constant,Names));
    }
    private Value Vector(double[] Numbers_)=>Value.Number($"{Value.Type(Numbers_.Length)}({string.Join(", ",Numbers_.Select(Numbers.Text))})",Numbers_.Length);
    /// <summary>式の結果に名前を付けて、2 度目からは名前で使う。</summary>
    private Value Keep(string Code,int Size){
        var Name="t"+this.Count++;
        this.Body.Append("    ").Append(Value.Type(Size)).Append(' ').Append(Name).Append(" = ").Append(Code).Append(";\n");
        return Value.Number(Name,Size);
    }
    private Value KeepSurface(string Code){
        var Name="s"+this.Count++;
        this.Body.Append("    UeSurface ").Append(Name).Append(" = ").Append(Code).Append(";\n");
        return new(ValueKind.Surface,Name,0);
    }
    /// <summary>計算の宣言に使えない文字を除いた名前。外から値を渡すときも、この名前を使う。</summary>
    internal static string Clean(string Name)=>string.Concat(Name.Select(static Character=>"\"=;|?".Contains(Character)?'_':Character)).Trim();
    private Value Parameter(string Name,double[] Default){
        Name=Clean(Name);
        var Index=this.Values.FindIndex(Item=>Item.Name.Equals(Name,StringComparison.OrdinalIgnoreCase));
        if(Index<0){
            Index=this.Values.Count;
            this.Values.Add(("V"+Index,Name,string.Join(",",Default.Select(static Number=>((float)Number).ToString("R",System.Globalization.CultureInfo.InvariantCulture)))));
        }
        return Value.Number("V"+Index,4);
    }
    /// <summary>画像の色を、明るさに比例する値へ直して読むか。</summary>
    internal static bool IsSrgb(string Sampler)=>Sampler is "" or "SAMPLERTYPE_Color" or "SAMPLERTYPE_Grayscale" or "SAMPLERTYPE_VirtualColor" or "SAMPLERTYPE_VirtualGrayscale";
    /// <summary>画像の名前から、元の画像の場所。面が 6 つの画像と、奥行きのある画像を見分けるため。</summary>
    private readonly Dictionary<string,string> Packages=new(StringComparer.Ordinal);
    private Value Texture(string? Path,string Sampler,string? Name){
        var Srgb=IsSrgb(Sampler);
        var Package="";
        if(UnrealText.Reference(Path) is{ }Found){ Package=UnrealImport.Source.Package(Found); }
        var Label=Clean(Name??Package+(Srgb?"":" 数"));
        var Index=this.Textures.FindIndex(Item=>Item.Name.Equals(Label,StringComparison.OrdinalIgnoreCase));
        if(Index<0){
            Index=this.Textures.Count;
            this.Samplers[Label]=Sampler;
            this.Textures.Add(("X"+Index,Label,this.Source.TextureAsset(Package,Sampler),Srgb));
        }
        this.Packages["X"+Index]=Package;
        return new(ValueKind.Texture,"X"+Index,0,Sampler);
    }
    private Value Lack(string What,int Size=1){
        this.Missing.Add(What);
        return Value.Number(Size==1?"0.0":$"(({Value.Type(Size)})0.0)",Size);
    }
    /// <summary>線の先の値。線が無ければ null。</summary>
    private Value? Evaluate(Scope Scope,Link? Link){
        if(Link is null){ return null; }
        if(Scope.File.Find(Link.Expression) is not{ }Expression){ return this.Lack("材質の式が見つからない"); }
        var Key=$"{Scope.Key}/{Link.Expression}:{Link.Output}";
        if(!this.Known.TryGetValue(Key,out var Found)){
            if(!this.Running.Add(Key)){ return this.Lack("材質の線が輪になっている"); }
            Found=this.Node(Scope,Expression,Link.Output);
            this.Running.Remove(Key);
            this.Known[Key]=Found;
        }
        if(Link.Channels.Length>0){ return Found.Pick(Link.Channels); }
        return Found;
    }
    private Value Input(Scope Scope,UnrealObject Expression,string Name,double Fallback)=>this.Evaluate(Scope,Link.Read(Expression.Get(Name)))??Value.Constant(Fallback);
    /// <summary>線が無いときの値が、式の設定にある入口。</summary>
    private Value Input(Scope Scope,UnrealObject Expression,string Name,string Constant,double Default)=>this.Input(Scope,Expression,Name,UnrealText.Number(Expression.Get(Constant),Default));
    /// <summary>
    /// まとめて運ばれる材質の出力（Material Attributes）のうち、1 つだけをたどる。設定されていなければ null。
    /// </summary>
    private Value? Attribute(Scope Scope,Link? Link,string Property){
        for(var Step=0;Step<200&&Link is not null;Step++){
            if(Scope.File.Find(Link.Expression) is not{ }Node){ return null; }
            var Class=MaterialFile.ShortClass(Node.Class)["MaterialExpression".Length..];
            switch(Class){
                case "MakeMaterialAttributes":{
                    var Key=Property;
                    if(Key.StartsWith("CustomizedUV",StringComparison.Ordinal)){ Key=$"CustomizedUVs({Key[^1]})"; }
                    return this.Evaluate(Scope,Read(Node.Get(Key)));
                }
                case "SetMaterialAttributes":{
                    var Index=Enumerable.Range(0,64).Where(Number=>Node.Get($"AttributeSetTypes({Number})") is{ }Id&&PropertyIds.GetValueOrDefault(Id)==Property).DefaultIfEmpty(-1).First();
                    if(Index>=0&&Read(Node.Get($"Inputs({Index+1})")) is{ }Set){ return this.Evaluate(Scope,Set); }
                    Link=Read(Node.Get("Inputs(0)"));
                    continue;
                }
                case "LandscapeLayerBlend":{
                    if(Property=="ShadingModel"){ return null; }
                    var Width=Properties.First(Item=>Item.Name==Property).Size;
                    var Key=$"{Scope.Key}/{Node.Name}.{Property}";
                    if(!this.Known.TryGetValue(Key,out var Mixed)){
                        var Found=new List<Value?>();
                        foreach(var (_,Text) in Node.Rows("Layers")){ Found.Add(this.Attribute(Scope,Read(UnrealText.Struct(Text).GetValueOrDefault("LayerInput")),Property)); }
                        if(Found.TrueForAll(static Item=>Item is null)){ return null; }
                        this.Known[Key]=Mixed=this.LandscapeBlend(Scope,Node,[.. Found.Select(Item=>(Item??Value.Number("UeDefaults(p)."+Property,Width)).Cast(Width))]);
                    }
                    return Mixed;
                }
                case "BlendMaterialAttributes":{
                    var (A,B)=(this.Attribute(Scope,Read(Node.Get("A")),Property),this.Attribute(Scope,Read(Node.Get("B")),Property));
                    if(A is null&&B is null||Property=="ShadingModel"){ return A??B; }
                    var Size=Properties.First(Item=>Item.Name==Property).Size;
                    var Fallback=Value.Number("UeDefaults(p)."+Property,Size);
                    return this.Keep($"lerp({(A??Fallback).Cast(Size).Code}, {(B??Fallback).Cast(Size).Code}, {this.Input(Scope,Node,"Alpha",0).Cast(1).Code})",Size);
                }
            }
            if(this.Through(Scope,Node,Link.Output) is not{ }Next){
                this.Missing.Add("材質の出力をまとめた線の途中の式："+Class);
                return null;
            }
            (Scope,Link)=Next;
        }
        return null;
    }
    private static Link? Read(string? Text)=>Link.Read(Text);
}
