using Microsoft.CodeAnalysis;

namespace CSharpGameEngine.Kernels.Tests;

/// <summary>GPU で動かせない C# を、正しい行のエラーにするか。黙って飛ばさないことが目的である。</summary>
public sealed class KernelTranslatorSpec {
    private const string Row="public struct Row { public int A; public uint B; public float F; public Vector3 V; public bool C; }";
    private const string Shared="""
        [EffectCells(16)] public struct Heat { public int Value; }
        public static class Tools { public static int Total; public static readonly int Fixed=3; public const int Known=4; }
        """;

    /// <summary><c>//!</c> の行に、指定した番号のエラーが出る。ほかの行には何も出ない。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("KERNEL001","終わる回数の分からない while","while(Row.A>0){ //!\n Row.A--;\n }")]
    [InlineData("KERNEL001","do","do{ //!\n Row.A--;\n }while(Row.A>0);")]
    [InlineData("KERNEL001","switch 文","switch(Row.A){ //!\n case 1:Row.A=2;break;\n }")]
    [InlineData("KERNEL001","switch 式","Row.A=Row.A switch{ 1=>2,_=>3 }; //!")]
    [InlineData("KERNEL001","例外","if(Row.A>0){\n throw null!; //!\n }")]
    [InlineData("KERNEL001","例外を受ける","try{ Row.A=1; }finally{ Row.A=2; } //!")]
    [InlineData("KERNEL001","桁あふれの検査","Row.A=checked(Row.A+Row.A); //!")]
    [InlineData("KERNEL001","桁あふれを検査する変換","Row.A=checked((int)Row.B); //!")]
    [InlineData("KERNEL001","ref の変数","ref var Value=ref Row.A; //!\n Value=3;")]
    [InlineData("KERNEL001","組の分解","(Row.A,Row.F)=(1,2f); //!")]
    [InlineData("KERNEL001","型の検査","Row.C=Row.A is 3 or 4; //!")]
    [InlineData("KERNEL001","数でない値","Row.F=float.NaN; //!")]
    [InlineData("KERNEL001","無限大","Row.F=1f+float.PositiveInfinity; //!")]
    [InlineData("KERNEL001","goto","goto End; //!\n End: Row.A=1; //!")]
    [InlineData("KERNEL001","ローカル関数","Row.A=1;\n static int Two()=>2; //!")]
    [InlineData("KERNEL001","ベクトルのビット演算","Row.V=Row.V&Row.V; //!")]
    [InlineData("KERNEL002","double","var Value=1.5; //!")]
    [InlineData("KERNEL002","途中だけの double","Row.F=(float)(Row.F*2.0); //!")]
    [InlineData("KERNEL002","uint の符号を変えて long になる","Row.A=(int)-Row.B; //!")]
    [InlineData("KERNEL002","文字列","var Text=\"a\"; //!")]
    [InlineData("KERNEL002","byte","var Small=(byte)Row.A; //!")]
    [InlineData("KERNEL002","class","var Made=new object(); //!")]
    [InlineData("KERNEL002","配列","var Many=new int[4]; //!")]
    [InlineData("KERNEL002","デリゲート","Func<int>Get=()=>3; //!")]
    [InlineData("KERNEL002","総称の struct","var Pair=new KeyValue<int>(); //!","public struct KeyValue<T> { public T Value; }")]
    [InlineData("KERNEL002","class を持つ struct","var Held=new Held(); //!","public struct Held { public string Name; }")]
    [InlineData("KERNEL002","中身を読めない struct","var When=new DateTime(); //!")]
    [InlineData("KERNEL002","値を持たない struct","var Nothing=new Nothing(); //!","public struct Nothing { }")]
    [InlineData("KERNEL002","重なった置き方","var Overlap=new Overlap(); //!","[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Explicit)] public struct Overlap { [System.Runtime.InteropServices.FieldOffset(0)] public int A; [System.Runtime.InteropServices.FieldOffset(0)] public int B; }")]
    [InlineData("KERNEL003","翻訳の決まりがない関数","Row.F=MathF.Cbrt(Row.F); //!")]
    [InlineData("KERNEL003","文字を出す","Console.WriteLine(); //!")]
    [InlineData("KERNEL003","総称のメソッド","Row.A=Same(Row.A); //!","","private static T Same<T>(T Value)=>Value;")]
    [InlineData("KERNEL003","中身のないメソッド","Row.A=Row.A.GetHashCode(); //!")]
    [InlineData("KERNEL004","自分を呼ぶ","Row.A=Loop(Row.A);","","private static int Loop(int Value)=>Value<=0?0:Loop(Value-1); //!")]
    [InlineData("KERNEL004","互いに呼ぶ","Row.A=Ping(Row.A);","","private static int Ping(int Value)=>Pong(Value);\n private static int Pong(int Value)=>Ping(Value); //!")]
    [InlineData("KERNEL005","上限が値しだいの for","for(var I=0;I<Row.A;I++){ Row.F+=1f; } //!")]
    [InlineData("KERNEL005","下限が値しだいの for","for(var I=Row.A;I<10;I++){ Row.F+=1f; } //!")]
    [InlineData("KERNEL005","条件のない for","for(var I=0;;I++){ if(I>3){ break; } } //!")]
    [InlineData("KERNEL005","数える変数を中で変える","for(var I=0;I<4;I++){ //!\n I-=1;\n }")]
    [InlineData("KERNEL005","数える変数を ref で渡す","for(var I=0;I<4;I++){ //!\n Down(ref I);\n }","","private static void Down(ref int Value)=>Value--;")]
    [InlineData("KERNEL005","数える向きが逆","for(var I=0;I<4;I--){ Row.F+=1f; } //!")]
    [InlineData("KERNEL005","0 の下へ回る uint","for(var I=4u;I>=0u;I--){ Row.F+=1f; } //!")]
    [InlineData("KERNEL005","端を越える int","for(var I=int.MaxValue-2;I<=int.MaxValue;I++){ Row.F+=1f; } //!")]
    [InlineData("KERNEL005","多すぎる回数","for(var I=0;I<100000;I++){ Row.F+=1f; } //!")]
    [InlineData("KERNEL006","同じ値を 2 つの ref へ","Swap(ref Row.A,ref Row.A); //!","","private static void Swap(ref int Left,ref int Right)=>Left=Right;")]
    [InlineData("KERNEL006","全体と一部","Set(ref Row,ref Row.A); //!","","private static void Set(ref Row Row,ref int Part)=>Part=Row.A;")]
    [InlineData("KERNEL006","書く値を in でも渡す","Copy(ref Row.V.X,in Row.V); //!","","private static void Copy(ref float To,in Vector3 From)=>To=From.Y;")]
    [InlineData("KERNEL006","自分を ref で渡す","Turn Turn=default;\n Turn.From(ref Turn.Value); //!","public struct Turn { public int Value; public void From(ref int Other)=>this.Value=Other; }")]
    [InlineData("KERNEL009","変わる static","Row.A=Tools.Total; //!")]
    [InlineData("KERNEL009","static へ書く","Tools.Total=Row.A; //!")]
    [InlineData("KERNEL009","readonly の static","Row.A=Tools.Fixed; //!")]
    public void Body(string Id,string Name,string Body,string Types="",string Members=""){
        AssertErrors(Id,Name,$"{Shared}\n{Types}\n[Effect] public struct Fx {{\n{Row}\n{Members}\npublic static void Run(ref Row Row){{\n{Body}\n}}\n}}");
    }

    /// <summary>段の引数の形。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("KERNEL007","粒がない","public static void Run(ref Row Row){ }\npublic static void Empty(uint Index){ } //!")]
    [InlineData("KERNEL007","粒を値で受ける","public static void Run(ref Row Row){ }\npublic static void Take(Row Row){ } //!")]
    [InlineData("KERNEL007","粒が 2 つ","public static void Run(ref Row Row){ }\npublic static void Two(ref Row Row,in Row Other){ } //!")]
    [InlineData("KERNEL007","書き換えも描きもしない","public static void Run(ref Row Row){ }\npublic static void Look(in Row Row){ } //!")]
    [InlineData("KERNEL007","動かしながら描く","public static Heat Run(ref Row Row)=>default; //!")]
    [InlineData("KERNEL007","全体の値へ書く","public static void Run(ref Row Row,ref Heat Other){ } //!")]
    [InlineData("KERNEL007","値の番号が 2 つ","public static void Run(ref Row Row,uint First,uint Second){ } //!")]
    [InlineData("KERNEL007","static でない段","public static void Run(ref Row Row){ }\npublic void Other(ref Row Row){ } //!")]
    [InlineData("KERNEL007","出来事を受ける段は、まだ作れない","public static void Run(ref Row Row){ }\npublic static void Born(in Hit Hit,ref Row Row){ } //!")]
    [InlineData("KERNEL007","同じ格子に足して読む","public static void Run(ref Row Row,ref EffectGrid<Heat>Grid,in EffectGrid<Heat>Same){ } //!")]
    [InlineData("KERNEL008","読む格子へ足す","public static void Run(ref Row Row,in EffectGrid<Heat>Grid){\n Grid.Add(0,default); //!\n }")]
    [InlineData("KERNEL008","足す格子を読む","public static void Run(ref Row Row,ref EffectGrid<Heat>Grid){\n Row.A=Grid[0].Value; //!\n }")]
    [InlineData("KERNEL008","目の数がない","public static void Run(ref Row Row,in EffectGrid<Bare>Grid){ } //!")]
    [InlineData("KERNEL008","目が小数を持つ","public static void Run(ref Row Row,in EffectGrid<Cold>Grid){ } //!")]
    [InlineData("KERNEL008","消す","public static void Run(ref Row Row,ref EffectGrid<Heat>Grid){\n Grid.Clear(); //!\n }")]
    public void Stages(string Id,string Name,string Members){
        const string More="public struct Bare { public int Value; }\n[EffectCells(4)] public struct Cold { public float Value; }\npublic struct Hit:CSharpGameEngine.Entities.IEvent { public int Value; }";
        AssertErrors(Id,Name,$"{Shared}\n{More}\n[Effect] public struct Fx {{\n{Row}\n{Members}\n}}");
    }

    [Fact,Trait("Category","Unit")]
    public void Translate(){
        {
            //1 つ目で止まらず、全部の行を調べる。同じ所は 1 回だけ出す
            var Result=new EffectSource($"[Effect] public struct Fx {{\n{Row}\npublic static void Run(ref Row Row){{\nvar X=1.5;\nRow.F=MathF.Cbrt(1f);\nHelp(ref Row);\nHelp(ref Row);\n}}\nprivate static void Help(ref Row Row){{\nwhile(true){{ }}\n}}\n}}").Translate();
            Assert.Null(Result.Program);
            Assert.Equal(["KERNEL002","KERNEL003","KERNEL001"],Result.Diagnostics.OrderBy(Line).Select(static Item=>Item.Id));
        }
        {
            //粒の型がない
            var Result=new EffectSource("[Effect] public struct Fx { public int Value; }").Translate();
            Assert.Null(Result.Program);
            Assert.Equal("KERNEL007",Assert.Single(Result.Diagnostics).Id);
        }
        {
            //使っていないメソッドは調べない
            var Result=new EffectSource($"[Effect] public struct Fx {{\n{Row}\npublic static void Run(ref Row Row)=>Row.A=1;\nprivate static double Unused()=>Math.Cbrt(3.0);\n}}").Translate();
            Assert.Empty(Result.Diagnostics);
            Assert.NotNull(Result.Program);
        }
        {
            //エラーの文に、使えない物の名前が入る
            var Result=new EffectSource($"[Effect] public struct Fx {{\n{Row}\npublic static void Run(ref Row Row)=>Row.F=MathF.Cbrt(1f);\n}}").Translate();
            Assert.Contains("Cbrt",Assert.Single(Result.Diagnostics).GetMessage());
        }
    }

    private static int Line(Diagnostic Item)=>Item.Location.GetLineSpan().StartLinePosition.Line;
    private static void AssertErrors(string Id,string Name,string Text){
        var Source=new EffectSource(Text,AllowErrors:false);
        var Expected=Source.Text.Split('\n').Select(static (Text,Index)=>(Text,Index)).Where(static Item=>Item.Text.Contains("//!")).Select(static Item=>Item.Index+1).ToArray();
        var Result=Source.Translate();
        var All=Name+":\n"+string.Join("\n",Result.Diagnostics);
        Assert.True(Result.Program==null,All);
        Assert.True(Expected.SequenceEqual(Result.Diagnostics.Select(static Item=>Line(Item)+1).Distinct().Order()),$"{All}\n期待した行: {string.Join(",",Expected)}");
        Assert.True(Result.Diagnostics.Any(Item=>Item.Id==Id),All);
        Assert.True(Result.Diagnostics.All(static Item=>Item.Severity==DiagnosticSeverity.Error),All);
    }
}
