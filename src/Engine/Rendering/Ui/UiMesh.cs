using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;
namespace AIGameEngine.Rendering;
/// <summary>三角形にする画面 1 枚。</summary>
/// <param name="Name">画面の名前。描き切れない時に知らせるために使う。</param>
public readonly record struct UiMeshSource(string Name,IReadOnlyList<UiDraw>Draws);
/// <summary>画面 1 枚分の三角形。番号は、<see cref="UiMesh.Vertices"/> と <see cref="UiMesh.Batches"/> の中の物。</summary>
public readonly record struct UiMeshPart(int FirstVertex,int VertexCount,int FirstBatch,int BatchCount);
/// <summary>
/// 描く物の並びから、画素の座標の三角形を作る。どの環境でも同じ頂点になる。
/// 斜めの辺には、透明へ消える 1 画素の帯を付ける。ドット絵の画面では、帯を付けず、中央が中に入る点だけを塗る。
/// </summary>
/// <param name="FontOf">字体を読む。読めなければ <see langword="null"/>。</param>
/// <param name="ImageOf">絵を読む。読めなければ <see langword="null"/>。</param>
/// <param name="Report">描けなかった物を知らせる。</param>
public sealed class UiMesh(Func<string,FontAtlas?>FontOf,Func<string,RenderTextureResource?>ImageOf,Action<string>Report){
    private const int Fallback='?';
    /// <summary>箱に乗せる字の、箱の余白。字の大きさに対する割合。</summary>
    private const float BoxMargin=0.06f;
    private readonly record struct Corner(Vector2 Place,Vector2 Uv,Vector4 Color);
    private readonly List<RenderScreenVertex>VertexList=[];
    private readonly List<RenderScreenBatch>BatchList=[];
    internal UiSheet Sheet{get;}=new();
    public IReadOnlyList<RenderScreenVertex>Vertices=>this.VertexList;
    public IReadOnlyList<RenderScreenBatch>Batches=>this.BatchList;
    /// <summary>まとめた絵の、変わった範囲を描画器へ送る。</summary>
    public void Flush(UiSheetSend Send)=>this.Sheet.Flush(Send);
    /// <summary>座標の 1 が何画素か、座標の 0 が来る場所。</summary>
    private float Scale;
    private Vector2 Origin;
    private bool IsDotted;
    /// <summary>今の画面の、最初のまとまり。</summary>
    private int FirstBatch;
    /// <summary>まとめた絵に入り切らなかった。</summary>
    private bool IsFull;
    /// <summary>今描いている物の、切り抜く辺。</summary>
    private readonly List<(Vector2 From,Vector2 Inward)>Edges=[];

    /// <summary>画面を奥から順に三角形にする。上限を超えたら、飾り、面、字の順に省く。</summary>
    /// <param name="IsDotted">ドット絵の画面なら true。1 点の大きさは <paramref name="Scale"/> で、どの点も、全部塗るか、全部塗らないかになる。</param>
    public UiMeshPart[]Build(IReadOnlyList<UiMeshSource>Sources,float Scale,Vector2 Origin,bool IsDotted=false,int MostVertices=RenderScreenLayer.MaximumVertices,int MostBatches=RenderScreenLayer.MaximumBatches){
        (this.Scale,this.Origin,this.IsDotted)=(Scale,Origin,IsDotted);
        var Result=new UiMeshPart[Sources.Count];
        for(var Least=UiRank.Decor;;Least++){
            this.Fill(Sources,Least,Result);
            if(this.IsFull){
                // 前のフレームまでの字を捨てて、このフレームに使う物だけを入れ直す。
                this.Sheet.Reset();
                this.Fill(Sources,Least,Result);
                if(this.IsFull){Report(T("使う字と小さな絵が多すぎて、1 枚の絵に入らない。入らない物は出さない。字体の種類か、同時に出す字を減らす。","Too many characters and small images are in use to fit in one texture. What does not fit is not shown. Reduce the number of fonts or characters shown at once.","Se usan demasiados caracteres e imágenes pequeñas para caber en una textura. Lo que no cabe no se muestra. Reduzca las fuentes o los caracteres simultáneos.","使用的文字和小图过多，一张贴图装不下。装不下的内容不显示。请减少字体种类或同时显示的文字数。","사용하는 글자와 작은 그림이 너무 많아 텍스처 한 장에 들어가지 않습니다. 들어가지 않는 것은 표시하지 않습니다. 글꼴 종류나 동시에 표시하는 글자를 줄이세요."));}
            }
            if(this.VertexList.Count<=MostVertices&&this.BatchList.Count<=MostBatches){return Result;}
            foreach(var Source in Sources){
                var Names=Source.Draws.Where(Draw=>Draw.Rank==Least).Select(static Draw=>Draw.Part).Distinct().ToArray();
                if(Names.Length>0&&Least<UiRank.Letter){Report(T($"画面「{Source.Name}」が描画の上限を超えたので、{KindOf(Least)}を省いた。部品：{string.Join(T("、",", ",", ","、",", "),Names)}",$"Screen \"{Source.Name}\" exceeded the drawing limit, so {KindOf(Least)} was omitted. Components: {string.Join(T("、",", ",", ","、",", "),Names)}",$"La pantalla «{Source.Name}» superó el límite de dibujo, así que se omitió {KindOf(Least)}. Componentes: {string.Join(T("、",", ",", ","、",", "),Names)}",$"界面“{Source.Name}”超过了绘制上限，已省略{KindOf(Least)}。组件：{string.Join(T("、",", ",", ","、",", "),Names)}",$"화면 \"{Source.Name}\"이(가) 그리기 상한을 넘어 {KindOf(Least)}을(를) 생략했습니다. 컴포넌트: {string.Join(T("、",", ",", ","、",", "),Names)}"));}
            }
            if(Least==UiRank.Letter){break;}
        }
        Report(T("画面の字が描画の上限を超えた。手前の字を出さない。","The text on screen exceeded the drawing limit. The text in front is not shown.","El texto de pantalla superó el límite de dibujo. El texto de delante no se muestra.","界面文字超过了绘制上限。不显示靠前的文字。","화면의 글자가 그리기 상한을 넘었습니다. 앞쪽 글자를 표시하지 않습니다."));
        for(var Index=0;Index<Result.Length;Index++){
            if(Result[Index].FirstVertex+Result[Index].VertexCount>MostVertices||Result[Index].FirstBatch+Result[Index].BatchCount>MostBatches){Result[Index]=default;}
        }
        return Result;
    }
    private static string KindOf(UiRank Rank){
        if(Rank==UiRank.Decor){return T("飾り","decorations","los adornos","装饰","장식");}
        return T("面","panels","los fondos","面板","면");
    }
    private void Fill(IReadOnlyList<UiMeshSource>Sources,UiRank Least,UiMeshPart[]Result){
        this.VertexList.Clear();
        this.BatchList.Clear();
        this.IsFull=false;
        for(var Index=0;Index<Sources.Count;Index++){
            var FirstVertex=this.VertexList.Count;
            this.FirstBatch=this.BatchList.Count;
            foreach(var Draw in Sources[Index].Draws){
                if(Draw.Rank>=Least){this.Add(in Draw);}
            }
            this.Close();
            Result[Index]=new(FirstVertex,this.VertexList.Count-FirstVertex,this.FirstBatch,this.BatchList.Count-this.FirstBatch);
        }
    }

    // ---- 描く物 ----

    private void Add(in UiDraw Draw){
        this.Edges.Clear();
        foreach(var Clip in Draw.Clips??[]){
            var Points=UiPolygon.Clean(Array.ConvertAll(Clip,Point=>Point*this.Scale+this.Origin));
            if(Points.Length==0){return;}
            for(var Index=0;Index<Points.Length;Index++){
                var Edge=Vector2.Normalize(Points[(Index+1)%Points.Length]-Points[Index]);
                this.Edges.Add((Points[Index],new Vector2(-Edge.Y,Edge.X)));
            }
        }
        var (Turn,HasSoftEdge)=this.TurnOf(in Draw);
        switch(Draw.Kind){
            case UiDrawKind.Text:this.Text(in Draw,in Turn);break;
            case UiDrawKind.Image:this.Image(in Draw,in Turn,HasSoftEdge);break;
            default:
                if(Draw.Points is {}Points){this.Shape(Array.ConvertAll(Points,Point=>UiMath.Transform(Point,Turn)),Draw.Color,Draw.LineWidth*ScaleOf(in Turn));}
                else{this.Quad(Draw.Place,Draw.Size,in Turn,Draw.Color,HasSoftEdge);}
                break;
        }
    }
    private static float ScaleOf(in Matrix3x2 Turn)=>MathF.Sqrt(MathF.Abs(Turn.GetDeterminant()));
    /// <summary>部品の座標から画素へ。傾いていなければ、置いた場所を画素にそろえる。動いている途中のずれは、ドット絵の画面でだけ、点の数に丸める。</summary>
    private (Matrix3x2 Turn,bool HasSoftEdge)TurnOf(in UiDraw Draw){
        var Whole=UiMath.ScaleThenMove(this.Scale,this.Origin);
        var Own=Draw.Turn??Matrix3x2.Identity;
        if(this.IsDotted&&Own is {M11:1f,M12:0f,M21:0f,M22:1f}){
            var Move=Round(Own.Translation)*this.Scale;
            // 面の左上は点にそろえる。字は、1 点より細かく置いても、読む時に点へそろう。
            var At=Round(Draw.Place)*this.Scale;
            if(Draw.Kind==UiDrawKind.Text){At=Round(Draw.Place*this.Scale);}
            if(Draw.Points is not null){At=Draw.Place*this.Scale;}
            return (UiMath.ScaleThenMove(this.Scale,this.Origin+Move+At-Draw.Place*this.Scale),false);
        }
        if(Own is not {M11:1f,M12:0f,M21:0f,M22:1f}){return (UiMath.Multiply(in Own,in Whole),true);}
        if(Draw.Points is not null){return (UiMath.Multiply(in Own,in Whole),true);}
        var Place=Draw.Place*this.Scale;
        var Shift=Own.Translation*this.Scale;
        var Snapped=Round(Place)+Shift;
        return (UiMath.ScaleThenMove(this.Scale,this.Origin+Snapped-Place),Vector2.DistanceSquared(Snapped,Round(Snapped))>1e-4f);
    }
    private static Vector2 Round(Vector2 Place)=>new(MathF.Round(Place.X),MathF.Round(Place.Y));

    private void Quad(Vector2 Place,Vector2 Size,in Matrix3x2 Turn,Vector4 Color,bool HasSoftEdge){
        this.UseSheet();
        this.Quad(Place,Size,in Turn,this.Sheet.White,this.Sheet.White,Coded(Color,0),HasSoftEdge);
    }
    private void Quad(Vector2 Place,Vector2 Size,in Matrix3x2 Turn,Vector2 From,Vector2 To,Vector4 Color,bool HasSoftEdge,bool IsLetter=false){
        Span<Vector2>Points=[
            UiMath.Transform(Place,in Turn),UiMath.Transform(Place+new Vector2(Size.X,0f),in Turn),
            UiMath.Transform(Place+Size,in Turn),UiMath.Transform(Place+new Vector2(0f,Size.Y),in Turn),
        ];
        Span<Vector2>Uvs=[From,new(To.X,From.Y),To,new(From.X,To.Y)];
        if(this.IsDotted){
            this.DottedQuad(Points,From,To,Color,IsLetter);
            return;
        }
        Span<Corner>Inner=stackalloc Corner[4];
        if(!HasSoftEdge&&this.Edges.Count==0){
            if(Color.W<=0f){return;}
            var Start=this.VertexList.Count;
            CollectionsMarshal.SetCount(this.VertexList,Start+6);
            var Added=CollectionsMarshal.AsSpan(this.VertexList)[Start..];
            Added[0]=new(Points[0],Uvs[0],Color);
            Added[1]=Added[3]=new(Points[1],Uvs[1],Color);
            Added[2]=Added[5]=new(Points[3],Uvs[3],Color);
            Added[4]=new(Points[2],Uvs[2],Color);
            return;
        }
        for(var Index=0;Index<4;Index++){Inner[Index]=new(Points[Index],Uvs[Index],Color);}
        if(HasSoftEdge&&ScaleOf(in Turn)>0f&&Vector2.DistanceSquared(Points[0],Points[2])>1f){
            // 大きさが負の部品は無いので、角の順はいつも時計回りになる。
            Vector2[]Corners=[.. Points];
            var Outwards=UiPolygon.OutwardsOf(Corners);
            Span<Corner>Outer=stackalloc Corner[4];
            for(var Index=0;Index<4;Index++){
                Outer[Index]=new(Corners[Index]+Outwards[Index]*0.5f,Uvs[Index],Color with{W=0f});
                Inner[Index]=Inner[Index] with{Place=Corners[Index]-Outwards[Index]*0.5f};
            }
            for(var Index=0;Index<4;Index++){
                var Next=(Index+1)%4;
                this.Triangle(Inner[Index],Outer[Index],Inner[Next]);
                this.Triangle(Outer[Index],Outer[Next],Inner[Next]);
            }
        }
        this.Triangle(Inner[0],Inner[1],Inner[3]);
        this.Triangle(Inner[1],Inner[2],Inner[3]);
    }
    /// <param name="Width">0 より大きければ、内側へこの太さの縁だけを描く。</param>
    private void Shape(Vector2[]Points,Vector4 Color,float Width){
        Points=UiPolygon.Clean(Points);
        if(Points.Length==0){return;}
        this.UseSheet();
        if(this.IsDotted){
            this.DottedShape(Points,Coded(Color,0),Width);
            return;
        }
        var Outwards=UiPolygon.OutwardsOf(Points);
        var Full=Coded(Color,0);
        if(Width>0f){
            Full.W*=Math.Min(Width,1f);
            Width=Math.Max(Width,1f);
        }
        var Clear=Full with{W=0f};
        var Inner=UiPolygon.Grow(Points,Outwards,-0.5f);
        this.Band(UiPolygon.Grow(Points,Outwards,0.5f),Clear,Inner,Full);
        if(Width>0f){
            var Far=UiPolygon.Grow(Points,Outwards,0.5f-Width);
            this.Band(Inner,Full,Far,Full);
            this.Band(Far,Full,UiPolygon.Grow(Points,Outwards,-0.5f-Width),Clear);
            return;
        }
        var Order=UiPolygon.Split(Inner);
        for(var Index=0;Index<Order.Count;Index+=3){this.Triangle(At(Order[Index]),At(Order[Index+1]),At(Order[Index+2]));}
        Corner At(int Index)=>new(Inner[Index],this.Sheet.White,Full);
    }
    private void Band(Vector2[]Outer,Vector4 OuterColor,Vector2[]Inner,Vector4 InnerColor){
        for(var Index=0;Index<Outer.Length;Index++){
            var Next=(Index+1)%Outer.Length;
            var (A,B)=(new Corner(Outer[Index],this.Sheet.White,OuterColor),new Corner(Outer[Next],this.Sheet.White,OuterColor));
            var (C,D)=(new Corner(Inner[Index],this.Sheet.White,InnerColor),new Corner(Inner[Next],this.Sheet.White,InnerColor));
            this.Triangle(A,B,C);
            this.Triangle(B,D,C);
        }
    }
    private void Image(in UiDraw Draw,in Matrix3x2 Turn,bool HasSoftEdge){
        if(ImageOf(Draw.Source) is not {}Picture){return;}
        var From=Vector2.Zero;
        var To=Vector2.One;
        if(Draw.Cut is {Z:>0f,W:>0f}Cut){
            var Whole=new Vector2(Picture.Width,Picture.Height);
            From=new Vector2(Cut.X,Cut.Y)/Whole;
            To=From+new Vector2(Cut.Z,Cut.W)/Whole;
        }
        if(Math.Max(Picture.Width,Picture.Height)>UiSheet.MostImage||Picture.IsRenderTarget||Picture.IsHalf){
            var Tint=Draw.Color;
            if(this.IsDotted){
                this.Use(Picture,RenderScreenShading.PixelSheet);
                Tint=Coded(Tint,0);
            }else{
                this.Use(Picture,RenderScreenShading.Image);
            }
            this.Quad(Draw.Place,Draw.Size,in Turn,From,To,Tint,HasSoftEdge);
            return;
        }
        if(this.Sheet.Of(Picture) is not {}Spot){
            this.IsFull=true;
            return;
        }
        this.UseSheet();
        var Size=Spot.To-Spot.From;
        this.Quad(Draw.Place,Draw.Size,in Turn,Spot.From+From*Size,Spot.From+To*Size,Coded(Draw.Color,0),HasSoftEdge);
    }

    // ---- ドット絵の画面 ----

    /// <summary>点の目の座標にした場所。1 が 1 点で、0 が画面の左上。</summary>
    private Vector2 DotOf(Vector2 Place)=>(Place-this.Origin)/this.Scale;
    private Vector2[]DotsOf(ReadOnlySpan<Vector2>Places){
        var Result=new Vector2[Places.Length];
        for(var Index=0;Index<Result.Length;Index++){Result[Index]=this.DotOf(Places[Index]);}
        return Result;
    }
    /// <summary>四角を点ごとに塗る。</summary>
    /// <param name="Points">左上から時計回りの、画素の場所。</param>
    /// <param name="IsLetter">字の四角。場所は点の目に寄せず、中央が中に入る点だけを塗る。</param>
    private void DottedQuad(ReadOnlySpan<Vector2>Points,Vector2 From,Vector2 To,Vector4 Color,bool IsLetter){
        if(Color.W<=0f){return;}
        var Places=this.DotsOf(Points);
        var IsStraight=Places[0].Y==Places[1].Y&&Places[1].X==Places[2].X&&Places[2].Y==Places[3].Y&&Places[3].X==Places[0].X;
        if(IsStraight&&!IsLetter){
            // 細い線が消えないように、大きさは切り上げる。計算の誤差では増やさない。
            const float Slack=0.01f;
            var Start=Round(Places[0]);
            var Size=Vector2.Max(Places[2]-Places[0]-new Vector2(Slack),Vector2.Zero);
            var End=Start+new Vector2(MathF.Ceiling(Size.X),MathF.Ceiling(Size.Y));
            Places=[Start,new(End.X,Start.Y),End,new(Start.X,End.Y)];
        }
        var (Right,Down)=(Places[1]-Places[0],Places[3]-Places[0]);
        var Area=UiPolygon.Cross(Right,Down);
        if(MathF.Abs(Area)<1e-6f){return;}
        // 点の目を 1 進んだ時の、絵の中の動き。
        var Span=To-From;
        var Across=new Vector2(Down.Y*Span.X,-Right.Y*Span.Y)/Area;
        var Along=new Vector2(-Down.X*Span.X,Right.X*Span.Y)/Area;
        var Uv=From-Across*Places[0].X-Along*Places[0].Y;
        if(IsLetter){
            // 読む場所を、絵の点の 1024 分の 1 の目の真ん中にそろえる。1 つの点の中の画素が、計算の誤差で違う答えにならないようにする。
            // 描く機械は 256 分の 1 まで見分ける。その境から離れるので、機械が端数を丸めても切り捨てても同じになる。
            // 目にそろえた誤差は端へ行くほどたまるので、字の真ん中の点から始める。
            const float Fine=UiSheet.Side*1024f;
            var Center=(Places[0]+Places[2])*0.5f;
            var Middle=new Vector2(MathF.Floor(Center.X)+0.5f,MathF.Floor(Center.Y)+0.5f);
            var Read=(Uv+Across*Middle.X+Along*Middle.Y)*Fine;
            Read=new Vector2(MathF.Floor(Read.X)+0.5f,MathF.Floor(Read.Y)+0.5f)/Fine;
            (Across,Along)=(Round(Across*Fine)/Fine,Round(Along*Fine)/Fine);
            Uv=Read-Across*Middle.X-Along*Middle.Y;
        }
        if(IsStraight&&this.Edges.Count==0){
            // 点の目に乗っていない字は、中央が中に入る点までにする。
            static Vector2 Snapped(Vector2 Place)=>new(MathF.Ceiling(Place.X-0.5f),MathF.Ceiling(Place.Y-0.5f));
            this.DottedRun(Snapped(Places[0]),Snapped(Places[2]),Uv,Across,Along,Color);
            return;
        }
        this.DottedFill(Places,null,Uv,Across,Along,Color);
    }
    /// <param name="Width">0 より大きければ、内側へこの太さの縁だけを塗る。1 点より細くはしない。</param>
    private void DottedShape(Vector2[]Points,Vector4 Color,float Width){
        var Outer=this.DotsOf(Points);
        Vector2[]?Hole=null;
        if(Width>0f){
            Hole=UiPolygon.Grow(Outer,UiPolygon.OutwardsOf(Outer),-Math.Max(Width/this.Scale,1f));
            for(var Index=0;Index<Outer.Length&&Hole is not null;Index++){
                var Next=(Index+1)%Outer.Length;
                // 縁が反対側の縁と重なったら、中は残らない。
                if(Vector2.Dot(Hole[Next]-Hole[Index],Outer[Next]-Outer[Index])<=0f){Hole=null;}
            }
        }
        this.DottedFill(Outer,Hole,this.Sheet.White,Vector2.Zero,Vector2.Zero,Color);
    }
    /// <summary>塗る点の並び。<c>Last</c> の点は入らない。</summary>
    private readonly record struct DotRun(int First,int Last,int Top);
    /// <summary>中央が形の中にある点を塗る。同じ並びが続く行は、1 つの四角にまとめる。</summary>
    /// <param name="Uv">点の目の (0,0) で読む、絵の中の場所。</param>
    private void DottedFill(Vector2[]Shape,Vector2[]?Hole,Vector2 Uv,Vector2 Across,Vector2 Along,Vector4 Color){
        var Top=UiMath.Whole(MathF.Floor(Shape.Min(static Point=>Point.Y)));
        var Bottom=UiMath.Whole(MathF.Ceiling(Shape.Max(static Point=>Point.Y)));
        var Cuts=new List<float>();
        List<DotRun>Before=[],Now=[];
        void Finish(DotRun Run,int Row)=>this.DottedRun(new(Run.First,Run.Top),new(Run.Last,Row),Uv,Across,Along,Color);
        for(var Row=Top;Row<Bottom;Row++){
            Cuts.Clear();
            Now.Clear();
            Crossings(Shape,Row+0.5f,Cuts);
            if(Hole is not null){Crossings(Hole,Row+0.5f,Cuts);}
            Cuts.Sort();
            for(var Index=0;Index+1<Cuts.Count;Index+=2){
                var (Left,Right)=this.Within(Cuts[Index],Cuts[Index+1],Row+0.5f);
                // 中央が左の端の上なら塗り、右の端の上なら塗らない。
                var First=UiMath.Whole(MathF.Ceiling(Left-0.5f));
                var Last=UiMath.Whole(MathF.Ceiling(Right-0.5f));
                if(First>=Last){continue;}
                var Same=Before.FindIndex(Run=>Run.First==First&&Run.Last==Last);
                if(Same<0){Now.Add(new(First,Last,Row));}
                else{
                    Now.Add(Before[Same]);
                    Before.RemoveAt(Same);
                }
            }
            foreach(var Run in Before){Finish(Run,Row);}
            (Before,Now)=(Now,Before);
        }
        foreach(var Run in Before){Finish(Run,Bottom);}
    }
    private static void Crossings(Vector2[]Points,float Y,List<float>Into){
        for(var Index=0;Index<Points.Length;Index++){
            var (From,To)=(Points[Index],Points[(Index+1)%Points.Length]);
            if(From.Y>Y!=To.Y>Y){Into.Add(From.X+(Y-From.Y)/(To.Y-From.Y)*(To.X-From.X));}
        }
    }
    /// <summary>切り抜く辺で、行の左右を狭める。</summary>
    private (float Left,float Right)Within(float Left,float Right,float Y){
        foreach(var (From,Inward) in this.Edges){
            var Start=this.DotOf(From);
            var Rest=(Y-Start.Y)*Inward.Y;
            if(MathF.Abs(Inward.X)<1e-6f){
                if(Rest<0f){return (0f,0f);}
                continue;
            }
            var Edge=Start.X-Rest/Inward.X;
            if(Inward.X>0f){Left=Math.Max(Left,Edge);}
            else{Right=Math.Min(Right,Edge);}
        }
        return (Left,Right);
    }
    /// <summary>点の目に乗った四角を 1 つ塗る。</summary>
    private void DottedRun(Vector2 From,Vector2 To,Vector2 Uv,Vector2 Across,Vector2 Along,Vector4 Color){
        if(To.X<=From.X||To.Y<=From.Y){return;}
        Corner At(float X,float Y)=>new(this.Origin+new Vector2(X,Y)*this.Scale,Uv+Across*X+Along*Y,Color);
        var (A,B,C,D)=(At(From.X,From.Y),At(To.X,From.Y),At(To.X,To.Y),At(From.X,To.Y));
        this.Emit(in A,in B,in D);
        this.Emit(in B,in C,in D);
    }

    // ---- 字 ----

    /// <summary>見た目の 1 字。毎フレーム字体を引かずに済むように、字体ごとに覚えておく。</summary>
    /// <param name="Width">送り幅。大きさ 1 の時の長さ。</param>
    private sealed class Letterform(string Text,FontAtlas Font,FontGlyph[]Glyphs,float Width){
        internal string Text{get;}=Text;
        internal FontAtlas Font{get;}=Font;
        internal FontGlyph[]Glyphs{get;}=Glyphs;
        internal float Width{get;}=Width;
        /// <summary>まとめた絵の中の場所と、それを調べた時の <see cref="UiSheet.Version"/>。</summary>
        internal readonly UiSpot[]Spots=new UiSpot[Glyphs.Length];
        internal int Version=-1;
    }
    /// <summary>覚える文の数の上限。値が変わり続ける字で増え続けないように、超えたら最初から覚え直す。</summary>
    private const int MostKept=4096;
    private readonly Dictionary<(FontAtlas Font,string Text),Letterform[]>Forms=[];
    private Letterform[]FormsOf(FontAtlas Font,string Text){
        if(this.Forms.TryGetValue((Font,Text),out var Found)){return Found;}
        if(this.Forms.Count>=MostKept){this.Forms.Clear();}
        return this.Forms[(Font,Text)]=[.. UiText.LettersOf(Text).Select(Letter=>this.FormOf(Font,Letter))];
    }
    private Letterform FormOf(FontAtlas Font,string Text){
        if(Text[0] is '\n' or '\r'){return new(Text,Font,[],0f);}
        var Glyphs=new List<FontGlyph>(1);
        foreach(var Rune in Text.EnumerateRunes()){
            if(this.TryGlyph(Font,Rune,out var Glyph)){Glyphs.Add(Glyph);}
        }
        return new(Text,Font,[.. Glyphs],Glyphs.Sum(static Glyph=>Glyph.Advance));
    }
    /// <summary>1 字と、その置き方。</summary>
    /// <param name="Pen">字の左端と、行の高さの中央。</param>
    /// <param name="Turn">部品の座標から画素へ。1 字の傾きも入っている。</param>
    private readonly record struct Placed(Letterform Form,float Size,Vector2 Pen,float Width,Matrix3x2 Turn,UiLetterLook Look,float Opacity);
    private readonly List<Placed>Laid=[];
    private void Text(in UiDraw Draw,in Matrix3x2 Turn){
        if(Draw.FontSize<=0f||FontOf(Draw.Source) is not {}Font){return;}
        this.UseSheet();
        this.Lay(in Draw,Font,in Turn);
        var Letters=CollectionsMarshal.AsSpan(this.Laid);
        // 隣の字の箱と縁が字を隠さないように、箱、縁、字の順に描く。
        foreach(ref readonly var Item in Letters){
            if(Item.Look==UiLetterLook.Plain){continue;}
            var Side=new Vector2(Math.Max(Item.Width,Item.Size*0.5f),Item.Size)+new Vector2(Item.Size*BoxMargin*2f);
            var Color=Draw.LineColor;
            if(Item.Look==UiLetterLook.Inverted){Color=Draw.Color;}
            this.Quad(Item.Pen+new Vector2(Item.Width*0.5f,0f)-Side*0.5f,Side,Item.Turn,Faded(Color,Item.Opacity),true);
        }
        if(Draw.LineWidth>0f&&Draw.LineColor.W>0f){
            foreach(ref readonly var Item in Letters){
                if(Item.Look==UiLetterLook.Plain){this.Letter(in Item,Faded(Draw.LineColor,Item.Opacity),Draw.LineWidth);}
            }
        }
        foreach(ref readonly var Item in Letters){
            var Color=Draw.Color;
            if(Item.Look==UiLetterLook.Inverted){Color=Draw.LineColor;}
            this.Letter(in Item,Faded(Color,Item.Opacity),0f);
        }
    }
    private static Vector4 Faded(Vector4 Color,float Opacity)=>Color with{W=Color.W*Opacity};
    /// <summary>字を並べる。1 字ごとに字体や大きさを替えても、文の字体の幅の升目の中央に置くので、行の長さは変わらない。</summary>
    private void Lay(in UiDraw Draw,FontAtlas Font,in Matrix3x2 Turn){
        this.Laid.Clear();
        var LineHeight=Draw.LineHeight;
        if(LineHeight<=0f){LineHeight=Font.LineHeight*Draw.FontSize;}
        var Pen=Draw.Place+new Vector2(0f,Middle(Font,Draw.FontSize));
        var Index=0;
        foreach(var Form in this.FormsOf(Font,Draw.Text)){
            if(Form.Text[0] is '\n' or '\r'){
                if(Form.Text.Contains('\n')){Pen=new(Draw.Place.X,Pen.Y+LineHeight);}
                continue;
            }
            var Own=new UiLetter(string.Empty);
            if(Index<Draw.Letters?.Count){Own=Draw.Letters[Index];}
            Index++;
            var Used=Form;
            // 飾りの字体に無い字は、文の字体で出す。
            if(Own.Font.Length>0&&FontOf(Own.Font) is {}Other&&Form.Text.EnumerateRunes().All(Rune=>Other.TryGetGlyph(Rune.Value,out _))){Used=this.FormsOf(Other,Form.Text)[0];}
            var Cell=Form.Width*Draw.FontSize;
            var Size=Draw.FontSize*Own.Scale;
            var Width=Used.Width*Size;
            var Around=Turn;
            if(Own.Tilt!=0f){Around=UiMath.Multiply(UiMath.Around(Pen+new Vector2(Cell*0.5f,Own.Y),Own.Tilt),in Turn);}
            if(Size>0f&&Own.Opacity>0f){this.Laid.Add(new(Used,Size,Pen+new Vector2((Cell-Width)*0.5f,Own.Y),Width,Around,Own.Look,Own.Opacity));}
            Pen.X+=Cell+Draw.Spacing;
        }
    }
    /// <summary>行の上の端から、字の高さの中央まで。</summary>
    private static float Middle(FontAtlas Font,float Size)=>(Font.Ascent-(Font.Ascent-Font.Descent)*0.5f)*Size;
    private readonly HashSet<(FontAtlas Font,int CodePoint)>Missing=[];
    private bool TryGlyph(FontAtlas Font,Rune Rune,out FontGlyph Glyph){
        if(Font.TryGetGlyph(Rune.Value,out Glyph)){return true;}
        if(this.Missing.Add((Font,Rune.Value))){Report(T($"字体に「{Rune}」（U+{Rune.Value:X4}）が無い。「?」で出す。",$"The font has no \"{Rune}\" (U+{Rune.Value:X4}). Shown as \"?\".",$"La fuente no tiene «{Rune}» (U+{Rune.Value:X4}). Se muestra como «?».",$"字体中没有“{Rune}”（U+{Rune.Value:X4}）。以“?”显示。",$"글꼴에 \"{Rune}\"(U+{Rune.Value:X4})이(가) 없습니다. \"?\"로 표시합니다."));}
        return Font.TryGetGlyph(Fallback,out Glyph);
    }
    /// <param name="Line">縁の太さ。0 なら字そのもの。</param>
    private void Letter(in Placed Item,Vector4 Color,float Line){
        if(Color.W<=0f){return;}
        var Form=Item.Form;
        var Font=Form.Font;
        var Edge=0.5f;
        if(Line>0f){Edge=Math.Max(0.5f-Line/(Item.Size*Font.SpreadEm*2f),8f/256f);}
        if(Form.Version!=this.Sheet.Version&&!this.Find(Form)){
            this.IsFull=true;
            return;
        }
        var Pen=Item.Pen+new Vector2(0f,(Font.Ascent-Font.Descent)*0.5f*Item.Size);
        for(var Index=0;Index<Form.Glyphs.Length;Index++){
            ref readonly var Glyph=ref Form.Glyphs[Index];
            if(Glyph.HasQuad){
                ref readonly var Spot=ref Form.Spots[Index];
                var Size=new Vector2(Glyph.PlaneRight-Glyph.PlaneLeft,Glyph.PlaneTop-Glyph.PlaneBottom)*Item.Size;
                this.Quad(Pen+new Vector2(Glyph.PlaneLeft,-Glyph.PlaneTop)*Item.Size,Size,Item.Turn,Spot.From,Spot.To,Coded(Color,1+Spot.Channel+4*(int)MathF.Round(Edge*256f)),false,true);
            }
            Pen.X+=Glyph.Advance*Item.Size;
        }
    }
    /// <summary>1 字を、まとめた絵に入れる。入らなければ false。</summary>
    private bool Find(Letterform Form){
        for(var Index=0;Index<Form.Glyphs.Length;Index++){
            if(!Form.Glyphs[Index].HasQuad){continue;}
            if(this.Sheet.Of(Form.Font,in Form.Glyphs[Index]) is not {}Spot){return false;}
            Form.Spots[Index]=Spot;
        }
        Form.Version=this.Sheet.Version;
        return true;
    }

    // ---- 三角形 ----

    /// <summary>描き方の番号を、赤の成分の整数の所に入れる。描き方が替わっても、描く命令を分けなくて済む。</summary>
    private static Vector4 Coded(Vector4 Color,int Way)=>Color with{X=Way+Math.Clamp(Color.X,0f,1f)*0.5f+0.25f};
    private void UseSheet(){
        var Shading=RenderScreenShading.Sheet;
        if(this.IsDotted){Shading=RenderScreenShading.PixelSheet;}
        this.Use(this.Sheet.Texture,Shading);
    }
    private void Use(RenderTextureResource Texture,RenderScreenShading Shading){
        if(this.BatchList.Count>this.FirstBatch&&ReferenceEquals(this.BatchList[^1].Texture,Texture)&&this.BatchList[^1].Shading==Shading){return;}
        this.Close();
        this.BatchList.Add(new(Texture,Shading,this.VertexList.Count,0,this.Scale,this.Origin));
    }
    /// <summary>今のまとまりの頂点の数を決める。何も描いていなければ捨てる。</summary>
    private void Close(){
        if(this.BatchList.Count==this.FirstBatch){return;}
        var Last=this.BatchList[^1];
        var Count=this.VertexList.Count-Last.FirstVertex;
        if(Count>0){this.BatchList[^1]=Last with{VertexCount=Count};}
        else{this.BatchList.RemoveAt(this.BatchList.Count-1);}
    }
    private void Triangle(in Corner A,in Corner B,in Corner C){
        if(this.Edges.Count==0){
            this.Emit(in A,in B,in C);
            return;
        }
        List<Corner>Piece=[A,B,C];
        this.Cut(Piece,0);
    }
    /// <summary>切り抜く辺を 1 本ずつ当てる。境の 1 画素では、外へ向かって薄くする。</summary>
    private void Cut(List<Corner>Piece,int At){
        if(Piece.Count<3){return;}
        if(At==this.Edges.Count){
            for(var Index=1;Index+1<Piece.Count;Index++){this.Emit(Piece[0],Piece[Index],Piece[Index+1]);}
            return;
        }
        var (From,Inward)=this.Edges[At];
        float Depth(in Corner Item)=>Vector2.Dot(Item.Place-From,Inward);
        this.Cut(Keep(Piece,Item=>Depth(in Item)-0.5f),At+1);
        var Soft=Keep(Keep(Piece,Item=>Depth(in Item)+0.5f),Item=>0.5f-Depth(in Item));
        for(var Index=0;Index<Soft.Count;Index++){
            var Item=Soft[Index];
            Soft[Index]=Item with{Color=Item.Color with{W=Item.Color.W*Math.Clamp(Depth(in Item)+0.5f,0f,1f)}};
        }
        this.Cut(Soft,At+1);
    }
    /// <summary><paramref name="Inside"/> が 0 以上の側だけを残す。</summary>
    private static List<Corner>Keep(List<Corner>Piece,Func<Corner,float>Inside){
        var Result=new List<Corner>(Piece.Count+1);
        for(var Index=0;Index<Piece.Count;Index++){
            var (Now,Next)=(Piece[Index],Piece[(Index+1)%Piece.Count]);
            var (Here,There)=(Inside(Now),Inside(Next));
            if(Here>=0f){Result.Add(Now);}
            if(Here>=0f==There>=0f||Here==There){continue;}
            var Share=Here/(Here-There);
            Result.Add(new(UiMath.Lerp(Now.Place,Next.Place,Share),UiMath.Lerp(Now.Uv,Next.Uv,Share),UiMath.Lerp(Now.Color,Next.Color,Share)));
        }
        return Result;
    }
    private void Emit(in Corner A,in Corner B,in Corner C){
        if(A.Color.W<=0f&&B.Color.W<=0f&&C.Color.W<=0f){return;}
        this.VertexList.Add(new(A.Place,A.Uv,A.Color));
        this.VertexList.Add(new(B.Place,B.Uv,B.Color));
        this.VertexList.Add(new(C.Place,C.Uv,C.Color));
    }
}
