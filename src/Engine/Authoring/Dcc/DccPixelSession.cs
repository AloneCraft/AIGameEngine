namespace AIGameEngine.Authoring.Dcc;

/// <summary>ドット絵の編集。変更の前の状態を覚え、元に戻す・やり直すができる。</summary>
public sealed class DccPixelSession{
    private const int HistoryLimit=100;
    private readonly List<State> Past=[];
    private readonly List<State> Future=[];
    private State? Pending;

    private sealed record State(int Width,int Height,DccRgba8[] Palette,byte[][] Frames,int Active);

    public DccPixelSession(DccPixelRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        this.Recipe=Recipe;
    }

    public DccPixelRecipe Recipe{get;private set;}
    public int ActiveFrame{get;private set;}
    public bool CanUndo=>this.Past.Count>0;
    public bool CanRedo=>this.Future.Count>0;

    /// <summary>別の絵に取り替える。元に戻す記録は消える。</summary>
    public void Open(DccPixelRecipe Next){
        ArgumentNullException.ThrowIfNull(Next);
        this.Recipe=Next;
        this.ActiveFrame=0;
        this.Past.Clear();
        this.Future.Clear();
        this.Pending=null;
    }

    /// <summary>筆を下ろす。<see cref="EndStroke"/> までを、元に戻す 1 回分にまとめる。</summary>
    public void BeginStroke()=>this.Pending=this.Capture();

    public void EndStroke(){
        if(this.Pending is {} Before&&!Before.Frames[this.ActiveFrame].AsSpan().SequenceEqual(this.Recipe.Frames[this.ActiveFrame])){this.Remember(Before);}
        this.Pending=null;
    }

    public void Paint(int X,int Y,byte Color,bool Mirror){
        this.RequireColor(Color);
        this.ActiveLayer().SetPixel(X,Y,Color,Mirror);
    }

    /// <summary>離れた 2 点の間を、途切れないように塗る。</summary>
    public void PaintLine(int FromX,int FromY,int ToX,int ToY,byte Color,bool Mirror){
        var Steps=Math.Max(1,Math.Max(Math.Abs(ToX-FromX),Math.Abs(ToY-FromY)));
        for(var Step=0;Step<=Steps;Step++){
            this.Paint(FromX+(int)Math.Round((ToX-FromX)*Step/(double)Steps),FromY+(int)Math.Round((ToY-FromY)*Step/(double)Steps),Color,Mirror);
        }
    }

    public void Fill(int X,int Y,byte Color,bool Mirror){
        this.RequireColor(Color);
        this.Change(()=>{
            var Layer=this.ActiveLayer();
            Layer.FloodFill(X,Y,Color);
            if(Mirror){Layer.FloodFill(this.Recipe.Width-1-X,Y,Color);}
        });
    }

    /// <summary>大きさを変える。左上をそろえ、はみ出した点は消え、広げた所は透明になる。</summary>
    public void Resize(int Width,int Height){
        DccPixelRecipe.RequireSize(Width,Height);
        this.Change(()=>{
            for(var Frame=0;Frame<this.Recipe.Frames.Count;Frame++){
                var Next=new byte[Width*Height];
                for(var Y=0;Y<Math.Min(Height,this.Recipe.Height);Y++){
                    this.Recipe.Frames[Frame].AsSpan(Y*this.Recipe.Width,Math.Min(Width,this.Recipe.Width)).CopyTo(Next.AsSpan(Y*Width));
                }
                this.Recipe.Frames[Frame]=Next;
            }
            this.Recipe.Width=Width;
            this.Recipe.Height=Height;
        });
    }

    public void SelectFrame(int Frame)=>this.ActiveFrame=Math.Clamp(Frame,0,this.Recipe.Frames.Count-1);

    /// <summary>今のコマの次に足す。<paramref name="Copy"/> なら今のコマを写す。</summary>
    public void AddFrame(bool Copy){
        if(this.Recipe.Frames.Count>=DccPixelRecipe.MaxFrames){throw new InvalidOperationException($"コマは {DccPixelRecipe.MaxFrames} 枚までです。");}
        this.Change(()=>{
            var Next=new byte[this.Recipe.Width*this.Recipe.Height];
            if(Copy){this.Recipe.Frames[this.ActiveFrame].CopyTo(Next,0);}
            this.Recipe.Frames.Insert(this.ActiveFrame+1,Next);
            this.ActiveFrame++;
        });
    }

    public void RemoveFrame(){
        if(this.Recipe.Frames.Count<=1){throw new InvalidOperationException("最後の 1 コマは消せません。");}
        this.Change(()=>{
            this.Recipe.Frames.RemoveAt(this.ActiveFrame);
            this.SelectFrame(this.ActiveFrame);
        });
    }

    /// <summary>色の表を 1 色変える。その色で塗った点は、すべて新しい色になる。</summary>
    public void SetColor(byte Index,DccRgba8 Color){
        if(Index==0){throw new InvalidOperationException("0 番は透明なので、色を変えられません。");}
        this.RequireColor(Index);
        this.Change(()=>this.Recipe.Palette[Index]=Color);
    }

    /// <summary>色の表の先頭を、別の組に取り替える。組より多い色は、そのまま残す。</summary>
    public void SetPalette(IReadOnlyList<DccRgba8> Colors){
        ArgumentNullException.ThrowIfNull(Colors);
        this.Change(()=>this.Recipe.Palette=[..Colors,..this.Recipe.Palette.Skip(Colors.Count)]);
    }

    public void AddColor(DccRgba8 Color){
        if(this.Recipe.Palette.Count>=256){throw new InvalidOperationException("色は 255 色までです。");}
        this.Change(()=>this.Recipe.Palette.Add(Color));
    }

    /// <summary>画像を読み込んで、今の絵と取り替える。半分より薄い点は透明にし、色が多すぎれば近い色をまとめる。</summary>
    /// <param name="Columns">画像に横へ並んでいるコマの数。</param>
    public void Import(int Width,int Height,ReadOnlySpan<byte> Rgba,int Columns=1){
        if(Columns is <1 or >DccPixelRecipe.MaxFrames||Width%Columns!=0){throw new InvalidOperationException($"画像の幅 {Width} を、{Columns} コマに等しく分けられません。");}
        var Across=Width/Columns;
        DccPixelRecipe.RequireSize(Across,Height);
        if(Rgba.Length!=Width*Height*4){throw new ArgumentException("画素の数が、画像の大きさと合いません。",nameof(Rgba));}
        var (Palette,Dots)=Reduce(Rgba);
        this.Change(()=>{
            this.Recipe.Width=Across;
            this.Recipe.Height=Height;
            this.Recipe.Palette=Palette;
            this.Recipe.Frames=[..Enumerable.Range(0,Columns).Select(_=>new byte[Across*Height])];
            for(var Y=0;Y<Height;Y++){
                for(var X=0;X<Width;X++){this.Recipe.Frames[X/Across][Y*Across+X%Across]=Dots[Y*Width+X];}
            }
            this.ActiveFrame=0;
        });
    }

    public bool Undo()=>this.Step(this.Past,this.Future);
    public bool Redo()=>this.Step(this.Future,this.Past);

    private void Change(Action Work){
        var Before=this.Capture();
        Work();
        this.Remember(Before);
    }

    private void Remember(State Before){
        this.Past.Add(Before);
        if(this.Past.Count>HistoryLimit){this.Past.RemoveAt(0);}
        this.Future.Clear();
    }

    private bool Step(List<State> From,List<State> To){
        if(From.Count==0){return false;}
        var Target=From[^1];
        From.RemoveAt(From.Count-1);
        To.Add(this.Capture());
        this.Recipe.Width=Target.Width;
        this.Recipe.Height=Target.Height;
        this.Recipe.Palette=[..Target.Palette];
        this.Recipe.Frames=[..Target.Frames];
        this.ActiveFrame=Target.Active;
        this.Pending=null;
        return true;
    }

    private State Capture()=>new(this.Recipe.Width,this.Recipe.Height,[..this.Recipe.Palette],[..this.Recipe.Frames.Select(static Frame=>(byte[])Frame.Clone())],this.ActiveFrame);

    private DccPixelLayer ActiveLayer()=>new(){Name="Frame",Width=this.Recipe.Width,Height=this.Recipe.Height,Indices=this.Recipe.Frames[this.ActiveFrame]};

    private void RequireColor(byte Color){
        if(Color>=this.Recipe.Palette.Count){throw new InvalidOperationException($"{Color} 番の色はありません。");}
    }

    /// <summary>255 色に収まるまで、色の細かさを半分ずつ落とす。まとめた色は、元の色の平均にする。</summary>
    private static (List<DccRgba8> Palette,byte[] Dots) Reduce(ReadOnlySpan<byte> Rgba){
        for(var Drop=0;;Drop++){
            var Slots=new Dictionary<int,int>();
            var Sums=new List<(long R,long G,long B,int Count)>();
            var Dots=new byte[Rgba.Length/4];
            var Fits=true;
            for(var Dot=0;Dot<Dots.Length&&Fits;Dot++){
                var Pixel=Rgba.Slice(Dot*4,4);
                if(Pixel[3]<128){continue;}
                var Key=Pixel[0]>>Drop<<16|Pixel[1]>>Drop<<8|Pixel[2]>>Drop;
                if(!Slots.TryGetValue(Key,out var Slot)){
                    Fits=Sums.Count<255;
                    Slot=Sums.Count;
                    Slots.Add(Key,Slot);
                    Sums.Add(default);
                }
                var Sum=Sums[Slot];
                Sums[Slot]=(Sum.R+Pixel[0],Sum.G+Pixel[1],Sum.B+Pixel[2],Sum.Count+1);
                Dots[Dot]=(byte)(Slot+1);
            }
            if(!Fits){continue;}
            return ([new(0,0,0,0),..Sums.Select(static Sum=>new DccRgba8((byte)(Sum.R/Sum.Count),(byte)(Sum.G/Sum.Count),(byte)(Sum.B/Sum.Count),255))],Dots);
        }
    }
}
