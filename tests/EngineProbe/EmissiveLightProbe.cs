using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 光る面の明かりを、tests/EmissiveLightProbe を窓を出さずに実際の GPU で動かして測り、計算値と比べる。合否の幅は機能票にある。
/// 値はすべて、床の原点の明るさを、計算値を 100 とした割合で表す。
/// </summary>
internal static class EmissiveLightProbe{
    private const int Frames=200,Width=960,Height=540;
    private const float Reflectance=0.5f,PanelNits=1000f;
    /// <summary>露出 EV100 7 の倍率（1 ÷ (1.2 × 2 の 7 乗)）。</summary>
    private const double Exposure=1/(1.2*128);
    /// <summary>白い点光源 11509 lm が、1.9 m 下の床に作る照度（lx）。</summary>
    private const double LampLux=11509/(4*Math.PI*1.9*1.9);

    /// <summary>1 つの光る面を、直接光と間接光の両方で数えないか。</summary>
    internal static JsonObject Once()=>InFolder(Folder=>{
        var Panel=Lux([new(new(0f,2f,0f),new(1f,0.2f,1f),PanelNits)]);
        // 床のすぐ近くで画面に映るので、画面の色をたどる光線が当たる。
        var Wall=Lux([new(new(0f,0.5f,0.6f),new(1f,1f,0.2f),PanelNits)]);
        // 閉じた部屋の跳ね返り。箱の出す光が、内側の 96 m² に均一に広がるとした近似。
        var Bounce=Math.PI*PanelNits*2.8*Reflectance/(96*(1-Reflectance));
        return new(){
            ["lampPercent"]=Percent(Folder,"lamp","high",LampLux),
            ["directOnlyPercent"]=Percent(Folder,"panel-direct","low",Panel),
            ["panelPercentProbes"]=Percent(Folder,"panel","low",Panel),
            ["panelPercentCards"]=Percent(Folder,"panel","high",Panel),
            ["panelInViewPercentCards"]=Percent(Folder,"panel-seen","high",Panel),
            ["wallDirectOnlyPercent"]=Percent(Folder,"wall-direct","low",Wall),
            ["wallPercentProbes"]=Percent(Folder,"wall","low",Wall),
            ["wallPercentCards"]=Percent(Folder,"wall","high",Wall),
            ["roomPercentProbes"]=Percent(Folder,"room","low",Panel+Bounce),
            ["roomPercentCards"]=Percent(Folder,"room","high",Panel+Bounce)
        };
    });

    /// <summary>長方形の明かりにならない面の光が、消えずに間接光で届くか。</summary>
    internal static JsonObject Kept()=>InFolder(Folder=>{
        var Panel=Lux([new(new(0f,2f,0f),new(1f,0.2f,1f),PanelNits)]);
        var Plates=Lux(Enumerable.Range(0,100).Select(static I=>new Box(new(I%10*0.2f-0.9f,1.91f,I/10*0.2f-0.9f),new(0.1f,0.02f,0.1f),PanelNits)));
        var Far=Lux([new(new(0f,25.1f,0f),new(4f,0.2f,4f),10_000f)]);
        return new(){
            ["animatedPercentProbes"]=Percent(Folder,"animated","low",Panel),
            ["animatedPercentCards"]=Percent(Folder,"animated","high",Panel),
            ["clusterPercentProbes"]=Percent(Folder,"cluster","low",Plates),
            ["clusterPercentCards"]=Percent(Folder,"cluster","high",Plates),
            ["farPercentProbes"]=Percent(Folder,"far","low",Far),
            ["farPercentCards"]=Percent(Folder,"far","high",Far)
        };
    });

    /// <summary>直接見える光る面、鏡に映る光る面、光る物の無い場面が、残してある絵と同じか。</summary>
    internal static JsonObject Unchanged()=>InFolder(Folder=>{
        var Result=new JsonObject();
        foreach(var (Mode,Quality) in Pictures){
            var Now=PngImage.Read(File.ReadAllBytes(Start(Folder,Mode,Quality)));
            var Before=PngImage.Read(File.ReadAllBytes(Reference(Mode,Quality)));
            int Most=0;
            for(var Y=0;Y<Height;Y++){
                for(var X=0;X<Width;X++){
                    var (A,B)=(Now.At(X,Y),Before.At(X,Y));
                    Most=Math.Max(Most,Math.Max(Math.Abs(A.R-B.R),Math.Max(Math.Abs(A.G-B.G),Math.Abs(A.B-B.B))));
                }
            }
            Result[$"{Mode}-{Quality}-levels"]=Most;
        }
        return Result;
    });

    /// <summary>比べる絵を撮り直す。意図して絵を変えたときだけ使う。</summary>
    internal static JsonObject Record()=>InFolder(Folder=>{
        foreach(var (Mode,Quality) in Pictures){File.Copy(Start(Folder,Mode,Quality),Reference(Mode,Quality),true);}
        return new(){["pictures"]=Pictures.Length};
    });

    private static readonly (string Mode,string Quality)[] Pictures=[("mirror","high"),("dark","low"),("dark","high")];
    private static string Reference(string Mode,string Quality)=>Path.Combine(Root(),"features","lighting.emissive-once",$"{Mode}-{Quality}.png");

    private readonly record struct Box(Vector3 Center,Vector3 Size,float Nits);

    /// <summary>光る箱が、床の原点に作る照度（lx）。箱の面を細かく分けて足す。箱どうしの重なりは無いものとする。</summary>
    private static double Lux(IEnumerable<Box> Boxes){
        const int Steps=40;
        double Total=0;
        foreach(var Box in Boxes){
            foreach(var Axis in new[]{Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ}){
                foreach(var Side in new[]{-1f,1f}){
                    var Normal=Axis*Side;
                    var (Right,Up)=(new Vector3(Axis.Y,Axis.Z,Axis.X),new Vector3(Axis.Z,Axis.X,Axis.Y));
                    var Face=Box.Center+Normal*Box.Size*0.5f;
                    var Area=(double)(Box.Size*Right).Length()*(Box.Size*Up).Length()/(Steps*Steps);
                    for(var I=0;I<Steps*Steps;I++){
                        var Point=Face+Right*Box.Size*((I%Steps+0.5f)/Steps-0.5f)+Up*Box.Size*((I/Steps+0.5f)/Steps-0.5f);
                        var Distance=Point.Length();
                        var Toward=Point/Distance;
                        Total+=Box.Nits*Math.Max(0,-Vector3.Dot(Toward,Normal))*Math.Max(0,Toward.Y)*Area/(Distance*Distance);
                    }
                }
            }
        }
        return Total;
    }

    /// <summary>画面の中央 40 画素四方（床の約 15 cm 四方）の明るさを、照度から求めた明るさと比べる。</summary>
    private static double Percent(string Folder,string Mode,string Quality,double Lux){
        var Image=PngImage.Read(File.ReadAllBytes(Start(Folder,Mode,Quality)));
        double Total=0;
        const int Half=20;
        for(var Y=Height/2-Half;Y<Height/2+Half;Y++){
            for(var X=Width/2-Half;X<Width/2+Half;X++){Total+=Undo(Image.At(X,Y).G);}
        }
        return Math.Round(100*Total/(4*Half*Half)/(Lux*Reflectance/Math.PI*Exposure),1);
    }

    /// <summary>表示用の変換 y = x(2.51x + 0.03) / (x(2.43x + 0.59) + 0.14) を元に戻す。</summary>
    private static double Undo(int Level){
        var Y=Math.Min(Level/255d,0.985);
        var A=2.51-2.43*Y;
        var B=0.03-0.59*Y;
        return (-B+Math.Sqrt(B*B+4*A*0.14*Y))/(2*A);
    }

    /// <summary>1 回動かし、撮った絵の場所を返す。</summary>
    private static string Start(string Folder,string Mode,string Quality){
        var Name=Path.Combine(Directory.CreateDirectory(Path.Combine(Folder,Guid.NewGuid().ToString("N"))).FullName,Mode);
        var Bin=Path.Combine(Root(),"tests","EmissiveLightProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"EmissiveLightProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // 呼び出し元の設定で、測る条件が変わらないようにする。
        foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
        Info.Environment["CGE_SCALABILITY_GI"]=Quality;
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]=Quality;
        Info.Environment["EMISSIVE_PROBE"]=Mode;
        Info.Environment["CGE_AUTOMATION_TICKS"]="1";
        Info.Environment["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Info.Environment["CGE_AUTOMATION_CAPTURE"]=Name+".png";
        Info.Environment["CGE_AUTOMATION_REPORT"]=Name+".json";
        using var Child=Process.Start(Info)!;
        var Errors=Child.StandardError.ReadToEndAsync();
        var Output=Child.StandardOutput.ReadToEndAsync();
        if(!Child.WaitForExit(TimeSpan.FromSeconds(200))){
            Child.Kill(true);
            throw new TimeoutException($"{Mode} が終わりません。");
        }
        if(Child.ExitCode!=0){throw new InvalidOperationException($"{Mode} を実行できません。\n{Errors.Result}\n{Output.Result}");}
        var Report=JsonNode.Parse(File.ReadAllText(Name+".json"))!;
        // 別の方式や別の機材へ黙って切り替わった結果を、記録に入れない。
        if((bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0||(bool)Report["lumenActive"]!!=(Quality!="low")||(int)Report["surfaceWidth"]!!=Width||(int)Report["surfaceHeight"]!!=Height){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。機材 {Report["graphicsAdapter"]}、カード式 {Report["lumenActive"]}、エラー {Report["d3d12Errors"]}、大きさ {Report["surfaceWidth"]}x{Report["surfaceHeight"]}");
        }
        return Name+".png";
    }

    private static JsonObject InFolder(Func<string,JsonObject> Work){
        var Folder=Directory.CreateTempSubdirectory("emissive-probe-").FullName;
        try{
            return Work(Folder);
        }finally{
            Directory.Delete(Folder,true);
        }
    }

    private static string Root(){
        for(var Folder=new DirectoryInfo(AppContext.BaseDirectory);Folder is not null;Folder=Folder.Parent){
            if(File.Exists(Path.Combine(Folder.FullName,"AIGameEngine.slnx"))){return Folder.FullName;}
        }
        throw new DirectoryNotFoundException("AIGameEngine.slnx が見つかりません。");
    }
}
