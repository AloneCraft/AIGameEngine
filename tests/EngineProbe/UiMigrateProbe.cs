using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 画面ファイルへ移したゲームが、移す前と同じに動き、同じ絵を出すかを調べる。基準は、移す前の版を同じ台本で動かして残した絵と記録。
/// 台本と基準は <c>features/ui.migrate/灯守の旅</c> にある。
/// </summary>
internal static class UiMigrateProbe{
    /// <summary>ゲームの画面の点の数。</summary>
    private const int Width=256,Height=240;
    /// <summary>動かす exe を替える。移す前の版で基準を作り直す時だけ使う。</summary>
    private const string GameVariable="UI_MIGRATE_GAME";
    /// <summary>途中の絵と記録を残すフォルダー。人が見る時だけ使う。</summary>
    private const string KeepVariable="UI_MIGRATE_KEEP";
    private static string Folder=>Path.Combine(GameRun.Root(),"features","ui.migrate","灯守の旅");

    /// <summary>
    /// 前の形式の見た目ファイルだけを持ち、画面ファイルの無い小さなゲームを、本物のビルドで調べる。黙って通らず、場所と直し方を出して止まるか。
    /// </summary>
    internal static JsonObject Build(){
        var Game=Directory.CreateTempSubdirectory("ui-migrate-build-").FullName;
        try{
            Directory.CreateDirectory(Path.Combine(Game,"Assets"));
            Directory.CreateDirectory(Path.Combine(Game,"Scenes"));
            foreach(var Name in (string[])["Directory.Build.props","Directory.Build.targets"]){
                File.WriteAllText(Path.Combine(Game,Name),$"""<Project><Import Project="{Path.Combine(GameRun.Root(),Name)}" /></Project>""");
            }
            File.WriteAllText(Path.Combine(Game,"Game.csproj"),$"""<Project Sdk="Microsoft.NET.Sdk"><Import Project="{Path.Combine(GameRun.Root(),"build","CSharpGameEngine.Game.props")}" /></Project>""");
            File.WriteAllText(Path.Combine(Game,"Scenes","Main.json"),"""{"schemaVersion":3,"className":"Main","root":{"name":"Level","components":[]}}""");
            File.WriteAllText(Path.Combine(Game,"Assets","古い.cgeuitheme"),"{\n\"schema\":\"cge-ui-theme/1\"\n}");
            var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Game,RedirectStandardOutput=true,StandardOutputEncoding=Encoding.UTF8,ArgumentList={"build",Path.Combine(Game,"Game.csproj"),"-restore","-t:CgeCheckUi","-m:1","-nodeReuse:false","--nologo"}};
            Info.Environment["DOTNET_CLI_FORCE_UTF8_ENCODING"]="true";
            using var Run=Process.Start(Info)!;
            var Output=Run.StandardOutput.ReadToEnd();
            Run.WaitForExit();
            var (Stops,Explains)=(0,0);
            if(Run.ExitCode!=0){ Stops=1; }
            if(Output.Split('\n').Any(static Line=>Line.Contains("古い.cgeuitheme(2,",StringComparison.Ordinal)&&Line.Contains(": error CGEUI001: ",StringComparison.Ordinal)&&Line.Contains("前の部品から移す",StringComparison.Ordinal))){ Explains=1; }
            if(Explains==0){ Console.Error.WriteLine(Output); }
            return new(){["stopsOnOldLook"]=Stops,["explainsHowToMove"]=Explains};
        }finally{
            Directory.Delete(Game,true);
        }
    }

    /// <summary>全部の台本を流し、基準の絵、記録、鳴らした音の数と比べる。</summary>
    internal static JsonObject Compare()=>Compare("");
    /// <summary>一番短い台本だけを比べる。壊した実装を見つけられるかを試す時に使う。</summary>
    internal static JsonObject CompareShort()=>Compare("5逃げる");
    private static JsonObject Compare(string Only){
        var Reasons=JsonNode.Parse(File.ReadAllText(Path.Combine(Folder,"違い.json")))!.AsArray();
        var (Pictures,Torn,Unlike,Explained,Saves,WrongSaves,WrongSounds)=(0,0,0,0,0,0,0);
        foreach(var Script in UiMigrateScript.All(Folder,Only)){
            var Run=Play(Script);
            foreach(var (Name,Picture) in Run.Pictures){
                Pictures++;
                Torn+=Picture.Torn;
                var Before=PngImage.Read(File.ReadAllBytes(PicturePath(Script.Name,Name)));
                var Areas=Reasons.Where(Reason=>(string?)Reason!["絵"]==$"{Script.Name}/{Name}").Select(static Reason=>Reason!["四角"]!.AsArray().Select(static Value=>(int)Value!).ToArray()).ToArray();
                var Here=0;
                for(var Y=0;Y<Height;Y++){
                    for(var X=0;X<Width;X++){
                        if(UiGameRun.Near(Before.At(X,Y),Picture.Dots[Y*Width+X])){continue;}
                        if(Areas.Any(Area=>X>=Area[0]&&Y>=Area[1]&&X<Area[0]+Area[2]&&Y<Area[1]+Area[3])){Explained++;}else{Here++;}
                    }
                }
                if(Here>0||Picture.Torn>0){Console.Error.WriteLine($"{Script.Name}/{Name}: 基準と違う点 {Here}、色のそろわない点 {Picture.Torn}");}
                Unlike+=Here;
            }
            Saves++;
            if(!Run.Save.AsSpan().SequenceEqual(File.ReadAllBytes(SavePath(Script.Name)))){
                WrongSaves++;
                Console.Error.WriteLine($"{Script.Name}: 記録が基準と違う（{Run.Save.Length} バイト。0 なら書かれていない）");
            }
            var Sounds=int.Parse(File.ReadAllText(SoundPath(Script.Name)),CultureInfo.InvariantCulture);
            if(Run.Sounds!=Sounds){
                WrongSounds++;
                Console.Error.WriteLine($"{Script.Name}: 鳴らした音 {Run.Sounds}、基準 {Sounds}");
            }
        }
        return new(){
            ["picturesCompared"]=Pictures,
            ["tornDots"]=Torn,
            ["unlikeDots"]=Unlike,
            ["explainedDots"]=Explained,
            ["savesCompared"]=Saves,
            ["wrongSaves"]=WrongSaves,
            ["wrongSounds"]=WrongSounds
        };
    }

    /// <summary>今の版を動かし、結果を基準として残す。移す前の版で 1 回だけ使う。</summary>
    internal static JsonObject Record(){
        var (Pictures,Torn)=(0,0);
        foreach(var Script in UiMigrateScript.All(Folder)){
            var Run=Play(Script);
            if(Run.Save.Length==0){throw new InvalidOperationException($"{Script.Name}: 台本の終わりまでに記録が書かれていません。");}
            foreach(var (Name,Picture) in Run.Pictures){
                Pictures++;
                Torn+=Picture.Torn;
                if(Picture.Torn>0){Console.Error.WriteLine($"{Script.Name}/{Name}: 色のそろわない点 {Picture.Torn}");}
                Directory.CreateDirectory(Path.GetDirectoryName(PicturePath(Script.Name,Name))!);
                File.WriteAllBytes(PicturePath(Script.Name,Name),Encode(Picture.Dots,Width,Height));
            }
            File.WriteAllBytes(SavePath(Script.Name),Run.Save);
            File.WriteAllText(SoundPath(Script.Name),Run.Sounds.ToString(CultureInfo.InvariantCulture)+"\n");
        }
        return new(){["pictures"]=Pictures,["tornDots"]=Torn};
    }
    private static string PicturePath(string Script,string Name)=>Path.Combine(Folder,"基準",Script,Name+".png");
    private static string SavePath(string Script)=>Path.Combine(Folder,"基準",Script+".sav");
    private static string SoundPath(string Script)=>Path.Combine(Folder,"基準",Script+".音の数.txt");

    /// <param name="Dots">点ごとの色。</param>
    /// <param name="Torn">1 つの点の中で、色がそろっていない点の数。</param>
    private readonly record struct Picture((int R,int G,int B)[] Dots,int Torn);
    private readonly record struct Result(IReadOnlyList<(string Name,Picture Picture)> Pictures,byte[] Save,int Sounds);

    private static Result Play(UiMigrateScript Script){
        var Temporary=Directory.CreateTempSubdirectory("ui-migrate-").FullName;
        try{
            // 遊ぶ人の本物の記録に触らないように、利用者のフォルダーを作業用の場所へ替える。
            var Home=Path.Combine(Temporary,"home");
            var Slot=Path.Combine(Home,"AppData","Local","CgeSaves","灯守の旅","slot00.sav");
            Directory.CreateDirectory(Path.GetDirectoryName(Slot)!);
            var Start=Script.Start;
            if(Script.StartFrom.Length>0){Start=File.ReadAllBytes(SavePath(Script.StartFrom));}
            if(Start is not null){File.WriteAllBytes(Slot,Start);}
            var Began=File.GetLastWriteTimeUtc(Slot);
            var Program=Environment.GetEnvironmentVariable(GameVariable);
            if(string.IsNullOrEmpty(Program)){
                Program=Directory.EnumerateFiles(Path.Combine(GameRun.Root(),"Games","灯守の旅","bin","Debug"),"灯守の旅.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
            }
            var Report=Path.Combine(Temporary,"report.json");
            var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardErrorEncoding=Encoding.UTF8};
            foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
            Info.Environment["USERPROFILE"]=Home;
            Info.Environment["LOCALAPPDATA"]=Path.Combine(Home,"AppData","Local");
            // GPU による違いを避けるため、ソフト描画を使う。
            Info.Environment["CGE_GRAPHICS_ADAPTER"]="warp";
            Info.Environment["CGE_SCALABILITY_GI"]="Low";
            Info.Environment["CGE_SCALABILITY_REFLECTIONS"]="Low";
            Info.Environment["CGE_AUTOMATION_TICKS"]="1";
            Info.Environment["CGE_AUTOMATION_FRAMES"]=Script.Frames.ToString(CultureInfo.InvariantCulture);
            Info.Environment["CGE_AUTOMATION_INPUT"]=Script.Input;
            Info.Environment["CGE_AUTOMATION_CAPTURE"]=Path.Combine(Temporary,"{frame}.png");
            Info.Environment["CGE_AUTOMATION_CAPTURE_EVERY"]=UiMigrateScript.Every.ToString(CultureInfo.InvariantCulture);
            Info.Environment["CGE_AUTOMATION_REPORT"]=Report;
            using var Child=Process.Start(Info)!;
            var Errors=Child.StandardError.ReadToEndAsync();
            var Output=Child.StandardOutput.ReadToEndAsync();
            if(!Child.WaitForExit(TimeSpan.FromSeconds(120+Script.Frames))){
                Child.Kill(true);
                throw new TimeoutException($"{Script.Name} が終わりません。");
            }
            if(Child.ExitCode!=0){throw new InvalidOperationException($"{Script.Name} を実行できません。\n{Errors.Result}\n{Output.Result}");}
            if(Errors.Result.Contains("CGE-UI-SCREEN",StringComparison.Ordinal)){throw new InvalidOperationException($"{Script.Name}: 画面のファイルに誤りがあります。\n{Errors.Result}");}
            var Read=JsonNode.Parse(File.ReadAllText(Report))!;
            if(!(bool)Read["isWarp"]!||(int)Read["d3d12Errors"]!!=0){throw new InvalidOperationException($"{Script.Name} の描画の条件が違います。{Read["graphicsAdapter"]}");}
            var Pictures=Script.Shots.Select(Shot=>(Shot.Name,Dots(PngImage.Read(File.ReadAllBytes(Path.Combine(Temporary,Shot.Frame.ToString("D4",CultureInfo.InvariantCulture)+".png")))))).ToArray();
            Keep(Script,Pictures);
            // 記録しなかった時や、ほかの場所へ書いた時は、空にする。前の記録と見まちがえない。
            byte[] Save=[];
            if(File.Exists(Slot)&&File.GetLastWriteTimeUtc(Slot)!=Began){Save=File.ReadAllBytes(Slot);}
            return new(Pictures,Save,(int)Read["audioStarted"]!);
        }finally{
            Directory.Delete(Temporary,true);
        }
    }
    private static void Keep(UiMigrateScript Script,IReadOnlyList<(string Name,Picture Picture)> Pictures){
        if(Environment.GetEnvironmentVariable(KeepVariable) is not {Length:>0} Place){return;}
        Directory.CreateDirectory(Path.Combine(Place,Script.Name));
        foreach(var (Name,Picture) in Pictures){File.WriteAllBytes(Path.Combine(Place,Script.Name,Name+".png"),Encode(Picture.Dots,Width,Height));}
    }

    /// <summary>整数倍に広げて中央に置いた絵を、1 点 1 画素に戻す。</summary>
    private static Picture Dots(PngImage Image){
        var Scale=Math.Min(Image.Width/Width,Image.Height/Height);
        if(Scale<2){throw new InvalidOperationException($"絵が小さすぎます。{Image.Width}×{Image.Height}");}
        var Left=(Image.Width-Width*Scale)/2;
        var Top=(Image.Height-Height*Scale)/2;
        var Result=new (int R,int G,int B)[Width*Height];
        var Torn=0;
        for(var Y=0;Y<Height;Y++){
            for(var X=0;X<Width;X++){
                var Color=Image.At(Left+X*Scale,Top+Y*Scale);
                Result[Y*Width+X]=Color;
                if(Enumerable.Range(1,Scale*Scale-1).Any(Index=>!UiGameRun.Near(Color,Image.At(Left+X*Scale+Index%Scale,Top+Y*Scale+Index/Scale)))){Torn++;}
            }
        }
        return new(Result,Torn);
    }

    private static byte[] Encode((int R,int G,int B)[] Dots,int Width,int Height){
        using var Result=new MemoryStream();
        Result.Write([137,80,78,71,13,10,26,10]);
        void Write(string Kind,ReadOnlySpan<byte> Body){
            Span<byte> Number=stackalloc byte[4];
            BinaryPrimitives.WriteInt32BigEndian(Number,Body.Length);
            Result.Write(Number);
            var Whole=new byte[4+Body.Length];
            Encoding.ASCII.GetBytes(Kind,Whole);
            Body.CopyTo(Whole.AsSpan(4));
            Result.Write(Whole);
            BinaryPrimitives.WriteUInt32BigEndian(Number,Checksum(Whole));
            Result.Write(Number);
        }
        var Head=new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(Head,Width);
        BinaryPrimitives.WriteInt32BigEndian(Head.AsSpan(4),Height);
        (Head[8],Head[9])=(8,2);
        Write("IHDR",Head);
        using var Packed=new MemoryStream();
        using(var Writer=new ZLibStream(Packed,CompressionLevel.SmallestSize,true)){
            for(var Y=0;Y<Height;Y++){
                Writer.WriteByte(0);
                for(var X=0;X<Width;X++){
                    var (R,G,B)=Dots[Y*Width+X];
                    Writer.Write([(byte)R,(byte)G,(byte)B]);
                }
            }
        }
        Write("IDAT",Packed.ToArray());
        Write("IEND",[]);
        return Result.ToArray();
    }
    private static uint Checksum(ReadOnlySpan<byte> Data){
        var Result=uint.MaxValue;
        foreach(var Value in Data){
            Result^=Value;
            for(var Bit=0;Bit<8;Bit++){Result=(Result>>1)^(0xEDB88320u&(0u-(Result&1)));}
        }
        return ~Result;
    }
}

/// <summary>
/// 決めた入力の台本。1 行に 1 つ書く。
/// <c>決定</c> <c>戻る</c> <c>上</c> <c>下</c> <c>左</c> <c>右</c> は、キーを 1 回押す。後ろに数を書くと、その回数だけ押す。
/// <c>歩く 上 3</c> は 3 マス歩く間、<c>押し続ける 下 60</c> は 60 フレームの間、キーを押す。<c>待つ 20</c> は 20 フレーム待つ。
/// <c>送る 2</c> は、会話の窓を 2 つ、全部出してから閉じる。
/// <c>撮る 名前</c> は、次に撮れるフレームまで待って絵を残す。<c>そろえる 12</c> は、次の行を、撮れるフレームのちょうど 12 フレーム前に始める。
/// 最初の行だけに、始める前の記録を書ける。<c>続き 台本の名前</c> は、その台本の終わりの記録を使う。
/// <c>記録 場所 X Y 金 くじ レベル</c> は、その場で作る。
/// </summary>
internal sealed class UiMigrateScript{
    /// <summary>絵を撮る間隔。</summary>
    internal const int Every=20;
    /// <summary>1 マス歩くフレーム数。</summary>
    private const int Step=11;
    private readonly List<(string Code,int From,int To)> Holds=[];
    private int Now=10;
    internal string Name{get;private init;}="";
    internal List<(string Name,int Frame)> Shots{get;}=[];
    internal string StartFrom{get;private set;}="";
    internal byte[]? Start{get;private set;}
    internal int Frames{get;private set;}
    internal string Input=>string.Join(";",this.Holds.Select(static Hold=>$"{Hold.Code}@{Hold.From}-{Hold.To}"));

    internal static IEnumerable<UiMigrateScript> All(string Folder,string Only=""){
        if(Only.Length==0){Only=Environment.GetEnvironmentVariable("UI_MIGRATE_ONLY")??"";}
        var Result=Directory.GetFiles(Path.Combine(Folder,"台本"),"*.txt").Order(StringComparer.Ordinal).Where(File=>Only.Length==0||Path.GetFileNameWithoutExtension(File)==Only).Select(static File=>Read(File)).ToArray();
        if(Result.Length==0){throw new InvalidOperationException("台本がありません。");}
        return Result;
    }
    private static UiMigrateScript Read(string File){
        var Result=new UiMigrateScript{Name=Path.GetFileNameWithoutExtension(File)};
        foreach(var Line in System.IO.File.ReadLines(File)){
            var Words=Line.Split('#')[0].Split(' ',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
            if(Words.Length==0){continue;}
            try{
                Result.Do(Words);
            }catch(Exception Error) when(Error is FormatException or IndexOutOfRangeException or KeyNotFoundException){
                throw new FormatException($"{File}: 「{Line}」を読めません。",Error);
            }
        }
        // 最後の操作の結果が出てから終わる。
        Result.Now+=30;
        Result.Frames=Result.Now;
        return Result;
    }
    private static int Number(string Text)=>int.Parse(Text,CultureInfo.InvariantCulture);
    private static readonly Dictionary<string,string> Keys=new(){["決定"]="Z",["戻る"]="X",["上"]="Up",["下"]="Down",["左"]="Left",["右"]="Right"};
    private void Hold(string Key,int Length,int Rest){
        this.Holds.Add((Keys[Key],this.Now,this.Now+Length));
        this.Now+=Length+Rest;
    }
    private void Do(string[] Words){
        switch(Words[0]){
            case "続き":this.StartFrom=Words[1];break;
            case "記録":this.Start=Save(Words[1],Number(Words[2]),Number(Words[3]),Number(Words[4]),ulong.Parse(Words[5],CultureInfo.InvariantCulture),Number(Words[6]));break;
            case "待つ":this.Now+=Number(Words[1]);break;
            case "歩く":this.Hold(Words[1],Number(Words[2])*Step-5,16);break;
            case "押し続ける":this.Hold(Words[1],Number(Words[2]),4);break;
            case "送る":
                for(var Index=0;Index<Number(Words[1])*2;Index++){this.Hold("決定",2,3);}
                break;
            case "そろえる":
                while((this.Now+Number(Words[1]))%Every!=0){this.Now++;}
                break;
            case "撮る":
                while(this.Now%Every!=0){this.Now++;}
                this.Shots.Add((Words[1],this.Now));
                this.Now++;
                break;
            default:
                var Times=1;
                if(Words.Length>1){Times=Number(Words[1]);}
                for(var Index=0;Index<Times;Index++){this.Hold(Words[0],2,3);}
                break;
        }
    }

    /// <summary>
    /// 移す前の版が書いた記録と同じ並びを、ゲームのコードを使わずに作る。並びが変わって読めなくなれば、台本が止まる。
    /// 四人は同じレベルで、体力と魔力は満タン。装備はレベルが 5 以上なら良い物を付ける。
    /// </summary>
    private static byte[] Save(string Place,int X,int Y,int Money,ulong Random,int Level){
        using var Body=new MemoryStream();
        using(var Writer=new BinaryWriter(Body)){
            Writer.Write((byte)Array.IndexOf(["村","野","洞"],Place));
            Writer.Write(X);
            Writer.Write(Y);
            Writer.Write(Money);
            Writer.Write(false);
            Writer.Write(Random);
            int[] Tools=[5,2,1];
            Writer.Write(Tools.Length);
            foreach(var Count in Tools){Writer.Write(Count);}
            Writer.Write(0);
            var Up=Level-1;
            (string Name,int Hp,int Mp,int Weapon,int Armor)[] Party=[("ソラ",42+Up*9,0,1,8),("ゴウ",36+Up*8,0,3,7),("ユイ",30+Up*6,14+Up*5,5,9),("レン",26+Up*5,18+Up*6,5,9)];
            Writer.Write(Party.Length);
            for(var Index=0;Index<Party.Length;Index++){
                var (Name,Hp,Mp,Weapon,Armor)=Party[Index];
                if(Level<5){(Weapon,Armor)=(-1,-1);}
                Writer.Write(Name);
                Writer.Write((byte)Index);
                Writer.Write(Level);
                Writer.Write(10*Up*Level);
                Writer.Write(Hp);
                Writer.Write(Mp);
                Writer.Write(Weapon);
                Writer.Write(Armor);
            }
        }
        var Content=Body.ToArray();
        var Result=new byte[44+Content.Length];
        "CGSV"u8.CopyTo(Result);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(4),1);
        BinaryPrimitives.WriteInt32LittleEndian(Result.AsSpan(8),Content.Length);
        SHA256.HashData(Content,Result.AsSpan(12,32));
        Content.CopyTo(Result.AsSpan(44));
        return Result;
    }
}
