using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
namespace AIGameEngine.UnrealImport;
/// <summary>図の中だけで使う素材も取り込み、UE の場所から素材を引く表（<c>Assets/素材の表.json</c>）を書く。</summary>
internal sealed partial class AssetTable(Source Source,Materials Materials,Convert Convert){
    [GeneratedRegex("^//@(?:value|texture) \\S+ \"(?<name>[^\"]+)\" = (?<value>\\S+)",RegexOptions.Multiline)]private static partial Regex Value();
    internal void Import(IEnumerable<string> Packages){
        foreach(var Package in Packages.Order(StringComparer.Ordinal)){
            if(Package.StartsWith("/Script/",StringComparison.Ordinal)||Package.Contains(':',StringComparison.Ordinal)){ continue; }
            if(File.Exists(Source.File(Package,".glb"))){ Convert.Model(Package); } else if(File.Exists(Source.File(Package,".groom"))){ Grooms.Import(Source,Materials,Package); } else if(File.Exists(Source.File(Package,".material.json"))){ Materials.Import(Package); } else if(File.Exists(Source.File(Package,".wav"))){
                UnrealImport.Source.Copy(Source.File(Package,".wav"),Source.AssetFile(UnrealImport.Source.Asset(Package,".wav")));
            } else if(File.Exists(Source.File(Package,".png"))||File.Exists(Source.File(Package,".hdr"))||File.Exists(Source.File(Package,".dds"))){ Source.TextureAsset(Package,""); } else if(File.Exists(Source.File(Package,".t3d"))){
                var Class=Code.Conversion.ClassOf(Source.File(Package,".t3d"));
                if(Class.EndsWith(".PaperFlipbook",StringComparison.Ordinal)){ Convert.Cards.Book(Package); }
                if(Source.CanvasSize(Package) is var (Width,Height)){ UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Package,CanvasFile)),new JsonArray(Width,Height)); }
                if(Class=="/Script/Niagara.NiagaraDataChannelAsset"){
                    var Systems=UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d"))).Children[0].All().SelectMany(static Item=>Item.Rows("Systems")).Select(static Item=>(JsonNode)UnrealImport.Source.Package(UnrealText.Unquote(Item.Text)));
                    UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Package,ChannelFile)),new JsonArray([.. Systems]));
                }
                if(Class=="/Script/PhysicsCore.PhysicalMaterial"){
                    var (Friction,Restitution)=Collision.SurfaceOf(UnrealText.Parse(UnrealText.ReadFile(Source.File(Package,".t3d"))).Children[0]);
                    UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Package,SurfaceFile)),new JsonArray(Friction,Restitution));
                }
                if(Class is "/Script/Engine.CurveFloat" or "/Script/Engine.CurveVector" or "/Script/Engine.CurveLinearColor"){ Curve(Package); }
            }
        }
    }
    /// <summary>画面に出す材質を、画像 1 枚（<c>.画面.png</c>）に焼いたときの、掛ける色。</summary>
    internal const string PictureFile=".画面.json";
    private const string CurveFile=".曲線.json",CanvasFile=".画布.json",SurfaceFile=".面.json",ChannelFile=".通り道.json";
    /// <summary>曲線の素材。1 本を「時刻,値,入る傾き,出る傾き,種類」を「;」でつないだ文字にする。</summary>
    private void Curve(string Package){
        var Lines=Code.BlueprintCode.Lines(UnrealText.ReadFile(Source.File(Package,".t3d")));
        UnrealImport.Source.Write(Source.AssetFile(UnrealImport.Source.Asset(Package,CurveFile)),new JsonArray([.. Lines.Select(static Line=>
            (JsonNode)string.Join(';',Line.Select(static Item=>string.Join(',',Item.Select(static Number=>Number.ToString("0.######",System.Globalization.CultureInfo.InvariantCulture))))))]));
    }
    /// <summary>ゲームの中に今ある素材から作るので、範囲を絞って取り込んだときも、前に取り込んだ物が残る。</summary>
    internal void Write(){
        var Root=Source.AssetFile("Assets");
        var (Canvases,Contacts,Channels,Pictures,Placers,Hairs)=(new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject());
        var (Surfaces,Values,Models,Boxes,Lengths,Sounds,Images,Curves)=(new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject());
        foreach(var File_ in Directory.EnumerateFiles(Root,"*",SearchOption.AllDirectories).Order(StringComparer.Ordinal)){
            var Asset="Assets/"+Path.GetRelativePath(Root,File_).Replace('\\','/');
            string Package(string Extension)=>Asset["Assets".Length..^Extension.Length];
            if(Asset.EndsWith(".material.json",StringComparison.Ordinal)){
                Surfaces[Package(".material.json")]=Asset;
                if(this.ValuesOf(File_) is { Count:>0 } Known){ Values[Asset]=Known; }
            } else if(Asset.EndsWith(".glb",StringComparison.Ordinal)){
                Models[Package(".glb")]=Asset;
                Measure(File_,Asset,Boxes,Lengths);
            } else if(Asset.EndsWith(CurveFile,StringComparison.Ordinal)){
                Curves[Package(CurveFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(CanvasFile,StringComparison.Ordinal)){
                Canvases[Package(CanvasFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(PictureFile,StringComparison.Ordinal)){
                Pictures[Package(PictureFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(Grooms.TableFile,StringComparison.Ordinal)){
                Hairs[Package(Grooms.TableFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(ChannelFile,StringComparison.Ordinal)){
                Channels[Package(ChannelFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(Placements.File_,StringComparison.Ordinal)){
                Placers[Package(Placements.File_)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(SurfaceFile,StringComparison.Ordinal)){
                Contacts[Package(SurfaceFile)]=JsonNode.Parse(File.ReadAllText(File_));
            } else if(Asset.EndsWith(".wav",StringComparison.Ordinal)){
                Sounds[Package(".wav")]=Asset;
                Lengths[Asset]=WaveSeconds(File_);
            } else if(Path.GetExtension(Asset) is ".png" or ".hdr" or ".dds"&&!Images.ContainsKey(Package(Path.GetExtension(Asset)))){ Images[Package(Path.GetExtension(Asset))]=Asset; }
        }
        UnrealImport.Source.Write(Path.Combine(Root,"素材の表.json"),new JsonObject{ ["画布"]=Canvases,["面"]=Contacts,["通り道"]=Channels,["毛筋"]=Hairs,["画面の絵"]=Pictures,["手続き"]=Placers,["絵の動き"]=Convert.Cards.Books,["材質"]=Surfaces,["材質の値"]=Values,["形"]=Models,["箱"]=Boxes,["長さ"]=Lengths,["音"]=Sounds,["画像"]=Images,["曲線"]=Curves });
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
