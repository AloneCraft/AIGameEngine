using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.UnrealImport;
/// <summary>書き出し元と、取り込み先のゲーム。素材の場所と、場面の名前の対応を決める。</summary>
internal sealed class Source(string From,string Game,string Root){
    internal string From{get;}=From;
    internal string Game{get;}=Game;
    /// <summary>場面と C# の名前空間の先頭。</summary>
    internal string Root{get;}=Root;
    /// <summary>
    /// 露出の下限と上限を、写真の単位（EV100）で書くプロジェクトか。UE の既定は「書かない」で、そのときは輝度（cd/m²）そのもの。
    /// 新しいプロジェクトのひな形は、<c>Config/DefaultEngine.ini</c> に「書く」と入れる。
    /// </summary>
    internal bool ExtendedLuminance{get;}=Setting(From,"r.DefaultFeature.AutoExposure.ExtendDefaultLuminanceRange") is "1" or "True" or "true";
    /// <summary>何も書いていないときの、露出の下限。</summary>
    internal double Darkest{
        get{
            if(this.ExtendedLuminance){return -10;}
            return 0.03;
        }
    }
    /// <summary>何も書いていないときの、露出の上限。</summary>
    internal double Brightest{
        get{
            if(this.ExtendedLuminance){return 20;}
            return 8;
        }
    }
    /// <summary>露出の下限・上限に書いた値を EV100 にする。エンジンの露出は 1/(1.2×2^EV100)、UE の輝度で書く露出は 1/輝度。</summary>
    internal double Ev100(double Value){
        if(this.ExtendedLuminance){return Value;}
        return Math.Log2(Math.Max(Value,0.0001)/1.2);
    }
    /// <summary>自動露出の測光に書いた明るさの範囲（log2）を、輝度（cd/m²）にする。写真の単位で書くプロジェクトでは EV100。</summary>
    internal double MeterLuminance(double Value){
        if(this.ExtendedLuminance){return 1.2*Math.Pow(2,Value);}
        return Math.Pow(2,Value);
    }
    /// <summary>何も書いていないときの、測光の下限と上限（log2）。</summary>
    internal (double Low,double High) MeterRange{
        get{
            if(this.ExtendedLuminance){return (-10,20);}
            return (-8,4);
        }
    }
    /// <summary>プロジェクトの設定 1 つ。書いていなければ null。</summary>
    private static string? Setting(string From,string Name){
        var Path=System.IO.Path.Combine(From,"Config","DefaultEngine.ini");
        if(!System.IO.File.Exists(Path)){return null;}
        return System.IO.File.ReadLines(Path).Select(static Line=>Line.Split(';')[0].Split('=',2)).LastOrDefault(Pair=>Pair.Length==2&&string.Equals(Pair[0].Trim(),Name,StringComparison.OrdinalIgnoreCase))?[1].Trim();
    }
    /// <summary>そのまま直せなかった物と、その数。</summary>
    internal SortedDictionary<string,int> Missing{get;}=new(StringComparer.Ordinal);
    internal void Miss(string What){
        this.Missing.TryGetValue(What,out var Count);
        this.Missing[What]=Count+1;
    }
    /// <summary><c>/Game/A/B.B</c> や <c>/Game/A/B.B_C</c> の、点より前。</summary>
    internal static string Package(string Path){
        var Dot=Path.LastIndexOf('.');
        if(Dot>Path.LastIndexOf('/')){return Path[..Dot];}
        return Path;
    }
    internal string File(string Package,string Extension)=>Path.Combine(this.From,Package.TrimStart('/').Replace('/',Path.DirectorySeparatorChar))+Extension;
    /// <summary>ゲームから見た素材のパス。UE の場所と同じ並びにする。</summary>
    internal static string Asset(string Package,string Extension)=>"Assets"+Package+Extension;
    internal string AssetFile(string Asset)=>Path.Combine(this.Game,Asset.Replace('/',Path.DirectorySeparatorChar));
    internal static string Id(string Key){
        var Bytes=MD5.HashData(Encoding.UTF8.GetBytes(Key));
        Bytes[6]=(byte)(Bytes[6]&0x0F|0x50);
        Bytes[8]=(byte)(Bytes[8]&0x3F|0x80);
        return new Guid(Bytes,bigEndian:true).ToString();
    }
    private readonly Dictionary<string,string> Names=new(StringComparer.Ordinal);
    private readonly HashSet<string> Used=new(StringComparer.OrdinalIgnoreCase);
    /// <summary>素材の場所ごとに、重ならない C# の名前を決める。決める順で変わらないよう、始めに全部の場所を順に渡しておく。</summary>
    internal string NameOf(string Package){
        if(this.Names.TryGetValue(Package,out var Known)){return Known;}
        var Name=Identifier(Package[(Package.LastIndexOf('/')+1)..]);
        var Unique=Name;
        for(var Number=2;!this.Used.Add(Unique);Number++){Unique=Name+"_"+Number;}
        this.Names.Add(Package,Unique);
        return Unique;
    }
    internal static string Identifier(string Text){
        var Result=new StringBuilder();
        foreach(var Character in Text){
            if(char.IsLetterOrDigit(Character)||Character=='_'){Result.Append(Character);}else{Result.Append('_');}
        }
        if(Result.Length==0||char.IsDigit(Result[0])){Result.Insert(0,'_');}
        return Result.ToString();
    }
    internal static readonly JsonSerializerOptions Json=new(){WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    /// <summary>中身が同じなら書かない。組み立て直しを減らすため。</summary>
    internal static void Write(string Path,string Text){
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        Text=Text.Replace("\r\n","\n",StringComparison.Ordinal);
        if(System.IO.File.Exists(Path)&&System.IO.File.ReadAllText(Path)==Text){return;}
        System.IO.File.WriteAllText(Path,Text,new UTF8Encoding(false));
    }
    /// <summary>中身が同じなら書かない。変わっていない物を、組み立てがまた処理しないようにするため。</summary>
    internal static void WriteBytes(string Path,byte[] Bytes){
        if(System.IO.File.Exists(Path)&&System.IO.File.ReadAllBytes(Path).AsSpan().SequenceEqual(Bytes)){return;}
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        System.IO.File.WriteAllBytes(Path,Bytes);
    }
    internal static void Write(string Path,JsonNode Node)=>Write(Path,Node.ToJsonString(Json)+"\n");
    private ILookup<string,string>? Exported;
    /// <summary>その名前で書き出した物の場所。</summary>
    internal IEnumerable<string> Find(string Name,string Extension){
        this.Exported??=Directory.EnumerateFiles(this.From,"*"+Extension,SearchOption.AllDirectories).ToLookup(static Item=>Path.GetFileNameWithoutExtension(Item),Item=>"/"+Path.GetRelativePath(this.From,Item)[..^Extension.Length].Replace('\\','/'));
        return this.Exported[Name];
    }
    private readonly Dictionary<(string Package,bool Srgb),string> Images=[];
    /// <summary>画像の素材。書き出せなかった画像は、UE の標準の画像で代える。</summary>
    internal string TextureAsset(string Package,string Sampler){
        if(Package.Length>0&&System.IO.File.Exists(this.File(Package,".png"))){
            var Asset_=Asset(Package,".png");
            Copy(this.File(Package,".png"),this.AssetFile(Asset_));
            return Asset_;
        }
        if(Package.Length>0&&System.IO.File.Exists(this.File(Package,".hdr"))){
            var Asset_=Asset(Package,".hdr");
            Copy(this.File(Package,".hdr"),this.AssetFile(Asset_));
            return Asset_;
        }
        if(Package.Length>0&&System.IO.File.Exists(this.File(Package,".dds"))){
            var Srgb=Surfaces.SurfaceCompiler.IsSrgb(Sampler);
            if(!this.Images.TryGetValue((Package,Srgb),out var Known)){
                Known=Asset(Package,FloatImage.Import(this.File(Package,".dds"),this.AssetFile(Asset(Package,"")),Srgb));
                this.Images.Add((Package,Srgb),Known);
            }
            return Known;
        }
        if(this.CanvasSize(Package) is not null||Package.StartsWith(ScreenCopies,StringComparison.Ordinal)){return "capture:"+Package;}
        if(Package.Length>0){this.Miss(T("画像の書き出しが無い：","Missing texture export: ","Falta la exportación de la textura: ","缺少贴图导出：","텍스처 내보내기가 없음: ")+Package);}
        var Other="/Engine/EngineResources/WhiteSquareTexture";
        if(Sampler.Contains("Normal",StringComparison.Ordinal)){Other="/Engine/EngineMaterials/DefaultNormal";}
        if(Package==Other){return "";}
        return this.TextureAsset(Other,"");
    }
    /// <summary>画面の絵の写し（SlatePostBuffer）。中身は、画面の部品（PostBufferUpdate）が作る。</summary>
    private const string ScreenCopies="/Engine/EngineResources/SlatePost";
    /// <summary>描いて中身を作る画像（TextureRenderTarget2D）の大きさ。そうでない素材なら null。</summary>
    internal (int Width,int Height)? CanvasSize(string Package){
        var Path_=this.File(Package,".t3d");
        if(Package.Length==0||!System.IO.File.Exists(Path_)||Code.Conversion.ClassOf(Path_)!="/Script/Engine.TextureRenderTarget2D"){return null;}
        var Item=UnrealText.Parse(UnrealText.ReadFile(Path_)).Children[0];
        return ((int)UnrealText.Number(Item.Get("SizeX"),256),(int)UnrealText.Number(Item.Get("SizeY"),256));
    }
    internal static void Copy(string From,string To){
        Directory.CreateDirectory(Path.GetDirectoryName(To)!);
        var Old=new FileInfo(To);
        var New=new FileInfo(From);
        if(Old.Exists&&Old.Length==New.Length&&Old.LastWriteTimeUtc==New.LastWriteTimeUtc){return;}
        System.IO.File.Copy(From,To,true);
    }
}
