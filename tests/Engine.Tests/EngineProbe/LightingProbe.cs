using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 照明の今の動きを、tests/LightingProbe を窓を出さずに実際の GPU で動かして測る。期待値は機能票にある。
/// 明るさは、表示用の変換を元に戻した線形の値で比べる。場面の露出は固定してある。
/// </summary>
internal static partial class LightingProbe{
    private const string Tiny="480x270",Small="960x540",FullHd="1920x1080";
    /// <summary>3440×1440 の画面で、題名の帯がある窓に収まる大きさ。</summary>
    private const string Wide="3440x1400";
    private const int SettledFrames=200,JumpFrames=480,ShortJumpFrames=160;
    /// <summary>絵の揺れは、飛んだ後の最後のこのコマ数で、続く 2 コマの違いを平均する。</summary>
    private const int FlickerFrames=60;
    /// <summary>読み込みと、間接光が落ち着くまでのコマは、時間の計算に入れない。</summary>
    private const int WarmUpFrames=100,TimedFrames=400;
    /// <summary>
    /// 負荷が軽いと GPU が周波数を下げ、同じ処理でも時間が 4 割ほど変わる。続いた 100 コマのうち、一番速い所を使う。
    /// </summary>
    private const int SteadyFrames=100,SteadyStep=20;
    /// <summary>描画している間に、ほかの処理が GPU を使ってよい割合。超えた回は捨てて測り直す。</summary>
    private const double OtherGpuLimitPercent=8;
    private const int MaximumRetries=12;
    /// <summary>ほかの処理が GPU を使い終わるのを待つ時間。1 回の検査の合計。</summary>
    private static readonly TimeSpan MaximumWait=TimeSpan.FromMinutes(10);
    private const int MaximumRuns=4;
    private const double AgreePercent=5;
    private static readonly string[] Rooms=["room-point","room-sun"],Qualities=["low","high","epic"];
    private static readonly string[] LumenPasses=["Lumen 表面","Lumen カードの照明","Lumen 放射輝度キャッシュ","Lumen プローブの追跡","Lumen まとめ","Lumen 反射の追跡"];
    private static readonly string[] ProbePasses=["GlobalIllumination"];
    private const string WholeFrame="(GPU 全体)",Memory="(GPU メモリ バイト)";

    /// <summary>遠い点光源、動く人物の跳ね返り、プローブ式での点光源の跳ね返り。</summary>
    internal static JsonObject Phenomena()=>InFolder(Folder=>{
        // 床の同じ場所の明るさ。平行光、1000 km の点光源、太陽の距離の点光源は、床で同じ 200 lx になる強さにしてある。
        double Floor(string Mode)=>Take(Folder,Mode,"high").Luminance(100,400,300,100);
        var Sun=Floor("field-sun");
        // 人物の右後ろの白い壁。人物が無ければ灰色なので、赤みは人物からの跳ね返りだけになる。
        double Redness(string Mode,int Left){
            var (R,G,_)=Take(Folder,Mode,"high").Mean(Left,320,50,90);
            return 100*(R-G)/G;
        }
        double Kept(string Suffix,int Left){
            var None=Redness("person-none"+Suffix,Left);
            var Box=Redness("person-box"+Suffix,Left)-None;
            // 箱の跳ね返りが無ければ、割合は決まらない。箱の赤みの検査が不合格になるように、測定は続ける。
            if(Box<=0){return 0;}
            return 100*(Redness("person-skin"+Suffix,Left)-None)/Box;
        }
        // 低い箱の手前の面。点光源の直接の光が届かない。
        double Shade(string Quality)=>Take(Folder,"room-point",Quality).Luminance(650,440,200,80);
        return new(){
            ["sunFloorLuminance"]=Round(Sun),
            ["nearPointLightPercent"]=Round(100*Floor("field-near")/Sun),
            ["farPointLightPercent"]=Round(100*Floor("field-far")/Sun),
            ["boxRednessPercent"]=Round(Redness("person-box",305)),
            ["skinnedBouncePercentOfBox"]=Round(Kept(string.Empty,305)),
            ["offScreenBoxRednessPercent"]=Round(Redness("person-box-out",50)),
            ["offScreenSkinnedBouncePercentOfBox"]=Round(Kept("-out",50)),
            ["cardShadeLuminance"]=Round(Shade("high")),
            ["probeShadeLuminance"]=Round(Shade("low"))
        };
    });

    /// <summary>
    /// 赤い部屋と青い部屋から、同じ灰色の部屋へカメラを飛ばす。飛んだ後の 2 つの絵の違いは、前にいた場所の名残だけになる。
    /// </summary>
    internal static JsonObject Jump()=>InFolder(Folder=>{
        LinearImage[] Frames(string Mode,string Quality,int Count,bool SmoothEdges=true){
            var Name=Start(Folder,Mode,Quality,Tiny,Count,true,SmoothEdges:SmoothEdges);
            var Camera=JsonNode.Parse(File.ReadAllText(Name+".json"))!["cameraPositions"]!.AsArray();
            var First=Enumerable.Range(1,Camera.Count-1).Single(I=>Camera[I]!.ToJsonString()!=Camera[I-1]!.ToJsonString());
            return Enumerable.Range(First+1,Count-First).Select(I=>LinearImage.Read($"{Name}-{I:D4}.png")).ToArray();
        }
        var Red=Frames("jump-red","high",JumpFrames);
        var Blue=Frames("jump-blue","high",JumpFrames);
        if(Red.Length!=Blue.Length){throw new InvalidDataException("飛んだコマが違います。");}
        var Settled=Red[^1].Luminance(0,0,Red[^1].Width,Red[^1].Height);
        var Left=Red.Zip(Blue,(A,B)=>100*A.MeanDifference(B)/Settled).ToArray();
        // 間接光の履歴があると、落ち着いた後の続く 2 コマはほぼ同じ絵になる。履歴を捨てると、コマごとに揺れる。
        // 縁ならしは前のコマを混ぜてこの揺れを隠すので、揺れだけは切って撮る。
        var Sharp=Frames("jump-red","high",JumpFrames,false);
        var Flicker=Enumerable.Range(Sharp.Length-FlickerFrames,FlickerFrames).Average(I=>100*Sharp[I].MeanDifference(Sharp[I-1])/Settled);
        // 前のコマを使わない方式なら、飛んだ直後のコマと次のコマは同じ絵になるはず。違いは、物、光、カメラの位置の食い違いを表す。
        var Plain=Frames("jump-red","low",ShortJumpFrames);
        var Next=Plain[1].Luminance(0,0,Plain[1].Width,Plain[1].Height);
        return new(){
            ["framesAfterJump"]=Left.Length,
            ["firstFrameMismatchPercent"]=Round(100*Plain[0].MeanDifference(Plain[1])/Next),
            ["secondFrameMismatchPercent"]=Round(100*Plain[1].MeanDifference(Plain[2])/Next),
            ["settledFlickerPercent"]=Round(Flicker),
            ["leftoverPercentFrame2"]=Round(Left[1]),
            ["leftoverPercentFrame10"]=Round(Left[9]),
            ["leftoverPercentFrame30"]=Round(Left[29]),
            ["leftoverPercentFrame60"]=Round(Left[59]),
            ["leftoverPercentLast"]=Round(Left[^1]),
            // 差が 1 % 以下になり、その後も超えないコマ。
            ["framesUntilOnePercent"]=Array.FindLastIndex(Left,static Value=>Value>1)+2
        };
    });

    /// <summary>同じ場面を 2 回撮った差と、機能票の隣に残した基準の絵との差。</summary>
    internal static JsonObject Pictures()=>InFolder(Folder=>{
        int Pictures=0,RepeatLevels=0;
        double RepeatPercent=0,ReferencePercent=0;
        foreach(var Room in Rooms){
            foreach(var Quality in Qualities){
                var First=Take(Folder,Room,Quality);
                var Second=Take(Folder,Room,Quality);
                var Reference=LinearImage.Read(Path.Combine(ReferenceFolder(),$"{Room}-{Quality}.png"));
                var Bright=Reference.Luminance(0,0,Reference.Width,Reference.Height);
                RepeatLevels=Math.Max(RepeatLevels,First.MaximumLevels(Second));
                RepeatPercent=Math.Max(RepeatPercent,100*First.MeanDifference(Second)/Bright);
                ReferencePercent=Math.Max(ReferencePercent,100*First.MeanDifference(Reference)/Bright);
                Pictures++;
            }
        }
        return new(){
            ["pictures"]=Pictures,
            ["repeatMaximumLevels"]=RepeatLevels,
            ["repeatMeanPercent"]=Round(RepeatPercent),
            ["referenceMeanPercent"]=Round(ReferencePercent)
        };
    });

    /// <summary>基準の絵を撮り直す。意図して絵を変えたときだけ使う。</summary>
    internal static JsonObject Record()=>InFolder(Folder=>{
        foreach(var Room in Rooms){
            foreach(var Quality in Qualities){
                File.Copy(Start(Folder,Room,Quality,Small,SettledFrames,false)+".png",Path.Combine(ReferenceFolder(),$"{Room}-{Quality}.png"),true);
            }
        }
        return new(){["pictures"]=Rooms.Length*Qualities.Length};
    });

    internal static JsonObject CostPoint()=>Cost("room-point");
    internal static JsonObject CostSun()=>Cost("room-sun");

    /// <summary>描画の段ごとの GPU 時間と、品質の段ごとの GPU メモリ。同じ条件を 2 回以上測る。</summary>
    private static JsonObject Cost(string Room)=>InFolder(Folder=>{
        var Result=new JsonObject{["scene"]=Room,["machine"]=Machine()};
        var Details=new JsonObject();
        int Configurations=0,MissingPasses=0;
        double RepeatPercent=0,MemoryRepeatPercent=0,OtherPercent=0;
        int Retries=0,ExtraRuns=0;
        using var Watch=new GpuWatch();
        var Waited=new Stopwatch();
        Dictionary<string,List<double>>? Quiet(string Quality,string Size){
            while(true){
                var Id=0;
                var Name=Start(Folder,Room,Quality,Size,WarmUpFrames+TimedFrames,false,Value=>Id=Value);
                var Other=Watch.OthersWhile(Id);
                if(Other<=OtherGpuLimitPercent){
                    OtherPercent=Math.Max(OtherPercent,Other);
                    return Timings(Name);
                }
                if(++Retries>MaximumRetries||Waited.Elapsed>MaximumWait){
                    throw new InvalidOperationException($"ほかの処理が GPU を使っているので、測れません（{Quality} {Size} の間に {Other:F1}%）。空いている時に測り直してください。");
                }
                Console.Error.WriteLine($"測り直し {Retries}: {Quality} {Size} の間に、ほかの処理が GPU を {Other:F1}% 使いました。");
                Waited.Start();
                do{
                    Thread.Sleep(TimeSpan.FromSeconds(3));
                }while(Watch.OthersLately(Id)>OtherGpuLimitPercent&&Waited.Elapsed<=MaximumWait);
                Waited.Stop();
            }
        }
        // 休んでいた GPU は周波数が上がるまで数秒かかるので、最初の 1 回は捨てる。
        Quiet(Qualities[0],FullHd);
        foreach(var Quality in Qualities){
            var Bytes=new List<double>();
            foreach(var Size in new[]{FullHd,Wide}){
                var Runs=new List<Dictionary<string,List<double>>>();
                // 周波数が下がると時間は延びるだけなので、速い方の 2 回が合うまで測る。合わなければ、その差をそのまま結果にする。
                while(Runs.Count<2||(Runs.Count<MaximumRuns&&Apart(Median(Runs[0][WholeFrame]),Median(Runs[1][WholeFrame]))>AgreePercent)){
                    if(Runs.Count>=2){ExtraRuns++;}
                    if(Quiet(Quality,Size) is not {} Run){break;}
                    Runs.Add(Run);
                    Runs.Sort(static (A,B)=>Median(A[WholeFrame]).CompareTo(Median(B[WholeFrame])));
                }
                // フレームごとの時間か GPU メモリが出ていなければ、測れた条件に数えない。
                if(Runs is not [var First,var Second,..]){
                    MissingPasses+=ExpectedPasses(Quality).Length;
                    continue;
                }
                Configurations++;
                MissingPasses+=ExpectedPasses(Quality).Count(Pass=>!First.TryGetValue(Pass,out var Values)||Median(Values)<=0);
                RepeatPercent=Math.Max(RepeatPercent,Apart(Median(First[WholeFrame]),Median(Second[WholeFrame])));
                MemoryRepeatPercent=Math.Max(MemoryRepeatPercent,Apart(Median(First[Memory]),Median(Second[Memory])));
                Bytes.Add(Median(First[Memory]));
                foreach(var (Pass,Values) in First){
                    if(Pass==Memory||Median(Values)<=0){continue;}
                    Details[$"{Quality} {Size} {Pass} 中央 ms"]=Round(Median(Values));
                    Details[$"{Quality} {Size} {Pass} 遅い方から5% ms"]=Round(At(Values,0.95));
                }
                Details[$"{Quality} {Size} GPU メモリ MB"]=Round(Bytes[^1]/1048576);
            }
            if(Bytes.Count<2){continue;}
            // メモリ = 決まった分 + 画素の数 × 1 画素の分。2 つの大きさから解く。
            var PerPixel=(Bytes[1]-Bytes[0])/(Pixels(Wide)-Pixels(FullHd));
            Details[$"{Quality} 1画素あたりのメモリ バイト"]=Round(PerPixel);
            Details[$"{Quality} 画面によらないメモリ MB"]=Round((Bytes[0]-PerPixel*Pixels(FullHd))/1048576);
        }
        Result["configurations"]=Configurations;
        Result["missingPasses"]=MissingPasses;
        Result["repeatGpuPercent"]=Round(RepeatPercent);
        Result["repeatMemoryPercent"]=Round(MemoryRepeatPercent);
        Result["otherGpuPercent"]=Round(OtherPercent);
        Result["retries"]=Retries;
        Result["extraRuns"]=ExtraRuns;
        foreach(var (Name,Value) in Details){Result[Name]=Value!.DeepClone();}
        if(Configurations==Qualities.Length*2){CompareWithRecord(Result,Path.Combine(ReferenceFolder(),$"cost-{Room}.json"));}
        return Result;
    });

    /// <summary>残してある記録より、どれだけ遅く、どれだけ多くメモリを使うか。機材かドライバーが違えば比べない。</summary>
    private static void CompareWithRecord(JsonObject Now,string RecordPath){
        if(!File.Exists(RecordPath)){return;}
        var Record=JsonNode.Parse(File.ReadAllText(RecordPath))!["measures"]!;
        if((string)Record["machine"]!!=(string)Now["machine"]!){return;}
        double Worst(string Suffix)=>Now.Where(Item=>Item.Key.EndsWith(Suffix,StringComparison.Ordinal)).Select(Item=>100*((double)Item.Value!/(double)Record[Item.Key]!-1)).Max();
        Now["slowerThanRecordPercent"]=Round(Worst(WholeFrame+" 中央 ms"));
        Now["moreMemoryThanRecordPercent"]=Round(Worst("GPU メモリ MB"));
    }

    private static string[] ExpectedPasses(string Quality){
        if(Quality=="low"){return ProbePasses;}
        return LumenPasses;
    }

    /// <summary>段の名前ごとの、一番速い <see cref="SteadyFrames"/> コマの値。フレームごとの値か GPU メモリが無ければ null。</summary>
    private static Dictionary<string,List<double>>? Timings(string Name){
        var Frames=new List<List<(string Pass,double Value)>>();
        foreach(var Line in File.ReadLines(Name+".txt")){
            if(Line.StartsWith("== ",StringComparison.Ordinal)){Frames.Add([]);continue;}
            var Parts=Line.Split('\t');
            Frames[^1].Add((Parts[0],double.Parse(Parts[1],CultureInfo.InvariantCulture)));
        }
        // GPU の時間は数コマ遅れて届くので、撮った数より少し少ない。
        if(Frames.Count<WarmUpFrames+TimedFrames-10){return null;}
        Dictionary<string,List<double>>? Best=null;
        for(var First=WarmUpFrames;First+SteadyFrames<=Frames.Count;First+=SteadyStep){
            var Part=Frames.Skip(First).Take(SteadyFrames).SelectMany(static Frame=>Frame).GroupBy(static Item=>Item.Pass).ToDictionary(static Group=>Group.Key,static Group=>Group.Select(static Item=>Item.Value).ToList());
            if(!Part.ContainsKey(Memory)||!Part.ContainsKey(WholeFrame)){return null;}
            if(Best is null||Median(Part[WholeFrame])<Median(Best[WholeFrame])){Best=Part;}
        }
        return Best;
    }

    private static double Median(List<double> Values)=>At(Values,0.5);
    private static double At(List<double> Values,double Part)=>Values.Order().ElementAt((int)((Values.Count-1)*Part));
    private static double Apart(double A,double B)=>100*Math.Abs(A-B)/Math.Min(A,B);
    private static double Pixels(string Size)=>Size.Split('x').Aggregate(1d,static (Total,Side)=>Total*int.Parse(Side,CultureInfo.InvariantCulture));
    private static double Round(double Value)=>Math.Round(Value,3);

    private static LinearImage Take(string Folder,string Mode,string Quality)=>LinearImage.Read(Start(Folder,Mode,Quality,Small,SettledFrames,false)+".png");

    /// <summary>1 回動かし、結果のファイルの、拡張子を除いた名前を返す。</summary>
    private static string Start(string Folder,string Mode,string Quality,string Size,int Frames,bool EveryFrame,Action<int>?Started=null,bool SmoothEdges=true){
        var Name=Path.Combine(Directory.CreateDirectory(Path.Combine(Folder,Guid.NewGuid().ToString("N"))).FullName,Mode);
        var Bin=Path.Combine(Root(),"tests","LightingProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"LightingProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // 呼び出し元の設定で、測る条件が変わらないようにする。
        foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
        Info.Environment["CGE_SCALABILITY_GI"]=Quality;
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]=Quality;
        Info.Environment["LIGHTING_PROBE"]=Mode;
        Info.Environment["LIGHTING_PROBE_SIZE"]=Size;
        Info.Environment["LIGHTING_PROBE_SHARP"]=SmoothEdges?"0":"1";
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        var Suffix=".png";
        if(EveryFrame){Suffix="-{frame}.png";}
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Name+Suffix;
        Info.Environment["CGE_AUTOMATION_REPORT"]=Name+".json";
        Info.Environment["CGE_PASS_TIMINGS"]=Name+".txt";
        Info.Environment["CGE_PASS_TIMINGS_FRAMES"]="1";
        using var Child=Process.Start(Info)!;
        Started?.Invoke(Child.Id);
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(100))){
            Child.Kill(true);
            throw new TimeoutException($"{Mode} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Mode} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Name+".json"))!;
        // 別の方式や別の機材へ黙って切り替わった結果を、記録に入れない。
        if((bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0||(bool)Report["lumenActive"]!!=(Quality!="low")||$"{Report["surfaceWidth"]}x{Report["surfaceHeight"]}"!=Size){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。機材 {Report["graphicsAdapter"]}、カード式 {Report["lumenActive"]}、エラー {Report["d3d12Errors"]}、大きさ {Report["surfaceWidth"]}x{Report["surfaceHeight"]}");
        }
        return Name;
    }

    private static string Machine(){
        var Info=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        foreach(var Argument in new[]{"-NoProfile","-NonInteractive","-Command","Get-CimInstance Win32_VideoController | ForEach-Object { $_.Name + ' ' + $_.DriverVersion }"}){Info.ArgumentList.Add(Argument);}
        using var Child=Process.Start(Info)!;
        var Text=Child.StandardOutput.ReadToEnd();
        Child.WaitForExit();
        return string.Join("、",Text.Split('\n',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries));
    }

    private static JsonObject InFolder(Func<string,JsonObject> Work){
        var Folder=Directory.CreateTempSubdirectory("lighting-probe-").FullName;
        try{
            return Work(Folder);
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static string ReferenceFolder()=>Path.Combine(Root(),"features","lighting.baseline");

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }

    /// <summary>処理ごとの GPU の使用時間を、Windows の計数器から続けて読む。</summary>
    private sealed partial class GpuWatch:IDisposable{
        /// <summary>検査が強制終了されると <see cref="Dispose"/> は動かない。裏に残らないように、検査の処理が終わったら自分で終わる。</summary>
        private static readonly string Script=$$"""
            try{$Probe=[Diagnostics.Process]::GetProcessById({{Environment.ProcessId}});$null=$Probe.Handle}catch{exit}
            while(-not $Probe.HasExited){
                $Rows=Get-CimInstance -Query "SELECT Name,RunningTime,Timestamp_Sys100NS FROM Win32_PerfRawData_GPUPerformanceCounters_GPUEngine WHERE Name LIKE '%engtype_3D' OR Name LIKE '%engtype_Compute%'"
                foreach($Row in $Rows){[Console]::Out.WriteLine($Row.Name+' '+$Row.RunningTime)}
                if($Rows){[Console]::Out.WriteLine('== '+$Rows[0].Timestamp_Sys100NS)}
                Start-Sleep -Milliseconds 100
            }
            """;
        private readonly Process Reader;
        private readonly List<(long Time,Dictionary<(int Id,string Adapter),long> Busy)> Samples=[];
        private Dictionary<(int Id,string Adapter),long> Current=[];

        internal GpuWatch(){
            var Info=new ProcessStartInfo("powershell.exe"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
            foreach(var Argument in new[]{"-NoProfile","-NonInteractive","-Command",Script}){Info.ArgumentList.Add(Argument);}
            this.Reader=Process.Start(Info)!;
            this.Reader.OutputDataReceived+=(_,Line)=>this.Add(Line.Data);
            this.Reader.BeginOutputReadLine();
            // 計数器は、最初の 1 回だけ読むのに数秒かかる。
            var Clock=Stopwatch.StartNew();
            while(this.Count<2){
                if(this.Reader.HasExited||Clock.Elapsed>TimeSpan.FromSeconds(40)){
                    this.Dispose();
                    throw new InvalidOperationException("処理ごとの GPU の使用時間を読めません。");
                }
                Thread.Sleep(100);
            }
        }

        private int Count{get{lock(this.Samples){return this.Samples.Count;}}}

        private void Add(string?Line){
            if(Line is null){return;}
            lock(this.Samples){
                if(Line.StartsWith("== ",StringComparison.Ordinal)){
                    this.Samples.Add((long.Parse(Line.AsSpan(3),CultureInfo.InvariantCulture),this.Current));
                    this.Current=[];
                    return;
                }
                var Found=EngineName().Match(Line);
                if(!Found.Success){return;}
                var Key=(int.Parse(Found.Groups[1].Value,CultureInfo.InvariantCulture),Found.Groups[2].Value);
                // Windows は負の使用時間を、符号なしの大きな数で返すことがある。使うのは前後の差だけなので、符号つきに読み替える。
                this.Current[Key]=this.Current.GetValueOrDefault(Key)+unchecked((long)ulong.Parse(Found.Groups[3].Value,CultureInfo.InvariantCulture));
            }
        }

        /// <summary>
        /// その処理が描画していた間に、ほかの処理が同じ GPU を使った割合。読み込みなど、GPU を使わない間は数えない。
        /// その間が 1 つも無ければ、確かめられないので 100 とする。
        /// </summary>
        internal double OthersWhile(int Id){
            lock(this.Samples){
                long Total=0,Others=0;
                for(var I=1;I<this.Samples.Count;I++){
                    var (Before,After)=(this.Samples[I-1],this.Samples[I]);
                    var Time=After.Time-Before.Time;
                    foreach(var (Key,Busy) in After.Busy){
                        if(Key.Id!=Id||!Before.Busy.TryGetValue(Key,out var Earlier)||Busy-Earlier<Time/50){continue;}
                        Total+=Time;
                        Others+=After.Busy.Where(Item=>Item.Key.Id!=Id&&Item.Key.Adapter==Key.Adapter).Sum(Item=>Math.Max(0,Item.Value-Before.Busy.GetValueOrDefault(Item.Key)));
                    }
                }
                if(Total==0){return 100;}
                return 100d*Others/Total;
            }
        }

        /// <summary>その処理が使った GPU を、直前の約 10 秒に、ほかの処理が使った割合。まだ 10 秒分が無ければ 100 とする。</summary>
        internal double OthersLately(int Id){
            const long Window=100_000_000;
            lock(this.Samples){
                var Last=this.Samples[^1];
                var First=this.Samples.FindLastIndex(Item=>Last.Time-Item.Time>=Window);
                if(First<0){return 100;}
                var Adapters=this.Samples.SelectMany(static Item=>Item.Busy.Keys).Where(Key=>Key.Id==Id).Select(static Key=>Key.Adapter).ToHashSet();
                long Others=0;
                for(var I=First+1;I<this.Samples.Count;I++){
                    var (Before,After)=(this.Samples[I-1],this.Samples[I]);
                    // 途中で始まった処理は、始まる前の値が無い。その処理の最初の 1 回は数えない。
                    Others+=After.Busy.Where(Item=>Item.Key.Id!=Id&&Adapters.Contains(Item.Key.Adapter)&&Before.Busy.ContainsKey(Item.Key)).Sum(Item=>Math.Max(0,Item.Value-Before.Busy[Item.Key]));
                }
                return 100d*Others/(Last.Time-this.Samples[First].Time);
            }
        }

        public void Dispose(){
            if(!this.Reader.HasExited){this.Reader.Kill(true);}
            this.Reader.Dispose();
        }

        [GeneratedRegex("^pid_([0-9]+)_luid_(0x[0-9A-Fa-f]+_0x[0-9A-Fa-f]+)_.* ([0-9]+)$")]
        private static partial Regex EngineName();
    }

    /// <summary>表示用の変換（Legacy の ACES 近似）を元に戻した絵。白く飛んだ所は、戻せる上限の明るさになる。</summary>
    private sealed class LinearImage(PngImage Source){
        private PngImage Image=>Source;
        private static readonly double[] Linear=[.. Enumerable.Range(0,256).Select(Undo)];
        internal int Width=>Source.Width;
        internal int Height=>Source.Height;
        internal static LinearImage Read(string FullPath)=>new(PngImage.Read(File.ReadAllBytes(FullPath)));

        /// <summary>y = x(2.51x + 0.03) / (x(2.43x + 0.59) + 0.14) を x について解く。</summary>
        private static double Undo(int Level){
            var Y=Math.Min(Level/255d,0.985);
            var A=2.51-2.43*Y;
            var B=0.03-0.59*Y;
            return (-B+Math.Sqrt(B*B+4*A*0.14*Y))/(2*A);
        }

        internal (double R,double G,double B) Mean(int Left,int Top,int Width,int Height){
            double R=0,G=0,B=0;
            for(var Y=Top;Y<Top+Height;Y++){
                for(var X=Left;X<Left+Width;X++){
                    var Point=Source.At(X,Y);
                    R+=Linear[Point.R];
                    G+=Linear[Point.G];
                    B+=Linear[Point.B];
                }
            }
            var Count=Width*Height;
            return (R/Count,G/Count,B/Count);
        }

        internal double Luminance(int Left,int Top,int Width,int Height){
            var (R,G,B)=this.Mean(Left,Top,Width,Height);
            return 0.2126*R+0.7152*G+0.0722*B;
        }

        internal double MeanDifference(LinearImage Other){
            this.RequireSameSize(Other);
            double Total=0;
            for(var Y=0;Y<this.Height;Y++){
                for(var X=0;X<this.Width;X++){
                    var (A,B)=(Source.At(X,Y),Other.Image.At(X,Y));
                    Total+=Math.Abs(Linear[A.R]-Linear[B.R])+Math.Abs(Linear[A.G]-Linear[B.G])+Math.Abs(Linear[A.B]-Linear[B.B]);
                }
            }
            return Total/(3d*this.Width*this.Height);
        }

        internal int MaximumLevels(LinearImage Other){
            this.RequireSameSize(Other);
            var Result=0;
            for(var Y=0;Y<this.Height;Y++){
                for(var X=0;X<this.Width;X++){
                    var (A,B)=(Source.At(X,Y),Other.Image.At(X,Y));
                    Result=Math.Max(Result,Math.Max(Math.Abs(A.R-B.R),Math.Max(Math.Abs(A.G-B.G),Math.Abs(A.B-B.B))));
                }
            }
            return Result;
        }

        private void RequireSameSize(LinearImage Other){
            if(this.Width!=Other.Width||this.Height!=Other.Height){throw new InvalidDataException("絵の大きさが違います。");}
        }
    }
}
