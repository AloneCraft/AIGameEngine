using System.Diagnostics;
using System.Globalization;
using Windows.Foundation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>絵の上の部品 1 つ。場所は画素。</summary>
internal sealed record UiPreviewPart(string Kind,string Name,Rect Bounds);
/// <param name="Picture">撮れなければ空。</param>
/// <param name="Frames">再生用の連続した絵。時刻の順。再生でなければ空。</param>
internal sealed record UiPreviewShot(string Picture,IReadOnlyList<UiPreviewPart>Parts,IReadOnlyList<string>Messages){
    internal IReadOnlyList<string>Frames{get;init;}=[];
}
/// <summary>映し方。</summary>
/// <param name="State">選んでいる部品の状態。空ならふだん。</param>
/// <param name="Time">画面を開いてからの秒数。<see langword="null"/> なら、動きが終わった姿。</param>
/// <param name="Play">0 より大きければ、この秒数ぶんを時間を進めながら撮る。</param>
internal readonly record struct UiPreviewView(string State="",float? Time=null,float Play=0f);

/// <summary>
/// 画面を本物の描画器で撮る <c>tools/UiPreview</c> を動かす。窓は出ず、利用者の入力も読まない。
/// </summary>
internal static class UiPreviewRunner{
    /// <summary>撮り始めるまで待つフレーム数。<c>tools/UiPreview</c> の値と合わせる。</summary>
    private const int Warmup=20;
    /// <summary>再生で、何フレームごとに 1 枚撮るか。60 分の 4 秒ごと。</summary>
    internal const int Every=4;
    private const string Output="tools/UiPreview/bin/Debug/net10.0-windows10.0.19041.0/win-x64/UiPreview.exe";

    /// <summary>この Studio が道具を作り直した、エンジンの場所。エンジンを変えた後の古い道具を使わないため。</summary>
    private static string? Built;

    internal static async Task<UiPreviewShot> Shoot(string EngineRoot,string GameRoot,string Screen,string Look,string Selected,string Canvas,string Folder,CancellationToken Token,UiPreviewView View=default){
        var Tool=Path.Combine(EngineRoot,Output);
        // Studio を起動して最初の 1 回は作り直す。変わっていなければ、数秒で終わる。
        if(Built!=EngineRoot||!File.Exists(Tool)){
            var Build=await Run("dotnet",EngineRoot,["build","tools/UiPreview/UiPreview.csproj","-nodeReuse:false","--nologo"],[],Token);
            var Errors=Build.Where(static Line=>Line.Contains("error ",StringComparison.Ordinal)).Take(5).ToArray();
            if(Errors.Length>0||!File.Exists(Tool)){return new("",[],[T("絵を撮る道具を作れませんでした。","Could not build the capture tool.","No se pudo crear la herramienta de captura.","无法生成截图工具。","촬영 도구를 만들지 못했습니다."),..Errors]);}
            Built=EngineRoot;
        }
        Directory.CreateDirectory(Folder);
        var Name=Guid.NewGuid().ToString("N");
        var Picture=Path.Combine(Folder,Name+".png");
        var Frames=Warmup;
        var Capture=Picture;
        var Values=new Dictionary<string,string>{
            ["CGE_AUTOMATION_TICKS"]="1",
            ["UI_PREVIEW_ROOT"]=GameRoot,["UI_PREVIEW_SCREEN"]=Screen,["UI_PREVIEW_LOOK"]=Look,["UI_PREVIEW_SELECTED"]=Selected,["UI_PREVIEW_CANVAS"]=Canvas,
            ["UI_PREVIEW_STATE"]=View.State,
        };
        if(View.Play>0f){
            Frames+=(int)MathF.Ceiling(View.Play*60f);
            Capture=Path.Combine(Folder,Name+"-{frame}.png");
            Values["CGE_AUTOMATION_CAPTURE_EVERY"]=Every.ToString(CultureInfo.InvariantCulture);
            Values["UI_PREVIEW_PLAY"]=View.Play.ToString(CultureInfo.InvariantCulture);
        }else if(View.Time is {} Time){
            Values["UI_PREVIEW_TIME"]=Time.ToString(CultureInfo.InvariantCulture);
        }
        Values["CGE_AUTOMATION_FRAMES"]=Frames.ToString(CultureInfo.InvariantCulture);
        Values["CGE_AUTOMATION_CAPTURE"]=Capture;
        var Lines=await Run(Tool,Path.GetDirectoryName(Tool)!,[],Values,Token);
        var Parts=new List<UiPreviewPart>();
        var Messages=new List<string>();
        foreach(var Line in Lines){
            var Words=Line.Split('\t');
            if(Words.Length==7&&Words[0]=="UIPREVIEW-PART"){
                static double Number(string Text)=>double.Parse(Text,CultureInfo.InvariantCulture);
                Parts.Add(new(Words[1],Words[2],new(Number(Words[3]),Number(Words[4]),Number(Words[5]),Number(Words[6]))));
            }else if(Line.StartsWith("UIPREVIEW ",StringComparison.Ordinal)&&!Messages.Contains(Line[10..])){
                Messages.Add(Line[10..]);
            }
        }
        var Played=new List<string>();
        if(View.Play>0f){
            foreach(var Item in Directory.EnumerateFiles(Folder,Name+"-*.png").Order(StringComparer.Ordinal)){
                var Number=Path.GetFileNameWithoutExtension(Item)[(Name.Length+1)..];
                if(int.Parse(Number,CultureInfo.InvariantCulture)<Warmup){
                    File.Delete(Item);
                }else{
                    Played.Add(Item);
                }
            }
            if(Played.Count>0){return new(Played[^1],Parts,Messages){Frames=Played};}
        }
        if(!File.Exists(Picture)){
            Messages.Add(T("絵を撮れませんでした。","Could not capture. ","No se pudo capturar. ","无法截图。","촬영하지 못했습니다. ")+Lines.FirstOrDefault(static Line=>Line.Contains("Exception",StringComparison.Ordinal)));
            return new("",Parts,Messages);
        }
        return new(Picture,Parts,Messages);
    }

    private static async Task<IReadOnlyList<string>> Run(string Program,string Folder,string[] Arguments,Dictionary<string,string> Environment,CancellationToken Token){
        var Start=new ProcessStartInfo(Program,Arguments){
            WorkingDirectory=Folder,UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,
            StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8,
        };
        foreach(var (Name,Value) in Environment){Start.Environment[Name]=Value;}
        using var Child=Process.Start(Start)??throw new InvalidOperationException(Program+T(" を起動できません。","Cannot start {0}.","No se puede iniciar {0}.","无法启动 {0}。","{0}을(를) 실행할 수 없습니다."));
        var Out=Child.StandardOutput.ReadToEndAsync(Token);
        var Errors=Child.StandardError.ReadToEndAsync(Token);
        using var Limit=CancellationTokenSource.CreateLinkedTokenSource(Token);
        Limit.CancelAfter(TimeSpan.FromMinutes(5));
        try{
            await Child.WaitForExitAsync(Limit.Token);
        }catch(OperationCanceledException){
            Child.Kill(true);
            throw;
        }
        return (await Out+await Errors).ReplaceLineEndings("\n").Split('\n');
    }
}
