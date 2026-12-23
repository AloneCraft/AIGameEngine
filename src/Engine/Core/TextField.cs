using System.Globalization;
using System.Text;
namespace CSharpGameEngine.Input;
/// <summary>文字にならない、編集のためのキー。</summary>
public enum TextEditKey:byte {
    None,Left,Right,Home,End,Insert,Delete,
}
/// <summary>
/// 文字の入力 1 つ。<see cref="Key"/> が <see cref="TextEditKey.None"/> なら <see cref="Character"/> が入力された文字で、Windows と同じく
/// 確定は <c>\r</c>、後ろを消すキーは <c>\b</c>、Escape は <c>\u001b</c>、Ctrl と英字は 1（A）～26（Z）、Ctrl と後ろを消すキーは <c>\u007f</c>。
/// </summary>
public readonly record struct TextInputEvent(char Character,TextEditKey Key=TextEditKey.None,bool Shift=false,bool Control=false);
/// <summary>文字の貼り付けとコピーの相手。</summary>
public interface ITextClipboard {
    /// <summary>文字が無ければ空。</summary>
    string ReadText();
    void WriteText(string Text);
}
/// <summary><see cref="TextField.Apply"/> で起きたこと。</summary>
[Flags]
public enum TextFieldResult:byte {
    None=0,
    TextChanged=1,
    /// <summary>長さの上限を超えたので、入りきらない分を捨てた。</summary>
    Truncated=2,
    /// <summary>Enter で確定した。</summary>
    Submitted=4,
    /// <summary>Escape でやめた。</summary>
    Cancelled=8,
}
/// <summary>
/// 1 行の文字の欄の中身。文字、カーソル、選択、元に戻すための記録を持つ。絵とマウスの位置は扱わず、文字の番号でやり取りする。
/// キーは Windows の文字の欄に合わせる。左右・Home・End、Ctrl と左右（単語）、Shift で選択、Ctrl と A・C・X・V・Z・Y、Delete、Insert。
/// 番号は UTF-16 の位置で、絵文字や濁点の付いた字のような、見た目の 1 字の途中には止まらない。
/// </summary>
public sealed class TextField {
    private const int HistoryLimit=100;
    private enum EditKind:byte { None,Typing,Erasing,Other }
    private readonly record struct Snapshot(string Text,int Caret,int Anchor);
    private readonly List<Snapshot>UndoHistory=[];
    private readonly List<Snapshot>RedoHistory=[];
    private EditKind LastEdit;
    private char HighSurrogate;
    /// <summary>見た目の 1 字ごとの始まりと、最後に文の長さ。</summary>
    private int[]Boundaries=[0];
    public TextField(int MaximumLength){
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaximumLength);
        this.MaximumLength=MaximumLength;
    }
    /// <summary>長さの上限（UTF-16 の数）。</summary>
    public int MaximumLength { get; }
    public string Text { get;private set; }=string.Empty;
    public int Caret { get;private set; }
    /// <summary>選択の、カーソルと反対の端。カーソルと同じなら、何も選んでいない。</summary>
    public int Anchor { get;private set; }
    public int SelectionStart=>Math.Min(this.Caret,this.Anchor);
    public int SelectionEnd=>Math.Max(this.Caret,this.Anchor);
    public bool HasSelection=>this.Caret!=this.Anchor;
    public string SelectedText=>this.Text[this.SelectionStart..this.SelectionEnd];
    public bool CanUndo=>this.UndoHistory.Count>0;
    public bool CanRedo=>this.RedoHistory.Count>0;
    /// <summary>中身を捨てて空にする。元に戻すための記録も消す。</summary>
    public void Clear(){
        this.SetText(string.Empty);
        this.Caret=this.Anchor=0;
        this.UndoHistory.Clear();
        this.RedoHistory.Clear();
        this.LastEdit=EditKind.None;
        this.HighSurrogate='\0';
    }
    public TextFieldResult Apply(in TextInputEvent Input,ITextClipboard Clipboard){
        ArgumentNullException.ThrowIfNull(Clipboard);
        switch(Input.Key){
            case TextEditKey.None:break;
            case TextEditKey.Left:
                // 選んでいるときは、Shift が無ければ選択の端へ移るだけ。
                this.Move(this.HasSelection&&!Input.Shift&&!Input.Control?this.SelectionStart:Input.Control?this.PreviousWord(this.Caret):this.Previous(this.Caret),Input.Shift);
                return TextFieldResult.None;
            case TextEditKey.Right:
                this.Move(this.HasSelection&&!Input.Shift&&!Input.Control?this.SelectionEnd:Input.Control?this.NextWord(this.Caret):this.Next(this.Caret),Input.Shift);
                return TextFieldResult.None;
            case TextEditKey.Home:this.Move(0,Input.Shift);return TextFieldResult.None;
            case TextEditKey.End:this.Move(this.Text.Length,Input.Shift);return TextFieldResult.None;
            case TextEditKey.Delete:
                if(Input.Shift){ return this.Cut(Clipboard); }
                return this.Erase(Input.Control?this.NextWord(this.Caret):this.Next(this.Caret));
            case TextEditKey.Insert:
                if(Input.Control){ this.Copy(Clipboard);return TextFieldResult.None; }
                return Input.Shift?this.Paste(Clipboard):TextFieldResult.None;
            default:return TextFieldResult.None;
        }
        switch(Input.Character){
            // Ctrl と M・[ も同じ文字になるが、確定や取り消しにはしない。
            case '\r':return Input.Control?TextFieldResult.None:TextFieldResult.Submitted;
            case '\u001b':return Input.Control?TextFieldResult.None:TextFieldResult.Cancelled;
            case '\b':return this.Erase(this.Previous(this.Caret));
            case '\u007f':return this.Erase(this.PreviousWord(this.Caret));
            case '\u0001':this.SelectAll();return TextFieldResult.None;
            case '\u0003':this.Copy(Clipboard);return TextFieldResult.None;
            case '\u0016':return this.Paste(Clipboard);
            case '\u0018':return this.Cut(Clipboard);
            case '\u0019':return this.Redo();
            case '\u001a':return Input.Shift?this.Redo():this.Undo();
        }
        if(char.IsControl(Input.Character)){ return TextFieldResult.None; }
        // 絵文字などは 2 つに分かれて届く。そろってから入れる。
        if(char.IsHighSurrogate(Input.Character)){
            this.HighSurrogate=Input.Character;
            return TextFieldResult.None;
        }
        var High=this.HighSurrogate;
        this.HighSurrogate='\0';
        if(!char.IsLowSurrogate(Input.Character)){ return this.Replace(Input.Character.ToString(),EditKind.Typing); }
        return High=='\0'?TextFieldResult.None:this.Replace(new string([High,Input.Character]),EditKind.Typing);
    }
    /// <summary>選んだ所を置き換えるか、カーソルの所に入れる。改行と制御文字は除く。</summary>
    public TextFieldResult Insert(string Value){
        ArgumentNullException.ThrowIfNull(Value);
        return this.Replace(Value,EditKind.Other);
    }
    public void Copy(ITextClipboard Clipboard){
        ArgumentNullException.ThrowIfNull(Clipboard);
        if(this.HasSelection){ Clipboard.WriteText(this.SelectedText); }
    }
    public TextFieldResult Cut(ITextClipboard Clipboard){
        if(!this.HasSelection){ return TextFieldResult.None; }
        this.Copy(Clipboard);
        this.LastEdit=EditKind.None;
        return this.Erase(this.Caret);
    }
    public TextFieldResult Paste(ITextClipboard Clipboard){
        ArgumentNullException.ThrowIfNull(Clipboard);
        return this.Replace(Clipboard.ReadText(),EditKind.Other);
    }
    public TextFieldResult Undo()=>this.Restore(this.UndoHistory,this.RedoHistory);
    public TextFieldResult Redo()=>this.Restore(this.RedoHistory,this.UndoHistory);
    public void SelectAll(){
        this.Move(0,false);
        this.Move(this.Text.Length,true);
    }
    /// <summary>カーソルを置く。<paramref name="Extend"/> なら、反対の端を残して選ぶ（ドラッグや、Shift を押しながらのクリック）。</summary>
    public void PlaceCaret(int Index,bool Extend)=>this.Move(this.Snap(Index),Extend);
    /// <summary>その位置の単語を選ぶ（ダブルクリック）。</summary>
    public void SelectWord(int Index){
        if(this.Text.Length==0){ return; }
        var Start=this.Snap(Math.Min(Index,this.Previous(this.Text.Length)));
        var Kind=this.KindAt(Start);
        var End=this.Next(Start);
        while(Start>0&&this.KindAt(this.Previous(Start))==Kind){ Start=this.Previous(Start); }
        while(End<this.Text.Length&&this.KindAt(End)==Kind){ End=this.Next(End); }
        this.Move(Start,false);
        this.Move(End,true);
    }
    /// <summary>1 字前の位置。先頭なら 0。</summary>
    public int Previous(int Index){
        var At=Array.BinarySearch(this.Boundaries,Index);
        return this.Boundaries[Math.Max(0,(At<0?~At:At)-1)];
    }
    /// <summary>1 字後の位置。末尾なら文の長さ。</summary>
    public int Next(int Index){
        var At=Array.BinarySearch(this.Boundaries,Index);
        return this.Boundaries[Math.Min(this.Boundaries.Length-1,At<0?~At:At+1)];
    }
    private int Snap(int Index){
        var At=Array.BinarySearch(this.Boundaries,Math.Clamp(Index,0,this.Text.Length));
        return this.Boundaries[At<0?~At-1:At];
    }
    private void Move(int Index,bool Extend){
        this.Caret=Index;
        if(!Extend){ this.Anchor=Index; }
        this.LastEdit=EditKind.None;
    }
    /// <summary>選んだ所を消す。選んでいなければ、カーソルから <paramref name="Other"/> までを消す。</summary>
    private TextFieldResult Erase(int Other){
        var Start=this.HasSelection?this.SelectionStart:Math.Min(this.Caret,Other);
        var End=this.HasSelection?this.SelectionEnd:Math.Max(this.Caret,Other);
        if(Start==End){ return TextFieldResult.None; }
        this.Remember(EditKind.Erasing);
        this.SetText(this.Text.Remove(Start,End-Start));
        this.Caret=this.Anchor=this.Snap(Start);
        return TextFieldResult.TextChanged;
    }
    private TextFieldResult Replace(string Value,EditKind Kind){
        var Clean=new StringBuilder(Value.Length);
        foreach(var Character in Value.EnumerateRunes()){
            if(Character.Value=='\t'){ Clean.Append(' '); }
            else if(!Rune.IsControl(Character)&&Character.Value is not (0x2028 or 0x2029)){ Clean.Append(Character.ToString()); }
        }
        var Added=Clean.ToString();
        var Room=this.MaximumLength-(this.Text.Length-(this.SelectionEnd-this.SelectionStart));
        var Result=TextFieldResult.None;
        if(Added.Length>Room){
            // 見た目の 1 字の途中では切らない。
            Added=Added[..BoundariesOf(Added).Last(Index=>Index<=Room)];
            Result=TextFieldResult.Truncated;
        }
        if(Added.Length==0){ return Result; }
        // 選んだ所を置き換えたときは、前の入力とまとめて戻さない。
        if(this.HasSelection){ this.LastEdit=EditKind.None; }
        this.Remember(Kind);
        var Start=this.SelectionStart;
        this.SetText(string.Concat(this.Text.AsSpan(0,Start),Added,this.Text.AsSpan(this.SelectionEnd)));
        // 入れた字が後ろの字とつながって 1 字になったら、その後ろへ。
        var End=Start+Added.Length;
        var At=this.Snap(End);
        this.Caret=this.Anchor=At==End?At:this.Next(At);
        return Result|TextFieldResult.TextChanged;
    }
    /// <summary>変える前の中身を覚える。続けて打った字と、続けて消した字は、まとめて 1 回で戻す。</summary>
    private void Remember(EditKind Kind){
        this.RedoHistory.Clear();
        if(Kind==this.LastEdit&&Kind!=EditKind.Other){ return; }
        this.LastEdit=Kind;
        if(this.UndoHistory.Count==HistoryLimit){ this.UndoHistory.RemoveAt(0); }
        this.UndoHistory.Add(new Snapshot(this.Text,this.Caret,this.Anchor));
    }
    private TextFieldResult Restore(List<Snapshot>From,List<Snapshot>To){
        if(From.Count==0){ return TextFieldResult.None; }
        To.Add(new Snapshot(this.Text,this.Caret,this.Anchor));
        var Last=From[^1];
        From.RemoveAt(From.Count-1);
        this.SetText(Last.Text);
        this.Caret=Last.Caret;
        this.Anchor=Last.Anchor;
        this.LastEdit=EditKind.None;
        return TextFieldResult.TextChanged;
    }
    private void SetText(string Value){
        this.Text=Value;
        this.Boundaries=BoundariesOf(Value);
    }
    private static int[]BoundariesOf(string Value)=>[.. StringInfo.ParseCombiningCharacters(Value),Value.Length];
    private int NextWord(int Index){
        if(Index>=this.Text.Length){ return Index; }
        var Kind=this.KindAt(Index);
        while(Index<this.Text.Length&&this.KindAt(Index)==Kind){ Index=this.Next(Index); }
        while(Index<this.Text.Length&&this.KindAt(Index)==WordKind.Space){ Index=this.Next(Index); }
        return Index;
    }
    private int PreviousWord(int Index){
        while(Index>0&&this.KindAt(this.Previous(Index))==WordKind.Space){ Index=this.Previous(Index); }
        if(Index==0){ return 0; }
        var Kind=this.KindAt(this.Previous(Index));
        while(Index>0&&this.KindAt(this.Previous(Index))==Kind){ Index=this.Previous(Index); }
        return Index;
    }
    private enum WordKind:byte { Space,Letter,Hiragana,Katakana,Kanji,Other }
    /// <summary>日本語は単語の間に空白が無いので、字の種類の変わり目を単語の境目とみなす。</summary>
    private WordKind KindAt(int Index){
        _=Rune.TryGetRuneAt(this.Text,Index,out var Character);
        return Character.Value switch {
            _ when Rune.IsWhiteSpace(Character)=>WordKind.Space,
            >=0x3041 and <=0x309F=>WordKind.Hiragana,
            >=0x30A1 and <=0x30FF or >=0xFF66 and <=0xFF9F=>WordKind.Katakana,
            0x3005 or >=0x3400 and <=0x9FFF or >=0xF900 and <=0xFAFF or >=0x20000 and <=0x3FFFF=>WordKind.Kanji,
            _=>Rune.IsLetterOrDigit(Character)||Character.Value=='_'?WordKind.Letter:WordKind.Other,
        };
    }
}
