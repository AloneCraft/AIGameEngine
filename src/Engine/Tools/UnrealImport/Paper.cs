using System.Numerics;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>UE の絵の板（Paper2D）。切り抜いた形を 1 つの形の素材に、絵を光を受けない材質に直す。</summary>
internal sealed class Paper(Source Source){
    internal readonly record struct Card(string Mesh,string Material);
    private readonly Dictionary<string,Card?> Known=new(StringComparer.Ordinal);
    private UnrealObject? Load(string Package){
        var Path=Source.File(Package,".t3d");
        if(!File.Exists(Path)){return null;}
        return UnrealText.Parse(UnrealText.ReadFile(Path)).Children.FirstOrDefault();
    }
    /// <summary>絵 1 枚。書き出しに形が無ければ null。</summary>
    internal Card? Find(string? Reference){
        var Package=UnrealImport.Source.Package(UnrealText.Reference(Reference)??"");
        if(Package.Length==0){return null;}
        if(!this.Known.TryGetValue(Package,out var Found)){this.Known.Add(Package,Found=this.Write(Package));}
        return Found;
    }
    private Card? Write(string Package){
        if(this.Load(Package) is not{}Main){
            Source.Miss(T("絵の板の書き出しが無い：","Missing sprite export: ","Falta la exportación del sprite: ","缺少精灵导出：","스프라이트 내보내기가 없음: ")+Package);
            return null;
        }
        // 三角形の角ごとに、横・縦（cm）と、絵の中の場所が並ぶ。
        var Corners=new List<Vector4>();
        for(var Index=0;Main.Get($"BakedRenderData({Index})") is{}Text;Index++){
            var Row=UnrealText.Struct(Text);
            float Side(string Name)=>(float)UnrealText.Number(Row.GetValueOrDefault(Name),0);
            Corners.Add(new(Side("X"),Side("Y"),Side("Z"),Side("W")));
        }
        if(Corners.Count<3){return null;}
        var Colors=new byte[Corners.Count*4];
        Colors.AsSpan().Fill(255);
        var Asset=UnrealImport.Source.Asset(Package,".glb");
        UnrealImport.Source.WriteBytes(Source.AssetFile(Asset),Glb.Write(Package[(Package.LastIndexOf('/')+1)..],[.. Corners.Select(static Item=>new Vector3(Item.X*0.01f,Item.Y*0.01f,0))],
            [.. Corners.Select(static _=>-Vector3.UnitZ)],[.. Corners.Select(static _=>new Vector4(1,0,0,1))],[.. Corners.Select(static Item=>new Vector2(Item.Z,Item.W))],Colors,
            [.. Enumerable.Range(0,Corners.Count).Select(static Index=>(ushort)Index)]));
        var Image=UnrealImport.Source.Package(UnrealText.Reference(Main.Get("BakedSourceTexture"))??UnrealText.Reference(Main.Get("SourceTexture"))??"");
        var Material=UnrealImport.Source.Asset(Image,".絵の板.material.json");
        var Texture=Source.TextureAsset(Image,"");
        UnrealImport.Source.Write(Source.AssetFile(Material),new JsonObject{["ColorR"]=0,["ColorG"]=0,["ColorB"]=0,["ColorMap"]=Texture,["EmissiveR"]=1,["EmissiveG"]=1,["EmissiveB"]=1,["EmissiveMap"]=Texture,
            ["Roughness"]=1,["Metallic"]=0,["Blend"]="Masked",["MaskThreshold"]=0.3333,["TwoSided"]=true});
        return new(Asset,Material);
    }
    internal void Write(Part Part,Pieces Result){
        if(this.Find(Part.Value("SourceSprite")) is not{}Card){return;}
        Put(Result,Card);
    }
    private static void Put(Pieces Result,Card Card){
        Result.Add("AIGameEngine.Runtime.Windows.StaticMesh",new(){["AssetPath"]=Card.Mesh});
        Result.Add("AIGameEngine.Runtime.Windows.MeshMaterials",new(){["Paths"]=Card.Material});
    }
    /// <summary>絵を次々に替えて動かす板。</summary>
    internal void WriteMoving(Part Part,Pieces Result){
        if(UnrealText.Reference(Part.Value("SourceFlipbook")) is not{}Path||this.Book(UnrealImport.Source.Package(Path)) is not{}Book){return;}
        Put(Result,Book.First);
        Result.Add(Source.Root+".UE.UE絵の動き",new(){["素材"]=UnrealImport.Source.Package(Path),["形"]=Book.Frames,["速さ"]=Place.Round(Book.Rate),["倍率"]=Place.Round(Part.Number("PlayRate",1)),["繰り返す"]=UnrealText.Bool(Part.Value("bLooping"),true)});
    }
    /// <summary>図が後から差し替える「絵の動き」の表。UE の場所から、形の列と速さと材質を引く。</summary>
    internal JsonObject Books{get;}=[];
    internal (Card First,string Frames,double Rate)? Book(string Package){
        if(this.Load(Package) is not{}Main){return null;}
        var Frames=new List<string>();
        Card? First=null;
        for(var Index=0;Main.Get($"KeyFrames({Index})") is{}Text;Index++){
            var Row=UnrealText.Struct(Text);
            if(this.Find(Row.GetValueOrDefault("Sprite")) is not{}Card){continue;}
            First??=Card;
            for(var Repeat=(int)UnrealText.Number(Row.GetValueOrDefault("FrameRun"),1);Repeat>0;Repeat--){Frames.Add(Card.Mesh);}
        }
        if(First is not{}Start){return null;}
        var Rate=UnrealText.Number(Main.Get("FramesPerSecond"),15);
        this.Books[Package]=new JsonObject{["形"]=string.Join('|',Frames),["速さ"]=Place.Round(Rate),["材質"]=Start.Material};
        return (Start,string.Join('|',Frames),Rate);
    }
}
