namespace AIGameEngine.Editor;
// One text model for game code, scene JSON and chat input. Win32 delivers committed IME text.
internal sealed class TextCanvas:Control{
    private string Buffer="";
    private int Caret,SelectionAnchor,TopLine,LeftOffset;
    private readonly Stack<(string,int)>UndoStack=new(),RedoStack=new();
    internal bool Dirty{get;private set;}
    internal bool Locked;
    internal string Value=>this.Buffer;
    internal void MarkSaved(){this.Dirty=false;}
    internal void LoadValue(string Value){
        this.Buffer=Value.Replace("\r\n","\n");
        this.SelectionAnchor=this.Caret=this.TopLine=this.LeftOffset=0;
        this.UndoStack.Clear();this.RedoStack.Clear();this.Dirty=false;this.Invalidate();
    }
    public TextCanvas(){
        this.SetStyle(ControlStyles.Selectable|ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint,true);
        this.Font=new Font("Consolas",11);
        this.TabStop=true;this.ImeMode=ImeMode.On;this.BackColor=Color.FromArgb(25,29,35);this.ForeColor=Color.Gainsboro;
    }
    private int LineHeight=>this.Font.Height+3;
    private static readonly TextFormatFlags Flags=TextFormatFlags.NoPadding|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine;
    private int WidthOf(string S){
        if(S.Length==0){
            return 0;
        }else{
            return TextRenderer.MeasureText(S,this.Font,Size.Empty,Flags).Width;
        }
    }
    private(int Row,int Start)Position(){
        int Start;
        if(this.Caret==0){
            Start=0;
        }else{
            Start=this.Buffer.LastIndexOf('\n',this.Caret-1)+1;
        }
        return(this.Buffer.AsSpan(0,Start).Count('\n'),Start);
    }
    protected override void OnPaint(PaintEventArgs E){
        E.Graphics.Clear(this.BackColor);
        var Lines=this.Buffer.Split('\n');
        var Offset=0;var Min=Math.Min(this.SelectionAnchor,this.Caret);var Max=Math.Max(this.SelectionAnchor,this.Caret);
        for(var Row=0;Row<Lines.Length;Row++){
            var Line=Lines[Row];var Y=(Row-this.TopLine)*this.LineHeight+5;
            if(Y>=this.Height){break;}
            if(Y>=0){
                var A=Math.Clamp(Min-Offset,0,Line.Length);var B=Math.Clamp(Max-Offset,0,Line.Length);
                if(A<B){E.Graphics.FillRectangle(Brushes.DarkSlateBlue,5-this.LeftOffset+this.WidthOf(Line[..A]),Y,this.WidthOf(Line[A..B]),this.LineHeight);}
                TextRenderer.DrawText(E.Graphics,Line,this.Font,new Point(5-this.LeftOffset,Y),this.ForeColor,Flags);
                if(this.Focused&&this.Caret>=Offset&&this.Caret<=Offset+Line.Length){
                    var X=5-this.LeftOffset+this.WidthOf(Line[..(this.Caret-Offset)]);
                    E.Graphics.DrawLine(Pens.White,X,Y,X,Y+this.Font.Height);
                }
            }
            Offset+=Line.Length+1;
        }
    }
    internal void GoTo(int Row,int Column){
        var Lines=this.Buffer.Split('\n');Row=Math.Clamp(Row,0,Lines.Length-1);
        this.MoveCaret(Lines.Take(Row).Sum(l=>l.Length+1)+Math.Clamp(Column,0,Lines[Row].Length),false);
    }
    private void MoveCaret(int Index,bool Select){
        this.Caret=Math.Clamp(Index,0,this.Buffer.Length);if(!Select){this.SelectionAnchor=this.Caret;}
        var(Row,Start)=this.Position();var Visible=Math.Max(1,this.Height/this.LineHeight-1);
        this.TopLine=Math.Clamp(this.TopLine,Math.Max(0,Row-Visible),Row);
        var Pixel=this.WidthOf(this.Buffer[Start..this.Caret]);
        this.LeftOffset=Math.Clamp(this.LeftOffset,Math.Max(0,Pixel-this.Width+25),Pixel);
        this.Invalidate();
    }
    private void Insert(string Text){
        if(this.Locked){return;}
        this.UndoStack.Push((this.Buffer,this.Caret));this.RedoStack.Clear();
        var A=Math.Min(this.SelectionAnchor,this.Caret);var B=Math.Max(this.SelectionAnchor,this.Caret);
        this.Buffer=this.Buffer[..A]+Text+this.Buffer[B..];this.Dirty=true;this.MoveCaret(A+Text.Length,false);
    }
    protected override bool IsInputKey(Keys Key)=>(Key&Keys.KeyCode)is Keys.Left or Keys.Right or Keys.Up or Keys.Down or Keys.Tab or Keys.Enter||base.IsInputKey(Key);
    protected override void OnKeyDown(KeyEventArgs E){
        base.OnKeyDown(E);
        var(Row,Start)=this.Position();var Lines=this.Buffer.Split('\n');
        var End=Start+Lines[Row].Length;var Min=Math.Min(this.Caret,this.SelectionAnchor);var Max=Math.Max(this.Caret,this.SelectionAnchor);
        if(E.Control){
            switch(E.KeyCode){
                case Keys.A:this.SelectionAnchor=0;this.MoveCaret(this.Buffer.Length,true);break;
                case Keys.C:case Keys.X:if(Max>Min){Clipboard.SetText(this.Buffer[Min..Max]);if(E.KeyCode==Keys.X){this.Insert("");}}break;
                case Keys.V:this.Insert(Clipboard.GetText().Replace("\r\n","\n"));break;
                case Keys.Z:case Keys.Y:
                    Stack<(string,int)>From;
                    if(E.KeyCode==Keys.Z){
                        From=this.UndoStack;
                    }else{
                        From=this.RedoStack;
                    }Stack<(string,int)>To;
                    if(E.KeyCode==Keys.Z){
                        To=this.RedoStack;
                    }else{
                        To=this.UndoStack;
                    }
                    if(!this.Locked&&From.TryPop(out var Prev)){To.Push((this.Buffer,this.Caret));this.Buffer=Prev.Item1;this.Dirty=true;this.MoveCaret(Prev.Item2,false);}break;
                default:return;
            }
        }else{
            switch(E.KeyCode){
                case Keys.Left:this.MoveCaret(this.Caret-1,E.Shift);break;
                case Keys.Right:this.MoveCaret(this.Caret+1,E.Shift);break;
                case Keys.Home:this.MoveCaret(Start,E.Shift);break;
                case Keys.End:this.MoveCaret(End,E.Shift);break;
                case Keys.Up:case Keys.Down:
                    int 選んだ値;
                    if(E.KeyCode==Keys.Up){
                        選んだ値=-1;
                    }else{
                        選んだ値=1;
                    }
                    var Next=Math.Clamp(Row+選んだ値,0,Lines.Length-1);
                    this.MoveCaret(Lines.Take(Next).Sum(l=>l.Length+1)+Math.Min(this.Caret-Start,Lines[Next].Length),E.Shift);break;
                case Keys.Back:if(Max==Min){this.SelectionAnchor=Math.Max(0,this.Caret-1);}this.Insert("");break;
                case Keys.Delete:if(Max==Min){this.SelectionAnchor=Math.Min(this.Buffer.Length,this.Caret+1);}this.Insert("");break;
                case Keys.Enter:this.Insert("\n");break;
                case Keys.Tab:this.Insert("    ");break;
                default:return;
            }
        }
        E.SuppressKeyPress=true;
    }
    protected override void OnKeyPress(KeyPressEventArgs E){base.OnKeyPress(E);if(!char.IsControl(E.KeyChar)){this.Insert(E.KeyChar.ToString());E.Handled=true;}}
    protected override void OnMouseDown(MouseEventArgs E){this.Focus();this.PointCaret(E.Location,(ModifierKeys&Keys.Shift)!=0);base.OnMouseDown(E);}
    protected override void OnMouseMove(MouseEventArgs E){if(E.Button==MouseButtons.Left){this.PointCaret(E.Location,true);}base.OnMouseMove(E);}
    private void PointCaret(Point P,bool Select){
        var Lines=this.Buffer.Split('\n');var Row=Math.Clamp(this.TopLine+(P.Y-5)/this.LineHeight,0,Lines.Length-1);
        var Line=Lines[Row];var Lo=0;var Hi=Line.Length;
        while(Lo<Hi){var Mid=(Lo+Hi+1)/2;if(this.WidthOf(Line[..Mid])<=P.X-4+this.LeftOffset){Lo=Mid;}else{Hi=Mid-1;}}
        this.MoveCaret(Lines.Take(Row).Sum(l=>l.Length+1)+Lo,Select);
    }
    protected override void OnMouseWheel(MouseEventArgs E){this.TopLine=Math.Clamp(this.TopLine-Math.Sign(E.Delta)*3,0,this.Buffer.Count(c=>c=='\n'));this.Invalidate();base.OnMouseWheel(E);}
}
