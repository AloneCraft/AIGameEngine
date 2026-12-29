using CSharpGameEngine.Runtime.Windows;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>1 字ずつ出す文が出そろったことと、前の形式の見た目を、ゲームから見える所に出すこと。</summary>
[Collection(nameof(RowSchedulerSpec))]
public sealed class UiScreenRevealSpec {
    private static readonly UiInput Submit=new(){ Submit=true };
    private static string Talk(UiScreenFiles Files,string Text)=>Files.Write("話.cgeui",$$"""
        {"schema":"cge-ui/1","kind":"screen","name":"話","children":[{"kind":"text","name":"せりふ","text":"{{Text}}","reveal":0.05,"action":"送る"}]}
        """);
    /// <summary>型を足す前でも組み立てられるように、名前で読む。</summary>
    private static bool Revealed(UiScreen Screen){
        var Field=typeof(UiScreen).GetField("Revealed");
        Assert.NotNull(Field);
        return (bool)Field.GetValue(Screen)!;
    }

    [Fact,Trait("Category","Unit")]
    public void 出そろったら真になり閉じるか文が無ければ偽になる(){
        using var Files=new UiScreenFiles();
        using var Rig=new UiScreenRig();
        var Screen=Rig.Show(Talk(Files,"あいうえおかきくけこ"),Files.Look);
        //10 字を 0.05 秒ずつなので、0.5 秒（30 フレーム）で出そろう
        for(var Index=0;Index<28;Index++){
            Rig.Frame();
            Assert.False(Revealed(Rig[Screen]),$"{Index} フレーム目");
        }
        for(var Index=0;Index<4;Index++){ Rig.Frame(); }
        Assert.True(Revealed(Rig[Screen]));
        Assert.Equal("",Rig.Signals);
        {
            //出し直すと、また途中になる。決定で残りを全部出せば、その場で真になる
            Rig.Set(Screen,static Value=>Value with { RevealSeconds=0f });
            Rig.Frame();
            Assert.False(Revealed(Rig[Screen]));
            Rig.Frame(Submit);
            Assert.True(Revealed(Rig[Screen]));
            Assert.Equal("",Rig.Signals);
        }
        Rig.Set(Screen,static Value=>Value with { Open=false });
        Rig.Frame();
        Assert.False(Revealed(Rig[Screen]));
        {
            //1 字ずつ出す文の無い画面
            var Other=Rig.Show();
            for(var Index=0;Index<3;Index++){ Rig.Frame(); }
            Assert.False(Revealed(Rig[Other]));
        }
    }

    [Fact,Trait("Category","Unit")]
    public void 前の形式の見た目は黙って無視せず場所と直し方を残す(){
        using var Files=new UiScreenFiles();
        var Look=Files.Write("古い.cgeuitheme","{\n\"schema\":\"cge-ui-theme/1\"}");
        var Source=new UiScreenSource(Talk(Files,"あ"),Look);
        Source.Refresh();
        var Message=Assert.Single(Source.Messages);
        Assert.Contains("古い.cgeuitheme(2,",Message);
        Assert.Contains("前の形式",Message);
        Assert.Contains("前の部品から移す",Message);
        Assert.Null(Source.Menu);
    }
}
