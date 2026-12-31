using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;

namespace AIGameEngine.EngineProbe;

/// <summary>
/// 間接光だけで数える光る箱の明るさを、大きさと高さを変えて、tests/EmissiveLightProbe を窓を出さずに実際の GPU で動かして測る。
/// 値は、真下の床の明るさを、計算値を 100 とした割合で表す。合否の幅は機能票にある。
/// </summary>
internal static class SizedLightProbe{
    private const int Frames=200,Width=960,Height=540;
    private const double Reflectance=0.5,Nits=1000;
    /// <summary>露出 EV100 7 の倍率（1 ÷ (1.2 × 2 の 7 乗)）。</summary>
    private const double Exposure=1/(1.2*128);

    /// <summary>カード式。画面の点から光線がじかに届く距離と、それより遠い距離。</summary>
    internal static JsonObject Cards()=>InFolder(Folder=>new(){
        ["small-near"]=Percent(Folder,"high",500,1900,200),
        ["panel"]=Percent(Folder,"high",1000,1900,200),
        ["panel-higher"]=Percent(Folder,"high",1000,3800,200),
        ["thin"]=Percent(Folder,"high",1000,1900,50),
        ["cube"]=Percent(Folder,"high",1000,1900,1000),
        ["wide"]=Percent(Folder,"high",4000,3800,200),
        ["ceiling"]=Percent(Folder,"high",20_000,1900,200),
        ["panel-far"]=Percent(Folder,"high",1000,6000,200),
        ["panel-farther"]=Percent(Folder,"high",1000,10_000,200),
        ["wide-far"]=Percent(Folder,"high",4000,15_000,200),
        ["wide-farther"]=Percent(Folder,"high",4000,25_000,200)
    });

    /// <summary>プローブ式。何も付かない名前は、点の層が床にうまり、点の間隔が 1 m のとき。fine は、点の層が床のすぐ上にあり、間隔が 0.3 m のとき。</summary>
    internal static JsonObject Probes()=>InFolder(Folder=>new(){
        ["panel"]=Percent(Folder,"low",1000,1900,200),
        ["panel-raised"]=Percent(Folder,"low",1000,1900,200,60),
        ["wide"]=Percent(Folder,"low",4000,3800,200),
        ["panel-fine"]=Percent(Folder,"low",1000,1900,200,60,300),
        ["wide-fine"]=Percent(Folder,"low",4000,3800,200,60,300),
        ["ceiling"]=Percent(Folder,"low",20_000,1900,200)
    });

    /// <summary>
    /// 光漏れと、光線の抜け。sealed は、明るい外から壁で隔てた部屋の床の輝度（cd/m²。外の光る面は 1000）。
    /// shaft は、反射しない筒の底の明るさ（計算値を 100 とした割合）。
    /// </summary>
    internal static JsonObject Leaks()=>InFolder(Folder=>new(){
        ["sealed-300mm"]=Math.Round(Nit(Folder,"sealed-300","high"),3),
        ["sealed-100mm"]=Math.Round(Nit(Folder,"sealed-100","high"),3),
        ["sealed-30mm"]=Math.Round(Nit(Folder,"sealed-30","high"),3),
        ["shaftPercent"]=Math.Round(100*Nit(Folder,"shaft-1000-3000","high")/(Lux(1,3)*Reflectance/Math.PI),1)
    });

    private static double Percent(string Folder,string Quality,int Wide,int Bottom,int Thick,int Raise=0,int Spacing=0){
        var Mode=$"sized-{Wide}-{Bottom}-{Thick}";
        if(Raise>0){Mode+=$"-{Raise}";}
        if(Spacing>0){Mode+=$"-{Spacing}";}
        var Expected=Lux(Wide/1000d,Bottom/1000d)*Reflectance/Math.PI;
        return Math.Round(100*Nit(Folder,Mode,Quality,Stops(Expected))/Expected,1);
    }

    /// <summary>光る箱が、真下の床に作る照度（lx）。真下から見えるのは下面だけなので、下面を細かく分けて足す。</summary>
    private static double Lux(double Wide,double Bottom){
        const int Steps=200;
        double Total=0;
        for(var Index=0;Index<Steps*Steps;Index++){
            var X=((Index%Steps+0.5)/Steps-0.5)*Wide;
            var Y=((Index/Steps+0.5)/Steps-0.5)*Wide;
            var Squared=X*X+Y*Y+Bottom*Bottom;
            Total+=Nits*Bottom*Bottom/(Squared*Squared)*Wide*Wide/(Steps*Steps);
        }
        return Total;
    }

    /// <summary>
    /// 露出を上げる段数。暗い床は、絵の 256 段階のうち数段階にしかならず、1 段階が 10% を超える。床が明るすぎない所まで、2 段を上限に上げて読む。
    /// 2 段なら、光る面の明るさは、光線 1 本の明るさの上限（Lumen.hlsl の MaximumGatheredBrightness）より下に収まる。
    /// </summary>
    private static int Stops(double Expected)=>(int)Math.Clamp(Math.Floor(Math.Log2(0.5/(Expected*Exposure))),0,2);

    /// <summary>画面の中央 40 画素四方の、床の輝度（cd/m²）。</summary>
    private static double Nit(string Folder,string Mode,string Quality,int Stops=0){
        var Image=PngImage.Read(File.ReadAllBytes(Start(Folder,Mode,Quality,Stops)));
        double Total=0;
        const int Half=20;
        for(var Y=Height/2-Half;Y<Height/2+Half;Y++){
            for(var X=Width/2-Half;X<Width/2+Half;X++){Total+=Undo(Image.At(X,Y).G);}
        }
        return Total/(4*Half*Half)/(Exposure*Math.Pow(2,Stops));
    }

    /// <summary>表示用の変換 y = x(2.51x + 0.03) / (x(2.43x + 0.59) + 0.14) を元に戻す。</summary>
    private static double Undo(int Level){
        var Y=Math.Min(Level/255d,0.985);
        var A=2.51-2.43*Y;
        var B=0.03-0.59*Y;
        return (-B+Math.Sqrt(B*B+4*A*0.14*Y))/(2*A);
    }

    /// <summary>1 回動かし、撮った絵の場所を返す。</summary>
    private static string Start(string Folder,string Mode,string Quality,int Stops){
        var Name=Path.Combine(Directory.CreateDirectory(Path.Combine(Folder,Guid.NewGuid().ToString("N"))).FullName,Mode);
        var Bin=Path.Combine(Root(),"tests","EmissiveLightProbe","bin","Debug");
        var Program=Directory.EnumerateFiles(Bin,"EmissiveLightProbe.exe",SearchOption.AllDirectories).OrderByDescending(File.GetLastWriteTimeUtc).First();
        var Info=new ProcessStartInfo(Program){WorkingDirectory=Path.GetDirectoryName(Program),UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
        // 呼び出し元の設定で、測る条件が変わらないようにする。
        foreach(var Variable in Info.Environment.Keys.Where(static Key=>Key.StartsWith("CGE_",StringComparison.OrdinalIgnoreCase)).ToArray()){Info.Environment.Remove(Variable);}
        Info.Environment["CGE_SCALABILITY_GI"]=Quality;
        Info.Environment["CGE_SCALABILITY_REFLECTIONS"]=Quality;
        Info.Environment["EMISSIVE_PROBE"]=Mode;
        Info.Environment["EMISSIVE_PROBE_STOPS"]=Stops.ToString(CultureInfo.InvariantCulture);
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
        var Folder=Directory.CreateTempSubdirectory("sized-probe-").FullName;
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
