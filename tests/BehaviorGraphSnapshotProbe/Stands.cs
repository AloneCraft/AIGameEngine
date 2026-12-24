using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Behaviour;
using CSharpGameEngine.Runtime.Simulation;
namespace BehaviorGraphSnapshotProbe;
/// <summary>確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform){}
    public void Spawn(ref 見回り Graph,ref BehaviorGraphRuntime<見回り> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 守り Graph,ref BehaviorGraphRuntime<守り> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 同時 Graph,ref BehaviorGraphRuntime<同時> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 繰り返し Graph,ref BehaviorGraphRuntime<繰り返し> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 間を空ける Graph,ref BehaviorGraphRuntime<間を空ける> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 時間切れ Graph,ref BehaviorGraphRuntime<時間切れ> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 中のグラフ Graph,ref BehaviorGraphRuntime<中のグラフ> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 外のグラフ Graph,ref BehaviorGraphRuntime<外のグラフ> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 名前替え Graph,ref BehaviorGraphRuntime<名前替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 替える中 Graph,ref BehaviorGraphRuntime<替える中> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 中の名前替え Graph,ref BehaviorGraphRuntime<中の名前替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 前に足す Graph,ref BehaviorGraphRuntime<前に足す> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 同時に足す Graph,ref BehaviorGraphRuntime<同時に足す> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 並べ替え Graph,ref BehaviorGraphRuntime<並べ替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 済んだ所を消す Graph,ref BehaviorGraphRuntime<済んだ所を消す> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 今の所を消す Graph,ref BehaviorGraphRuntime<今の所を消す> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 行動替え Graph,ref BehaviorGraphRuntime<行動替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref 種類替え Graph,ref BehaviorGraphRuntime<種類替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
    public void Spawn(ref つなぎ替え Graph,ref BehaviorGraphRuntime<つなぎ替え> Runtime,ref 値 Values,ref 甲 First,ref 乙 Second,ref 丙 Third,ref 記録 Record){}
}
internal static partial class Probe {
    /// <summary>グラフの名前、作り方、進み具合の読み方。</summary>
    private static readonly (string Graph,Func<Session,Entity>Make,Func<Session,Entity,string>Progress)[]Stands=[
        ("見回り",static Session=>Session.World.Create(new 見回り(),new BehaviorGraphRuntime<見回り>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<見回り> Runtime)?Progress(Runtime,NamesOf<見回り>()):"無い"),
        ("守り",static Session=>Session.World.Create(new 守り(),new BehaviorGraphRuntime<守り>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<守り> Runtime)?Progress(Runtime,NamesOf<守り>()):"無い"),
        ("同時",static Session=>Session.World.Create(new 同時(),new BehaviorGraphRuntime<同時>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<同時> Runtime)?Progress(Runtime,NamesOf<同時>()):"無い"),
        ("繰り返し",static Session=>Session.World.Create(new 繰り返し(),new BehaviorGraphRuntime<繰り返し>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<繰り返し> Runtime)?Progress(Runtime,NamesOf<繰り返し>()):"無い"),
        ("間を空ける",static Session=>Session.World.Create(new 間を空ける(),new BehaviorGraphRuntime<間を空ける>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<間を空ける> Runtime)?Progress(Runtime,NamesOf<間を空ける>()):"無い"),
        ("時間切れ",static Session=>Session.World.Create(new 時間切れ(),new BehaviorGraphRuntime<時間切れ>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<時間切れ> Runtime)?Progress(Runtime,NamesOf<時間切れ>()):"無い"),
        ("中のグラフ",static Session=>Session.World.Create(new 中のグラフ(),new BehaviorGraphRuntime<中のグラフ>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<中のグラフ> Runtime)?Progress(Runtime,NamesOf<中のグラフ>()):"無い"),
        ("外のグラフ",static Session=>Session.World.Create(new 外のグラフ(),new BehaviorGraphRuntime<外のグラフ>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<外のグラフ> Runtime)?Progress(Runtime,NamesOf<外のグラフ>()):"無い"),
        ("名前替え",static Session=>Session.World.Create(new 名前替え(),new BehaviorGraphRuntime<名前替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<名前替え> Runtime)?Progress(Runtime,NamesOf<名前替え>()):"無い"),
        ("替える中",static Session=>Session.World.Create(new 替える中(),new BehaviorGraphRuntime<替える中>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<替える中> Runtime)?Progress(Runtime,NamesOf<替える中>()):"無い"),
        ("中の名前替え",static Session=>Session.World.Create(new 中の名前替え(),new BehaviorGraphRuntime<中の名前替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<中の名前替え> Runtime)?Progress(Runtime,NamesOf<中の名前替え>()):"無い"),
        ("前に足す",static Session=>Session.World.Create(new 前に足す(),new BehaviorGraphRuntime<前に足す>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<前に足す> Runtime)?Progress(Runtime,NamesOf<前に足す>()):"無い"),
        ("同時に足す",static Session=>Session.World.Create(new 同時に足す(),new BehaviorGraphRuntime<同時に足す>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<同時に足す> Runtime)?Progress(Runtime,NamesOf<同時に足す>()):"無い"),
        ("並べ替え",static Session=>Session.World.Create(new 並べ替え(),new BehaviorGraphRuntime<並べ替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<並べ替え> Runtime)?Progress(Runtime,NamesOf<並べ替え>()):"無い"),
        ("済んだ所を消す",static Session=>Session.World.Create(new 済んだ所を消す(),new BehaviorGraphRuntime<済んだ所を消す>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<済んだ所を消す> Runtime)?Progress(Runtime,NamesOf<済んだ所を消す>()):"無い"),
        ("今の所を消す",static Session=>Session.World.Create(new 今の所を消す(),new BehaviorGraphRuntime<今の所を消す>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<今の所を消す> Runtime)?Progress(Runtime,NamesOf<今の所を消す>()):"無い"),
        ("行動替え",static Session=>Session.World.Create(new 行動替え(),new BehaviorGraphRuntime<行動替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<行動替え> Runtime)?Progress(Runtime,NamesOf<行動替え>()):"無い"),
        ("種類替え",static Session=>Session.World.Create(new 種類替え(),new BehaviorGraphRuntime<種類替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<種類替え> Runtime)?Progress(Runtime,NamesOf<種類替え>()):"無い"),
        ("つなぎ替え",static Session=>Session.World.Create(new つなぎ替え(),new BehaviorGraphRuntime<つなぎ替え>(),new 値(),new 甲(),new 乙(),new 丙(),new 記録()),
            static (Session,Entity)=>Session.World.TryGetComponent(Entity,out BehaviorGraphRuntime<つなぎ替え> Runtime)?Progress(Runtime,NamesOf<つなぎ替え>()):"無い"),
    ];
}
