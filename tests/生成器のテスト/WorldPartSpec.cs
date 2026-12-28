using System.Reflection;

namespace AIGameEngine.CodeAnalysis.Tests;

[Collection("GeneratedWorldBackend")]
public sealed class WorldPartSpec {
    /// <summary>
    /// 部品の種類と組み合わせの数だけ増えるコードが、World に直接集まらないこと。
    /// コンパイラーは 1 つの型の中を順番に処理するので、集まると、ゲームを 1 行直すたびに待つ時間が延びる。
    /// </summary>
    [Fact,Trait("Category","Unit")]
    public void Build(){
        const int Kinds=24;
        var Code="using AIGameEngine.Entities;\nnamespace Sample;\n"+string.Join("\n",Enumerable.Range(0,Kinds).Select(static Index=>$"public struct D{Index} {{ public int Value; public Entity Friend; }}"));
        var Nodes=string.Join(",",Enumerable.Range(0,Kinds).Select(static Index=>{
            var Parts=string.Join(",",Enumerable.Range(Index,3).Select(static At=>$"{{\"type\":\"Sample.D{At%Kinds}\",\"members\":{{}}}}"));
            return $"{{\"id\":\"00000000-0000-0000-0002-{Index:d12}\",\"name\":\"D{Index}\",\"components\":[{{\"type\":\"AIGameEngine.Entities.Transform\",\"members\":{{}}}},{Parts}],\"children\":[]}}";
        }));
        var Json="{\"schemaVersion\":3,\"namespace\":\"Sample.Scenes\",\"className\":\"Level\",\"root\":{\"id\":\"00000000-0000-0000-0000-000000000001\",\"name\":\"Level\",\"components\":[],\"children\":["+Nodes+"]}}";
        var Backend=SceneInstantiateEmitterSpec.CompileWith(Code,Json,0).GetTypes().Single(static Type=>Type.Name=="GeneratedWorldBackend");
        const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.DeclaredOnly;
        static int Size(Type Type)=>Type.GetMethods(All).Sum(static Method=>Method.GetMethodBody()?.GetILAsByteArray()?.Length??0);
        static IEnumerable<Type>Inside(Type Type)=>Type.GetNestedTypes(BindingFlags.Public|BindingFlags.NonPublic).SelectMany(static Child=>Inside(Child).Prepend(Child));
        var (Own,Whole)=(Size(Backend),Size(Backend)+Inside(Backend).Sum(Size));
        Assert.True(Own*2<Whole,$"GeneratedWorldBackend に直接ある IL {Own} バイト、入れ子を含む全部 {Whole} バイト");
    }
}
