using System.Buffers.Binary;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json.Nodes;
using AIGameEngine.UnrealImport.Surfaces;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>
/// UE の地形（Landscape）の 1 区画を、形の素材 1 つに直す。高さと向きは区画の画像から、材質の層の濃さは頂点の色に入れる。
/// 頂点は画像の点と同じ間隔なので、情報は減らない。
/// </summary>
internal sealed class Landscape(Source Source,Materials Materials){
    /// <summary>UE が高さの 0 に使う値と、1cm あたりの段の数。</summary>
    private const int Middle=32768;
    private const double Steps=128;
    /// <summary>穴とみなす、見えなさの濃さ。</summary>
    private const int Hole=170;
    private readonly record struct Image(int Width,int Height,byte[] Bgra){
        /// <param name="Channel">0 から順に、赤・緑・青・透け方。</param>
        internal int At(int X,int Y,int Channel)=>this.Bgra[(Y*this.Width+X)*4+(Channel==3?3:2-Channel)];
    }
    private readonly Dictionary<UnrealObject,Image?> Images=[];
    private readonly Dictionary<string,string> LayerNames=new(StringComparer.Ordinal);
    private Image? Read(UnrealObject Owner,string? Reference){
        if(UnrealText.Reference(Reference) is not{}Path){return null;}
        var Name=Path[(Path.LastIndexOfAny([':','.'])+1)..];
        if(Owner.Children.Find(Item=>Item.Name==Name) is not{}Texture){return null;}
        if(this.Images.TryGetValue(Texture,out var Known)){return Known;}
        Image? Result=null;
        var Info=UnrealText.Struct(Texture.Get("Source"));
        var (Width,Height)=((int)UnrealText.Number(Info.GetValueOrDefault("SizeX"),0),(int)UnrealText.Number(Info.GetValueOrDefault("SizeY"),0));
        var Line=Texture.Lines.Find(static Item=>Item.Contains("TextureSourceData",StringComparison.Ordinal));
        if(Width>0&&Height>0&&Line is not null){
            var Bytes=new byte[Width*Height*4];
            var Count=0;
            var Start=Line.IndexOf("PayloadSize=",StringComparison.Ordinal);
            foreach(var Range in Line.AsSpan(Start).Split(' ')){
                var Word=Line.AsSpan(Start)[Range];
                if(Word.Length is 0 or >2){continue;}
                if(Count==Bytes.Length){break;}
                Bytes[Count++]=byte.Parse(Word,NumberStyles.HexNumber,CultureInfo.InvariantCulture);
            }
            if(Count==Bytes.Length){
                // UE は、1 つ上の行との差だけを書くことがある。
                if(Info.GetValueOrDefault("CompressionFormat")=="TSCF_UEDELTA"){
                    for(var At=Width*4;At<Bytes.Length;At++){Bytes[At]=unchecked((byte)(Bytes[At]+Bytes[At-Width*4]));}
                }
                Result=new(Width,Height,Bytes);
            }
        }
        this.Images.Add(Texture,Result);
        return Result;
    }
    private string LayerName(string? Reference){
        var Package=UnrealImport.Source.Package(UnrealText.Reference(Reference)??"");
        if(this.LayerNames.TryGetValue(Package,out var Known)){return Known;}
        var Name=Package[(Package.LastIndexOf('/')+1)..];
        var File_=Source.File(Package,".t3d");
        if(Package.Length>0&&File.Exists(File_)){
            Name=UnrealText.Unquote(UnrealText.Parse(UnrealText.ReadFile(File_)).All().Select(static Item=>Item.Get("LayerName")).FirstOrDefault(static Item=>Item is not null)??Name);
        }
        this.LayerNames.Add(Package,Name);
        return Name;
    }
    /// <summary>区画の形を書く。高さが書き出しに無ければ null。</summary>
    internal (string Mesh,string Material)? Write(Part Part,string Key){
        if(Part.Owner is not{}Owner||this.Read(Owner,Part.Value("HeightmapTexture")) is not{}Heights){
            Source.Miss(T("地形の高さが書き出しに無い区画","Landscape sections without exported heights","Secciones del terreno sin alturas exportadas","导出数据中没有高度的地形区块","내보내기에 높이가 없는 지형 구역"));
            return null;
        }
        var Blocks=Math.Max((int)Part.Number("NumSubsections",1),1);
        var Quads=Math.Max((int)Part.Number("SubsectionSizeQuads",63),1);
        var Side=Blocks*Quads+1;
        // 区画の中で分けてある所は、境の列を両方が持つ。
        int Texel(int At)=>At+Math.Min(At/Quads,Blocks-1);
        var Shift=UnrealText.Struct(Part.Value("HeightmapScaleBias"));
        var (Left,Top)=((int)Math.Round(UnrealText.Number(Shift.GetValueOrDefault("Z"),0)*Heights.Width),(int)Math.Round(UnrealText.Number(Shift.GetValueOrDefault("W"),0)*Heights.Height));
        var Surface=UnrealText.Reference(Part.Value("OverrideMaterial"))??UnrealText.Reference(Owner.Get("LandscapeMaterial"));
        var Order=Materials.Layers(Surface);
        var Layers=new List<(Image Image,int Channel,int Slot)>();
        (Image Image,int Channel)? Hidden=null;
        foreach(var (Name,Text) in Part.Values.Where(static Item=>Item.Key.StartsWith("WeightmapLayerAllocations(",StringComparison.Ordinal))){
            var Row=UnrealText.Struct(Text);
            var Index=(int)UnrealText.Number(Row.GetValueOrDefault("WeightmapTextureIndex"),0);
            if(this.Read(Owner,Part.Value($"WeightmapTextures({Index})")) is not{}Weights){continue;}
            var Channel=(int)UnrealText.Number(Row.GetValueOrDefault("WeightmapTextureChannel"),0);
            if((Row.GetValueOrDefault("LayerInfo")??"").Contains("LandscapeVisibilityLayerInfo",StringComparison.Ordinal)){
                Hidden=(Weights,Channel);
                continue;
            }
            var Slot=Order.IndexOf(this.LayerName(Row.GetValueOrDefault("LayerInfo")));
            if(Slot is >=0 and <4){Layers.Add((Weights,Channel,Slot));}
        }
        var (BaseX,BaseY)=(Part.Number("SectionBaseX",0),Part.Number("SectionBaseY",0));
        var Count=Side*Side;
        var (Positions,Normals,Uvs)=(new Vector3[Count],new Vector3[Count],new Vector2[Count]);
        var (Tangents,Colors)=(new Vector4[Count],new byte[Count*4]);
        for(var Y=0;Y<Side;Y++){
            for(var X=0;X<Side;X++){
                var (At,U,V)=(Y*Side+X,Left+Texel(X),Top+Texel(Y));
                var Height=((Heights.At(U,V,0)<<8|Heights.At(U,V,1))-Middle)/Steps;
                Positions[At]=new((float)(X*0.01),(float)(Height*0.01),(float)(Y*0.01));
                // 画像の向きは、地形を拡大した後の向き。形は拡大する前の大きさで書くので、拡大の分を戻す。
                var (Nx,Ny)=(Heights.At(U,V,2)/127.5-1,Heights.At(U,V,3)/127.5-1);
                var Nz=Math.Sqrt(Math.Max(1-Nx*Nx-Ny*Ny,1e-4));
                var Normal=Vector3.Normalize(new((float)(Nx*Math.Abs(Part.World.Sx)),(float)(Nz*Math.Abs(Part.World.Sz)),(float)(Ny*Math.Abs(Part.World.Sy))));
                Normals[At]=Normal;
                Tangents[At]=new(Vector3.Normalize(Vector3.UnitX-Normal*Normal.X),1);
                Uvs[At]=new((float)(BaseX+X),(float)(BaseY+Y));
                foreach(var (Weights,Channel,Slot) in Layers){
                    var (WeightX,WeightY)=(Texel(X),Texel(Y));
                    if(WeightX<Weights.Width&&WeightY<Weights.Height){Colors[At*4+Slot]=(byte)Weights.At(WeightX,WeightY,Channel);}
                }
                // どの層も塗っていない所は、最初の層で埋める。
                if(BinaryPrimitives.ReadInt32LittleEndian(Colors.AsSpan(At*4))==0){Colors[At*4]=255;}
            }
        }
        var Indices=new List<ushort>((Side-1)*(Side-1)*6);
        for(var Y=0;Y<Side-1;Y++){
            for(var X=0;X<Side-1;X++){
                if(Hidden is{}Mask&&Mask.Image.At(Texel(X),Texel(Y),Mask.Channel)>=Hole){continue;}
                var At=Y*Side+X;
                foreach(var Corner in (int[])[At,At+Side,At+Side+1,At,At+Side+1,At+1]){Indices.Add((ushort)Corner);}
            }
        }
        if(Indices.Count==0){return null;}
        var Asset="Assets/地形/"+UnrealImport.Source.Id(Key)+".glb";
        UnrealImport.Source.WriteBytes(Source.AssetFile(Asset),Glb.Write(Part.Name,Positions,Normals,Tangents,Uvs,Colors,CollectionsMarshal.AsSpan(Indices)));
        return (Asset,Materials.Import(Surface));
    }
}
