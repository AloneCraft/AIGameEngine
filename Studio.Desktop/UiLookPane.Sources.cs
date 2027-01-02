using AIGameEngine.Ui;
using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>値がどのファイルの何行目から来たかを、重ねる順に並べる。計算は <see cref="UiLook.Explain"/>。</summary>
internal sealed partial class UiLookPane{
    private readonly TextBlock Sources=new(){TextWrapping=TextWrapping.Wrap,IsTextSelectionEnabled=true};

    /// <summary>左の絵で選んだ部品に、<paramref name="Member"/> の値がどこから来るかを出す。</summary>
    internal void ShowSource(string Target,string Member){
        AutomationProperties.SetName(this.Sources,T("値の出どころ","Value sources","Origen de valores","值的来源","값의 출처"));
        if(this.Editing is not {} Editing||this.GameRoot is not {} Root||this.Screens.SelectedItem is not string ScreenPath){return;}
        if(this.ChosenPart() is not {} Part){
            this.Sources.Text=T("出どころを見るには、先に左の絵で部品を押してください。","To see sources, click a component in the picture on the left first.","Para ver el origen, pulsa antes un componente en la imagen de la izquierda.","要查看来源，请先在左侧图中点击组件。","출처를 보려면 먼저 왼쪽 그림에서 컴포넌트를 누르세요.");
            return;
        }
        var Problems=new UiProblems();
        var Document=UiScreenDocument.Read(File.ReadAllBytes(Path.Combine(Root,ScreenPath)),ScreenPath,Problems);
        if(Document?.Find(Part.Name) is not {} Found||Editing.Look() is not {} Look){
            this.Sources.Text=T("この部品の出どころを調べられません。","Cannot determine sources for this component.","No se puede determinar el origen de este componente.","无法查明此组件的来源。","이 컴포넌트의 출처를 확인할 수 없습니다.");
            return;
        }
        var Active=UiStates.None;
        if(Enum.TryParse<UiStates>(States[Math.Max(0,this.State_.SelectedIndex)].State,true,out var Shown)){Active=Shown;}
        var Colon=Target.LastIndexOf(':');
        if(Colon>0&&Enum.TryParse<UiStates>(Target[(Colon+1)..],true,out var Written)){Active|=Written;}
        var Lines=new List<string>{Part.Name+T(" の ",": ",": "," 的 ","의 ")+Member+T("（弱い順。下ほど強い）"," (weakest first; lower wins)"," (de débil a fuerte; abajo gana)","（由弱到强，越靠下越强）","(약한 순. 아래일수록 강함)")};
        foreach(var Item in Look.Explain(UiLookTarget.Of(Found),Active,Member)){
            var Mark="";
            if(Item.Wins){Mark=T("　← 使う値","　← in use","　← en uso","　← 实际使用","　← 사용하는 값");}
            var File_=Path.GetFileName(Item.Location.FilePath??"");
            Lines.Add(T($"{StepName(Item.Step)}　{Item.Key}　{File_} の {Item.Location.Line} 行目　{Item.Value}{Mark}",$"{StepName(Item.Step)}　{Item.Key}　{File_} line {Item.Location.Line}　{Item.Value}{Mark}",$"{StepName(Item.Step)}　{Item.Key}　{File_} línea {Item.Location.Line}　{Item.Value}{Mark}",$"{StepName(Item.Step)}　{Item.Key}　{File_} 第 {Item.Location.Line} 行　{Item.Value}{Mark}",$"{StepName(Item.Step)}　{Item.Key}　{File_}의 {Item.Location.Line}행　{Item.Value}{Mark}"));
        }
        if(Lines.Count==1){Lines.Add(T("この部品に当たる書き方がありません。直す所の鍵が、この部品と違うかもしれません。","No rule matches this component. The key where you edit may differ from this component.","Ninguna regla afecta a este componente. La clave que editas quizá no sea la suya.","没有匹配此组件的写法。要修改处的键可能与此组件不同。","이 컴포넌트에 해당하는 설정이 없습니다. 고친 곳의 키가 이 컴포넌트와 다를 수 있습니다."));}
        this.Sources.Text=string.Join("\n",Lines);
    }
    /// <summary>段の名前は日本語の値で比べるので、出すときだけ訳す。</summary>
    private static string StepName(string Step){
        switch(Step){
            case UiExplained.Usual:return T("ふだんの値","Base value","Valor normal","常规值","평소 값");
            case UiExplained.State:return T("状態の差","State difference","Diferencia de estado","状态差异","상태 차이");
            case UiExplained.Clip:return T("時間割","Clip","Clip","时间表","시간표");
            case UiExplained.Jitter:return T("揺れ","Jitter","Vibración","抖动","흔들림");
            default:return Step;
        }
    }
}
