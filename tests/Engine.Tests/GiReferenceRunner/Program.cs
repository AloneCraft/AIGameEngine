using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>基準の絵を作る、比べる、検査のために測る、のどれかを行う。</summary>
internal static class Program{
    private const string Usage="""
        使い方: GiReference 命令 [設定]
          list                              場面の名前と目的を出す
          render 場面 ... | all             基準の絵を作る。結果は --out（標準は .artifacts/gi-reference）
              --size 480x270 --samples 1024 --seed 1 --threads 0 --stop 0
              --stop は、計算の量を倍にしたときの差（%）。それ以下になったら終える
          compare 基準 比べる絵             2 枚の差を測る。.pfm は nit、.png は表示用の 8 ビットとして読む
              --ev 7 --compensation 0       場面の露出（PostProcessVolume と同じ値）
              --layers 名前                 render が書いた層。影の中（間接光だけ）の差も出す
              --dark 左,上,幅,高さ --bright 左,上,幅,高さ   暗いはずの場所への漏れを出す
              --map 絵.png                  差の大きい所を明るくした絵を書く
          capture フォルダー                エンジンの絵を撮る（Windows と GPU が要る）
          scorecard 絵のフォルダー          撮った絵を採点し、表を書く。--samples 1024 --out フォルダー
          measure 測定名 出力ファイル       機能票の検査が使う。analytic、repeat、scenes、scorecard
        """;
    internal static readonly JsonSerializerOptions Readable=new(){WriteIndented=true,Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};
    private static readonly string[] Known=["out","size","samples","seed","threads","stop","ev","compensation","layers","dark","bright","map"];

    internal static int RunMain(string[] Args){
        var Words=new List<string>();
        var Settings=new Dictionary<string,string>();
        for(var I=0;I<Args.Length;I++){
            if(!Args[I].StartsWith("--",StringComparison.Ordinal)){
                Words.Add(Args[I]);
                continue;
            }
            if(!Known.Contains(Args[I][2..])||I+1>=Args.Length){
                Console.Error.WriteLine("使えない設定です: "+Args[I]+"\n"+Usage);
                return 2;
            }
            Settings[Args[I][2..]]=Args[++I];
        }
        try{
            switch(Words){
                case ["list"]:
                    foreach(var Name in SceneReader.Names){Console.WriteLine($"{Name,-18}{SceneReader.Load(Name).Purpose}");}
                    return 0;
                case ["render",..{Count:>0}]:
                    Render([..Words.Skip(1)],Settings);
                    return 0;
                case ["compare",var Reference,var Test]:
                    Print(Compare(Reference,Test,Settings));
                    return 0;
                case ["capture",var Folder]:
                    Scorecard.Capture(Path.GetFullPath(Folder));
                    return 0;
                case ["scorecard",var Folder]:
                    WriteCard(Path.GetFullPath(Folder),Output(Settings),(int)Number(Settings,"samples",1024));
                    return 0;
                case ["measure",var Name,var File]:
                    Print(Write(new(){["measures"]=Measure(Name)},File));
                    return 0;
            }
        }catch(Exception Error) when(Error is ArgumentException or InvalidDataException or IOException or PlatformNotSupportedException or FormatException or InvalidOperationException or TimeoutException){
            Console.Error.WriteLine(Error.Message);
            return 1;
        }
        Console.Error.WriteLine(Usage);
        return 2;
    }

    private static JsonObject Measure(string Name){
        switch(Name){
            case "analytic":return Analytic.Measure(1);
            case "repeat":return Probes.Repeat();
            case "scenes":return Probes.Scenes();
            case "scorecard":
                var Folder=Path.Combine(Output([]),"scorecard");
                Scorecard.Capture(Folder);
                return WriteCard(Folder,Folder,512);
            default:throw new ArgumentException("測定名は analytic、repeat、scenes、scorecard のどれかです: "+Name);
        }
    }

    private static JsonObject WriteCard(string Pictures,string Folder,int Samples){
        var Card=Scorecard.Judge(Pictures,Folder,Samples);
        if(Card["rows"]!.AsArray().Count==0){throw new FileNotFoundException(Pictures+" に、場面-品質.png の名前の絵がありません。");}
        Directory.CreateDirectory(Folder);
        Write(Card,Path.Combine(Folder,"scorecard.json"));
        var Table=Scorecard.Table(Card);
        File.WriteAllText(Path.Combine(Folder,"scorecard.md"),Table);
        Console.WriteLine(Table);
        return Card;
    }

    private static void Render(string[] Names,Dictionary<string,string> Settings){
        if(Names is ["all"]){Names=SceneReader.Names;}
        var (Width,Height)=Studio.Size(Settings.GetValueOrDefault("size","480x270"));
        var Seed=(ulong)Number(Settings,"seed",1);
        foreach(var Name in Names){
            var Scene=SceneReader.Load(Name);
            Console.WriteLine($"{Name}（{Scene.Purpose}）");
            var (Picture,Rounds)=Studio.Paint(Scene,Width,Height,(int)Number(Settings,"samples",1024),Seed,Number(Settings,"stop",0),(int)Number(Settings,"threads",0),static Item=>{
                var Change="";
                if(double.IsFinite(Item.ChangePercent)){Change=$"、半分の量との差 {Item.ChangePercent:F2} %";}
                Console.WriteLine($"  光線 {Item.Samples,6} 本: 雑音 {Item.NoisePercent:F2} %{Change}、{Item.Seconds:F1} 秒");
            });
            Studio.Save(Scene,Picture,Rounds,Seed,Output(Settings));
        }
        Console.WriteLine("保存した場所: "+Output(Settings));
    }

    private static JsonObject Compare(string Reference,string Test,Dictionary<string,string> Settings){
        var Exposure=DisplayCurve.Exposure(Number(Settings,"ev",7),Number(Settings,"compensation",0));
        var Screen=Reference.EndsWith(".png",StringComparison.OrdinalIgnoreCase)||Test.EndsWith(".png",StringComparison.OrdinalIgnoreCase);
        LinearImage Read(string FullPath){
            if(FullPath.EndsWith(".png",StringComparison.OrdinalIgnoreCase)){return LinearImage.ReadPng(FullPath).Map(DisplayCurve.Undo);}
            var Image=LinearImage.ReadPfm(FullPath).Map(Color=>Color*Exposure);
            // 片方が 8 ビットの絵なら、もう片方も同じ粗さにそろえる。
            if(Screen){Image=Image.Map(static Color=>DisplayCurve.Undo(DisplayCurve.Quantize(DisplayCurve.Apply(Color))));}
            return Image;
        }
        var (A,B)=(Read(Reference),Read(Test));
        int[]?Shade=null;
        if(Settings.TryGetValue("layers",out var Layers)){
            LinearImage Layer(string Name)=>LinearImage.ReadPfm($"{Layers}.{Name}.pfm");
            var (Diffuse,Specular)=(Layer("diffuse"),Layer("specular"));
            var Indirect=new LinearImage(Diffuse.Width,Diffuse.Height);
            for(var I=0;I<Indirect.Count;I++){Indirect[I]=Diffuse[I]+Specular[I];}
            Shade=ImageComparison.IndirectOnly(Layer("direct"),Layer("emission"),Indirect);
        }
        var Result=ImageComparison.Measure(A,B,Shade);
        if(Settings.TryGetValue("dark",out var Dark)&&Settings.TryGetValue("bright",out var Bright)){
            foreach(var (Name,Image) in new[]{("reference",A),("test",B)}){
                var Leak=ImageComparison.LeakOf(Image,Area(Dark),Area(Bright));
                Result[Name+"LeakMeanPercent"]=Math.Round(Leak.MeanPercent,4);
                Result[Name+"LeakMaximumPercent"]=Math.Round(Leak.MaximumPercent,4);
            }
        }
        if(Settings.TryGetValue("map",out var Map)){
            var Seen=Flip.Compare(A.Map(DisplayCurve.Apply),B.Map(DisplayCurve.Apply));
            var Image=new LinearImage(A.Width,A.Height);
            for(var I=0;I<Seen.Length;I++){Image[I]=Vector.Gray(Seen[I]);}
            Image.WritePng(Map);
        }
        return Result;
    }

    private static Region Area(string Text){
        if(Text.Split(',')is not [var Left,var Top,var Width,var Height]){throw new ArgumentException("範囲は 左,上,幅,高さ と書いてください: "+Text);}
        int Whole(string Part)=>int.Parse(Part,CultureInfo.InvariantCulture);
        return new(Whole(Left),Whole(Top),Whole(Width),Whole(Height));
    }

    private static double Number(Dictionary<string,string> Settings,string Name,double Fallback){
        if(!Settings.TryGetValue(Name,out var Text)){return Fallback;}
        return double.Parse(Text,CultureInfo.InvariantCulture);
    }

    private static string Output(Dictionary<string,string> Settings)=>Path.GetFullPath(Settings.GetValueOrDefault("out",Path.Combine(Repository.Root,".artifacts","gi-reference")));

    private static JsonObject Write(JsonObject Value,string FullPath){
        File.WriteAllText(FullPath,Value.ToJsonString(Readable)+"\n");
        return Value;
    }

    private static void Print(JsonObject Value)=>Console.WriteLine(Value.ToJsonString(Readable));
}
