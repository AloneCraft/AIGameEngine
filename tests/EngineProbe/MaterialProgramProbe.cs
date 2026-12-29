using System.Text;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>tests/MaterialProgramProbe を動かし、材質の計算で画像へ描いた値と、画像へ描かない材質の絵を調べる。</summary>
internal static class MaterialProgramProbe{
    private const string Game="MaterialProgramProbe";
    private const int Frames=90;
    /// <summary>1 コマに進める固定ティックの数。</summary>
    private const int Ticks=8;
    private const string SelfReadReport="that it draws to";

    private readonly record struct Area(int Left,int Top,int Right,int Bottom){
        internal bool Holds(int X,int Y)=>X>=this.Left&&X<this.Right&&Y>=this.Top&&Y<this.Bottom;
    }

    private sealed record Shot(PngImage Picture,string[] Reports);

    /// <summary>描いた回数と画像の値がちょうど合うときだけ緑、違えば赤になる箱を写す。</summary>
    internal static JsonObject Canvas()=>EffectVolumeProbe.InFolder(static Folder=>{
        var Box=new Area(370,0,590,230);
        var Shots=TakeAll(Folder,("canvas",Frames),("selfread",Frames));
        var (Plain,SelfRead)=(Shots[0],Shots[1]);
        return new(){
            ["matchedPixels"]=Count(Plain.Picture,Box,IsGreen),
            ["wrongPixels"]=Count(Plain.Picture,Box,IsRed),
            // 自分が描く画像を読む材質は、断ったことを知らせ、絵を変えない。
            ["selfReadMatchedPixels"]=Count(SelfRead.Picture,Box,IsGreen),
            ["selfReadWrongPixels"]=Count(SelfRead.Picture,Box,IsRed),
            ["selfReadReports"]=SelfRead.Reports.Count(IsSelfRead),
            ["otherReports"]=Plain.Reports.Length+SelfRead.Reports.Count(static Report=>!IsSelfRead(Report))
        };
    });

    /// <summary>画像へ描かない材質が、これまでどおりに写るか。同じ見た目は部品の値だけで描いた絵と比べ、計算でしか作れない物は出ているかを見る。</summary>
    internal static JsonObject Programs()=>EffectVolumeProbe.InFolder(static Folder=>{
        // 半透明の箱は比べない。部品の半透明は浅い角度ほど濃くするが、計算は書いた濃さをそのまま使う。
        var Glass=new Area(365,230,475,360);
        var Wave=new Area(375,180,465,235);
        var Shots=TakeAll(Folder,("plain",Frames),("program",Frames),("all",Frames),("all",Frames+7));
        var (Parts,Same,First,Later)=(Shots[0].Picture,Shots[1].Picture,Shots[2].Picture,Shots[3].Picture);
        return new(){
            ["differentFromPartsPixels"]=Changed(Parts,Same,6,(X,Y)=>!Glass.Holds(X,Y)),
            ["holesPixels"]=Changed(Same,First,2,new Area(220,170,330,240).Holds),
            ["wavePixels"]=Changed(Same,First,2,Wave.Holds),
            ["additivePixels"]=Changed(Same,First,2,new Area(515,170,610,265).Holds),
            ["refractionPixels"]=Changed(Same,First,2,new Area(655,175,745,235).Holds),
            // 時間がたつと、揺れる形が変わる。
            ["waveMovedPixels"]=Changed(First,Later,10,Wave.Holds),
            ["reports"]=Shots.Sum(static Shot=>Shot.Reports.Length)
        };
    });

    /// <summary>画像へ描く入口は、<c>//@canvas</c> を書いた材質の成果物にだけ入る。</summary>
    internal static JsonObject Entries(){
        var Sources=Path.Combine(GameRun.Root(),"tests",Game,"Assets");
        var Built=Directory.EnumerateFiles(Path.Combine(GameRun.Root(),"tests",Game,"bin","Debug"),Game+".exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var (Canvases,Others,Wrong)=(0,0,0);
        foreach(var Source in Directory.EnumerateFiles(Sources,"*.cgesurface")){
            var Wanted=File.ReadLines(Source).Any(static Line=>Line.StartsWith("//@canvas",StringComparison.Ordinal));
            var Artifact=File.ReadAllBytes(Path.Combine(Path.GetDirectoryName(Built)!,"Assets",Path.GetFileName(Source)+".cgeshaderartifact"));
            if(Wanted){Canvases++;}else{Others++;}
            if(Artifact.AsSpan().IndexOf(Encoding.UTF8.GetBytes("ProgramCanvas"))>=0!=Wanted){Wrong++;}
        }
        return new(){["canvasPrograms"]=Canvases,["otherPrograms"]=Others,["wrongEntryPrograms"]=Wrong};
    }

    private static Shot[] TakeAll(string Folder,params (string Mode,int Frames)[] Cases){
        var Shots=new Shot[Cases.Length];
        // 窓の画面を持つので、全部を 1 度には動かさない。
        Parallel.For(0,Cases.Length,new ParallelOptions{MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/2,1,4)},Index=>{
            var Log=Path.Combine(Folder,$"reports{Index}.txt");
            var Shown=Log;
            // Wine は、ほかの環境のファイルを Z: に置く。
            if(!OperatingSystem.IsWindows()){Shown="Z:"+Log;}
            var Picture=GameRun.Start(Folder,Game,Cases[Index].Frames,Ticks,("MATERIAL_PROBE",Cases[Index].Mode),("MATERIAL_PROBE_LOG",Shown)).Picture();
            string[] Reports=[];
            if(File.Exists(Log)){Reports=File.ReadAllLines(Log);}
            Shots[Index]=new(Picture,Reports);
        });
        return Shots;
    }

    private static bool IsSelfRead(string Report)=>Report.Contains(SelfReadReport,StringComparison.Ordinal);
    private static bool IsGreen((int R,int G,int B) Color)=>Color.G>150&&Color.R<90&&Color.B<90;
    private static bool IsRed((int R,int G,int B) Color)=>Color.R>150&&Color.G<90&&Color.B<90;
    private static int Count(PngImage Picture,Area Inside,Func<(int R,int G,int B),bool> Wanted)=>
        EffectVolumeProbe.Weigh(Picture,(X,Y)=>Convert.ToInt32(Inside.Holds(X,Y)&&Wanted(Picture.At(X,Y)))).Count;

    /// <summary>赤緑青のどれかが <paramref name="Limit"/> より大きく違う画素の数。</summary>
    private static int Changed(PngImage A,PngImage B,int Limit,Func<int,int,bool> Inside){
        if((A.Width,A.Height)!=(B.Width,B.Height)){throw new InvalidDataException("絵の大きさが違います。");}
        return EffectVolumeProbe.Weigh(A,(X,Y)=>{
            if(!Inside(X,Y)){return 0;}
            var (Left,Right)=(A.At(X,Y),B.At(X,Y));
            return Convert.ToInt32(Math.Max(Math.Abs(Left.R-Right.R),Math.Max(Math.Abs(Left.G-Right.G),Math.Abs(Left.B-Right.B)))>Limit);
        }).Count;
    }
}
