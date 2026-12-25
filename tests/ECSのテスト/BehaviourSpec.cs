using CSharpGameEngine.Runtime.Behaviour;
namespace CSharpGameEngine.Entities.Tests;
/// <summary>状態木と時間割の読み方。</summary>
public sealed class BehaviourSpec {
    private static LogicalScalar S(double Value)=>LogicalScalar.FromSingle((float)Value);
    private const string Guard="""
        {"states":[
          {"name":"追う","enter":["距離 < 5"],"children":[
            {"name":"走る","to":[{"state":"休む","done":true}]},
            {"name":"休む"}],"to":[{"state":"平時","when":["距離 > 8"]}]},
          {"name":"平時","children":[
            {"name":"見回る","enter":["!疲れた"],"to":[{"state":"座る","after":6}]},
            {"name":"座る"}],"to":[{"state":"追う","when":["距離 < 5"]}]}]}
        """;

    [Fact]public void StateTree(){
        var Tree=StateTreeAsset.Parse(Guard);
        var Values=new Dictionary<string,LogicalScalar>(){ ["距離"]=S(10) };
        string Step(ref int State,double Seconds,bool Done,out bool Changed){ State=Tree.Next(State,S(Seconds),Done,Values,out Changed);return Tree.NameOf(State); }
        {
            // 上から順に、条件のそろう最初の末端を選ぶ。
            Assert.Equal("見回る",Tree.NameOf(Tree.Start(Values)));
            Values["疲れた"]=S(1);
            Assert.Equal("座る",Tree.NameOf(Tree.Start(Values)));
            Values["疲れた"]=S(0);
        }
        var State=Tree.Start(Values);
        {
            // 時間が来るまでは移らない。
            Assert.Equal("見回る",Step(ref State,5.9,false,out var Early));
            Assert.False(Early);
            Assert.Equal("座る",Step(ref State,6,false,out var Late));
            Assert.True(Late);
        }
        {
            // 親の移り先も調べ、移った先では子を選ぶ。
            Values["距離"]=S(4);
            Assert.Equal("走る",Step(ref State,0,false,out _));
            Assert.True(Tree.IsIn(State,"追う"));
            Assert.False(Tree.IsIn(State,"平時"));
            // 終わりの知らせで移る。
            Assert.Equal("走る",Step(ref State,9,false,out _));
            Assert.Equal("休む",Step(ref State,9,true,out _));
            // 5 と 8 の間では、どちらへも移らない。
            Values["距離"]=S(7);
            Assert.Equal("休む",Step(ref State,9,false,out var Changed));
            Assert.False(Changed);
            Values["距離"]=S(9);
            Assert.Equal("見回る",Step(ref State,9,false,out _));
        }
        {
            // 根からの名前と、名前から末端の状態を引ける。子を持つ状態は、留まれる状態ではない。
            Assert.Equal(["平時","座る"],Tree.PathOf(Tree.LeafOf("座る")));
            Assert.Empty(Tree.PathOf(StateTreeAsset.None));
            Assert.Equal(StateTreeAsset.None,Tree.LeafOf("平時"));
            Assert.Equal(StateTreeAsset.None,Tree.LeafOf("無い"));
        }
        {
            // 間違ったファイルは、読むときに断る。
            foreach(var Wrong in new[]{"{","{\"states\":[]}","{\"states\":[{\"name\":\"a\"},{\"name\":\"a\"}]}","{\"states\":[{\"name\":\"a\",\"to\":[{\"state\":\"b\"}]}]}"}){
                Assert.Throws<InvalidDataException>(()=>StateTreeAsset.Parse(Wrong));
            }
        }
    }

    [Fact]public void Sequence(){
        var Asset=SequenceAsset.Parse("""
            {"length":4,"tracks":[
              {"node":"箱","property":"position","keys":[{"t":1,"v":[0,0,0]},{"t":3,"v":[4,0,0],"ease":"smooth"}]},
              {"node":"箱","property":"visible","keys":[{"t":0,"v":true},{"t":2,"v":false}]},
              {"property":"event","keys":[{"t":0,"text":"始め"},{"t":2,"text":"中"},{"t":4,"text":"終わり"}]}]}
            """);
        double Position(double Time){
            var Result=double.NaN;
            Asset.Evaluate(S(Time),(Node,Property,Value)=>{ if(Property==SequenceProperty.Position){ Assert.Equal("箱",Node);Assert.True(Value.Number.R.TryToSingle(out var R));Result=R; } });
            return Result;
        }
        bool Visible(double Time){
            var Result=false;
            Asset.Evaluate(S(Time),(_,Property,Value)=>{ if(Property==SequenceProperty.Visible){ Result=!Value.Number.R.IsZero; } });
            return Result;
        }
        {
            // 最初の鍵より前と最後の鍵より後は、端の値のまま。間はなめらかに進む。
            Assert.Equal(0,Position(0));
            Assert.Equal(2,Position(2),3);
            Assert.Equal(0.625,Position(1.5),3);
            Assert.Equal(4,Position(4));
            Assert.True(Visible(1.99));
            Assert.False(Visible(2));
        }
        {
            // 知らせは、刻みの切り方によらず 1 回ずつ。逆に流しても拾う。
            foreach(var Steps in new[]{1,3,60}){
                var Events=new List<string>();
                for(var Step=0;Step<Steps;Step++){ Asset.Collect(S(4.0*Step/Steps),S(4.0*(Step+1)/Steps),Step==0,Events); }
                Assert.Equal(["始め","中","終わり"],Events);
            }
            var Back=new List<string>();
            Asset.Collect(S(4),S(0),false,Back);
            Assert.Equal(2,Back.Count);
        }
        {
            foreach(var Wrong in new[]{"{\"length\":0,\"tracks\":[]}","{\"length\":1,\"tracks\":[{\"property\":\"nothing\",\"keys\":[]}]}",
                "{\"length\":1,\"tracks\":[{\"property\":\"light\",\"keys\":[{\"t\":1,\"v\":1},{\"t\":0,\"v\":1}]}]}"}){
                Assert.Throws<InvalidDataException>(()=>SequenceAsset.Parse(Wrong));
            }
        }
    }
}
