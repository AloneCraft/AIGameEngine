using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport;
/// <summary>図の中だけで使う素材も取り込み、UE の場所から素材を引く表（<c>Assets/素材の表.json</c>）を書く。</summary>
internal sealed partial class AssetTable(Source Source,Materials Materials,Convert Convert){
    [GeneratedRegex("^//@value \\S+ \"(?<name>[^\"]+)\" = (?<value>\\S+)",RegexOptions.Multiline)]private static partial Regex Value();
    internal void Import(IEnumerable<string> Packages){
        foreach(var Package in Packages.Order(StringComparer.Ordinal)){
            if(Package.StartsWith("/Script/",StringComparison.Ordinal)||Package.Contains(':',StringComparison.Ordinal)){ continue; }
            if(File.Exists(Source.File(Package,".glb"))){ Convert.Model(Package); } else if(File.Exists(Source.File(Package,".material.json"))){ Materials.Import(Package); } else if(File.Exists(Source.File(Package,".wav"))){
                UnrealImport.Source.Copy(Source.File(Package,".wav"),Source.AssetFile(UnrealImport.Source.Asset(Package,".wav")));
            } else if(File.Exists(Source.File(Package,".png"))||File.Exists(Source.File(Package,".hdr"))||File.Exists(Source.File(Package,".dds"))){ Source.TextureAsset(Package,""); } else if(File.Exists(Source.File(Package,".t3d"))&&Code.Conversion.ClassOf(Source.File(Package,".t3d")).EndsWith(".PaperFlipbook",StringComparison.Ordinal)){ Convert.Cards.Book(Package); }
        }
    }
    /// <summary>ゲームの中に今ある素材から作るので、範囲を絞って取り込んだときも、前に取り込んだ物が残る。</summary>
    internal void Write(){
        var Root=Source.AssetFile("Assets");
        var (Surfaces,Values,Models,Boxes,Lengths,Sounds,Images)=(new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject());
        foreach(var File_ in Directory.EnumerateFiles(Root,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Asset="Assets/"+Path.GetRelativePath(Root,File_).Replace('\\','/');
            string Package(string Extension)=>Asset["Assets".Length..^Extension.Length];
            if(Asset.EndsWith(".material.json",StringComparison.Ordinal)){
                Surfaces[Package(".material.json")]=Asset;
                if(this.ValuesOf(File_) is { Count:>0 } Known){ Values[Asset]=Known; }
            } else if(Asset.EndsWith(".glb",StringComparison.Ordinal)){
                Models[Package(".glb")]=Asset;
                Measure(File_,Asset,Boxes,Lengths);
            } else if(Asset.EndsWith(".wav",StringComparison.Ordinal)){
                Sounds[Package(".wav")]=Asset;
                Lengths[Asset]=WaveSeconds(File_);
            } else if(Path.GetExtension(Asset) is ".png" or ".hdr" or ".dds"&&!Images.ContainsKey(Package(Path.GetExtension(Asset)))){ Images[Package(Path.GetExtension(Asset))]=Asset; }
        }
        UnrealImport.Source.Write(Path.Combine(Root,"素材の表.json"),new JsonObject{ ["絵の動き"]=Convert.Cards.Books,["材質"]=Surfaces,["材質の値"]=Values,["形"]=Models,["箱"]=Boxes,["長さ"]=Lengths,["音"]=Sounds,["画像"]=Images });
    }
    private JsonObject? ValuesOf(string File_){
        using var Document=JsonDocument.Parse(File.ReadAllText(File_));
        if(!Document.RootElement.TryGetProperty("Program",out var Program)||!File.Exists(Source.AssetFile(Program.GetString()!))){ return null; }
        var Result=new JsonObject();
        foreach(Match Item in Value().Matches(File.ReadAllText(Source.AssetFile(Program.GetString()!)))){ Result[Item.Groups["name"].Value]=Item.Groups["value"].Value; }
        if(Document.RootElement.TryGetProperty("ProgramValues",out var Own)&&Own.ValueKind==JsonValueKind.String){
            foreach(var Pair in Own.GetString()!.Split(';')){
                var At=Pair.IndexOf('=');
                if(At>0){ Result[Pair[..At]]=Pair[(At+1)..]; }
            }
        }
        return Result;
    }
    /// <summary>形の大きさ（cm、UE の軸）と、動きの長さ（秒）。glTF の軸は x=X、y=Z、z=Y、単位は m。</summary>
    private static void Measure(string File_,string Asset,JsonObject Boxes,JsonObject Lengths){
        using var Stream=File.OpenRead(File_);
        Span<byte> Head=stackalloc byte[20];
        Stream.ReadExactly(Head);
        var Text=new byte[BinaryPrimitives.ReadInt32LittleEndian(Head[12..])];
        Stream.ReadExactly(Text);
        using var Document=JsonDocument.Parse(Text);
        var Root=Document.RootElement;
        double[] Low=[double.MaxValue,double.MaxValue,double.MaxValue],High=[double.MinValue,double.MinValue,double.MinValue];
        if(Root.TryGetProperty("meshes",out var Meshes)){
            foreach(var Primitive in Meshes.EnumerateArray().SelectMany(static Item=>Item.GetProperty("primitives").EnumerateArray())){
                if(!Primitive.GetProperty("attributes").TryGetProperty("POSITION",out var Accessor)){ continue; }
                var Points=Root.GetProperty("accessors")[Accessor.GetInt32()];
                if(!Points.TryGetProperty("min",out var Min)||!Points.TryGetProperty("max",out var Max)){ continue; }
                for(var Axis=0;Axis<3;Axis++){ (Low[Axis],High[Axis])=(Math.Min(Low[Axis],Min[Axis].GetDouble()),Math.Max(High[Axis],Max[Axis].GetDouble())); }
            }
        }
        if(Low[0]<=High[0]){ Boxes[Asset]=new JsonArray([.. new[]{ Low[0],Low[2],Low[1],High[0],High[2],High[1] }.Select(static Item=>(JsonNode)Math.Round(Item*100,3))]); }
        if(!Root.TryGetProperty("animations",out var Motions)){ return; }
        var Seconds=0.0;
        foreach(var Sampler in Motions.EnumerateArray().SelectMany(static Item=>Item.GetProperty("samplers").EnumerateArray())){
            if(Root.GetProperty("accessors")[Sampler.GetProperty("input").GetInt32()].TryGetProperty("max",out var End)){ Seconds=Math.Max(Seconds,End[0].GetDouble()); }
        }
        Lengths[Asset]=Math.Round(Seconds,4);
    }
    private static double WaveSeconds(string File_){
        using var Reader=new BinaryReader(File.OpenRead(File_));
        Reader.BaseStream.Position=12;
        var Rate=0;
        while(Reader.BaseStream.Position+8<=Reader.BaseStream.Length){
            var (Kind,Size)=(Reader.ReadUInt32(),Reader.ReadUInt32());
            var Next=Reader.BaseStream.Position+Size+(Size&1);
            if(Kind==0x20746D66){
                Reader.BaseStream.Position+=8;
                Rate=Reader.ReadInt32();
            }
            if(Kind==0x61746164&&Rate>0){ return Math.Round(Size/(double)Rate,4); }
            Reader.BaseStream.Position=Next;
        }
        return 0;
    }
}
