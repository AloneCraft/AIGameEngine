using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.UnrealImport.Surfaces;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>焼いた材質（glTF と、元の設定の .material.json）を、エンジンの材質の素材に直す。</summary>
internal sealed class Materials(Source Source){
    private readonly Dictionary<string,string> Done=new(StringComparer.Ordinal);
    private readonly Programs Programs=new(Source);
    internal IEnumerable<string> ProgramAssets=>this.Programs.Assets;
    /// <summary>その材質の計算が受け取る値の名前。</summary>
    internal IEnumerable<string> ValueNames(string? Path){
        this.Import(Path);
        return this.Programs.ValueNames(Path);
    }
    /// <summary>地形の材質が使う層の名前。並びは、頂点の色の成分（赤・緑・青・透け方）の順。</summary>
    internal List<string> Layers(string? Path)=>this.Programs.Layers(Path);
    internal void MarkCanvas(string Package){
        this.Import(Package);
        this.Programs.MarkCanvas(Package);
    }
    internal void Finish()=>this.Programs.WriteShared();
    /// <summary>材質の素材のパス。書き出しに無い材質なら空。</summary>
    internal string Import(string? Path){
        if(string.IsNullOrEmpty(Path)){return "";}
        var Package=UnrealImport.Source.Package(Path);
        if(this.Done.TryGetValue(Package,out var Known)){return Known;}
        var Asset="";
        // 図から直した計算を使う。直せない材質のために、UE が画像に焼いた物も残す。
        var Result=new JsonObject();
        if(File.Exists(Source.File(Package,".gltf"))&&File.Exists(Source.File(Package,".material.json"))){Result=this.Convert(Package);}
        if(this.Programs.Import(Package,Result)||Result.Count>0){
            Asset=UnrealImport.Source.Asset(Package,".material.json");
            UnrealImport.Source.Write(Source.AssetFile(Asset),Result);
        }else{
            Source.Miss(T("材質の書き出しが無い：","Missing material export: ","Falta la exportación del material: ","缺少材质导出：","머티리얼 내보내기가 없음: ")+Package);
        }
        this.Done.Add(Package,Asset);
        return Asset;
    }
    private JsonObject Convert(string Package){
        using var Baked=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".gltf")));
        using var Settings=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".material.json")));
        var Result=new JsonObject();
        var Material=Baked.RootElement.GetProperty("materials")[0];
        var Info=Settings.RootElement;
        var Blend=Info.GetProperty("blend").GetString()!;
        var Shading=Info.GetProperty("shading").GetString()!;
        var Color=new double[]{1,1,1,1};
        string? ColorMap=null;
        var (Roughness,Metallic)=(1.0,1.0);
        if(Material.TryGetProperty("pbrMetallicRoughness",out var Pbr)){
            if(Pbr.TryGetProperty("baseColorFactor",out var Factor)){Color=[.. Factor.EnumerateArray().Select(static Item=>Item.GetDouble())];}
            ColorMap=this.Texture(Baked.RootElement,Pbr,"baseColorTexture",Package);
            if(Pbr.TryGetProperty("roughnessFactor",out var Rough)){Roughness=Rough.GetDouble();}
            if(Pbr.TryGetProperty("metallicFactor",out var Metal)){Metallic=Metal.GetDouble();}
            Put(Result,"RoughnessMetallicMap",this.Texture(Baked.RootElement,Pbr,"metallicRoughnessTexture",Package));
        }
        var Emissive=new double[]{0,0,0};
        if(Material.TryGetProperty("emissiveFactor",out var Glow)){Emissive=[.. Glow.EnumerateArray().Select(static Item=>Item.GetDouble())];}
        var EmissiveMap=this.Texture(Baked.RootElement,Material,"emissiveTexture",Package);
        if(Material.TryGetProperty("extensions",out var Extensions)){
            if(Extensions.TryGetProperty("KHR_materials_emissive_strength",out var Strength)&&Strength.TryGetProperty("emissiveStrength",out var Scale)){
                Emissive=[.. Emissive.Select(Value=>Value*Scale.GetDouble())];
            }
            if(Extensions.TryGetProperty("KHR_materials_unlit",out _)){
                // 光を受けない材質。書き出しは、光る色を基本の色に入れる。
                Emissive=[Color[0],Color[1],Color[2]];
                EmissiveMap=ColorMap;
                Color=[0,0,0,Color[3]];
                (Roughness,Metallic)=(1,0);
            }
            if(Extensions.TryGetProperty("KHR_materials_clearcoat",out var Coat)){
                Put(Result,"ClearCoat",Number(Coat,"clearcoatFactor",0));
                Put(Result,"ClearCoatRoughness",Number(Coat,"clearcoatRoughnessFactor",0));
            }
        }
        if(Info.GetProperty("domain").GetString()!.Contains("DECAL",StringComparison.Ordinal)){
            Result["Blend"]="Decal";
        }else if(Blend.Contains("MASKED",StringComparison.Ordinal)){
            Result["Blend"]="Masked";
        }else if(!Blend.Contains("OPAQUE",StringComparison.Ordinal)){
            Result["Blend"]="Translucent";
        }
        if(Info.GetProperty("twoSided").GetBoolean()){Result["TwoSided"]=true;}
        // 色の画像があるときも、係数は掛け合わせる。
        Result["ColorR"]=Space.Clamp(Color[0]);
        Result["ColorG"]=Space.Clamp(Color[1]);
        Result["ColorB"]=Space.Clamp(Color[2]);
        if(Color[3]<1){Result["Opacity"]=Space.Clamp(Color[3]);}
        Put(Result,"ColorMap",ColorMap);
        Result["Roughness"]=Space.Clamp(Roughness);
        Result["Metallic"]=Space.Clamp(Metallic);
        if(Emissive.Any(static Value=>Value>0)){
            Result["EmissiveR"]=Place.Round(Emissive[0]);
            Result["EmissiveG"]=Place.Round(Emissive[1]);
            Result["EmissiveB"]=Place.Round(Emissive[2]);
            Put(Result,"EmissiveMap",EmissiveMap);
        }
        Put(Result,"NormalMap",this.Texture(Baked.RootElement,Material,"normalTexture",Package));
        if(Material.TryGetProperty("alphaCutoff",out var Cutoff)){Result["MaskThreshold"]=Space.Clamp(Cutoff.GetDouble());}
        if(Shading.Contains("SUBSURFACE",StringComparison.Ordinal)||Shading.Contains("FOLIAGE",StringComparison.Ordinal)){Result["Scattering"]=0.4;}
        return Result;
    }
    private static void Put(JsonObject Result,string Name,string? Value){
        if(!string.IsNullOrEmpty(Value)){Result[Name]=Value;}
    }
    private static void Put(JsonObject Result,string Name,double Value)=>Result[Name]=Space.Clamp(Value);
    private static double Number(JsonElement Value,string Name,double Fallback){
        if(Value.TryGetProperty(Name,out var Found)){return Found.GetDouble();}
        return Fallback;
    }
    private string? Texture(JsonElement Baked,JsonElement Owner,string Name,string Package){
        if(!Owner.TryGetProperty(Name,out var Slot)||!Slot.TryGetProperty("index",out var Index)){return null;}
        var Texture=Baked.GetProperty("textures")[Index.GetInt32()];
        var Uri=Uri_(Baked.GetProperty("images")[Texture.GetProperty("source").GetInt32()].GetProperty("uri").GetString()!);
        var Folder=Package[..Package.LastIndexOf('/')];
        var From=Path.Combine(Path.GetDirectoryName(Source.File(Package,""))!,Uri);
        if(!File.Exists(From)){
            Source.Miss(T("材質の画像が無い：","Missing material image: ","Falta la imagen del material: ","缺少材质图像：","머티리얼 이미지가 없음: ")+Uri);
            return null;
        }
        var Asset="Assets"+Folder+"/"+Uri;
        UnrealImport.Source.Copy(From,Source.AssetFile(Asset));
        return Asset;
    }
    private static string Uri_(string Value)=>System.Uri.UnescapeDataString(Value);
    /// <summary>文字に使う、色だけの材質。</summary>
    internal string Plain(double R,double G,double B){
        var Name=string.Create(CultureInfo.InvariantCulture,$"Assets/文字の色/{(int)Math.Round(R*255):X2}{(int)Math.Round(G*255):X2}{(int)Math.Round(B*255):X2}.material.json");
        if(this.Done.TryAdd(Name,Name)){
            UnrealImport.Source.Write(Source.AssetFile(Name),new JsonObject{["ColorR"]=Space.Clamp(R),["ColorG"]=Space.Clamp(G),["ColorB"]=Space.Clamp(B),["Roughness"]=0.7});
        }
        return Name;
    }
}
internal static class Space{
    internal static JsonNode Clamp(double Value)=>Place.Round(Math.Clamp(Value,0,1));
    /// <summary>sRGB の 0～255 を、線形の 0～1 に直す。</summary>
    internal static double Linear(double Byte){
        var Value=Byte/255;
        if(Value<=0.04045){return Value/12.92;}
        return Math.Pow((Value+0.055)/1.055,2.4);
    }
}
