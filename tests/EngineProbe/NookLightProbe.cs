using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 一面の光る天井の下で、反射しない壁の溝の底が、壁に隠される分だけ暗くなるかを、tests/EmissiveLightProbe を窓を出さずに実際の GPU で動かして測る。
/// 値は、開けた床の明るさを 100 とした割合。長い溝の底の中央から天井が見える割合は、幅 w・深さ h のとき、(w/2)÷√((w/2)²＋h²)。合否の幅は機能票にある。
/// </summary>
internal static class NookLightProbe{
    private const int Frames=200,Width=960,Height=540;

    internal static JsonObject Nooks()=>InFolder(Folder=>{
        var Open=Nit(Folder,"nook-0-0-100","high");
        var Result=new JsonObject{["openChangePercent"]=Math.Round(100*Open/Nit(Folder,"nook-0-0-0","high"),1)};
        // 鏡に映る天井の明るさは、近くの遮りを入れても変わらない。計算値は、天井の 100 cd/m² × 鏡の反射率 0.9。
        var (Shine,ShineOff)=(Nit(Folder,"shine-100-100-100","high"),Nit(Folder,"shine-100-100-0","high"));
        Result["mirrorChangePercent"]=Math.Round(100*Shine/ShineOff,1);
        Result["mirrorPercentOfOpenFloor"]=Math.Round(100*Shine/Open,1);
        foreach(var (Wide,Deep) in new[]{(100,100),(100,200),(200,200),(60,200)}){
            var Seen=Wide/2d/Math.Sqrt(Wide*Wide/4d+Deep*Deep);
            foreach(var Quality in new[]{"high","epic"}){
                var Name=$"{Wide}x{Deep}-{Quality}";
                Result[Name]=Math.Round(100*Nit(Folder,$"nook-{Wide}-{Deep}-100",Quality)/Open,1);
                Result[Name+"-off"]=Math.Round(100*Nit(Folder,$"nook-{Wide}-{Deep}-0",Quality)/Open,1);
            }
            Result[$"{Wide}x{Deep}-expected"]=Math.Round(100*Seen,1);
        }
        return Result;
    });

    /// <summary>画面の中央（横 8・縦 20 画素）の、床の明るさ。</summary>
    private static double Nit(string Folder,string Mode,string Quality){
        var Image=PngImage.Read(File.ReadAllBytes(Start(Folder,Mode,Quality)));
        double Total=0;
        for(var Y=Height/2-10;Y<Height/2+10;Y++){
            for(var X=Width/2-4;X<Width/2+4;X++){Total+=Undo(Image.At(X,Y).G);}
        }
        return Total/160;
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
        if((bool)Report["isWarp"]!||(int)Report["d3d12Errors"]!!=0||!(bool)Report["lumenActive"]!||(int)Report["surfaceWidth"]!!=Width||(int)Report["surfaceHeight"]!!=Height){
            throw new InvalidOperationException($"{Mode} の描画の条件が違います。機材 {Report["graphicsAdapter"]}、カード式 {Report["lumenActive"]}、エラー {Report["d3d12Errors"]}、大きさ {Report["surfaceWidth"]}x{Report["surfaceHeight"]}。");
        }
        return Name+".png";
    }

    private static JsonObject InFolder(Func<string,JsonObject> Work){
        var Folder=Directory.CreateTempSubdirectory("nook-probe-").FullName;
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
