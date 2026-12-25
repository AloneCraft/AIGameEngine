public struct Frame {
    public float Step;
    public uint Seed;
    public float Gravity;
    public float Drag;
    public float Turbulence;
}
/// <summary>種と番号だけから決まる乱数。</summary>
public struct Dice(uint Seed) {
    private uint State=Seed*747796405u+2891336453u;
    public uint Next(){
        this.State=this.State*747796405u+2891336453u;
        var Word=((this.State>>(int)((this.State>>28)+4u))^this.State)*277803737u;
        return (Word>>22)^Word;
    }
    public float Unit()=>(this.Next()>>8)/16777216f;
    public float Range(float Low,float High)=>Low+(High-Low)*this.Unit();
}
[EffectCells(32*32*32)]
public struct Mass { public int Amount; public uint Count; }

/// <summary>噴き出して落ち、床ではね返る火花。生まれ直しも自分で行う。</summary>
[Effect(Capacity=4096)]
public struct Sparks {
    private const int Side=32;
    private const int Whole=1<<16;
    public struct Spark {
        public Vector3 Position;
        public float Age;
        public Vector3 Velocity;
        public float Life;
        public uint Id;
        public Vector4 Trail;
        public float Shade;
    }
    public readonly struct Sprite(Vector3 Position,float Size,Vector3 Color) {
        public readonly Vector3 Position=Position;
        public readonly float Size=Size;
        public readonly Vector3 Color=Color;
    }

    public static void Renew(ref Spark Spark,in Frame Frame,uint Index){
        Spark.Age+=Frame.Step;
        if(Spark.Age<Spark.Life){ return; }
        Spark.Id++;
        var Dice=new Dice((Index*2654435769u)^(Spark.Id*40503u)^Frame.Seed);
        var Around=Dice.Range(0f,MathF.PI*2f);
        var Wide=MathF.Sqrt(Dice.Unit())*0.4f;
        Spark.Position=new(0f,0.2f,0f);
        Spark.Velocity=new Vector3(MathF.Cos(Around)*Wide,1f,MathF.Sin(Around)*Wide)*Dice.Range(4f,6f);
        Spark.Life=Dice.Range(0.5f,1.5f);
        Spark.Age=0f;
    }
    public static void Forces(ref Spark Spark,in Frame Frame){
        var Air=Noise(Spark.Position*0.7f)*Frame.Turbulence;
        Spark.Velocity.Y-=Frame.Gravity*Frame.Step;
        Spark.Velocity=Air+(Spark.Velocity-Air)*(1f/(1f+Frame.Drag*Frame.Step));
    }
    public static void Move(ref Spark Spark,in Frame Frame){
        Spark.Position+=Spark.Velocity*Frame.Step;
        Spark.Trail=new(Spark.Position,Spark.Age);
        if(Spark.Position.Y<0f){
            Spark.Position.Y=-Spark.Position.Y;
            Spark.Velocity*=new Vector3(0.8f,-0.4f,0.8f);
        }
    }
    /// <summary>重さを、まわりの 8 つの目に分けて足す。分けた物の合計は、必ず元と同じになる。</summary>
    public static void Deposit(in Spark Spark,ref EffectGrid<Mass>Grid){
        var At=Spark.Position*4f+new Vector3(16f,1f,16f);
        int X=Cell(At.X),Y=Cell(At.Y),Z=Cell(At.Z);
        var Part=Vector3.Clamp(At-new Vector3(X,Y,Z),Vector3.Zero,Vector3.One);
        var Left=Whole;
        for(var Corner=0;Corner<8;Corner++){
            int I=Corner&1,J=Corner>>1&1,K=Corner>>2;
            var Share=(int)(Weight(Part.X,I)*Weight(Part.Y,J)*Weight(Part.Z,K)*Whole);
            if(Corner==7){ Share=Left; }
            Left-=Share;
            Grid.Add(X+I+Side*(Y+J+Side*(Z+K)),new Mass{ Amount=Share,Count=1u });
        }
    }
    /// <summary>混んでいる所ほど暗くする。全部の粒が足し終わってから読む。</summary>
    public static void Crowd(ref Spark Spark,in EffectGrid<Mass>Grid){
        var At=Spark.Position*4f+new Vector3(16f,1f,16f);
        var Here=Grid[Cell(At.X)+Side*(Cell(At.Y)+Side*Cell(At.Z))];
        Spark.Shade=1f/(1f+Here.Amount/(float)Whole);
    }
    public static Sprite Draw(in Spark Spark){
        var Rate=Math.Clamp(Spark.Age/Spark.Life,0f,1f);
        return new(Spark.Position,0.03f*(1f-Rate),Vector3.Lerp(new(1f,0.6f,0.2f),new(1f,0.1f,0f),Rate)*Spark.Shade);
    }

    private static float Weight(float Part,int Far)=>Far==0?1f-Part:Part;
    private static int Cell(float At)=>Math.Clamp((int)MathF.Floor(At),0,Side-2);
    private static Vector3 Lattice(int X,int Y,int Z){
        var Dice=new Dice(((uint)X*73856093u)^((uint)Y*19349663u)^((uint)Z*83492791u));
        return new(Dice.Range(-1f,1f),Dice.Range(-1f,1f),Dice.Range(-1f,1f));
    }
    private static Vector3 Noise(Vector3 At){
        var Base=new Vector3(MathF.Floor(At.X),MathF.Floor(At.Y),MathF.Floor(At.Z));
        var Part=At-Base;
        Part=Part*Part*(new Vector3(3f)-2f*Part);
        var Sum=Vector3.Zero;
        for(var Corner=0;Corner<8;Corner++){
            int I=Corner&1,J=Corner>>1&1,K=Corner>>2;
            Sum+=Lattice((int)Base.X+I,(int)Base.Y+J,(int)Base.Z+K)*(Weight(Part.X,I)*Weight(Part.Y,J)*Weight(Part.Z,K));
        }
        return Sum;
    }
}
