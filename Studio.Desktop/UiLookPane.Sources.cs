using CSharpGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

/// <summary>値がどのファイルの何行目から来たかを、重ねる順に並べる。計算は <see cref="UiLook.Explain"/>。</summary>
internal sealed partial class UiLookPane{
    private readonly TextBlock Sources=new(){TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};

    /// <summary>左の絵で選んだ部品に、<paramref name="Member"/> の値がどこから来るかを出す。</summary>
    internal void ShowSource(string Target,string Member){
        AutomationProperties.SetName(this.Sources,"値の出どころ");
        if(this.Editing is not { } Editing||this.GameRoot is not { } Root||this.Screens.SelectedItem is not string ScreenPath){return;}
        if(this.ChosenPart() is not { } Part){
            this.Sources.Text="出どころを見るには、先に左の絵で部品を押してください。";
            return;
        }
        var Problems=new UiProblems();
        var Document=UiScreenDocument.Read(File.ReadAllBytes(Path.Combine(Root,ScreenPath)),ScreenPath,Problems);
        if(Document?.Find(Part.Name) is not { } Found||Editing.Look() is not { } Look){
            this.Sources.Text="この部品の出どころを調べられません。";
            return;
        }
        var Active=UiStates.None;
        if(Enum.TryParse<UiStates>(States[Math.Max(0,this.State_.SelectedIndex)].State,true,out var Shown)){Active=Shown;}
        var Colon=Target.LastIndexOf(':');
        if(Colon>0&&Enum.TryParse<UiStates>(Target[(Colon+1)..],true,out var Written)){Active|=Written;}
        var Lines=new List<string>{Part.Name+" の "+Member+"（弱い順。下ほど強い）"};
        foreach(var Item in Look.Explain(UiLookTarget.Of(Found),Active,Member)){
            var Mark="";
            if(Item.Wins){Mark="　← 使う値";}
            var File_=Path.GetFileName(Item.Location.FilePath??"");
            Lines.Add($"{Item.Step}　{Item.Key}　{File_} の {Item.Location.Line} 行目　{Item.Value}{Mark}");
        }
        if(Lines.Count==1){Lines.Add("この部品に当たる書き方がありません。直す所の鍵が、この部品と違うかもしれません。");}
        this.Sources.Text=string.Join("\n",Lines);
    }
}
