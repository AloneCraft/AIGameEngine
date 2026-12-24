using System.Numerics;
using CSharpGameEngine.Effects;
using CSharpGameEngine.Recipes;
using CSharpGameEngine.Runtime.Windows;

namespace EffectRecipeProbe.Recipes;

/// <summary>左の端をさおに留めた旗。点と点を糸でつなぎ、風で動かす。</summary>
public sealed class Flag:IMotionRecipe {
    public float Width=1.5f;
    public float Height=1f;
    public int Columns=30;
    public int Rows=20;
    /// <summary>風の速さ（m/s）。</summary>
    public float Wind=6f;
    /// <summary>糸の長さをそろえる回数。</summary>
    public int Rounds=12;
    private Vector3[]Last=[];
    private Vector3[]Rest=[];
    private Vector3 Offset;

    public void Start(ProceduralShape Shape,ref EffectRandom Random){
        this.Offset=Random.InBox()*100f;
        for(var Row=0;Row<=this.Rows;Row++){
            for(var Column=0;Column<=this.Columns;Column++){
                var Uv=new Vector2(Column/(float)this.Columns,1f-Row/(float)this.Rows);
                Shape.Point(new(Uv.X*this.Width,(1f-Uv.Y)*this.Height,0f),-Vector3.UnitZ,Vector3.UnitX,Uv);
            }
        }
        for(var Row=0;Row<this.Rows;Row++){
            for(var Column=0;Column<this.Columns;Column++){
                var First=this.Of(Row,Column);
                Shape.Triangle(First,First+1,First+this.Columns+2,-Vector3.UnitZ);
                Shape.Triangle(First,First+this.Columns+2,First+this.Columns+1,-Vector3.UnitZ);
            }
        }
    }
    private int Of(int Row,int Column)=>Row*(this.Columns+1)+Column;
    public void Step(Span<Vector3>Points,float Time,float Step,ref EffectRandom Random){
        if(this.Rest.Length==0){
            this.Rest=Points.ToArray();
            this.Last=Points.ToArray();
        }
        for(var Point=0;Point<Points.Length;Point++){
            var Now=Points[Point];
            var Gust=new Vector3(this.Wind,0f,0f)+new Vector3(0f,0.4f,1f)*(this.Wind*0.7f*ShapeNoise.Rough(Now*1.2f+this.Offset-new Vector3(Time*this.Wind*0.5f,0f,0f),2));
            var Speed=(Now-this.Last[Point])/Step;
            Points[Point]=Now+(Now-this.Last[Point])*0.995f+((Gust-Speed)*2.5f-Vector3.UnitY*9.8f)*(Step*Step);
            this.Last[Point]=Now;
        }
        for(var Round=0;Round<this.Rounds;Round++){
            for(var Row=0;Row<=this.Rows;Row++){
                for(var Column=0;Column<=this.Columns;Column++){
                    var Point=this.Of(Row,Column);
                    if(Column<this.Columns){ this.Tie(Points,Point,Point+1); }
                    if(Row<this.Rows){ this.Tie(Points,Point,Point+this.Columns+1); }
                }
                Points[this.Of(Row,0)]=this.Rest[this.Of(Row,0)];
            }
        }
    }
    private void Tie(Span<Vector3>Points,int First,int Second){
        var Between=Points[Second]-Points[First];
        var Length=Between.Length();
        if(Length<1e-6f){ return; }
        var Move=Between*(0.5f*(1f-Vector3.Distance(this.Rest[First],this.Rest[Second])/Length));
        Points[First]+=Move;
        Points[Second]-=Move;
    }
}
