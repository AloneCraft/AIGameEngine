using System.Numerics;

namespace AIGameEngine.Studio;

/// <summary>印の色。画面に出したときの見た目の色を渡し、重ね合わせに使う線形の光に変換して持つ。</summary>
internal readonly record struct MarkColor(Vector3 Light,float Alpha){
    /// <summary>表示の最後で log2(1+光) に変換するので、その逆を掛けておくと、見た目が指定した色になる。</summary>
    internal MarkColor(uint Rgb,float Alpha=1):this(new Vector3(
        MathF.Pow(2,(Rgb>>16&255)/255f)-1,MathF.Pow(2,(Rgb>>8&255)/255f)-1,MathF.Pow(2,(Rgb&255)/255f)-1),Alpha){}
    internal MarkColor Fade(float Part)=>this with{Alpha=this.Alpha*Part};
}

/// <summary>
/// 3D 画面に重ねる線と面の一覧。1 コマごとに作り直す。
/// 位置はカメラからの相対座標で画素に変換し、太さは画面の上で一定に保つ。奥行きも渡し、物に隠れた部分をシェーダーで暗くする。
/// </summary>
internal sealed class SceneMarks{
    /// <summary>画面の上の位置 2、奥行きの逆数、線の横の位置、線の半分の太さ、両端までの長さ 2、色 4。</summary>
    internal const int Stride=11;
    private const float Near=.08f;
    private static readonly MarkColor Rim=new(0x0B0A0F,.6f);

    private readonly record struct Spot(Vector2 At,float Depth,float Half);
    private readonly List<float> Vertices=[];
    private readonly List<Spot> Run=[];
    private Vector3 Eye,Right,Up,Forward;
    private ViewLens Lens=ViewLens.Usual;

    /// <summary>表示の大きさ（画素）と、文字の大きさの単位 1 当たりの画素数。</summary>
    internal Vector2 Size{get;private set;}
    internal float Scale{get;private set;}=1;
    internal int Count=>this.Vertices.Count/Stride;
    internal ReadOnlySpan<float> Data=>System.Runtime.InteropServices.CollectionsMarshal.AsSpan(this.Vertices);
    /// <summary>専用深度バッファと 3D シェーディングで描画するギズモの頂点。</summary>
    internal SceneGizmo3D Gizmo3D{get;}=new();

    /// <summary>面を通る光の道具と軸。呼び出し側が毎コマ決める。</summary>
    internal string CueMode{get;set;}="Position";
    internal Vector3[] CueAxes{get;}=[Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ];
    /// <summary>面を通る光の進み。動きを止めている間は null。</summary>
    internal (int Axis,float Part)? Cue{get;private set;}

    internal void Begin(Vector3 Eye,(Vector3 Right,Vector3 Up,Vector3 Forward) View,ViewLens Lens,Vector2 Size,float Scale,double? CueTurn){
        this.Vertices.Clear();
        this.Gizmo3D.Clear();
        this.Eye=Eye;
        this.Lens=Lens;
        (this.Right,this.Up,this.Forward)=View;
        this.Size=Size;
        this.Scale=Scale;
        this.CueTurn=CueTurn;
        this.Cue=null;
    }
    private double? CueTurn;
    /// <summary>道具と軸が決まった後に、光の進みを求める。移動と回転は R・U・F の順、拡縮は広がって集まる。</summary>
    internal void SetCue(string Mode,Func<int,Vector3> Axes){
        this.CueMode=Mode;
        for(var Index=0;Index<3;Index++){this.CueAxes[Index]=Axes(Index);}
        if(this.CueTurn is not {} Turn){return;}
        if(Mode=="Scale"){
            this.Cue=(-1,(float)UiMotion.Wave(Turn,1));
            return;
        }
        var Axis=Math.Min(2,(int)(Turn*3));
        var Part=Turn*3-Axis;
        this.Cue=(Axis,(float)(Part*Part*(3-2*Part)));
    }

    internal float DepthOf(Vector3 World)=>Vector3.Dot(World-this.Eye,this.Forward);
    /// <summary>世界の点を画面の画素へ移す。カメラの後ろなら null。</summary>
    internal Vector2? Project(Vector3 World){
        var Offset=World-this.Eye;
        var Depth=Vector3.Dot(Offset,this.Forward);
        if(!(Depth>Near)){return null;}
        var PerMetre=this.Size.Y/this.Lens.SpanAt(Depth);
        return new(this.Size.X*.5f+Vector3.Dot(Offset,this.Right)*PerMetre,this.Size.Y*.5f-Vector3.Dot(Offset,this.Up)*PerMetre);
    }

    // ---- 線 ----

    /// <summary>太さが一定の線。つなぎ目を 1 本の帯にするので、半透明でも濃くならない。</summary>
    internal void Line(IEnumerable<Vector3> Points,float Width,MarkColor Color,bool Rimmed=false){
        this.Run.Clear();
        foreach(var Point in Points){
            if(this.Project(Point) is not {} At){
                this.Flush(Color,Rimmed);
                continue;
            }
            this.Run.Add(new(At,this.DepthOf(Point),Width*.5f*this.Scale));
        }
        this.Flush(Color,Rimmed);
    }
    internal void Line(Vector3 A,Vector3 B,float Width,MarkColor Color,bool Rimmed=false)=>this.Line([A,B],Width,Color,Rimmed);
    /// <summary>太さが端で変わる線。先を 0 にすると矢じりになる。</summary>
    internal void Taper(Vector3 A,Vector3 B,float FromWidth,float ToWidth,MarkColor Color,bool Rimmed=false){
        if(this.Project(A) is {} P&&this.Project(B) is {} Q){
            this.Run.Clear();
            this.Run.Add(new(P,this.DepthOf(A),FromWidth*.5f*this.Scale));
            this.Run.Add(new(Q,this.DepthOf(B),ToWidth*.5f*this.Scale));
            this.Flush(Color,Rimmed);
        }
    }
    /// <summary>画面の画素で場所を決める線。物に隠れない。</summary>
    internal void Flat(IEnumerable<Vector2> Points,float Width,MarkColor Color,float? ToWidth=null,bool Rimmed=false){
        this.Run.Clear();
        foreach(var Point in Points){this.Run.Add(new(Point,0,Width*.5f*this.Scale));}
        if(ToWidth is {} End&&this.Run.Count>0){this.Run[^1]=this.Run[^1] with{Half=End*.5f*this.Scale};}
        this.Flush(Color,Rimmed);
    }

    private void Flush(MarkColor Color,bool Rimmed){
        if(this.Run.Count>=2){
            if(Rimmed){this.Strip(1.5f*this.Scale,Rim.Fade(Color.Alpha));}
            this.Strip(0,Color);
        }
        this.Run.Clear();
    }
    private void Strip(float Grow,MarkColor Color){
        var Total=0f;
        for(var Index=1;Index<this.Run.Count;Index++){Total+=Vector2.Distance(this.Run[Index-1].At,this.Run[Index].At);}
        if(!(Total>.01f)){return;}
        var Along=0f;
        (Vector2 At,float Depth,float Half,float Along,Vector2 Side) Before=default;
        for(var Index=0;Index<this.Run.Count;Index++){
            var Spot=this.Run[Index];
            var Into=Heading(Index-1,Index);
            var Out=Heading(Index,Index+1);
            if(Into==default){Into=Out;}
            if(Out==default){Out=Into;}
            var Middle=Into+Out;
            Middle=Middle.LengthSquared()<1e-4f?Into:Vector2.Normalize(Middle);
            // 折れ目でも太さが変わらないように、曲がりの分だけ外へ広げる。
            var Side=new Vector2(-Middle.Y,Middle.X)/MathF.Max(.5f,Vector2.Dot(Middle,Into));
            if(Index>0){Along+=Vector2.Distance(this.Run[Index-1].At,Spot.At);}
            var Half=Spot.Half+Grow;
            var At=Spot.At;
            var Ahead=Along;
            // 両端は、縁をなめらかにする分だけ延ばす。
            if(Index==0){At-=Out*(Grow+1);Ahead-=Grow+1;}
            if(Index==this.Run.Count-1){At+=Into*(Grow+1);Ahead+=Grow+1;}
            var Now=(At,Spot.Depth,Half,Ahead,Side);
            if(Index>0){
                Put(Before,-1);Put(Before,1);Put(Now,1);
                Put(Before,-1);Put(Now,1);Put(Now,-1);
            }
            Before=Now;
        }
        Vector2 Heading(int From,int To){
            if(From<0||To>=this.Run.Count){return default;}
            var Step=this.Run[To].At-this.Run[From].At;
            return Step.LengthSquared()<1e-8f?default:Vector2.Normalize(Step);
        }
        void Put((Vector2 At,float Depth,float Half,float Along,Vector2 Side) Spot,int Sign)=>
            this.Add(Spot.At+Spot.Side*(Sign*(Spot.Half+1)),Spot.Depth,Sign*(Spot.Half+1),Spot.Half,Spot.Along+Grow,Total-Spot.Along+Grow,Color);
    }

    // ---- 面 ----

    /// <summary>中心と縁の点で作る扇。</summary>
    internal void Fan(Vector3 Center,IReadOnlyList<Vector3> Rim,MarkColor Color){
        if(this.Project(Center) is not {} Middle){return;}
        for(var Index=1;Index<Rim.Count;Index++){
            if(this.Project(Rim[Index-1]) is not {} A||this.Project(Rim[Index]) is not {} B){continue;}
            this.Add(Middle,this.DepthOf(Center),0,1e4f,1e4f,1e4f,Color);
            this.Add(A,this.DepthOf(Rim[Index-1]),0,1e4f,1e4f,1e4f,Color);
            this.Add(B,this.DepthOf(Rim[Index]),0,1e4f,1e4f,1e4f,Color);
        }
    }

    private void Add(Vector2 At,float Depth,float Across,float Half,float Along,float Remain,MarkColor Color){
        this.Vertices.Add(At.X/this.Size.X*2-1);
        this.Vertices.Add(1-At.Y/this.Size.Y*2);
        // 画面の上では、奥行きの逆数がまっすぐに変わる。0 は、いつも手前に出す印。
        this.Vertices.Add(Depth>0?1/Depth:0);
        this.Vertices.Add(Across);
        this.Vertices.Add(Half);
        this.Vertices.Add(Along);
        this.Vertices.Add(Remain);
        this.Vertices.Add(Color.Light.X);
        this.Vertices.Add(Color.Light.Y);
        this.Vertices.Add(Color.Light.Z);
        this.Vertices.Add(Color.Alpha);
    }
}
