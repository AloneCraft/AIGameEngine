using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Destruction;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Generated;
using CSharpGameEngine.Numerics;
using CSharpGameEngine.Runtime.Character;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Simulation;
using CSharpGameEngine.Runtime.Windows;
using CSharpGameEngine.World;
using Breaker=CSharpGameEngine.Destruction.Destruction;
namespace DestructionProbe;
/// <summary>確認で作る物の部品の組を教える。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Kinds:ISystem {
    public void Spawn(ref Transform Transform,ref Collider Collider,ref Destructible Destructible,ref DestructibleState Runtime){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity){}
    public void Spawn(ref Transform Transform,ref Collider Collider,ref RigidBody Body,ref PhysicsRotation Rotation,ref PhysicsVelocity Velocity,ref Destructible Destructible,ref DestructibleState Runtime){}
    public void Spawn(ref Transform Transform,ref StrainField Field,ref StrainFieldState Runtime){}
    public void Spawn(ref Transform Transform,ref ForceField Field,ref ForceFieldState Runtime){}
    public void Spawn(ref Transform Transform,ref CharacterMotion Motion,ref CharacterMotionState Moving,ref DestructionImpact Impact){}
}
/// <summary>サービスを受け取り、頼まれたことを 1 回だけ行う。</summary>
[SystemPhase(SystemPhase.FrameInput)]
internal struct Grab:IWorldSystem {
    internal static Action<Breaker>?Order;
    internal static Breaker?Service;
    public void Update(Breaker Destruction){
        Service=Destruction;
        Order?.Invoke(Destruction);
        Order=null;
    }
}
[SystemPhase(SystemPhase.PostPhysics)]
internal struct CountReset:IWorldSystem {
    public void Update(ref State State)=>Count.Pieces=Count.Fragments=0;
}
/// <summary>最後に進めたフレームの、破片の剛体と、破片の絵の数。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
[RunsAfter(typeof(CountReset))]
internal struct Count:ISystem {
    internal static int Pieces;
    internal static int Fragments;
    public void Update(in DestructiblePiece Piece,ref State State)=>Pieces++;
    public void Update(in DestructibleFragment Fragment,ref State State)=>Fragments++;
}
/// <summary>
/// 壊れる物を含む世界を保存し、別に起動した世界と同じ世界へ読み直す。割れる前の物と破片が両方現れたり、ひびや溜まったひずみを忘れたりせず、元の世界と同じように壊れ続けることを確かめる。
/// 引数が無ければ全部を行い、合わない数を終了コードにする。組の名前とファイルを渡すと、数だけをそのファイルに書く。
/// </summary>
internal static class Probe {
    private static readonly string EventHash=new('0',64);
    private static readonly (string Group,string Name,Action<Session> Body)[]Cases=[
        ("broken","割れた物を別の世界へ",BrokenFresh),
        ("broken","割れた後、割れる前へ戻す",BrokenToWhole),
        ("broken","割れる前へ戻してから、違う割れ方をする",BrokenAnotherWay),
        ("broken","作った直後へ戻す",BrokenToUnloaded),
        ("broken","もっと割れた後、少し割れた時へ戻す",BrokenDeeper),
        ("broken","動く物が割れた後を別の世界へ",BrokenMoving),
        ("broken","大きさを変え、下を固定した物",BrokenAnchored),
        ("broken","破片が消える時刻",Lifetime),
        ("broken","破片の数の上限",Budget),
        ("broken","区画に置いた物",BrokenCell),
        ("broken","素材が変わって戻せない物",BrokenUnfit),
        ("strain","溜まったひずみで割れる",Accumulated),
        ("strain","溜まったひずみが薄れる",Faded),
        ("strain","薄れないひずみ",Kept),
        ("strain","切れても離れない結合",Cracked),
        ("strain","載っているだけの重さを、衝撃と数えない",Resting),
        ("strain","触れ続ける人を、ぶつかり直したと数えない",Leaning),
        ("fields","ひずみの場は 1 回だけ",StrainOnce),
        ("fields","押す場は、同じ物を 1 回だけ",ForceOnce),
    ];
    private static int Main(string[]Arguments){
        Breaker.Register("Wall",Wall());
        var Passed=0;
        var Failed=0;
        foreach(var (Group,Name,Body) in Cases){
            if(Arguments.Length>0&&Arguments[0]!=Group){ continue; }
            using var Session=new Session();
            try{
                Body(Session);
                Passed++;
                Console.WriteLine($"ok   {Group}：{Name}");
            }catch(Exception Failure){
                Failed++;
                Console.WriteLine($"FAIL {Group}：{Name}：{Failure.Message}");
            }
        }
        if(Arguments.Length<2){ return Failed; }
        File.WriteAllText(Arguments[1],"{\"measures\":{\"passed\":"+Passed+",\"failed\":"+Failed+"}}");
        return 0;
    }
    private static readonly Logical.Vector3 Half=new(1,1,LogicalScalar.FromRatio(1,5));
    /// <summary>縦横に 4 つずつの箱へ割れる、幅 2 m、高さ 2 m、厚さ 40 cm の壁。割れ片の場所は、小数の精度によらない。</summary>
    private static PrefractureAsset Wall(int Count=16){
        var Boxes=Enumerable.Range(0,Count).Select(static Index=>{
            var Center=new Vector3((Index%4-1.5f)*0.5f,(Index/4-1.5f)*0.5f,0);
            return (Vector3[])[.. Enumerable.Range(0,8).Select(Corner=>Center+new Vector3(0.25f,0.25f,0.2f)*new Vector3((Corner&1)*2-1,(Corner>>1&1)*2-1,(Corner>>2&1)*2-1))];
        }).ToArray();
        Assert(PrefractureAssembler.TryAssemble(Boxes,"wall"+Count,new(Count,7,500,2000),out var Asset,out var Error)&&Asset is not null,Error);
        return Asset!;
    }
    /// <summary>どの結合も 1000 N·s で切れる壁。ひずみは薄れない。</summary>
    private static Destructible Settings()=>new(){
        FractureAsset="Wall",FragmentCount=16,Seed=7,BreakStrain=1000,ClusterStrengthScale=1,StrainDecay=0,DamagePropagation=0,Anchor=DestructibleAnchor.None,FragmentLifetime=0,FragmentBudget=0,
    };
    private static Collider Box(Logical.Vector3 Extents)=>new(){ Shape=ColliderShape.Box,HalfExtents=Extents };
    private static Transform At(LogicalScalar R,LogicalScalar U,LogicalScalar F)=>new(){ Position=new(R,U,F) };
    private static Entity Stand(Session Session,in Destructible Settings,int Up=50)=>
        Session.World.Create(At(0,Up,0),Box(Half),Settings,new DestructibleState());
    /// <summary>壁の右上を中心に、ひずみを加えて 1 フレーム進める。</summary>
    private static void Hit(Session Session,LogicalScalar Strain,LogicalScalar Radius,int Up=50)=>
        Session.Frame(Breaker=>Breaker.ApplyStrain(new(1,Up+1,0),Radius,Strain));
    private static DestructibleState Read(Session Session,Entity Wall){
        Assert(Session.World.TryGetComponent(Wall,out DestructibleState Runtime),"壁がない");
        return Runtime;
    }
    /// <summary>破片の番号と、その中の割れ片。破片の Entity の数が合うことも確かめる。</summary>
    private static string Pieces(Session Session,Entity Wall){
        Assert(Session.Service.TryGetState(Wall,out var Fracture),"壁の割れ方が分からない");
        var Live=Fracture.Pieces.ToArray();
        var Bodies=0;
        if(!Fracture.IsWhole){ Bodies=Live.Length; }
        Assert(Session.PieceCount==Bodies,$"破片の剛体が {Bodies} 個のはずが {Session.PieceCount} 個");
        var Fragments=Live.Sum(static Piece=>Piece.Fragments.Count);
        Assert(Session.FragmentCount==Fragments,$"破片の絵が {Fragments} 個のはずが {Session.FragmentCount} 個");
        var Expected=Bodies;
        if(Fracture.IsWhole){ Expected=1; }
        Assert(Session.Physics.BodyCount==Expected,$"当たりが {Expected} 個のはずが {Session.Physics.BodyCount} 個");
        foreach(var Piece in Live){
            var Body=Session.Service.PieceBody(Wall,Piece.Id);
            Assert(Session.World.IsAlive(Body)&&Session.Service.Owns(Body),$"破片 {Piece.Id} の剛体を引けない");
            foreach(var Fragment in Piece.Fragments){
                Assert(Session.World.TryGetComponent(Session.Service.FragmentEntity(Wall,Fragment),out DestructibleFragment Visual)&&Visual.Body==Body,$"割れ片 {Fragment} の絵が、破片 {Piece.Id} に付いていない");
            }
        }
        return string.Join(";",Live.Select(static Piece=>$"{Piece.Id}:{string.Join(",",Piece.Fragments)}"));
    }
    /// <summary>2 つの世界を並べて進め、状態の要約値が一致し続けることを確かめる。</summary>
    private static void Together(Session Session,Session Other,int Frames){
        for(var Index=0;Index<Frames;Index++){
            Session.Frame();
            Other.Frame();
            Assert(StateOf(Session)==StateOf(Other),$"{Index+1} フレーム後の状態が違う");
        }
    }
    private static string StateOf(Session Session){
        Assert(EcsSnapshotArtifactCodec.TryRead(Session.Save(),World.SnapshotSchemaFingerprint,out var Document,out _),"保存を読めない");
        return Document!.StateHash;
    }
    /// <summary>別に起動した世界。元の世界とティックの番号が違っていても、続きは同じになる。</summary>
    private static Session Fresh(byte[]Saved,int Before=7){
        var Other=new Session();
        for(var Index=0;Index<Before;Index++){ Other.Frame(); }
        Other.Restore(Saved);
        return Other;
    }
    private static void BrokenFresh(Session Session){
        var Settled=Settings();
        var Wall=Stand(Session,Settled);
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(5);
        var Before=Read(Session,Wall);
        Assert(Before.Broken&&Before.Pieces is >1 and <16&&Before.BreakSerial==1,$"一部だけ割れるはずが、破片が {Before.Pieces} 個");
        using var Other=Fresh(Session.Save());
        Assert(Read(Other,Wall).Equals(Before),"読み直した直後の、壊れた知らせが違う");
        Together(Session,Other,20);
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"破片が違う");
        // 続けて割っても、同じ割れ方になる。
        Hit(Session,4000,3,49);
        Hit(Other,4000,3,49);
        Together(Session,Other,20);
        Assert(Read(Session,Wall).Pieces>Before.Pieces,"続けて割れない");
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"続けて割った破片が違う");
    }
    private static void BrokenToWhole(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        var Saved=Session.Save();
        var Whole=Pieces(Session,Wall);
        Hit(Session,9000,1);
        Session.Frames(5);
        var First=Pieces(Session,Wall);
        Assert(First!=Whole,"割れない");
        for(var Time=0;Time<2;Time++){
            Session.Restore(Saved);
            Session.Frames(3);
            Assert(Pieces(Session,Wall)==Whole&&!Read(Session,Wall).Broken&&Read(Session,Wall).BreakSerial==0,"割れる前に戻らない");
            Hit(Session,9000,1);
            Session.Frames(5);
            Assert(Pieces(Session,Wall)==First,"戻した後の割れ方が違う");
        }
    }
    private static void BrokenAnotherWay(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        var Saved=Session.Save();
        Hit(Session,9000,1);
        Session.Frames(5);
        Session.Restore(Saved);
        // 戻した次のティックに割る。
        Hit(Session,5000,3);
        using var Other=Fresh(Saved);
        Hit(Other,5000,3);
        Session.Frames(5);
        Other.Frames(5);
        Assert(Read(Session,Wall).Pieces==16,"全部には割れない");
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"同じ世界と別の世界で割れ方が違う");
    }
    private static void BrokenToUnloaded(Session Session){
        var Wall=Stand(Session,Settings());
        var Saved=Session.Save();
        Session.Frames(3);
        var Whole=Pieces(Session,Wall);
        Hit(Session,9000,1);
        Session.Frames(5);
        Session.Restore(Saved);
        Session.Frames(3);
        Assert(Pieces(Session,Wall)==Whole,"割れる前に戻らない");
        Hit(Session,9000,1);
        Session.Frames(2);
        Assert(Read(Session,Wall).Broken,"戻した後に割れない");
        _=Pieces(Session,Wall);
    }
    private static void BrokenDeeper(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(5);
        var Saved=Session.Save();
        var Little=Pieces(Session,Wall);
        Hit(Session,5000,3);
        Session.Frames(5);
        var Deep=Pieces(Session,Wall);
        Assert(Deep!=Little,"続けて割れない");
        Session.Restore(Saved);
        Session.Frames(1);
        Assert(Pieces(Session,Wall)==Little,"少し割れた時に戻らない");
        Session.Restore(Saved);
        Hit(Session,5000,3);
        Session.Frames(5);
        Assert(Pieces(Session,Wall)==Deep,"戻した後の割れ方が違う");
    }
    private static void BrokenMoving(Session Session){
        var Wall=Session.World.Create(At(0,50,0),Box(Half),new RigidBody { Mass=800,GravityFactor=LogicalScalar.FromRatio(1,2),LinearDamping=LogicalScalar.FromRatio(1,10) },new PhysicsRotation { Value=LogicalQuaternion.Identity },
            new PhysicsVelocity { Linear=new(2,0,0),Angular=new(0,0,1) },Settings(),new DestructibleState());
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(5);
        Assert(Read(Session,Wall).Pieces is >1 and <16,"一部だけ割れない");
        using var Other=Fresh(Session.Save());
        Together(Session,Other,10);
        Hit(Session,9000,6,49);
        Hit(Other,9000,6,49);
        Together(Session,Other,30);
        Assert(Read(Session,Wall).Pieces==16,"続けて割れない");
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"破片が違う");
    }
    private static void BrokenAnchored(Session Session){
        var Settled=Settings();
        Settled.Anchor=DestructibleAnchor.Bottom;
        var Wall=Session.World.Create(new Transform { Position=new(0,50,0),Scale=new(2,LogicalScalar.FromRatio(1,2),1) },Box(Half),Settled,new DestructibleState());
        Session.Frames(3);
        Session.Frame(static Breaker=>Breaker.ApplyStrain(new(2,LogicalScalar.FromRatio(101,2),0),2,4000));
        Session.Frames(5);
        Assert(Read(Session,Wall) is { Pieces:>1 and <16 } First&&First.LoosePieces<First.Pieces,"下の破片が残らない");
        using var Other=Fresh(Session.Save());
        // 物理は接触の計算の控えを保存しないので、積み重なった物の場所は、壊れる物でなくても 1 mm ほど違う。割れ方は同じになる。
        Session.Frame();
        Other.Frame();
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"破片が違う");
        Assert(Session.Service.TryGetState(Wall,out var Fracture),"壁の割れ方が分からない");
        foreach(var Piece in Fracture.Pieces){
            Transform There=default;
            Assert(Session.World.TryGetComponent(Session.Service.PieceBody(Wall,Piece.Id),out Transform Here)&&Other.World.TryGetComponent(Other.Service.PieceBody(Wall,Piece.Id),out There),$"破片 {Piece.Id} の剛体がない");
            Assert((Here.Position-There.Position).LengthSquared<LogicalScalar.FromRatio(4,1000000),$"破片 {Piece.Id} の場所が {Here.Position-There.Position} だけ違う");
        }
        foreach(var Target in (ReadOnlySpan<Session>)[Session,Other]){ Target.Frame(static Breaker=>Breaker.ApplyStrain(new(0,50,0),10,9000)); }
        Session.Frames(2);
        Other.Frames(2);
        Assert(Read(Session,Wall).Pieces==16&&Read(Session,Wall).LoosePieces<16,"続けて割れない");
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"破片が違う");
    }
    private static void Lifetime(Session Session){
        var Settled=Settings();
        Settled.FragmentLifetime=LogicalScalar.FromRatio(1,2);
        var Wall=Stand(Session,Settled);
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(10);
        var Pieces1=Read(Session,Wall).Pieces;
        Hit(Session,9000,6,49);
        Session.Frames(5);
        Assert(Read(Session,Wall).Pieces>Pieces1,"続けて割れない");
        using var Other=Fresh(Session.Save(),40);
        Together(Session,Other,40);
        Assert(Read(Session,Wall).Pieces==0&&Session.FragmentCount==0&&Other.FragmentCount==0,"破片が消えない");
        // 全部消えた後を読み直しても、壁は戻って来ない。
        using var Empty=Fresh(Session.Save());
        Together(Session,Empty,5);
        Assert(Empty.FragmentCount==0&&Empty.Physics.BodyCount==0&&Read(Empty,Wall).Broken,"消えた壁が戻って来た");
    }
    private static void Budget(Session Session){
        var Settled=Settings();
        Settled.FragmentBudget=5;
        var Wall=Stand(Session,Settled);
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(2);
        using var Other=Fresh(Session.Save());
        Hit(Session,9000,6);
        Hit(Other,9000,6);
        Together(Session,Other,5);
        Assert(Read(Session,Wall).Pieces==5,$"破片が 5 個のはずが {Read(Session,Wall).Pieces} 個");
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"残った破片が違う");
    }
    private static readonly WorldCellId Cell=new(StableId.New());
    private static readonly PersistentEntityId Ground=new(StableId.New());
    private static void BrokenCell(Session Session){
        var Wall=Stand(Session,Settings());
        Session.World.AttachToCell(Cell,Ground,Wall);
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(5);
        var Saved=Session.Save();
        var Before=Read(Session,Wall);
        var Little=Pieces(Session,Wall);
        using var Other=new Session();
        // 区画の場面は、読み直す前に読み込まれている。
        var There=Stand(Other,Settings());
        Other.World.AttachToCell(Cell,Ground,There);
        Other.Frames(4);
        Other.Restore(Saved);
        Other.Frames(1);
        Assert(Pieces(Other,There)==Little&&Read(Other,There).Equals(Before),"別の世界で、割れた時の状態に戻らない");
        Hit(Session,5000,3);
        Hit(Other,5000,3);
        Session.Frames(5);
        Other.Frames(5);
        Assert(Pieces(Session,Wall)!=Little&&Pieces(Other,There)==Pieces(Session,Wall),"続けて割った破片が違う");
        Session.Restore(Saved);
        Session.Frames(1);
        Assert(Pieces(Session,Wall)==Little&&Read(Session,Wall).Equals(Before),"同じ世界で、割れた時の状態に戻らない");
    }
    private static void BrokenUnfit(Session Session){
        Breaker.Register("Changing",Wall());
        var Settled=Settings();
        Settled.FractureAsset="Changing";
        var Wall1=Stand(Session,Settled);
        Session.Frames(3);
        Hit(Session,9000,1);
        Session.Frames(5);
        Assert(Read(Session,Wall1).Broken,"割れない");
        Breaker.Register("Changing",Wall(8));
        var Usual=Console.Error;
        using var Written=new StringWriter();
        Console.SetError(Written);
        try{
            using var Other=Fresh(Session.Save());
            Other.Frames(10);
            Assert(Read(Other,Wall1).Problem is { }Problem&&Problem.Contains("DST012",StringComparison.Ordinal),"戻せないことを知らせない");
            Assert(Written.ToString().Split("DST012").Length==2,"戻せない知らせが 1 回でない");
        }finally{ Console.SetError(Usual); }
    }
    private static void Accumulated(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        Hit(Session,900,6);
        Session.Frames(5);
        Assert(!Read(Session,Wall).Broken,"1 回で割れた");
        var Saved=Session.Save();
        using var Other=Fresh(Saved);
        Hit(Session,900,6);
        Hit(Other,900,6);
        Together(Session,Other,5);
        Assert(Read(Session,Wall).Broken,"2 回でも割れない");
        // 叩く前の世界へ戻したら、ひずみも戻る。
        Session.Restore(Saved);
        Session.Frames(1);
        Assert(!Read(Session,Wall).Broken&&Session.Service.TryGetState(Wall,out var Fracture)&&Highest(Fracture)>LogicalScalar.FromInt64(500)&&Highest(Fracture)<LogicalScalar.FromInt64(900),"溜まったひずみが戻らない");
    }
    private static LogicalScalar Highest(FractureState Fracture)=>Enumerable.Range(0,Fracture.Asset.Bonds.Count).Max(Fracture.InternalStrainOf);
    private static void Faded(Session Session){
        var Settled=Settings();
        Settled.StrainDecay=1;
        var Wall=Stand(Session,Settled);
        Session.Frames(3);
        Hit(Session,900,6);
        Session.Frames(17);
        using var Other=Fresh(Session.Save());
        for(var Index=0;Index<16;Index++){
            Session.Frames(60);
            Other.Frames(60);
            Assert(Session.Service.TryGetState(Wall,out var First),"壁の割れ方が分からない");
            var Left=Highest(First);
            Assert(Other.Service.TryGetState(Wall,out var Second)&&Enumerable.Range(0,First.Asset.Bonds.Count).All(Bond=>First.InternalStrainOf(Bond)==Second.InternalStrainOf(Bond)),$"{Index+1} 秒後の、残ったひずみが違う");
            Assert(StateOf(Session)==StateOf(Other),$"{Index+1} 秒後の状態が違う");
            if(Index!=2){ continue; }
            Assert(Left>LogicalScalar.Zero&&Left<LogicalScalar.FromInt64(50),$"3 秒ほどで {Left} のひずみが残った");
            // 途中の保存からも、同じに続く。
            using var Third=Fresh(Session.Save());
            Hit(Third,900,6);
            Assert(!Read(Third,Wall).Broken,"薄れたのに割れた");
        }
        Assert(Session.Service.TryGetState(Wall,out var Last)&&Highest(Last).IsZero,"古いひずみが消えない");
    }
    private static void Kept(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        Hit(Session,900,6);
        Session.Frames(1500);
        using var Other=Fresh(Session.Save());
        Together(Session,Other,2);
        Hit(Session,900,6);
        Hit(Other,900,6);
        Together(Session,Other,3);
        Assert(Read(Session,Wall).Broken,"薄れないはずのひずみが消えた");
    }
    private static void Cracked(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        // 1 本だけ切っても、ほかの結合でつながっている。
        var Bond=-1;
        Session.Frame(Breaker=>{
            Assert(Breaker.TryGetState(Wall,out var Fracture),"壁の割れ方が分からない");
            Bond=Enumerable.Range(0,Fracture.Asset.Bonds.Count).First(Index=>{
                var Pair=Fracture.Asset.Bonds[Index];
                return Fracture.Asset.Bonds.Count(Other=>Other.FirstFragment==Pair.FirstFragment||Other.SecondFragment==Pair.FirstFragment)>1
                    &&Fracture.Asset.Bonds.Count(Other=>Other.FirstFragment==Pair.SecondFragment||Other.SecondFragment==Pair.SecondFragment)>1;
            });
            Fracture.AddStrain(Bond,2000);
        });
        Session.Frames(2);
        Assert(Read(Session,Wall) is { Broken:false,BrokenBonds:1,BreakSerial:1 },$"結合が 1 本だけ切れない（{Read(Session,Wall).BrokenBonds} 本）");
        using var Other=Fresh(Session.Save());
        Together(Session,Other,3);
        Assert(Other.Service.TryGetState(Wall,out var Fracture)&&Fracture.IsBondBroken(Bond)&&Fracture.BrokenBondCount==1&&Fracture.IsWhole,"切れた結合を忘れた");
        Hit(Session,9000,1);
        Hit(Other,9000,1);
        Together(Session,Other,5);
        Assert(Pieces(Session,Wall)==Pieces(Other,Wall),"続けて割った破片が違う");
    }
    private static void Resting(Session Session){
        var Settled=Settings();
        Settled.BreakStrain=100000;
        var Wall=Stand(Session,Settled);
        // 壁の上に、200 kg の箱を静かに載せる。
        var Side=LogicalScalar.FromRatio(1,5);
        Session.World.Create(At(0,51+Side,0),Box(new(Side,Side,Side)),new RigidBody { Mass=200,AllowSleep=false },new PhysicsRotation { Value=LogicalQuaternion.Identity },PhysicsVelocity.Zero);
        Session.Frames(60);
        Assert(Session.Service.TryGetState(Wall,out var Fracture),"壁の割れ方が分からない");
        var Before=Highest(Fracture);
        Session.Frames(10);
        Assert(Highest(Fracture)==Before,"載っているだけで、ひずみが溜まった");
        var Saved=Session.Save();
        foreach(var Same in (ReadOnlySpan<bool>)[false,true]){
            using var Other=Fresh(Saved);
            var Target=Other;
            if(Same){
                Target=Session;
                Session.Restore(Saved);
            }
            Target.Frames(10);
            Assert(Target.Service.TryGetState(Wall,out var After)&&Highest(After)==Before,$"読み直しただけで、ひずみが {Before} から {Highest(After)} に増えた");
        }
    }
    private static void Leaning(Session Session){
        var Settled=Settings();
        Settled.BreakStrain=100000;
        var Wall=Stand(Session,Settled);
        // 壁の正面に触れ、奥へ進もうとし続ける人。動かす System は無いので、その場で押し続ける。
        Session.World.Create(At(0,50,-Half.F-LogicalScalar.FromRatio(35,100)),new CharacterMotion(),new CharacterMotionState { Velocity=new(0,0,5) },new DestructionImpact());
        Session.Frames(20);
        Assert(Session.Service.TryGetState(Wall,out var Fracture),"壁の割れ方が分からない");
        var Before=Highest(Fracture);
        Assert(Before>LogicalScalar.Zero,"人が壁を押していない");
        Session.Frames(10);
        Assert(Highest(Fracture)==Before,"触れ続けるだけで、ひずみが溜まった");
        var Saved=Session.Save();
        using var Other=Fresh(Saved);
        Together(Session,Other,10);
        Assert(Other.Service.TryGetState(Wall,out var After)&&Highest(After)==Before,$"読み直しただけで、ひずみが {Before} から {Highest(After)} に増えた");
        Session.Restore(Saved);
        Session.Frames(10);
        Assert(Session.Service.TryGetState(Wall,out After)&&Highest(After)==Before,$"戻しただけで、ひずみが {Before} から {Highest(After)} に増えた");
    }
    private static void StrainOnce(Session Session){
        var Wall=Stand(Session,Settings());
        Session.Frames(3);
        Session.World.Create(At(1,51,0),new StrainField { Radius=6,Strain=900 },new StrainFieldState());
        Session.Frames(5);
        Assert(!Read(Session,Wall).Broken,"1 回で割れた");
        using var Other=Fresh(Session.Save());
        Together(Session,Other,5);
        Assert(!Read(Other,Wall).Broken,"読み直すと、もう 1 回作用した");
    }
    private static void ForceOnce(Session Session){
        var Ball=Session.World.Create(At(1,50,0),new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,4) },new RigidBody { Mass=10,GravityFactor=0 },new PhysicsRotation { Value=LogicalQuaternion.Identity },PhysicsVelocity.Zero);
        Session.Frames(3);
        var Field=Session.World.Create(At(0,50,0),new ForceField { Radius=20,Speed=2 },new ForceFieldState());
        Session.Frames(5);
        Assert(Session.World.TryGetComponent(Ball,out PhysicsVelocity Before)&&Before.Linear.R>LogicalScalar.One&&Before.Linear.R<LogicalScalar.FromInt64(2),"押されていない");
        var Saved=Session.Save();
        // 保存した後に近づいた物も、押す。
        var Late=Session.World.Create(At(-1,50,0),new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,4) },new RigidBody { Mass=10,GravityFactor=0 },new PhysicsRotation { Value=LogicalQuaternion.Identity },PhysicsVelocity.Zero);
        Session.Frames(5);
        Assert(Session.World.TryGetComponent(Field,out ForceFieldState Pushed)&&Pushed.Pushed==2&&Session.World.TryGetComponent(Late,out PhysicsVelocity Second)&&Second.Linear.R<LogicalScalar.Zero,"後から来た物を押さない");
        using var Other=Fresh(Saved);
        foreach(var Target in (ReadOnlySpan<Session>)[Other,Session]){
            if(Target==Session){ Session.Restore(Saved); }
            Target.Frames(5);
            Assert(Target.World.TryGetComponent(Ball,out PhysicsVelocity After)&&After.Linear==Before.Linear,"読み直すと、もう 1 回押した");
            Assert(Target.World.TryGetComponent(Field,out Pushed)&&Pushed.Pushed==1,$"押した数が 1 のはずが {Pushed.Pushed}");
            Late=Target.World.Create(At(-1,50,0),new Collider { Shape=ColliderShape.Sphere,Radius=LogicalScalar.FromRatio(1,4) },new RigidBody { Mass=10,GravityFactor=0 },new PhysicsRotation { Value=LogicalQuaternion.Identity },PhysicsVelocity.Zero);
            Target.Frames(5);
            Assert(Target.World.TryGetComponent(Late,out Second)&&Second.Linear.R<LogicalScalar.Zero,"読み直した後に来た物を押さない");
        }
    }
    private static void Assert(bool Condition,string Message){ if(!Condition){ throw new InvalidOperationException(Message); } }
    private sealed class Session:IDisposable {
        private readonly EngineHost Host=new();
        private State State;
        private GeneratedSystemSet Systems;
        private FixedTickScheduler Ticks;
        private Breaker?Held;
        internal Session(){
            this.State=this.Host.CreateState();
            this.Ticks=this.Host.FixedTicks;
            this.State.Enabled=true;
            this.State.ExecutionMode=EngineExecutionMode.Runtime;
        }
        internal ref World World=>ref this.Host.World;
        internal DeterministicPhysicsWorld Physics=>(DeterministicPhysicsWorld)this.Host.Physics.World(ReferenceFrameId.Root);
        internal Breaker Service=>this.Held??throw new InvalidOperationException("まだ 1 フレームも進んでいない");
        internal int PieceCount { get;private set; }
        internal int FragmentCount { get;private set; }
        internal byte[]Save()=>this.World.CaptureSnapshot(1,EventHash);
        internal void Restore(byte[]Saved){
            var Result=this.World.RestoreSnapshot(Saved);
            Assert(Result.Succeeded,Result.Error.ToString());
        }
        internal void Frames(int Count){
            for(var Index=0;Index<Count;Index++){ this.Frame(); }
        }
        /// <summary>1 ティックの長さのフレームを 1 つ進める。<paramref name="Order"/> は、そのフレームの始めに行う。</summary>
        internal void Frame(Action<Breaker>?Order=null){
            Grab.Order=Order;
            GeneratedGameLoop.RunFrame(ref this.State,ref this.Systems,ref this.Ticks,1000L,1000L*this.State.FixedTickRate,this.Host);
            this.Held=Grab.Service;
            (this.PieceCount,this.FragmentCount)=(Count.Pieces,Count.Fragments);
        }
        public void Dispose(){
            GeneratedGameLoop.Shutdown(ref this.State,ref this.Systems,this.Host);
            this.Host.Dispose();
        }
    }
}
