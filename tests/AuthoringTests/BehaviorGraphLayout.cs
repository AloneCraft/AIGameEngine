using Target=AIGameEngine.Authoring.BehaviorGraphLayout;

namespace AIGameEngine.Authoring.Tests;

public sealed class BehaviorGraphLayout{
    private const int W=Target.ColumnWidth,H=Target.RowHeight;
    private static BehaviorGraphView Graph(string Members)=>new Authoring.BehaviorGraphEditing("partial struct A:IBehaviorGraph{"+Members+"}").Graphs[0];

    [Fact,Trait("Category","Unit")]public void Read(){
        const string Text="{\n  \"version\": 1,\n  \"graphs\": {\n    \"A\": {\n      \"places\": {\n        \"Root\": [\n          1,\n          -2\n        ]\n      },\n      \"next\": {\n        \"Wait\": 4\n      }\n    }\n  }\n}\n";
        Assert.Equal(Text,Target.Read(Text).Write());
        //無い、壊れている、知らない版、形の違う値は、何も覚えていないことにする
        foreach(var Bad in new[]{null,"","{","[]","{\"version\":2,\"graphs\":{\"A\":{\"places\":{\"Root\":[1,2]}}}}","{\"version\":1}","{\"version\":1,\"graphs\":{\"A\":null}}","{\"version\":1,\"graphs\":{\"A\":{\"places\":{\"Root\":[1]}}}}"}){
            Assert.Equal("",Target.Read(Bad).Write());
        }
    }

    [Fact,Trait("Category","Unit")]public void Arrange(){
        const string Tree="public static BehaviorNode Root=>Sequence(B,C);static BehaviorNode D=>Wait(1);static BehaviorNode B=>Sequence(E,F);static BehaviorNode C=>Wait(1);static BehaviorNode E=>Wait(1);static BehaviorNode F=>Wait(1);";
        {
            //子は親の下に、書いた順で左から並ぶ。重ならない。つないでいないノードは右に出る
            var Places=Target.Read(null).Arrange(Graph(Tree));
            Assert.Equal((new(0,2*H),new(W,2*H),new(W/2,H),new(2*W,H)),(Places["E"],Places["F"],Places["B"],Places["C"]));
            Assert.Equal((new(W*5/4,0),new(3*W,0)),(Places["Root"],Places["D"]));
            Assert.Equal(Places.Count,Places.Values.Distinct().Count());
        }
        {
            //動かしたノードの下は、一緒に動く
            var Places=Target.Read("{\"version\":1,\"graphs\":{\"A\":{\"places\":{\"B\":[1000,500]}}}}").Arrange(Graph(Tree));
            Assert.Equal((new(1000,500),new(1000-W/2,500+H),new(2*W,H)),(Places["B"],Places["E"],Places["C"]));
        }
        {
            //手で名前を変えて印を付けた時も、前の場所に出る
            var Places=Target.Read("{\"version\":1,\"graphs\":{\"A\":{\"places\":{\"前\":[7,8]}}}}").Arrange(Graph("public static BehaviorNode Root=>Sequence(後);[FormerName(\"前\")]static BehaviorNode 後=>Wait(1);"));
            Assert.Equal(new(7,8),Places["後"]);
        }
        {
            //輪になった間違いでも、全部のノードが出る
            Assert.Equal(3,Target.Read(null).Arrange(Graph("public static BehaviorNode Root=>Wait(1);static BehaviorNode B=>Sequence(C);static BehaviorNode C=>Sequence(B);")).Count);
        }
    }
}
