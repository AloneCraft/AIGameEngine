namespace CSharpGameEngine.Kernels.Tests;

/// <summary>値の置き場と、計算のまとめ方。GPU を使わずに確かめる。</summary>
public sealed class KernelProgramSpec {
    private const string Chain="""
        [EffectCells(16)] public struct Heat { public int Value; public uint Count; }
        [EffectCells(4)] public struct Cold { public int Value; }
        public struct Wind { public Vector3 Speed; public bool On; }
        public struct Frame { public float Step; }
        public struct Dot { public float Size; public Vector2 At; }
        """;
    private static KernelProgram Program(string Stages,KernelOptions?Options=null)=>
        new EffectSource($"{Chain}\n[Effect(Capacity=77)] public struct Fx {{\npublic struct Row {{ public Vector3 Position; public int A; public int B; public int C; public Vector2 Unread; }}\n{Stages}\n}}").Program(Options);
    private static string Shape(KernelProgram Program)=>string.Join(" | ",Program.Passes.Select(static Pass=>string.Join("+",Pass.Stages)));

    [Theory,Trait("Category","Unit")]
    [InlineData("独立した段","One+Two","public static void One(ref Row Row)=>Row.A++; public static void Two(ref Row Row)=>Row.B+=Row.A;")]
    [InlineData("足した値を読む前で切る","Put | Get","public static void Put(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.A,default); public static void Get(ref Row Row,in EffectGrid<Heat>Grid)=>Row.B+=Grid[0].Value;")]
    [InlineData("読んだ格子へ足す前で切る","Get | Put","public static void Get(ref Row Row,in EffectGrid<Heat>Grid)=>Row.B+=Grid[0].Value; public static void Put(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.B,default);")]
    [InlineData("足すだけなら続ける","Put+Again","public static void Put(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.A,default); public static void Again(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.B,default);")]
    [InlineData("別の格子なら続ける","Put+Get","public static void Put(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.A,default); public static void Get(ref Row Row,in EffectGrid<Cold>Grid)=>Row.B+=Grid[0].Value;")]
    [InlineData("間に段があっても切る","Put+One | Get","public static void Put(in Row Row,ref EffectGrid<Heat>Grid)=>Grid.Add(Row.A,default); public static void One(ref Row Row)=>Row.A++; public static void Get(ref Row Row,in EffectGrid<Heat>Grid)=>Row.B+=Grid[0].Value;")]
    [InlineData("描く段は 1 つで 1 回","One | Draw | Two","public static void One(ref Row Row)=>Row.A++; public static Dot Draw(in Row Row)=>new(){ Size=Row.A }; public static void Two(ref Row Row)=>Row.A++;")]
    public void Passes(string Name,string Expected,string Stages){
        var Merged=Program(Stages);
        Assert.True(Expected==Shape(Merged),Name+": "+Shape(Merged));
        var Split=Program(Stages,new(){ MergeStages=false });
        Assert.Equal(Expected.Replace("+"," | "),Shape(Split));
    }

    [Fact,Trait("Category","Unit")]
    public void Fields(){
        const string Stages="""
            public static void One(ref Row Row){ Row.A=Row.C; Row.B=3; Row.Position.Y=2f; }
            public static Dot Draw(in Row Row)=>new(){ Size=Row.Position.X+Row.A };
            """;
        {
            //書くだけの B と、触らない Unread を外す。場所は宣言した順に詰める
            var Actual=Program(Stages);
            Assert.Equal([("Position",0,3),("A",3,1),("C",4,1)],Actual.Fields.Select(static Field=>(Field.Name,Field.Offset,Field.Words)));
            Assert.Equal<string>(["B","Unread"],Actual.DroppedFields);
            Assert.Equal((5,77,"Sample.Fx"),(Actual.Stride,Actual.Capacity,Actual.Name));
        }
        {
            //外さない指定
            var Actual=Program(Stages,new(){ RemoveUnused=false });
            Assert.Equal(["Position","A","B","C","Unread"],Actual.Fields.Select(static Field=>Field.Name));
            Assert.Empty(Actual.DroppedFields);
            Assert.Equal(8,Actual.Stride);
        }
        {
            //自分の値を増やすだけでも、前の値を読んでいる
            Assert.Equal(["A"],Program("public static void One(ref Row Row)=>Row.A+=1;").Fields.Select(static Field=>Field.Name));
        }
        {
            //補助のメソッドの中と、ref で渡した先も調べる
            var Actual=Program("public static void One(ref Row Row){ Deep(ref Row); Out(out Row.B); } private static void Deep(ref Row Row){ Row.C=1; Row.A=Read(in Row); } private static int Read(in Row Row)=>(int)Row.Position.X+Row.A; private static void Out(out int Value)=>Value=3;");
            Assert.Equal(["Position","A"],Actual.Fields.Select(static Field=>Field.Name));
            Assert.Equal<string>(["B","C","Unread"],Actual.DroppedFields);
        }
        {
            //粒を丸ごと写したら、全部を読んだとみなす
            Assert.Empty(Program("public static void One(ref Row Row){ var Copy=Row; Row.A=Copy.B; }").DroppedFields);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void PassTraffic(){
        {
            //読む値と書く値だけを運ぶ。一部だけ書く Position は、残りを守るために読む
            var Pass=Assert.Single(Program("public static void One(ref Row Row){ if(Row.C>0){ Row.A=1; } Row.Position.Y=2f; Row.B+=Row.A+(int)Row.Position.X; }").Passes);
            Assert.Equal(["Position","A","B","C"],Pass.Loads.Order(StringComparer.Ordinal).OrderBy(static Name=>Name=="Position"?0:1));
            Assert.Equal(["Position","A","B"],Pass.Stores.Order(StringComparer.Ordinal).OrderBy(static Name=>Name=="Position"?0:1));
        }
        {
            //一部だけ書いて、自分では読まない値も、残りを守るために読む
            var Pass=Program("public static void One(ref Row Row)=>Row.Position.Y=2f; public static Dot Draw(in Row Row)=>new(){ Size=Row.Position.X };").Passes[0];
            Assert.Equal<string>(["Position"],Pass.Loads);
            Assert.Equal<string>(["Position"],Pass.Stores);
        }
        {
            //描く段は粒を書かない
            var Actual=Program("public static void One(ref Row Row)=>Row.A++; public static Dot Draw(in Row Row)=>new(){ Size=Row.A };");
            Assert.Equal((null,0),(Actual.Passes[0].DrawnTypeName,Actual.Passes[0].DrawnWords));
            Assert.Equal(("Sample.Dot",3),(Actual.Passes[1].DrawnTypeName,Actual.Passes[1].DrawnWords));
            Assert.Equal<string>(["A"],Actual.Passes[1].Loads);
            Assert.Empty(Actual.Passes[1].Stores);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void Inputs(){
        var Actual=Program("public static void One(ref Row Row,in Wind Wind)=>Row.A+=(int)Wind.Speed.X; public static void Two(ref Row Row,in Frame Frame,in Wind Wind,in Fx Fx)=>Row.A+=(int)Frame.Step+(int)Fx.Power; public float Power;");
        Assert.Equal([("Sample.Wind",4,4),("Sample.Frame",8,1),("Sample.Fx",9,1)],Actual.Inputs.Select(static Input=>(Input.TypeName,Input.Offset,Input.Words)));
        Assert.Equal(12,Actual.ParameterWords);
        Assert.Equal(4,Program("public static void One(ref Row Row)=>Row.A++;").ParameterWords);
    }

    [Fact,Trait("Category","Unit")]
    public void Cells(){
        var Actual=Program("public static void One(ref Row Row,in EffectGrid<Cold>Cold)=>Row.A+=Cold[1].Value; public static void Two(in Row Row,ref EffectGrid<Heat>Heat,in EffectGrid<Cold>Cold)=>Heat.Add(Row.A,default);");
        Assert.Equal([("Sample.Cold",4,0,1),("Sample.Heat",16,4,2)],Actual.Cells.Select(static Cells=>(Cells.TypeName,Cells.Count,Cells.Offset,Cells.Words)));
        Assert.Equal(36,Actual.CellWords);
        var Pass=Assert.Single(Actual.Passes);
        Assert.Equal<string>(["Sample.Cold"],Pass.CellReads);
        Assert.Equal<string>(["Sample.Heat"],Pass.CellAdds);
    }

    /// <summary>書き出した文字列を、製品で使う翻訳の道具が受け取るか。</summary>
    [Theory,Trait("Category","Unit")]
    [InlineData("Sparks")]
    [InlineData("Statements")]
    [InlineData("Names")]
    public void Write(string Sample){
        var Program=EffectSource.Sample(Sample).Program();
        foreach(var Pass in Program.Passes){
            var Hlsl=Program.Write(Pass,KernelLanguage.Hlsl);
            Assert.NotEmpty(ShaderTools.Dxil(Hlsl));
            Assert.NotEmpty(ShaderTools.HlslToSpirv(Hlsl));
            Assert.NotEmpty(ShaderTools.GlslToSpirv(Program.Write(Pass,KernelLanguage.Glsl)));
        }
        {
            //同じ C# からは、いつも同じ文字列になる
            var Again=EffectSource.Sample(Sample).Program();
            foreach(var Language in Enum.GetValues<KernelLanguage>()){
                Assert.Equal(Program.Passes.Select(Pass=>Program.Write(Pass,Language)),Again.Passes.Select(Pass=>Again.Write(Pass,Language)));
            }
        }
        {
            //ずらす幅を下の 5 ビットに限る。試験の GPU は自分でも限るので、答えでは見分けられない
            var Shift=KernelProgramSpec.Program("public static void One(ref Row Row){ Row.A=Row.A<<Row.B; Row.B=Row.A>>Row.C; }");
            Assert.All(Enum.GetValues<KernelLanguage>(),Language=>Assert.Equal(2,Shift.Write(Shift.Passes[0],Language).Split("&31u").Length-1));
        }
        {
            //3 つの言語は、英数字と記号だけで書く
            foreach(var Language in Enum.GetValues<KernelLanguage>()){
                Assert.All(Program.Passes,Pass=>Assert.DoesNotContain(Program.Write(Pass,Language),static Letter=>Letter>126||Letter<' '&&Letter!='\n'));
            }
        }
    }
}
