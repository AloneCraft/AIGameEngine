using System.Security.Cryptography;
using System.Text;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Core;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>当たりのある物を置いただけのゲームで、選んだ層の物だけが水をせき止め、動かせるかを測る。</summary>
internal static class GateGame {
    private static readonly string EventHash=new('0',64);
    private static readonly PhysicsLayer Doors=new(3);
    private static readonly PhysicsLayer Crates=new(5);
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Tenth=LogicalScalar.FromRatio(1,10);
    private const int Columns=64;
    /// <summary>16 m×4 m の範囲。板は中心にあり、板の左右のマスは 31 と 32。</summary>
    private static WaterFlow Pool()=>new(){ Width=16,Length=4,Blocks=PhysicsLayerMask.FromLayer(Doors.Value) };
    private static Transform At(Logical.Vector3 Place)=>new(){ Position=Place };
    private static Collider Door(bool Trigger=false)=>WaterBodyProbe.Session.Box(Tenth,1,3) with{ Layer=Doors,IsTrigger=Trigger };
    internal static void Run(SortedDictionary<string,object>Measures){
        Layers(Measures);
        Floating(Measures);
        Opening(Measures);
        Resume(Measures);
        Far(Measures);
    }
    /// <summary>板の右にある水の、全部の桁を足した値。左の端から水を出し続ける。</summary>
    private static Int128 Right(Session Session,Entity Water,int From=34){
        Int128 Sum=0;
        var Cells=Session.Cells(Water).Depth!;
        for(var Index=0;Index<Cells.Length;Index++){
            if(Index%(Columns+2)-1>=From){ Sum+=Cells[Index].Raw.Value; }
        }
        return Sum;
    }
    private static Int128 Total(Session Session,Entity Water)=>Right(Session,Water,-1);
    private static Entity Build(Session Session,Logical.Vector3 Origin,WaterFlow Flow,Collider Door,out Entity Board){
        var Water=Session.Water(At(Origin),Flow);
        Session.Source(Origin+new Logical.Vector3(-6,1,0),new(){ Rate=2,Radius=1 });
        Board=Session.Board(At(Origin+new Logical.Vector3(0,1,0)),Door);
        return Water;
    }
    private static void Layers(SortedDictionary<string,object>Measures){
        float Leak(WaterFlow Flow,Collider Door){
            using Session Session=new();
            var Water=Build(Session,default,Flow,Door,out _);
            Session.Step(60*8);
            return (float)Right(Session,Water)/4294967296/16;
        }
        // 8 秒で 16 m³ 入る。右の半分に入った量を m³ で測る。
        Measures["closedLeak"]=Leak(Pool(),Door());
        Measures["closedTurnedLeak"]=Leak(Pool(),Door() with{ Center=new(0,-Tenth*2,0) });
        Measures["notChosenPasses"]=Leak(Pool() with{ Blocks=PhysicsLayerMask.None },Door())>2;
        Measures["otherLayerPasses"]=Leak(Pool() with{ Blocks=PhysicsLayerMask.FromLayer(4) },Door())>2;
        Measures["triggerPasses"]=Leak(Pool(),Door(true))>2;
    }
    /// <summary>選んだ層の物だけが浮く。せき止める物は、選んであっても浮かない。</summary>
    private static void Floating(SortedDictionary<string,object>Measures){
        bool Floats(PhysicsLayerMask Affects,PhysicsLayerMask Blocks){
            using Session Session=new();
            Session.Water(At(default),new(){ Width=8,Length=8,StartsWithWater=true,StartLevel=1,Affects=Affects,Blocks=Blocks });
            var Crate=Session.Body(At(new(0,1,0)),WaterBodyProbe.Session.Box(Tenth*3,Tenth*2,Half) with{ Layer=Crates },120);
            Session.Step(180);
            return Session.Read(Crate).Position.U>Half;
        }
        var Own=PhysicsLayerMask.FromLayer(Crates.Value);
        Measures["floatsWhenChosen"]=Floats(Own,PhysicsLayerMask.None);
        Measures["sinksWhenNotChosen"]=!Floats(PhysicsLayerMask.FromLayer(Doors.Value),PhysicsLayerMask.None);
        Measures["blockerDoesNotFloat"]=!Floats(PhysicsLayerMask.All,Own);
    }
    /// <summary>門を閉じてためる。上げると流れ、下ろすと止まり、消すとまた流れる。水源を止めた後の総量は変わらない。</summary>
    private static void Opening(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Water=Session.Water(At(default),Pool() with{ StartsWithWater=false });
        var Tap=Session.Source(new(-6,1,0),new(){ Rate=4,Radius=1 });
        var Board=Session.Board(At(new(0,1,0)),Door());
        Session.Step(60*4);
        Session.World.TrySetComponent(Tap,new WaterSource { Rate=0 });
        Session.Step(2);
        var Before=Total(Session,Water);
        var Changed=0;
        void Move(int Ticks,Func<int,LogicalScalar>Height){
            var Index=0;
            for(;Index<Ticks;Index++){
                Session.World.TrySetComponent(Board,At(new(0,Height(Index),0)));
                Session.Step(1);
                if(Total(Session,Water)!=Before){ Changed++; }
            }
        }
        Measures["heldBack"]=Right(Session,Water)==0;
        // 1 秒で 0.5 m 上げ、4 秒待つ。
        Move(60,static Index=>1+LogicalScalar.FromRatio(Index+1,120));
        Move(30,static _=>LogicalScalar.FromRatio(3,2));
        var Opened=Right(Session,Water);
        Measures["opensCubicMetres"]=(float)Opened/4294967296/16;
        // 1 秒で下ろす。下ろした後は、右の量が変わらない。
        Move(60,static Index=>LogicalScalar.FromRatio(3,2)-LogicalScalar.FromRatio(Index+1,120));
        var Closed=Right(Session,Water,33);
        Move(120,static _=>1);
        Measures["closesAgain"]=Right(Session,Water,33)==Closed;
        Session.World.Destroy(Board);
        Session.Step(180);
        if(Total(Session,Water)!=Before){ Changed++; }
        Measures["flowsWhenRemoved"]=Right(Session,Water)>Closed;
        Measures["totalChangedTicks"]=Changed;
        Measures["faults"]=Session.Faults;
    }
    /// <summary>門が動いている途中で保存し、続けた場合と、復元して続けた場合を、毎ティック比べる。</summary>
    private static void Resume(SortedDictionary<string,object>Measures){
        using Session Session=new();
        var Water=Build(Session,default,Pool(),Door(),out var Board);
        WorldCellId Cell=new(StableId.New());
        foreach(var Entity in Session.All){ Session.World.AttachToCell(Cell,new PersistentEntityId(StableId.New()),Entity); }
        void Lift(int Index){
            Session.World.TrySetComponent(Board,At(new(0,1+LogicalScalar.FromRatio(Index,240),0)));
            Session.Step(1);
        }
        Session.Step(200);
        for(var Index=0;Index<40;Index++){ Lift(Index); }
        var Saved=Session.World.CaptureSnapshot(1,EventHash);
        List<string>Expected=[];
        for(var Index=40;Index<160;Index++){
            Lift(Index);
            Expected.Add(Session.WaterDigest(Water));
        }
        Measures["restored"]=Session.World.RestoreSnapshot(Saved).Succeeded;
        var Different=0;
        for(var Index=40;Index<160;Index++){
            Lift(Index);
            if(Session.WaterDigest(Water)!=Expected[Index-40]){ Different++; }
        }
        Measures["resumeDifferentTicks"]=Different;
        Measures["resumeDistinctTicks"]=Expected.Distinct().Count();
    }
    /// <summary>回した範囲と斜めの門を、原点の近くと、とても遠い所で動かす。</summary>
    private static void Far(SortedDictionary<string,object>Measures){
        var Near=Travel(default);
        var Away=Travel(new(LogicalScalar.FromInt64(1L<<45)+LogicalScalar.FromRatio(1,8),LogicalScalar.FromInt64(-(1L<<44))+LogicalScalar.FromRatio(3,8),1L<<46));
        Measures["farSame"]=Near==Away;
        Measures["digest"]=Near;
        static string Travel(Logical.Vector3 Origin){
            using Session Session=new();
            var Turn=WaterBodyProbe.Session.Turn(Logical.Vector3.UnitU,0.4f);
            var Water=Session.Water(new Transform { Position=Origin,Rotation=Turn },Pool() with{ StartsWithWater=true,StartLevel=Half });
            Session.Source(Origin+new Logical.Vector3(-5,1,0),new(){ Rate=3,Radius=1 });
            var Board=Session.Board(At(Origin+new Logical.Vector3(0,1,0)),Door());
            var Crate=Session.Body(At(Origin+new Logical.Vector3(-3,1,0)),WaterBodyProbe.Session.Box(Tenth*3,Tenth*2,Half),120);
            var Text=new StringBuilder();
            for(var Index=0;Index<240;Index++){
                Session.World.TrySetComponent(Board,At(Origin+new Logical.Vector3(0,1+LogicalScalar.FromRatio(Index,300),0)));
                Session.Step(1);
                Text.Append(Session.WaterDigest(Water)).Append(Session.BodyText(Crate,Origin));
            }
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text.ToString())));
        }
    }
}
