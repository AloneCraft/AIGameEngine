public enum Mood:uint { Calm,Angry=5 }
public struct Counter {
    public int Value;
    public int Take(){
        this.Value++;
        return this.Value;
    }
    public readonly int Doubled=>this.Value*2;
    public readonly int Plus(int Other)=>this.Value+Other;
}
public struct Pair {
    public Counter Left;
    public Counter Right;
    public bool Flag;
}
public struct Box(int Size) {
    public int Size=Size;
    public int Extra=7;
    public Box(int Size,int Extra):this(Size){ this.Extra+=Extra; }
    public static Box operator+(Box Left,Box Right)=>new(Left.Size+Right.Size,Left.Extra);
    public int Area { get; private set; }
    public void Fill()=>this.Area=this.Size*this.Size;
    public int Grow(){
        this.Area+=3;
        return this.Area;
    }
}
public struct Setting {
    public Counter Start;
    public Vector2 Scale;
    public bool On;
    public Mood Mood;
}

/// <summary>文の順番、写し、参照の決まりを 1 つずつ試す。答えは全部整数なので、完全に一致する。</summary>
[Effect]
public struct Statements {
    public struct Row {
        public int Input;
        public int Order,Compound,Chosen,Skipped,Joined;
        public int Copied,ByValue,OutVariable,PartReference,Nested,Built,Chained,Operator;
        public int Loop,Down,Broken,Inner,Uneven;
        public int Early,Assigned,PostPre,Property,Held,Named,Optional;
        public int Constant,Uniform,Words,Unused;
        public Vector3 Corner;
        public Pair Pair;
        public Mood Mood;
        public bool Kept;
    }

    public static void Order(ref Row Row){
        Counter Count=default;
        Count.Value=Row.Input&7;
        // 引数は左から順に計算する
        Row.Order=Three(Count.Take(),Count.Take()*10,Count.Take()*100);
        // 左の値は、右の呼び出しが書き換える前に読む
        Row.Compound=Count.Value;
        Row.Compound+=Count.Value*1000+Count.Take()+Count.Value;
        var Sum=Row.Input;
        Sum+=Raise(ref Sum);
        Row.Compound^=Sum;
    }
    public static void Branches(ref Row Row){
        Counter Count=default;
        // 選ばれない側は、書き換えも行わない
        var Chosen=Row.Input>0?Count.Take():Count.Take()+Count.Take();
        Row.Chosen=Chosen*10+Count.Value;
        Count=default;
        var Both=Row.Input>3&&Count.Take()>0;
        var Either=Row.Input>3||Count.Take()>5;
        Row.Skipped=Count.Value*4+(Both?2:0)+(Either?1:0);
        // 短絡しない演算は、両方を計算する
        Count=default;
        var All=Row.Input>3&Count.Take()>0|Count.Take()==9;
        Row.Joined=Count.Value*2+(All^Row.Input>10?1:0);
    }
    public static void Copies(ref Row Row,in Setting Setting){
        // in の値のメソッドは、写しに書く
        Row.Copied=Setting.Start.Take()*100+Setting.Start.Take()*10+Setting.Start.Value;
        var Box=new Counter{ Value=Row.Input };
        Row.ByValue=Spend(Box)*3+Box.Value;
        Row.OutVariable=Split(Row.Input,out var Low)*1000+Low;
        Split(Row.Input,out _);
        Raise(ref Row.PartReference);
        Raise(ref Row.PartReference);
        Row.Pair.Left.Value=Row.Input;
        Row.Pair.Flag=Row.Pair.Left.Take()>Row.Pair.Right.Take();
        Row.Nested=Row.Pair.Left.Value*10+Row.Pair.Right.Value;
        Lift(ref Row.Corner.Y);
        Lift(ref Row.Corner.Y);
    }
    public static void Making(ref Row Row){
        var Box=new Box(Row.Input,2);
        Row.Built=Box.Size*100+Box.Extra;
        Row.Chained=new Pair{ Left={ Value=3 },Right=new(){ Value=Row.Input } }.Right.Value;
        Row.Operator=(Box+new Box(5)).Size;
        Box.Fill();
        Row.Property=Box.Area+new Counter{ Value=4 }.Doubled+Box.Size.CompareWith(3);
        // プロパティは値を写して渡すので、後の引数が書き換えても変わらない
        Row.Held=Joined(Box.Area,Box.Grow());
    }
    public static void Loops(ref Row Row){
        for(var Index=0;Index<10;Index++){
            if(Index==Row.Input){ continue; }
            Row.Loop+=Index*Index;
        }
        for(var Index=9u;Index>=2u;Index-=3u){ Row.Down=Row.Down*10+(int)Index; }
        for(var Index=0;Index<100;Index+=7){
            Row.Broken=Index;
            if(Index>Row.Input*3){ break; }
        }
        for(var I=0;I<4;I++){
            for(var J=I;J<4;J++){
                if(J==2){ continue; }
                Row.Inner+=I*10+J;
            }
        }
        var Limit=Row.Input;
        for(var Index=0;Index<Math.Min(Limit,20);Index+=3){ Row.Uneven+=Index+1; }
    }
    public static void Returns(ref Row Row){
        Row.Early=Sign(Row.Input)*10+Find(Row.Input);
        int First,Second;
        First=Second=Row.Input+1;
        Row.Assigned=First*Second;
        var Step=Row.Input;
        Row.PostPre=Step++*100+ ++Step*10-Step--;
        Row.PostPre^= --Step;
        Row.Named=Three(High:Row.Input,Low:1,Middle:2);
        Row.Optional=Scaled(Row.Input)+Scaled(Row.Input,5);
        {
            var Step2=3;
            Row.Optional+=Step2;
        }
        {
            var Step2=4;
            Row.Optional*=Step2;
        }
    }
    public static void Values(ref Row Row,uint Index,in Setting Setting){
        const int Half=int.MaxValue/2;
        Row.Constant=Half^int.MinValue^unchecked((int)4000000000u);
        Row.Uniform=(int)(Setting.Scale.X*8f)+(Setting.On?100:200)+Setting.Start.Doubled+Setting.Start.Plus(3);
        Row.Words=(int)(Index*3u)+(int)Setting.Mood;
        Row.Mood=Row.Input>4?Mood.Angry:Mood.Calm;
        Row.Kept=!Row.Kept&&Row.Mood!=Mood.Calm;
    }

    private static int Three(int Low,int Middle,int High)=>Low+Middle*7+High*31;
    private static int Joined(in int First,int Second)=>First*100+Second;
    private static int Raise(ref int Value){
        Value+=5;
        return Value*2;
    }
    private static void Lift(ref float Value)=>Value+=1.5f;
    private static int Spend(Counter Count){
        Count.Take();
        Count.Value*=2;
        return Count.Value;
    }
    private static int Split(int Value,out int Low){
        Low=Value&3;
        return Value>>2;
    }
    private static int Sign(int Value){
        if(Value>5){
            return 1;
        }else if(Value<2){
            return -1;
        }
        return 0;
    }
    private static int Find(int Value){
        for(var Index=0;Index<8;Index++){
            if(Index*Index>=Value){ return Index; }
        }
        return 99;
    }
    private static int Scaled(int Value,int Times=3)=>Value*Times;
}
internal static class Extensions {
    public static int CompareWith(this int Value,int Other)=>Value-Other;
}
