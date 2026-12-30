using AIGameEngine.Authoring;

public sealed class EffectBlocksTest{
    private static string Repository(params string[]Parts){
        var Folder=AppContext.BaseDirectory;
        while(!File.Exists(Path.Combine(Folder,"AIGameEngine.slnx"))){Folder=Path.GetDirectoryName(Folder)!;}
        return File.ReadAllText(Path.Combine([Folder,..Parts]));
    }
    private static readonly string Source="""
        using AIGameEngine.Effects;
        /// <summary>火花。</summary>
        [Effect(Capacity=4096)]
        public struct Sparks() {
            /// <summary>1 秒に出す数。</summary>
            public float Rate=600f;
            public OverLife Size;   // 大きさ
            public struct Spark { public Vector3 Position,Velocity;public float Age,Life; }

            [EffectBirth(PerSecond=nameof(Rate))]
            public static void Spray(ref Spark Spark,ref EffectRandom Random)=>Spark.Life=Random.Range(0.5f,1f);
            public static void Move(ref Spark Spark,in Sparks Sparks,in EffectFrame Frame){
                // 重力
                Motion.Fall(ref Spark.Velocity,9.8f,Frame.Step);
                var   Part=Spark.Age/Spark.Life;
                Spark.Position+=Spark.Velocity*(Frame.Step*Part);
                if(Spark.Position.Y<0f){
                    Spark.Position.Y=0f;
                }else{
                    while(false){ }
                }
            }
            [EffectDraw(Look=EffectLook.Smoke)]
            public static EffectSprite Draw(in Spark Spark,in Sparks Sparks)=>new(Spark.Position,Sparks.Size.At(Spark.Age/Spark.Life),Vector3.One){ Angle=Spark.Age };
        }

        """.ReplaceLineEndings("\n");

    [Fact]public void Read(){
        {
            //段は宣言の順の列になり、値には始めの値と説明が付く
            var Effect=Assert.Single(EffectDocument.Read(Source));
            Assert.Equal("Sparks",Effect.Name);
            Assert.False(Effect.HasMistakes);
            Assert.Equal([("Rate","float","600f","1 秒に出す数。"),("Size","OverLife","","")],Effect.Values.Select(static Item=>(Item.Name,Item.Type,Item.Default,Item.Note)));
            Assert.Equal([("Spray",EffectStageKind.Birth,"PerSecond = Rate"),("Move",EffectStageKind.Update,""),("Draw",EffectStageKind.Draw,"奥から重ねる")],Effect.Columns.Select(static Item=>(Item.Name,Item.Kind,Item.Note)));
        }
        {
            //文はブロックになり、引数は宣言と同じ名前の入力になる。書き換える相手は入力に出さない
            var Move=EffectDocument.Read(Source)[0].Columns[1];
            Assert.Equal(["Fall","Part とおく","Position に足す","もし"],Move.Blocks.Select(static Item=>Item.Title));
            Assert.Equal([("Gravity","9.8f"),("Step","Frame.Step")],Move.Blocks[0].Inputs.Select(static Item=>(Item.Name,Item.Text)));
            Assert.Equal("下へ引く。負なら浮き上がる。",Move.Blocks[0].Note);
            Assert.Equal("Spark.Position.Y<0f",Move.Blocks[3].Inputs[0].Text);
            Assert.Equal(["合うとき","合わないとき"],Move.Blocks[3].Children.Select(static Item=>Item.Title));
            Assert.Equal("Position.Y を決める",Move.Blocks[3].Children[0].Blocks[0].Title);
            //ブロックにできない文は、C# のまま見せる
            var Code=Move.Blocks[3].Children[1].Blocks[0];
            Assert.True(Code.IsCode);
            Assert.Equal("while(false){ }",Code.Note);
        }
        {
            //描く板の値は、名前の付いた入力になる
            var Draw=Assert.Single(EffectDocument.Read(Source)[0].Columns[2].Blocks);
            Assert.Equal(["Position","Size","Color","Angle"],Draw.Inputs.Select(static Item=>Item.Name));
        }
        {
            //試験で使う本物の効果も、全部の文を読める
            foreach(var Name in new[]{"Fountain.cs","Puff.cs","Flare.cs"}){
                var Effect=EffectDocument.Read(Repository("tests","Engine.Tests","Effects","見本",Name))[0];
                static IEnumerable<EffectBlock>All(IEnumerable<EffectBlock>Items)=>Items.SelectMany(static Item=>All(Item.Children.SelectMany(static Branch=>Branch.Blocks)).Prepend(Item));
                Assert.DoesNotContain(All(Effect.Columns.SelectMany(static Item=>Item.Blocks)),static Item=>Item.IsCode);
            }
        }
        {
            //効果のないファイルと、書きかけのファイル
            Assert.Empty(EffectDocument.Read("class A{ }"));
            Assert.True(EffectDocument.Read(Source.Replace("9.8f,","9.8f,,"))[0].HasMistakes);
        }
    }

    /// <summary>変わった行の番号。行の数が違えば失敗する。</summary>
    private static int[]Changed(string Before,string After){
        var (A,B)=(Before.Split('\n'),After.Split('\n'));
        Assert.Equal(A.Length,B.Length);
        return [..Enumerable.Range(0,A.Length).Where(Index=>A[Index]!=B[Index])];
    }
    [Fact]public void Replace(){
        foreach(var End in new[]{"\n","\r\n"}){
            var Text=Source.ReplaceLineEndings(End);
            var Effect=EffectDocument.Read(Text)[0];
            {
                //入力 1 つを変えると、その行だけが変わる
                var Input=Effect.Columns[1].Blocks[0].Inputs[0];
                var Next=Effect.Replace(Input.Span,"Sparks.Rate*0.1f");
                Assert.Equal("        Motion.Fall(ref Spark.Velocity,Sparks.Rate*0.1f,Frame.Step);",Next.Split(End)[Assert.Single(Changed(Text,Next))]);
                Assert.Equal("Sparks.Rate*0.1f",EffectDocument.Read(Next)[0].Columns[1].Blocks[0].Inputs[0].Text);
            }
            {
                //始めの値を変える。書いていない値には足す
                Assert.Contains("public float Rate=30f;"+End,Effect.SetDefault(Effect.Values[0],"30f"));
                Assert.Contains("public OverLife Size=0.5f;   // 大きさ"+End,Effect.SetDefault(Effect.Values[1],"0.5f"));
            }
            {
                //式として読めない文字は、書き込まない
                foreach(var Wrong in new[]{"","1f)","a b","1f;","("}){Assert.Throws<FormatException>(()=>Effect.Replace(Effect.Columns[1].Blocks[0].Inputs[0].Span,Wrong));}
            }
        }
    }
    [Fact]public void Swap(){
        //順番を入れ替えても、説明の行と空白は動かない
        var Effect=EffectDocument.Read(Source)[0];
        var Blocks=Effect.Columns[1].Blocks;
        var Next=Effect.Swap(Blocks[0],Blocks[1]);
        Assert.Equal(["Part とおく","Fall","Position に足す","もし"],EffectDocument.Read(Next)[0].Columns[1].Blocks.Select(static Item=>Item.Title));
        Assert.Equal(2,Changed(Source,Next).Length);
        Assert.Equal(Source,EffectDocument.Read(Next)[0].Swap(EffectDocument.Read(Next)[0].Columns[1].Blocks[1],EffectDocument.Read(Next)[0].Columns[1].Blocks[0]));
    }
    [Fact]public void Remove(){
        {
            //行ごと消える
            var Effect=EffectDocument.Read(Source)[0];
            var Next=Effect.Remove(Effect.Columns[1].Blocks[1]);
            Assert.Equal(string.Concat(Source.Split('\n').Where(static Line=>!Line.Contains("var   Part")).Select(static Line=>Line+"\n"))[..^1],Next);
        }
        {
            //同じ行にほかの物があれば、文だけが消える
            var Text=Source.Replace("Motion.Fall(ref Spark.Velocity,9.8f,Frame.Step);","A();B();");
            var Effect=EffectDocument.Read(Text)[0];
            Assert.Equal(Text.Replace("A();B();","B();"),Effect.Remove(Effect.Columns[1].Blocks[0]));
        }
    }
    [Fact]public void Add(){
        {
            //段の最後に、同じ字下げで足す
            var Effect=EffectDocument.Read(Source)[0];
            var Part=EffectParts.All.Single(static Item=>Item.Name=="Motion.Drag");
            var Next=Effect.Add(Effect.Columns[1],EffectParts.CodeFor(Part,"Spark","Frame"));
            Assert.Contains("\n        }\n        Motion.Drag(ref Spark.Velocity,Vector3.Zero,1f,Frame.Step);\n    }\n",Next);
            Assert.Equal("Drag",EffectDocument.Read(Next)[0].Columns[1].Blocks[^1].Title);
        }
        {
            //空の段にも足せる
            var Text="[Effect] struct A{\n    public static void Move(ref B B){\n    }\n}\n";
            var Effect=EffectDocument.Read(Text)[0];
            var Next=Effect.Add(Effect.Columns[0],"C();");
            Assert.Equal("C",Assert.Single(EffectDocument.Read(Next)[0].Columns[0].Blocks).Title);
        }
        {
            //式 1 つの段には足せないことを伝える
            var Effect=EffectDocument.Read(Source)[0];
            Assert.Throws<InvalidOperationException>(()=>Effect.Add(Effect.Columns[0],"A();"));
        }
    }
    [Fact]public void All(){
        //部品の一覧は、エンジンのソースと同じ
        Assert.Equal(["Motion.Move","Motion.Fall","Motion.Drag","Motion.Attract","Motion.Orbit"],EffectParts.All.Select(static Item=>Item.Name));
        Assert.All(EffectParts.All,static Item=>Assert.NotEmpty(Item.Note));
    }
}
