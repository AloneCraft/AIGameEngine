using System.Reflection;

namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>生成された起動処理が、自動実行で選んだ場面を読み込み、足りない指定では止まるか。</summary>
[Collection("GeneratedWorldBackend")]
public sealed class SceneStartupSystemEmitterSpec{
    private const string Runner="""
        using AIGameEngine.Entities;
        namespace Sample;
        public struct C1 { public int Value; }
        public static class Runner {
            /// <summary>起動処理を 1 回動かし、できた物の番号を足した値。</summary>
            public static int Run(){
                var World=new AIGameEngine.Entities.World();
                var State=new AIGameEngine.Entities.State(World);
                var Bootstrap=new Bootstrap();
                new Scenes.First__StartupSystem().Update(ref Bootstrap,ref State);
                World.PlaybackStructuralChanges(ref State);
                var Sum=0;
                for(var Index=0;Index<100;Index++){
                    for(var Generation=0U;Generation<4;Generation++){
                        var Entity=new AIGameEngine.Entities.Entity(Index,Generation);
                        if(World.IsAlive(Entity)&&World.TryGetComponent(Entity,out C1 Value)){ Sum+=Value.Value; }
                    }
                }
                return Sum;
            }
        }
        """;
    private static string Scene(string Name,int Value,bool Startup){
        var Order="";
        if(Startup){Order="\"startupOrder\":0,";}
        return $$$"""
            {"schemaVersion":3,"namespace":"Sample.Scenes","className":"{{{Name}}}",{{{Order}}}
            "root":{"id":"00000000-0000-0000-0000-0000000000{{{Value:D2}}}","name":"{{{Name}}}","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{} },{"type":"Sample.C1","members":{"Value":{{{Value}}}}}],"children":[]}}
            """;
    }
    [Fact,Trait("Category","Unit")]public void EmitHiddenSystem(){
        var Both=Run(SceneInstantiateEmitterSpec.CompileWith(Runner,Scene("First",1,true),0,("Second",Scene("Second",10,false))));
        {
            //指定が無いときは、起動時の場面だけを読み込む
            Assert.Equal(1,Both(null,null,null));
        }
        {
            //場所がそろっているときは、選んだ場面を足すか、差し替える
            Assert.Equal(11,Both("Sample.Scenes.Second","Sample.Scenes.First",null));
            Assert.Equal(10,Both("Sample.Scenes.Second","Sample.Scenes.First","1"));
        }
        {
            //場所が無いとき、場所の名前が違うとき、場面の名前が違うときは、元の場面のまま進まずに止まる
            Assert.Throws<InvalidOperationException>(()=>Both("Sample.Scenes.Second",null,null));
            Assert.Throws<InvalidOperationException>(()=>Both("Sample.Scenes.Second","Sample.Scenes.Typo",null));
            Assert.Throws<InvalidOperationException>(()=>Both("Sample.Scenes.Typo","Sample.Scenes.First",null));
        }
        {
            //起動時の場面しか無いゲームでも、指定を黙って無視しない
            var Single=Run(SceneInstantiateEmitterSpec.CompileWith(Runner,Scene("First",1,true),0));
            Assert.Equal(1,Single(null,null,null));
            Assert.Throws<InvalidOperationException>(()=>Single("Sample.Scenes.Second",null,null));
        }
    }
    private static Func<string?,string?,string?,int>Run(Assembly Game)=>(Level,At,Replace)=>{
        (string Name,string?Value)[]Settings=[("CGE_AUTOMATION_LEVEL",Level),("CGE_AUTOMATION_LEVEL_AT",At),("CGE_AUTOMATION_LEVEL_REPLACE",Replace)];
        var Before=Settings.Select(static Item=>Environment.GetEnvironmentVariable(Item.Name)).ToArray();
        try{
            foreach(var (Name,Value) in Settings){Environment.SetEnvironmentVariable(Name,Value);}
            return Game.GetType("Sample.Runner",throwOnError:true)!.GetMethod("Run")!.CreateDelegate<Func<int>>()();
        }finally{
            for(var Index=0;Index<Settings.Length;Index++){Environment.SetEnvironmentVariable(Settings[Index].Name,Before[Index]);}
        }
    };
}
