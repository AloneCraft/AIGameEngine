namespace AIGameEngine.GiReference;

/// <summary>透視のカメラ。<paramref name="FovY"/> は縦の画角（ラジアン）。</summary>
internal readonly struct Camera(Vector Position,Matrix Axes,double FovY){
    private readonly Vector Origin=Position;
    private readonly Matrix Axes=Axes;
    private readonly double HalfHeight=Tangent(FovY/2);

    /// <summary><paramref name="X"/> と <paramref name="Y"/> は、画面の左上を (0, 0)、右下を (1, 1) とした場所。</summary>
    internal Ray Through(double X,double Y,double Aspect){
        var Direction=this.Axes*new Vector((2*X-1)*this.HalfHeight*Aspect,(1-2*Y)*this.HalfHeight,1);
        return new(this.Origin,Direction.Normalized);
    }

    private static double Tangent(double Radians){
        var (Sin,Cos)=Precise.SinCosTurns(Radians/(2*Math.PI));
        return Sin/Cos;
    }
}

/// <summary>
/// 経路追跡の入力。位置はすべて、カメラを原点とした相対の位置にしておく。
/// <paramref name="Sky"/> は、何にも当たらない光線が受け取る輝度（nit）。どの向きも同じ明るさの空だけを扱う。
/// </summary>
internal sealed class Scene{
    /// <summary>これ以下の数なら、毎回すべての光を調べる。</summary>
    private const int AllLights=4;
    private readonly Shape[] Shapes;
    private readonly GlowingShape?[] Glowing;
    private readonly int[] GlowingIndex;
    private readonly BoundsTree Tree;
    internal readonly Light[] Lights;
    internal readonly (PanelLight Light,int Index)[] Panels;
    internal readonly Vector Sky;

    internal Scene(IEnumerable<Shape> Shapes,IEnumerable<Light>? Lights=null,Vector Sky=default){
        this.Shapes=[..Shapes];
        this.Sky=Sky;
        var All=new List<Light>(Lights??[]);
        this.Glowing=new GlowingShape?[this.Shapes.Length];
        this.GlowingIndex=new int[this.Shapes.Length];
        for(var I=0;I<this.Shapes.Length;I++){
            if(this.Shapes[I].Material.Emission.IsZero){continue;}
            this.GlowingIndex[I]=All.Count;
            this.Glowing[I]=new(this.Shapes[I]);
            All.Add(this.Glowing[I]!);
        }
        this.Lights=[..All];
        this.Panels=[..this.Lights.Select(static (Light,Index)=>(Light as PanelLight,Index)).Where(static Item=>Item.Item1 is not null).Select(static Item=>(Item.Item1!,Item.Index))];
        this.Tree=new(this.Shapes);
    }

    internal bool TestsAllLights=>this.Lights.Length<=AllLights;

    /// <summary>1 つだけ光を調べるときに、その光を選ぶ確率。</summary>
    internal double Chance(int Index,Vector Position){
        if(this.TestsAllLights){return 1;}
        double Total=0;
        foreach(var Light in this.Lights){Total+=Light.Weight(Position);}
        if(Total<=0){return 0;}
        return this.Lights[Index].Weight(Position)/Total;
    }

    internal bool Hit(in Ray Ray,out double Distance,out Shape? Shape,out Surface Surface,out int Index,out int Part){
        Distance=double.PositiveInfinity;
        Part=0;
        Index=this.Tree.Nearest(Ray,ref Distance,ref Part);
        if(Index<0){
            Shape=null;
            Surface=default;
            return false;
        }
        Shape=this.Shapes[Index];
        Surface=Shape.At(Ray,Distance,Part);
        return true;
    }

    /// <summary>
    /// 光線が当たった形が光るとき、同じ向きを「光を選ぶ方法」で選ぶ確率の密度。二つの方法の結果を混ぜる重みに使う。
    /// </summary>
    internal double LightDensity(int Index,Vector From,Vector Direction,double Distance,Vector Normal,int Part){
        if(this.Glowing[Index] is not { } Glow){return 0;}
        return Glow.Density(From,Direction,Distance,Normal,Part)*this.Chance(this.GlowingIndex[Index],From);
    }

    internal bool Blocked(in Ray Ray,double Distance)=>this.Tree.Any(Ray,Distance);
}

/// <summary>形を箱でまとめた木。光線が通らない箱の中を調べずに済ませる。</summary>
internal sealed class BoundsTree{
    private const int LeafSize=2;
    private readonly record struct Node(Vector Low,Vector High,int First,int Count,int Right);
    private readonly Shape[] Shapes;
    private readonly int[] Order;
    private readonly List<Node> Building=[];
    private readonly Node[] Nodes;

    internal BoundsTree(Shape[] Shapes){
        this.Shapes=Shapes;
        this.Order=[..Enumerable.Range(0,Shapes.Length)];
        if(Shapes.Length>0){this.Build(0,Shapes.Length);}
        this.Nodes=[..this.Building];
    }

    private int Build(int First,int Count){
        var Low=Vector.Gray(double.PositiveInfinity);
        var High=-Low;
        foreach(var Index in this.Order.AsSpan(First,Count)){
            var Bounds=this.Shapes[Index].Bounds;
            Low=Vector.Min(Low,Bounds.Low);
            High=Vector.Max(High,Bounds.High);
        }
        // 丸めの誤差で、ふちに触れる光線を落とさない。
        var Margin=Vector.Gray(1e-9*(1+Math.Max(Low.LargestMagnitude,High.LargestMagnitude)));
        var Place=this.Building.Count;
        this.Building.Add(new(Low-Margin,High+Margin,First,Count,0));
        if(Count<=LeafSize){return Place;}
        var Best=double.PositiveInfinity;
        int BestAxis=0,BestCount=Count/2;
        for(var Axis=0;Axis<3;Axis++){
            this.Sort(First,Count,Axis);
            var Costs=new double[Count];
            for(var Side=0;Side<2;Side++){
                var (L,H)=(Vector.Gray(double.PositiveInfinity),Vector.Gray(double.NegativeInfinity));
                for(var I=0;I<Count-1;I++){
                    var At=I;
                    if(Side==1){At=Count-1-I;}
                    var Bounds=this.Shapes[this.Order[First+At]].Bounds;
                    (L,H)=(Vector.Min(L,Bounds.Low),Vector.Max(H,Bounds.High));
                    var S=H-L;
                    var Split=At+1;
                    if(Side==1){Split=At;}
                    Costs[Split]+=(I+1)*(S.X*S.Y+S.Y*S.Z+S.Z*S.X);
                }
            }
            for(var Split=1;Split<Count;Split++){
                if(Costs[Split]<Best){(Best,BestAxis,BestCount)=(Costs[Split],Axis,Split);}
            }
        }
        this.Sort(First,Count,BestAxis);
        this.Build(First,BestCount);
        var Right=this.Build(First+BestCount,Count-BestCount);
        this.Building[Place]=this.Building[Place] with{Count=0,Right=Right};
        return Place;
    }

    private void Sort(int First,int Count,int Axis){
        double Key(int Index){
            var (Low,High)=this.Shapes[Index].Bounds;
            var Middle=Low+High;
            switch(Axis){
                case 0:return Middle.X;
                case 1:return Middle.Y;
                default:return Middle.Z;
            }
        }
        // 同じ値のときに順番が変わらないよう、番号でも並べる。
        this.Order.AsSpan(First,Count).Sort((A,B)=>(Key(A),A).CompareTo((Key(B),B)));
    }

    private static bool Enters(in Node Node,Vector Origin,Vector Inverse,double Nearest){
        var A=(Node.Low-Origin)*Inverse;
        var B=(Node.High-Origin)*Inverse;
        var Enter=Math.Max(Math.Max(Math.Min(A.X,B.X),Math.Min(A.Y,B.Y)),Math.Max(Math.Min(A.Z,B.Z),0));
        var Leave=Math.Min(Math.Min(Math.Max(A.X,B.X),Math.Max(A.Y,B.Y)),Math.Min(Math.Max(A.Z,B.Z),Nearest));
        return Enter<=Leave;
    }

    private static Vector Inverse(Vector Value)=>new(1/Value.X,1/Value.Y,1/Value.Z);

    internal int Nearest(in Ray Ray,ref double Distance,ref int Part)=>this.Walk(Ray,ref Distance,ref Part,false);

    internal bool Any(in Ray Ray,double Distance){
        var Part=0;
        return this.Walk(Ray,ref Distance,ref Part,true)>=0;
    }

    private int Walk(in Ray Ray,ref double Distance,ref int Part,bool First){
        var Found=-1;
        if(this.Nodes.Length==0){return Found;}
        var Inverse=BoundsTree.Inverse(Ray.Direction);
        Span<int> Waiting=stackalloc int[64];
        var Depth=1;
        Waiting[0]=0;
        while(Depth>0){
            var Place=Waiting[--Depth];
            ref readonly var Node=ref this.Nodes[Place];
            if(!Enters(Node,Ray.Origin,Inverse,Distance)){continue;}
            if(Node.Count==0){
                if(Depth+2>Waiting.Length){throw new InvalidOperationException("形の木が深すぎます。");}
                Waiting[Depth++]=Node.Right;
                Waiting[Depth++]=Place+1;
                continue;
            }
            for(var I=Node.First;I<Node.First+Node.Count;I++){
                var Index=this.Order[I];
                if(!this.Shapes[Index].Intersect(Ray,ref Distance,ref Part)){continue;}
                Found=Index;
                if(First){return Found;}
            }
        }
        return Found;
    }
}
