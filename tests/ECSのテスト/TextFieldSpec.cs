using CSharpGameEngine.Input;
namespace CSharpGameEngine.Tests;
public sealed class TextFieldSpec {
    private sealed class Clipboard:ITextClipboard {
        public string Text=string.Empty;
        public string ReadText()=>this.Text;
        public void WriteText(string Text)=>this.Text=Text;
    }
    private readonly Clipboard Board=new();
    private TextFieldResult Type(TextField Field,string Text){
        var Result=TextFieldResult.None;
        foreach(var Character in Text){ Result|=Field.Apply(new TextInputEvent(Character),this.Board); }
        return Result;
    }
    private TextFieldResult Press(TextField Field,TextEditKey Key,bool Shift=false,bool Control=false)=>Field.Apply(new TextInputEvent('\0',Key,Shift,Control),this.Board);
    private TextFieldResult Ctrl(TextField Field,char Letter,bool Shift=false)=>Field.Apply(new TextInputEvent((char)(Letter-'A'+1),TextEditKey.None,Shift,true),this.Board);

    [Fact]
    public void TypingGoesToTheCaretAndReplacesTheSelection(){
        var Field=new TextField(100);
        this.Type(Field,"駅前広場");
        this.Press(Field,TextEditKey.Left);
        this.Press(Field,TextEditKey.Left);
        this.Type(Field,"の");
        Assert.Equal("駅前の広場",Field.Text);
        Assert.Equal(3,Field.Caret);
        this.Press(Field,TextEditKey.Home,Shift:true);
        Assert.Equal("駅前の",Field.SelectedText);
        this.Type(Field,"大");
        Assert.Equal("大広場",Field.Text);
        this.Press(Field,TextEditKey.Delete);
        Assert.Equal("大場",Field.Text);
        this.Type(Field,"\b\b");
        Assert.Equal("場",Field.Text);
        // 選んでいるときの左右は、選択の端へ移るだけ。
        this.Type(Field,"所");
        Field.SelectAll();
        this.Press(Field,TextEditKey.Left);
        Assert.Equal((0,false),(Field.Caret,Field.HasSelection));
        Field.SelectAll();
        this.Press(Field,TextEditKey.Right);
        Assert.Equal((2,false),(Field.Caret,Field.HasSelection));
    }

    [Fact]
    public void CopyCutAndPasteUseTheClipboard(){
        var Field=new TextField(100);
        this.Type(Field,"広場を作って");
        this.Board.Text="前から";
        this.Ctrl(Field,'C');
        Assert.Equal("前から",this.Board.Text);
        this.Ctrl(Field,'A');
        this.Ctrl(Field,'C');
        Assert.Equal("広場を作って",this.Board.Text);
        this.Press(Field,TextEditKey.End);
        this.Ctrl(Field,'V');
        Assert.Equal("広場を作って広場を作って",Field.Text);
        Field.PlaceCaret(6,false);
        Field.PlaceCaret(12,true);
        Assert.Equal(TextFieldResult.TextChanged,this.Ctrl(Field,'X'));
        Assert.Equal("広場を作って",Field.Text);
        // Shift と Delete、Ctrl と Insert、Shift と Insert でも同じ。
        this.Ctrl(Field,'A');
        this.Press(Field,TextEditKey.Delete,Shift:true);
        Assert.Equal(string.Empty,Field.Text);
        this.Press(Field,TextEditKey.Insert,Shift:true);
        this.Press(Field,TextEditKey.Insert,Shift:true);
        Assert.Equal("広場を作って広場を作って",Field.Text);
        // 改行は欄に入らず、タブは空白になる。
        Field.Clear();
        this.Board.Text="駅前に\r\n広場を\t作って\u0000\u2028";
        this.Ctrl(Field,'V');
        Assert.Equal("駅前に広場を 作って",Field.Text);
        this.Board.Text=string.Empty;
        Assert.Equal(TextFieldResult.None,this.Ctrl(Field,'V'));
    }

    [Fact]
    public void WhatDoesNotFitIsCutBetweenVisibleCharacters(){
        var Field=new TextField(5);
        Assert.Equal(TextFieldResult.TextChanged,this.Type(Field,"1234"));
        // 絵文字は 2 つ分。1 つ分しか空きが無いので、半分だけ入れたりしない。
        Assert.Equal(TextFieldResult.Truncated,this.Type(Field,"😀"));
        Assert.Equal("1234",Field.Text);
        Field.SelectAll();
        Assert.Equal(TextFieldResult.TextChanged|TextFieldResult.Truncated,Field.Insert("あ😀😀😀"));
        Assert.Equal("あ😀😀",Field.Text);
        Assert.Equal(TextFieldResult.Truncated,this.Type(Field,"い"));
    }

    [Fact]
    public void TheCaretNeverStopsInsideAVisibleCharacter(){
        var Field=new TextField(100);
        // 2 つに分かれて届く絵文字と、濁点を後から付けた「が」、家族の絵文字。
        this.Type(Field,"a😀か\u3099👨‍👩‍👧b");
        List<int>Stops=[Field.Caret];
        while(Field.Caret>0){
            this.Press(Field,TextEditKey.Left);
            Stops.Add(Field.Caret);
        }
        Assert.Equal([14,13,5,3,1,0],Stops);
        Field.PlaceCaret(9,false);
        Assert.Equal(5,Field.Caret);
        this.Press(Field,TextEditKey.Delete);
        this.Type(Field,"\b\b");
        Assert.Equal("ab",Field.Text);
        // 相手の居ない半分は捨てる。
        this.Type(Field,"\uDE00\uD83D");
        this.Type(Field,"c");
        Assert.Equal("acb",Field.Text);
    }

    [Fact]
    public void ControlMovesAndErasesByWord(){
        var Field=new TextField(100);
        this.Type(Field,"駅前に大きいベンチ new bench");
        List<int>Stops=[];
        while(Field.Caret>0){
            this.Press(Field,TextEditKey.Left,Control:true);
            Stops.Add(Field.Caret);
        }
        Assert.Equal([14,10,6,4,3,2,0],Stops);
        this.Press(Field,TextEditKey.Right,Control:true);
        Assert.Equal(2,Field.Caret);
        this.Press(Field,TextEditKey.End);
        Field.Apply(new TextInputEvent('\u007f',TextEditKey.None,false,true),this.Board);
        Assert.Equal("駅前に大きいベンチ new ",Field.Text);
        this.Press(Field,TextEditKey.Home);
        this.Press(Field,TextEditKey.Delete,Control:true);
        Assert.Equal("に大きいベンチ new ",Field.Text);
        Field.SelectWord(5);
        Assert.Equal("ベンチ",Field.SelectedText);
        Field.SelectWord(99);
        Assert.Equal(" ",Field.SelectedText);
        Field.Clear();
        Field.SelectWord(0);
        Assert.False(Field.HasSelection);
    }

    [Fact]
    public void UndoReturnsTheTextAndTheCaret(){
        var Field=new TextField(100);
        this.Type(Field,"駅前に");
        this.Board.Text="広場";
        this.Ctrl(Field,'V');
        this.Ctrl(Field,'V');
        this.Type(Field,"\b\b\b");
        Assert.Equal("駅前に広",Field.Text);
        List<string>Seen=[];
        while(Field.CanUndo){
            this.Ctrl(Field,'Z');
            Seen.Add(Field.Text);
        }
        Assert.Equal(["駅前に広場広場","駅前に広場","駅前に",string.Empty],Seen);
        Assert.Equal(TextFieldResult.None,this.Ctrl(Field,'Z'));
        this.Ctrl(Field,'Y');
        this.Ctrl(Field,'Z',Shift:true);
        Assert.Equal(("駅前に広場",5),(Field.Text,Field.Caret));
        // 打ち直したら、やり直しは消える。
        this.Type(Field,"を");
        Assert.False(Field.CanRedo);
        // カーソルを動かした後の入力は、別の 1 回になる。
        this.Press(Field,TextEditKey.Home);
        this.Type(Field,"北の");
        this.Ctrl(Field,'Z');
        Assert.Equal(("駅前に広場を",0),(Field.Text,Field.Caret));
    }

    [Fact]
    public void EnterAndEscapeAreReportedAndControlLettersAreNot(){
        var Field=new TextField(100);
        Assert.Equal(TextFieldResult.Submitted,Field.Apply(new TextInputEvent('\r'),this.Board));
        Assert.Equal(TextFieldResult.Cancelled,Field.Apply(new TextInputEvent('\u001b'),this.Board));
        foreach(var Letter in "BDEFGHIJKLMNOPQRSTUW"){ Assert.Equal(TextFieldResult.None,this.Ctrl(Field,Letter)); }
        Assert.Equal(TextFieldResult.None,Field.Apply(new TextInputEvent('\u001b',TextEditKey.None,false,true),this.Board));
        Assert.Equal(string.Empty,Field.Text);
    }
}
