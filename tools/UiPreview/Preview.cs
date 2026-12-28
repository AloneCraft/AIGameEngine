using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Windows;
namespace UiPreview;
/// <summary>映す画面の印。</summary>
public struct Preview { public bool Applied; }
/// <summary>
/// 環境変数で指された画面を開く。<c>UI_PREVIEW_ROOT</c> はゲームのフォルダー、<c>UI_PREVIEW_SCREEN</c> と <c>UI_PREVIEW_LOOK</c> は、そこからの道。
/// <c>UI_PREVIEW_PATH</c> は開いている下位メニュー、<c>UI_PREVIEW_SELECTED</c> は選んでいる部品の名前。
/// </summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsBefore(typeof(UiScreenBegin))]
internal struct PreviewOpen:ISystem {
    private static string Of(string Name)=>Environment.GetEnvironmentVariable(Name)??"";
    public void Update(ref Preview Preview,ref UiScreen Screen,ref UiInput Input){
        Input=new(){ UsePointer=false };
        if(Preview.Applied){ return; }
        Preview.Applied=true;
        if(Of("UI_PREVIEW_ROOT").Length>0){ GameFiles.PreviewRoot=Of("UI_PREVIEW_ROOT"); }
        Screen.Screen=Of("UI_PREVIEW_SCREEN");
        Screen.Look=Of("UI_PREVIEW_LOOK");
        Screen.Path=Of("UI_PREVIEW_PATH");
        Screen.Selected=Of("UI_PREVIEW_SELECTED");
        Screen.Open=true;
    }
}
/// <summary>読めなかった理由を、出力へ書く。</summary>
[SystemPhase(SystemPhase.FrameInput)]
[RunsAfter(typeof(UiScreenWriteback))]
internal struct PreviewReport:ISystem {
    public void Update(ref Preview Preview,UiScreens Screens){
        if(Screens.Diagnostics.Count==0){ return; }
        foreach(var Line in Screens.Diagnostics){ Console.WriteLine("UIPREVIEW "+Line); }
    }
}
