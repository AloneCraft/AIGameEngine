namespace AIGameEngine.CodeAnalysis.Tests;

/// <summary>シーン JSON から作った物が、保存と読み直しで一致するか。</summary>
[Collection("GeneratedWorldBackend")]
public sealed class GameSystemSnapshotEmitterSpec {
    private const string Source="""
        using System.Collections.Generic;
        using System.Linq;
        using AIGameEngine.Entities;
        namespace Sample;
        public struct C1 { public int Value; }
        public struct C2 { public Entity Friend; public Entity? Maybe; public SceneInstance Home; }
        public static class Runner {
            private static readonly string EventHash=new('0',64);
            private static List<Entity> All(World World){
                var Result=new List<Entity>();
                for(var Index=0;Index<World.GetStatistics().EntitySlotCount;Index++){
                    for(var Generation=1U;Generation<6;Generation++){ if(World.IsAlive(new(Index,Generation))){ Result.Add(new(Index,Generation)); } }
                }
                return Result;
            }
            /// <summary>物の名前の代わりに C1 の値を使い、番号によらない形で World を書き出す。</summary>
            public static List<string> Describe(World World){
                string Name(Entity Entity)=>!World.IsAlive(Entity)?"-":World.TryGetComponent(Entity,out C1 Value)?"n"+Value.Value:"root";
                var Lines=new List<string>();
                foreach(var Entity in All(World)){
                    var Line=Name(Entity)+" scene="+World.GetOwningSceneDefinition(Entity)+" top="+Name(World.GetSceneRoot(World.GetOwningScene(Entity)))+" on="+World.IsEntityEnabled(Entity);
                    if(World.TryGetComponent(Entity,out Transform Transform)){ Line+=" at="+Transform.Position; }
                    if(World.TryGetComponent(Entity,out Parent Parent)){ Line+=" parent="+Name(Parent.Value); }
                    if(World.TryGetComponent(Entity,out C2 Link)){ Line+=" friend="+Name(Link.Friend)+" maybe="+(Link.Maybe is { } Maybe?Name(Maybe):"none")+" home="+World.GetSceneEntities(Link.Home).Length; }
                    Lines.Add(Line);
                }
                Lines.Sort(System.StringComparer.Ordinal);
                return Lines;
            }
            private static Entity Find(World World,int Value)=>All(World).First(Entity=>World.TryGetComponent(Entity,out C1 Found)&&Found.Value==Value);
            public static byte[] Save(out List<string> Expected){
                var World=new World();
                var Scene=Scenes.Level.Instantiate(World);
                World.TrySetComponent(Find(World,2),new C2 { Friend=Find(World,5),Maybe=Find(World,3),Home=Scene });
                World.TrySetComponent(Find(World,4),new C2 { Friend=Find(World,6),Maybe=null,Home=default });
                World.TrySetComponent(Find(World,5),new Transform { Position=new(7,8,9) });
                World.SetEntityEnabled(Find(World,3),false);
                World.Destroy(Find(World,6));
                Expected=Describe(World);
                return World.CaptureSnapshot(1,EventHash);
            }
            /// <summary>読み直した World の書き出しと、もう一度保存した物。Kind は 0 が空、1 が場面を読み込み済み、2 が番号のずれた World。</summary>
            public static List<string> Load(byte[] Snapshot,int Kind,out byte[] Again){
                var World=new World();
                if(Kind==2){ for(var Index=0;Index<9;Index++){ World.Create(new C1 { Value=100+Index }); } }
                if(Kind>0){ Scenes.Level.Instantiate(World); }
                var Result=World.RestoreSnapshot(Snapshot);
                if(!Result.Succeeded){ throw new System.InvalidOperationException(Result.Error.Message); }
                Again=World.CaptureSnapshot(1,EventHash);
                return Describe(World);
            }
        }
        public struct Touch:ISystem {
            public void Spawn(ref C1 Value){}
        }
        """;
    private const string Json="""
        {"schemaVersion":3,"namespace":"Sample.Scenes","className":"Level",
        "root":{"id":"00000000-0000-0000-0000-000000000001","name":"Level","components":[],"children":[
          {"id":"00000000-0000-0000-0001-000000000002","name":"N2","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":2,"U":0,"F":0} } },{"type":"Sample.C1","members":{"Value":2}},{"type":"Sample.C2","members":{}}],"children":[
            {"id":"00000000-0000-0000-0001-000000000003","name":"N3","components":[{"type":"AIGameEngine.Entities.Transform","members":{}},{"type":"Sample.C1","members":{"Value":3}}],"children":[
              {"id":"00000000-0000-0000-0001-000000000004","name":"N4","components":[{"type":"AIGameEngine.Entities.Transform","members":{}},{"type":"Sample.C1","members":{"Value":4}},{"type":"Sample.C2","members":{}}],"children":[]}]}]},
          {"id":"00000000-0000-0000-0001-000000000005","name":"N5","components":[{"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":5,"U":0,"F":0} } },{"type":"Sample.C1","members":{"Value":5}}],"children":[]},
          {"id":"00000000-0000-0000-0001-000000000006","name":"N6","components":[{"type":"AIGameEngine.Entities.Transform","members":{}},{"type":"Sample.C1","members":{"Value":6}}],"children":[]}]}}
        """;

    [Fact,Trait("Category","Unit")]
    public void Emit(){
        var Runner=SceneInstantiateEmitterSpec.CompileWith(Source,Json,0).GetType("Sample.Runner",throwOnError:true)!;
        object?[]Saved=[null];
        var Snapshot=(byte[])Runner.GetMethod("Save")!.Invoke(null,Saved)!;
        var Expected=(List<string>)Saved[0]!;
        //比べる元が、確かめたい形を含んでいること
        Assert.Equal(5,Expected.Count);
        Assert.Contains(Expected,static Line=>Line.StartsWith("n2 ",StringComparison.Ordinal)&&Line.Contains(" parent=root friend=n5 maybe=n3 home=",StringComparison.Ordinal));
        Assert.Contains(Expected,static Line=>Line.StartsWith("n3 ",StringComparison.Ordinal)&&Line.Contains(" on=False ",StringComparison.Ordinal)&&Line.EndsWith(" parent=n2",StringComparison.Ordinal));
        Assert.Contains(Expected,static Line=>Line.StartsWith("n4 ",StringComparison.Ordinal)&&Line.Contains(" parent=n3 friend=- maybe=none ",StringComparison.Ordinal));
        for(var Kind=0;Kind<3;Kind++){
            object?[]Loaded=[Snapshot,Kind,null];
            Assert.Equal(Expected,(List<string>)Runner.GetMethod("Load")!.Invoke(null,Loaded)!);
            //余分な物がいなかった World では、もう一度保存しても 1 バイトも変わらない
            if(Kind<2){ Assert.Equal(Snapshot,(byte[])Loaded[2]!); }
        }
    }
}
