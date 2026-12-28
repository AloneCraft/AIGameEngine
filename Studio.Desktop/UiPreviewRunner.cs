using System.Diagnostics;
using System.Globalization;
using Windows.Foundation;

namespace AIGameEngine.Studio;

/// <summary>絵の上の部品 1 つ。場所は画素。</summary>
internal sealed record UiPreviewPart(string Kind,string Name,Rect Bounds);
/// <param name="Picture">撮れなければ空。</param>
internal sealed record UiPreviewShot(string Picture,IReadOnlyList<UiPreviewPart>Parts,IReadOnlyList<string>Messages);

/// <summary>
/// 画面を本物の描画器で撮る <c>tools/UiPreview</c> を動かす。窓は出ず、利用者の入力も読まない。
/// </summary>
internal static class UiPreviewRunner{
    private const string Output="tools/UiPreview/bin/Debug/net10.0-windows10.0.19041.0/win-x64/UiPreview.exe";

    internal static async Task<UiPreviewShot> Shoot(string EngineRoot,string GameRoot,string Screen,string Look,string Selected,string Canvas,string Folder,CancellationToken Token){
        var Tool=Path.Combine(EngineRoot,Output);
        if(!File.Exists(Tool)){
            var Build=await Run("dotnet",EngineRoot,["build","tools/UiPreview/UiPreview.csproj","-nodeReuse:false","--nologo"],[],Token);
            if(!File.Exists(Tool)){return new("",[],["絵を撮る道具を作れませんでした。",..Build.Where(static Line=>Line.Contains("error",StringComparison.Ordinal)).Take(5)]);}
        }
        Directory.CreateDirectory(Folder);
        var Picture=Path.Combine(Folder,Guid.NewGuid().ToString("N")+".png");
        var Lines=await Run(Tool,Path.GetDirectoryName(Tool)!,[],new(){
            ["CGE_AUTOMATION_TICKS"]="1",["CGE_AUTOMATION_FRAMES"]="20",["CGE_AUTOMATION_CAPTURE"]=Picture,
            ["UI_PREVIEW_ROOT"]=GameRoot,["UI_PREVIEW_SCREEN"]=Screen,["UI_PREVIEW_LOOK"]=Look,["UI_PREVIEW_SELECTED"]=Selected,["UI_PREVIEW_CANVAS"]=Canvas,
        },Token);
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
        if(!File.Exists(Picture)){
            Messages.Add("絵を撮れませんでした。"+Lines.FirstOrDefault(static Line=>Line.Contains("Exception",StringComparison.Ordinal)));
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
        using var Child=Process.Start(Start)??throw new InvalidOperationException(Program+" を起動できません。");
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
