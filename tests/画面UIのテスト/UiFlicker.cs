using System.Numerics;
using CSharpGameEngine.Ui;
namespace CSharpGameEngine.Tests;
/// <summary>
/// 画面を粗い升目に分け、面の明るさの点滅を数える。数え方は WCAG 2.3.1：明るさが 1 割以上、上がって下がる（か、その逆の）組を 1 回とする。
/// 字は細かく、広い範囲の明るさを変えないので数えない。何も描いていない所は、中くらいの灰色とみなす。
/// </summary>
internal sealed class UiFlicker{
    private const int Columns=48,Rows=27,FramesPerSecond=60,MostFlashes=3;
    private const float Enough=0.1f,Bright=0.8f;
    /// <summary>升ごとの、向きが替わる直前の明るさと、今の向き、替わったフレーム。</summary>
    private readonly (float Edge,int Direction)[]Cells=new (float Edge,int Direction)[Columns*Rows];
    private readonly List<int>[]Turns=[.. Enumerable.Range(0,Columns*Rows).Select(static _=>new List<int>())];
    private int Frame;
    /// <summary>1 秒に 3 回を超えて点滅した升の、一番多い割合。</summary>
    internal float WorstShare { get;private set; }

    internal void Add(IReadOnlyList<UiDraw>Draws){
        var Step=UiShapeSamples.Wide/new Vector2(Columns,Rows);
        var Fast=0;
        for(var Index=0;Index<this.Cells.Length;Index++){
            var Point=(new Vector2(Index%Columns,Index/Columns)+new Vector2(0.5f))*Step;
            this.Look(Index,LightAt(Draws,Point));
            // 上がって下がるまでで 1 回。
            var Recent=this.Turns[Index].Count(At=>this.Frame-At<FramesPerSecond);
            if(Recent/2>MostFlashes){ Fast++; }
        }
        this.WorstShare=Math.Max(this.WorstShare,(float)Fast/this.Cells.Length);
        this.Frame++;
    }
    private void Look(int Index,float Light){
        ref var Cell=ref this.Cells[Index];
        if(this.Frame==0){
            Cell=(Light,0);
            return;
        }
        var Change=Light-Cell.Edge;
        // 同じ向きに進んでいる間は、端を延ばす。
        if(Cell.Direction!=0&&MathF.Sign(Change)==Cell.Direction){
            Cell.Edge=Light;
            return;
        }
        if(MathF.Abs(Change)<Enough||Math.Min(Light,Cell.Edge)>=Bright){ return; }
        Cell=(Light,MathF.Sign(Change));
        this.Turns[Index].Add(this.Frame);
    }
    private static float LightAt(IReadOnlyList<UiDraw>Draws,Vector2 Point){
        var Color=new Vector3(0.5f);
        foreach(var Draw in Draws){
            if(Draw.Kind==UiDrawKind.Text||(Draw.Points is not null&&Draw.LineWidth>0f)||!Holds(Draw,Point)){ continue; }
            Color=Vector3.Lerp(Color,new(Draw.Color.X,Draw.Color.Y,Draw.Color.Z),Draw.Color.W);
        }
        static float Linear(float Value)=>MathF.Pow(Value,2.2f);
        return 0.2126f*Linear(Color.X)+0.7152f*Linear(Color.Y)+0.0722f*Linear(Color.Z);
    }
    private static bool Holds(in UiDraw Draw,Vector2 Point){
        if(Draw.Clips is { }Clips&&!Clips.All(Clip=>IsInside(Clip,Point))){ return false; }
        if(Draw.Turn is { }Turn){
            if(!Matrix3x2.Invert(Turn,out var Back)){ return false; }
            Point=Vector2.Transform(Point,Back);
        }
        if(Draw.Points is { }Points){ return IsInside(Points,Point); }
        var Local=Point-Draw.Place;
        return Local.X>=0f&&Local.Y>=0f&&Local.X<Draw.Size.X&&Local.Y<Draw.Size.Y;
    }
    /// <summary>点から右へ引いた線が、辺を横切る数の奇数と偶数で決める。</summary>
    private static bool IsInside(Vector2[]Points,Vector2 Point){
        var Result=false;
        for(var (Index,Before)=(0,Points.Length-1);Index<Points.Length;Before=Index++){
            var (From,To)=(Points[Before],Points[Index]);
            if((From.Y>Point.Y)!=(To.Y>Point.Y)&&Point.X<(To.X-From.X)*(Point.Y-From.Y)/(To.Y-From.Y)+From.X){ Result=!Result; }
        }
        return Result;
    }
}
