using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport.Surfaces;
/// <summary>
/// 材質と、材質の値を変えた物（インスタンス）を、計算の素材に直す。値だけが違う物は 1 つの計算を共有し、
/// 図の道すじを選ぶ設定（静的な切り替え、重ね方）が違う物は、別の計算になる。
/// </summary>
internal sealed class Programs(Source Source){
    private readonly MaterialFiles Files=new(Source);
    private readonly Dictionary<string,(string Asset,SurfaceCompiler Compiler)?> Made=new(StringComparer.Ordinal);
    /// <summary>書いた計算の素材。</summary>
    internal IEnumerable<string> Assets=>this.Made.Values.Where(static Item=>Item is not null).Select(static Item=>Item!.Value.Asset);
    private readonly Dictionary<string,SurfaceCompiler> Used=new(StringComparer.Ordinal);
    internal IEnumerable<string> ValueNames(string? Path){
        if(Path is null||!this.Used.TryGetValue(UnrealImport.Source.Package(Path),out var Found)){return [];}
        return Found.ValueNames;
    }
    internal List<string> Layers(string? Path){
        var File=this.Files.Load(Path);
        for(var Step=0;Step<30&&File is{Class:"MaterialInstanceConstant"};Step++){File=this.Files.Load(UnrealText.Reference(File.Main.Get("Parent")));}
        return File?.Layers()??[];
    }
    /// <summary>計算の素材と、渡す値を <paramref name="Result"/> に書く。直せない材質なら何もしない。</summary>
    internal bool Import(string Package,JsonObject Result){
        var Chain=new List<MaterialFile>();
        // 動いている間に作られた材質は、図を持たない。元の材質をたどり、記録に残した値を最後に重ねる。
        var Changed_=this.Dynamic(Package,out var Origin);
        var File=this.Files.Load(Origin);
        while(File is{Class:"MaterialInstanceConstant"}&&Chain.Count<30){
            Chain.Insert(0,File);
            File=this.Files.Load(UnrealText.Reference(File.Main.Get("Parent")));
        }
        if(File is not{Class:"Material"}){
            Source.Miss(T("材質の図が無い：","Missing material graph: ","Falta el grafo del material: ","缺少材质图：","머티리얼 그래프가 없음: ")+Package);
            return false;
        }
        var Overrides=new Overrides();
        foreach(var Item in Chain){Overrides.Take(Item.Main);}
        if(Changed_ is not null){Overrides.Take(Changed_);}
        var Kind=string.Join(";",Overrides.Switches.Select(static Item=>Item.Key+"="+Item.Value))+"/"+string.Join(";",Overrides.Masks.Select(static Item=>Item.Key+"="+Item.Value))+"/"+string.Join(";",Overrides.Settings.Select(static Item=>Item.Key+"="+Item.Value));
        var Key=File.Package+"|"+Kind;
        if(!this.Made.TryGetValue(Key,out var Program)){
            var Compiler=new SurfaceCompiler(this.Files,File,Overrides);
            if(Compiler.Unusable is{}Domain){
                Source.Miss(T("面に塗れない材質：","Material that cannot be applied to surfaces: ","Material que no se puede aplicar a superficies: ","无法用于表面的材质：","표면에 적용할 수 없는 머티리얼: ")+Domain);
            }else{
                var Asset="Assets"+File.Package;
                if(Kind!="//"){Asset+="."+System.Convert.ToHexString(MD5.HashData(Encoding.UTF8.GetBytes(Kind)))[..6].ToLowerInvariant();}
                Asset+=".cgesurface";
                UnrealImport.Source.Write(Source.AssetFile(Asset),Compiler.Compile());
                foreach(var Lack in Compiler.Lacks){Source.Miss(Lack);}
                Program=(Asset,Compiler);
            }
            this.Made.Add(Key,Program);
        }
        if(Program is not{}Found){return false;}
        this.Used[Package]=Found.Compiler;
        var Changes=new List<string>();
        foreach(var Name in Found.Compiler.ValueNames){
            var Changed=Overrides.Numbers.FirstOrDefault(Item=>SurfaceCompiler.Clean(Item.Key).Equals(Name,StringComparison.OrdinalIgnoreCase)).Value;
            if(Changed is null){continue;}
            var Row=Changed.StartsWith('(')?Numbers.Vector(Changed):[UnrealText.Number(Changed,0)];
            Changes.Add(Name+"="+string.Join(",",Row.Select(static Item=>((float)Item).ToString("R",System.Globalization.CultureInfo.InvariantCulture))));
        }
        foreach(var Name in Found.Compiler.TextureNames){
            var Changed=Overrides.Textures.FirstOrDefault(Item=>SurfaceCompiler.Clean(Item.Key).Equals(Name,StringComparison.OrdinalIgnoreCase)).Value;
            if(UnrealText.Reference(Changed) is{}Path){Changes.Add(Name+"="+Source.TextureAsset(UnrealImport.Source.Package(Path),Found.Compiler.SamplerOf(Name)));}
        }
        Result["Program"]=Found.Asset;
        if(Changes.Count>0){Result["ProgramValues"]=string.Join(";",Changes);}
        if(Found.Compiler.TwoSided){Result["TwoSided"]=true;}
        Result["MaskThreshold"]=Space.Clamp(Found.Compiler.MaskThreshold);
        return true;
    }
    private const string Runtime="/Dynamic/";
    private JsonNode? Dynamic(string Package,out string Origin){
        Origin=Package;
        var Record=Source.File(Package,".material.json");
        if(!Package.StartsWith(Runtime,StringComparison.Ordinal)||!System.IO.File.Exists(Record)){return null;}
        var Root=JsonNode.Parse(System.IO.File.ReadAllText(Record))!;
        // 名前は「元の材質の名前_値の印」。同じ名前の材質が複数あれば、いちばん元の材質に近い場所の物を選ぶ。
        var Name=Package[Runtime.Length..Package.LastIndexOf('_')];
        var Base=UnrealImport.Source.Package(Root["base"]!.GetValue<string>());
        Origin=Source.Find(Name,".t3d").OrderByDescending(Item=>Item.Zip(Base).TakeWhile(static Pair=>Pair.First==Pair.Second).Count()).FirstOrDefault(Item=>this.Files.Load(Item)?.Class is "Material" or "MaterialInstanceConstant")??Base;
        return Root["parameters"];
    }
    /// <summary>図が画像へ描く材質に、画像へ描く入口を足す。ほかの材質に足すと、使わない翻訳が増えるだけになる。</summary>
    internal void MarkCanvas(string Package){
        if(!this.Used.TryGetValue(Package,out var Compiler)||Compiler.Marked){return;}
        Compiler.Marked=true;
        var Path_=Source.AssetFile(this.Made.Values.First(Item=>Item?.Compiler==Compiler)!.Value.Asset);
        var Line="\n//@canvas\n";
        if(Compiler.Signed){Line="\n//@canvas signed\n";}
        var Text=System.IO.File.ReadAllText(Path_);
        var At=Text.IndexOf('\n',Text.IndexOf("//@lighting",StringComparison.Ordinal));
        UnrealImport.Source.Write(Path_,Text[..At]+Line+Text[(At+1)..]);
    }
    /// <summary>共通の関数を、ゲームの素材の根に置く。</summary>
    internal void WriteShared(){
        foreach(var Name in (string[])["UE.hlsl","UECustom.hlsl","UEDistance.hlsl"]){
            using var Reader=new StreamReader(typeof(Programs).Assembly.GetManifestResourceStream(Name)!,Encoding.UTF8);
            UnrealImport.Source.Write(Source.AssetFile("Assets/"+Name),Reader.ReadToEnd());
        }
    }
}
