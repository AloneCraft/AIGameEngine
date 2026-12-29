using System.Diagnostics;
using System.Numerics;
using CSharpGameEngine.Contracts;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Runtime.Physics;
using CSharpGameEngine.Runtime.Windows;
namespace WaterBodyProbe;
/// <summary>水を読む入口を、試験から使えるようにする。</summary>
[SystemPhase(SystemPhase.PostPhysics)]
internal struct ProbeFlows:IWorldSystem {
    internal static WaterFlows?Current;
    public void Update(WaterFlows Flows,ref State State)=>Current=Flows;
}
/// <summary>描く水面の形を測る。画面は使わない。場所は範囲の中心から見た値で、計算の写し（float）と同じ向き。</summary>
internal static class LookGame {
    private const float Cell=0.25f;
    private static readonly LogicalScalar Half=LogicalScalar.FromRatio(1,2);
    private static readonly LogicalScalar Tenth=LogicalScalar.FromRatio(1,10);
    internal static void Run(SortedDictionary<string,object>Measures){
        Follow(Measures);
        Shore(Measures);
        Wall(Measures);
        Fall(Measures);
        Foam(Measures);
        Spray(Measures);
        Quiet(Measures);
        Speed(Measures);
    }
    /// <summary>底と深さの式から、水の写しを作る。</summary>
    private static WaterFlowPicture Picture(int Columns,int Rows,Func<float,float,float>Bed,Func<float,float,float>Level,float SpeedR=0,float SpeedF=0){
        var Count=Columns*Rows;
        var Made=new WaterFlowPicture{
            Columns=Columns,Rows=Rows,CellSize=Cell,Tick=1,ChangedTick=1,BedValues=new float[Count],DepthValues=new float[Count],PreviousValues=new float[Count],SpeedRValues=new float[Count],SpeedFValues=new float[Count],
        };
        for(var Index=0;Index<Count;Index++){
            var (X,Z)=((Index%Columns+0.5f-Columns*0.5f)*Cell,(Index/Columns+0.5f-Rows*0.5f)*Cell);
            Made.BedValues[Index]=Bed(X,Z);
            Made.DepthValues[Index]=Made.PreviousValues[Index]=MathF.Max(Level(X,Z)-Bed(X,Z),0);
            if(Made.DepthValues[Index]>0){ (Made.SpeedRValues[Index],Made.SpeedFValues[Index])=(SpeedR,SpeedF); }
        }
        return Made;
    }
    private static void Next(WaterFlowPicture Picture,bool Changed=true){
        Picture.Tick++;
        if(Changed){ Picture.ChangedTick=Picture.Tick; }
    }
    /// <summary>描く三角形。つぶれている物は除く。</summary>
    private static List<(Vector3 A,Vector3 B,Vector3 C,bool Falling)>Triangles(WaterFlowSheet Sheet){
        List<(Vector3,Vector3,Vector3,bool)>Found=[];
        var Indices=Sheet.Mesh().Indices;
        for(var Index=0;Index<Indices.Count;Index+=3){
            var (A,B,C)=(Sheet.Vertices[(int)Indices[Index]].Position,Sheet.Vertices[(int)Indices[Index+1]].Position,Sheet.Vertices[(int)Indices[Index+2]].Position);
            if(Vector3.Cross(B-A,C-A).Length()<1e-7f){ continue; }
            Found.Add((A,B,C,Sheet.Extras[(int)Indices[Index]].Color.Z>0.5f));
        }
        return Found;
    }
    /// <summary>三角形の中の点。頂点と辺を少し避ける。</summary>
    private static IEnumerable<Vector3>Points(Vector3 A,Vector3 B,Vector3 C){
        const int Parts=4;
        for(var First=0;First<=Parts;First++){
            for(var Second=0;Second<=Parts-First;Second++){
                var (Left,Right)=(0.02f+0.94f*First/Parts,0.02f+0.94f*Second/Parts);
                yield return A*Left+B*Right+C*(1-Left-Right);
            }
        }
    }
    /// <summary>物を落とし、水を注ぎ続ける水路で、描く水面と、浮く力に使う水面を比べる。つながった水の上だけを見る。描いても、水は変わらない。</summary>
    private static void Follow(SortedDictionary<string,object>Measures){
        var (Worst,Compared,Tallest)=(0f,0,0f);
        string Play(bool Draws){
            using Session Session=new();
            var Water=Session.Water(new(),new(){ Width=8,Length=6,StartsWithWater=true,StartLevel=Half,Blocks=PhysicsLayerMask.FromLayer(3) });
            Session.Source(new(-3,1,-1),new(){ Rate=1,Radius=Half });
            Session.Board(new(){ Position=new(1,0,1) },Session.Box(1,Tenth*2,1) with{ Layer=new(3) });
            Session.Body(new(){ Position=new(Tenth,2,Tenth*2) },Session.Box(Tenth*4,Tenth*3,Half),200);
            WaterFlowSheet?Sheet=null;
            for(var Step=0;Step<240;Step++){
                Session.Step(1);
                if(!Draws||!ProbeFlows.Current!.TryRead(Water,out var Picture)){ continue; }
                Sheet??=new(Picture);
                Sheet.Update(Picture,1f,60,out _);
                if(Step%12!=0){ continue; }
                foreach(var (A,B,C,Falling) in Triangles(Sheet)){
                    if(Falling){ continue; }
                    foreach(var Point in Points(A,B,C)){
                        if(!Together(Picture,Point)||!ProbeWaters.Current!.TrySample(new(LogicalScalar.FromSingle(Point.X),10,LogicalScalar.FromSingle(Point.Z)),out var Sample)){ continue; }
                        Worst=MathF.Max(Worst,MathF.Abs(Session.Number(Sample.Level)-Point.Y));
                        Tallest=MathF.Max(Tallest,MathF.Abs(Point.Y-0.5f));
                        Compared++;
                    }
                }
            }
            return Session.WaterDigest(Water);
        }
        Measures["drawSame"]=Play(true)==Play(false);
        Measures["followErrorMetres"]=Worst;
        Measures["followPoints"]=Compared;
        Measures["followWaveMetres"]=Tallest;
        // まわりの 9 マスが全部ぬれていて、どの隣とも水面が続いている。
        static bool Together(WaterFlowPicture Picture,Vector3 Point){
            var (Column,Row)=((int)MathF.Floor(Point.X/Cell+Picture.Columns*0.5f),(int)MathF.Floor(Point.Z/Cell+Picture.Rows*0.5f));
            var (Bed,Top)=(float.MinValue,float.MaxValue);
            for(var Back=Row-1;Back<=Row+1;Back++){
                for(var Left=Column-1;Left<=Column+1;Left++){
                    if((uint)Back>=(uint)Picture.Rows||(uint)Left>=(uint)Picture.Columns){ return false; }
                    var Index=Back*Picture.Columns+Left;
                    if(Picture.DepthValues[Index]<0.01f){ return false; }
                    (Bed,Top)=(MathF.Max(Bed,Picture.BedValues[Index]),MathF.Min(Top,Picture.BedValues[Index]+Picture.DepthValues[Index]));
                }
            }
            return Bed<Top;
        }
    }
    /// <summary>斜めの浜の静かな水。描く水面が地面と交わる線は、まっすぐな水際に沿い、乾いた地面の上には何も出ない。</summary>
    private static void Shore(SortedDictionary<string,object>Measures){
        var Worst=0f;
        var Above=0f;
        var Bumpy=0f;
        var Shores=0;
        foreach(var Angle in new[]{ 0f,0.35f,0.785398f,1.2f,2.5f,4f }){
            var (Along,Across)=(MathF.Cos(Angle),MathF.Sin(Angle));
            foreach(var Slope in new[]{ 0.1f,0.4f,1f }){
                // 水際は、中心から 0.07 m ずれた、まっすぐな線になる。
                float Ground(float X,float Z)=>(X*Along+Z*Across-0.07f)*Slope;
                var Sheet=new WaterFlowSheet(Picture(32,32,Ground,static(_,_)=>0));
                Sheet.Update(Picture(32,32,Ground,static(_,_)=>0),1f,60,out _);
                foreach(var (A,B,C,_) in Triangles(Sheet)){
                    foreach(var Point in Points(A,B,C)){
                        var Dry=Point.Y-Ground(Point.X,Point.Z);
                        var Outside=X(Point);
                        if(Dry>0){
                            // 陸の側へはみ出した長さ。
                            Worst=MathF.Max(Worst,Outside);
                            Above=MathF.Max(Above,Point.Y);
                        // 水の側に残った、描かれていない長さ。
                        }else{ Bumpy=MathF.Max(Bumpy,-Outside); }
                    }
                }
                Shores++;
                float X(Vector3 Point)=>Point.X*Along+Point.Z*Across-0.07f;
            }
        }
        Measures["shoreOverMetres"]=Worst;
        Measures["shoreShortMetres"]=Bumpy;
        Measures["shoreAboveMetres"]=Above;
        Measures["shores"]=Shores;
    }
    /// <summary>マスの途中に立つ薄い板。水面は板の面まで届き、反対の側へ出ない。マスを全部うめる床の上では、水際として切る。</summary>
    private static void Wall(SortedDictionary<string,object>Measures){
        var Made=Picture(16,8,static(X,_)=>X is>0 and<Cell?1.5f:0f,static(X,_)=>X<0?0.8f:-1f);
        Made.Outlines=[WaterOutline.Around([new(8.4f,-1),new(8.7f,-1),new(8.4f,9),new(8.7f,9)])];
        var Sheet=new WaterFlowSheet(Made);
        Sheet.Update(Made,1f,60,out _);
        var Reach=Triangles(Sheet).SelectMany(static Triangle=>new[]{ Triangle.A,Triangle.B,Triangle.C }).Max(static Point=>Point.X);
        Measures["wallGapMetres"]=MathF.Abs(Reach-0.4f*Cell);
        Measures["wallLevelErrorMetres"]=Triangles(Sheet).SelectMany(static Triangle=>new[]{ Triangle.A,Triangle.B,Triangle.C }).Max(static Point=>MathF.Abs(Point.Y-0.8f));
        // 床の箱: 高さは同じ 0.5 m で、全部のマスをうめている。水は左の半分だけに 0.2 m ある。
        var Floor=Picture(16,8,static(_,_)=>0.5f,static(X,_)=>X<0?0.7f:0f);
        Floor.Outlines=[WaterOutline.Around([new(0,0),new(16,0),new(0,8),new(16,8)])];
        Sheet=new(Floor);
        Sheet.Update(Floor,1f,60,out _);
        var Points=Triangles(Sheet).SelectMany(static Triangle=>new[]{ Triangle.A,Triangle.B,Triangle.C }).ToArray();
        // 斜めに立つ四角い柱。描く水面の面積は、柱の断面の分だけ小さくなり、重なりもすき間も無い。
        var Turned=new[]{ new Vector2(8.3f,2.1f),new Vector2(12.2f,4.9f),new Vector2(9.4f,8.8f),new Vector2(5.5f,6.0f) };
        var Pillar=Picture(16,12,(X,Z)=>Inside(new(X/Cell+8,Z/Cell+6))?2f:0f,static(_,_)=>0.5f);
        Pillar.Outlines=[WaterOutline.Around([..Turned])];
        var Around=new WaterFlowSheet(Pillar);
        Around.Update(Pillar,1f,60,out _);
        var Hidden=0;
        var Covered=0f;
        foreach(var (A,B,C,_) in Triangles(Around)){
            // 岸として柱の中へ沈めた三角形は、柱に隠れる。
            var Middle=(A+B+C)/3;
            if(MathF.Min(A.Y,MathF.Min(B.Y,C.Y))<0.499f){
                Hidden++;
                continue;
            }
            Covered+=Vector3.Cross(B-A,C-A).Length()/2;
        }
        // 柱の断面は 4.8 マス四方。
        Measures["pillarAreaErrorPercent"]=100*MathF.Abs(Covered/((16*12-Vector2.Distance(Turned[0],Turned[1])*Vector2.Distance(Turned[1],Turned[2]))*Cell*Cell)-1);
        Measures["pillarHidden"]=Hidden;
        // 柱が少しでも重なるマスは、計算ではふさがる。
        bool Inside(Vector2 Point){
            for(var Index=0;Index<4;Index++){
                var (From,To)=(Turned[Index],Turned[(Index+1)%4]);
                var Away=Vector2.Normalize(new(To.Y-From.Y,From.X-To.X));
                if(Vector2.Dot(Point-From,Away)>(MathF.Abs(Away.X)+MathF.Abs(Away.Y))/2){ return false; }
            }
            return true;
        }
        Measures["floorEdgeSinks"]=Points.Where(static Point=>Point.X>0.01f).All(static Point=>Point.Y<0.5f);
        Measures["floorEdgeClosed"]=Points.Any(static Point=>Point.X>0.01f);
    }
    /// <summary>1.5 m の段差から落ちる水。帯は上の水面から出て、放物線で下の水面に着く。上と下の水面を、斜めの面でつながない。</summary>
    private static void Fall(SortedDictionary<string,object>Measures){
        var Made=Picture(24,8,static(X,_)=>X<0?1.5f:0f,static(X,_)=>X<0?1.8f:0.4f,1.2f);
        var Sheet=new WaterFlowSheet(Made);
        Sheet.Update(Made,1f,60,out _);
        var All=Triangles(Sheet);
        var Falling=All.Where(static Triangle=>Triangle.Falling).ToArray();
        Measures["fallTriangles"]=Falling.Length;
        Measures["fallHighest"]=Falling.SelectMany(Corners).Max(static Point=>Point.Y);
        Measures["fallLowest"]=Falling.SelectMany(Corners).Min(static Point=>Point.Y);
        // 落ちた高さ h の所は、縁から 速さ×√(2h/g) だけ離れる。
        Measures["fallCurveErrorMetres"]=Falling.SelectMany(Corners).Max(static Point=>MathF.Abs(Point.X-1.2f*MathF.Sqrt(2*MathF.Max(1.8f-Point.Y,0)/9.80665f)));
        Measures["fallSlopedMetres"]=All.Where(static Triangle=>!Triangle.Falling).Max(static Triangle=>MathF.Max(Triangle.A.Y,MathF.Max(Triangle.B.Y,Triangle.C.Y))-MathF.Min(Triangle.A.Y,MathF.Min(Triangle.B.Y,Triangle.C.Y)));
        Measures["falls"]=Sheet.Falls.Count;
        // 1 秒に落ちる量は、幅 2 m × 深さ 0.3 m × 速さ 1.2 m/s。
        Measures["fallFlowErrorPercent"]=100*MathF.Abs(Sheet.Falls.Sum(static Fall=>Fall.Flow)/0.72f-1);
        // 表の向き。水面は上、帯は落ちる先を向く。
        Measures["fallBackwards"]=All.Count(static Triangle=>{
            var Normal=Vector3.Cross(Triangle.B-Triangle.A,Triangle.C-Triangle.A);
            if(Triangle.Falling){ return Normal.X>=0; }
            return Normal.Y>=0;
        });
        // 流れの速さと着く高さが、マスごとに違う滝。となり合う帯の端は、同じ場所にある。
        var Uneven=Picture(24,8,static(X,_)=>X<0?1.5f:0f,static(X,Z)=>X<0?1.8f+0.02f*MathF.Sin(Z*3):0.4f+0.03f*MathF.Cos(Z*2));
        for(var Index=0;Index<Uneven.SpeedRValues.Length;Index++){ Uneven.SpeedRValues[Index]=1+0.5f*MathF.Sin(Index/24*1.3f); }
        Sheet=new(Uneven);
        Sheet.Update(Uneven,1f,60,out _);
        var Ends=Triangles(Sheet).Where(static Triangle=>Triangle.Falling).SelectMany(Corners).Distinct().ToArray();
        // 縁の 9 つの点の、それぞれから下りる 4 段。ずれていれば、点が増える。
        Measures["fallEdgePoints"]=Ends.Length;
        // 水が動いていなければ落ちない。低い段は、帯にせず斜めの水面でつなぐ。
        var Still=Picture(24,8,static(X,_)=>X<0?1.5f:0f,static(X,_)=>X<0?1.8f:0.4f);
        var Low=Picture(24,8,static(X,_)=>X<0?0.1f:0f,static(X,_)=>X<0?0.2f:0.05f,1.2f);
        Measures["fallsWhenStill"]=Count(Still);
        Measures["fallsOnLowStep"]=Count(Low);
        static Vector3[]Corners((Vector3 A,Vector3 B,Vector3 C,bool Falling)Triangle)=>[Triangle.A,Triangle.B,Triangle.C];
        static int Count(WaterFlowPicture Picture){
            var Sheet=new WaterFlowSheet(Picture);
            Sheet.Update(Picture,1f,60,out _);
            return Sheet.Falls.Count;
        }
    }
    /// <summary>泡は、滝の下と、流れがぶつかる所で増え、流れに運ばれ、やがて消える。静かな水には出ない。</summary>
    private static void Foam(SortedDictionary<string,object>Measures){
        // 滝の下は、右へ 1 m/s で流れる。
        var Made=Picture(48,8,static(X,_)=>X<-4?1.5f:0f,static(X,_)=>X<-4?1.8f:0.4f,1f);
        var Sheet=new WaterFlowSheet(Made);
        for(var Step=0;Step<60;Step++){
            Next(Made);
            Sheet.Update(Made,1f,60,out _);
        }
        Measures["foamUnderFall"]=Most(Sheet,-4,-3);
        Measures["foamAboveFall"]=Most(Sheet,-6,-4.3f);
        // 1 秒で流れるのは 1 m。まだ 3 m 先には届かない。
        Measures["foamTooEarly"]=Most(Sheet,0,6);
        for(var Step=0;Step<240;Step++){
            Next(Made);
            Sheet.Update(Made,1f,60,out _);
        }
        Measures["foamCarried"]=Most(Sheet,-2,-1);
        // 左から 2 m/s で来た水が、止まった水にぶつかる。
        var Jump=Picture(48,8,static(_,_)=>0,static(X,_)=>X<0?0.2f:0.6f);
        for(var Index=0;Index<Jump.DepthValues.Length;Index++){
            if(Index%48<24){ Jump.SpeedRValues[Index]=2; }
        }
        Sheet=new(Jump);
        for(var Step=0;Step<120;Step++){
            Next(Jump);
            Sheet.Update(Jump,1f,60,out _);
        }
        Measures["foamWhereFlowMeets"]=Most(Sheet,-0.5f,0.5f);
        Measures["foamBeforeMeeting"]=Most(Sheet,-6,-1);
        // 流れが止まると、消えて、描き直しも止まる。
        Array.Clear(Jump.SpeedRValues);
        var Drawn=0;
        for(var Step=0;Step<60*12;Step++){
            Next(Jump,Step==0);
            if(Sheet.Update(Jump,1f,60,out _)){ Drawn=Step; }
        }
        Measures["foamLastSeconds"]=Drawn/60f;
        Measures["foamLeft"]=Most(Sheet,-6,6);
        static float Most(WaterFlowSheet Sheet,float From,float To){
            var Highest=0f;
            for(var Index=0;Index<Sheet.Vertices.Length;Index++){
                var Extra=Sheet.Extras[Index].Color;
                if(Extra.Z<0.5f&&Sheet.Vertices[Index].Position.X>=From&&Sheet.Vertices[Index].Position.X<=To){ Highest=MathF.Max(Highest,Extra.X); }
            }
            return Highest;
        }
    }
    /// <summary>となり合う滝は 1 つにまとまり、勢いが強いほど、しぶきが多い。</summary>
    private static void Spray(SortedDictionary<string,object>Measures){
        List<WaterFall>Falls=[];
        for(var Along=0;Along<8;Along++){ Falls.Add(new(1,12,Along,1.5f,0.09f,new(0.3f,0.4f,(Along-3.5f)*Cell))); }
        // 離れた、小さな滝。
        Falls.Add(new(1,12,10,1.5f,0.01f,new(0.3f,0.4f,6.5f*Cell)));
        var Groups=WaterFlowSpray.Gather(Falls);
        Measures["sprayGroups"]=Groups.Count;
        Measures["sprayWidestCells"]=Groups[0].To-Groups[0].From+1;
        Measures["sprayCentreErrorMetres"]=Vector3.Distance(Groups[0].Landing,new(0.3f,0.4f,0));
        var Strong=WaterFlowSpray.Look(Groups[0],Cell,true).Drops.Rate;
        var Weak=WaterFlowSpray.Look(Groups[1],Cell,true).Drops.Rate;
        Measures["sprayStrongerRate"]=Strong/Weak;
        Measures["sprayWidthMetres"]=WaterFlowSpray.Look(Groups[0],Cell,true).Drops.Area.Z*2;
        for(var Index=0;Index<40;Index++){ Falls.Add(new(3,Index,20,1,0.02f,default)); }
        Measures["sprayMost"]=WaterFlowSpray.Gather(Falls).Count;
    }
    /// <summary>静かな水は 1 度だけ描く。前と今のティックの間は、まっすぐにつなぐ。水が広がったら、点を増やす。</summary>
    private static void Quiet(SortedDictionary<string,object>Measures){
        var Made=Picture(16,16,static(_,_)=>0,static(_,_)=>0.5f);
        var Sheet=new WaterFlowSheet(Made);
        Sheet.Update(Made,1f,60,out _);
        var Drawn=0;
        for(var Step=0;Step<60;Step++){
            Next(Made,false);
            if(Sheet.Update(Made,0.5f,60,out _)){ Drawn++; }
        }
        Measures["quietDraws"]=Drawn;
        Next(Made);
        for(var Index=0;Index<Made.DepthValues.Length;Index++){ Made.DepthValues[Index]=0.6f; }
        Sheet.Update(Made,0.25f,60,out _);
        Measures["betweenTicksErrorMetres"]=Triangles(Sheet).Max(static Triangle=>MathF.Abs(Triangle.A.Y-0.525f));
        // 1 マスから、全部へ広がる。毎回作り直すのではなく、足りなくなった時だけ作り直す。
        var (Resizes,Wrong)=(0,0);
        var Spread=Picture(64,64,static(_,_)=>0,static(_,_)=>-1);
        Sheet=new(Spread);
        for(var Step=0;Step<64*64;Step+=16){
            Next(Spread);
            for(var Index=Step;Index<Step+16;Index++){ Spread.DepthValues[Index]=Spread.PreviousValues[Index]=0.3f; }
            Sheet.Update(Spread,1f,60,out var Resized);
            if(Resized){ Resizes++; }
        }
        // 全部のマスがぬれた。水面の面積は 16 m 四方になる。
        var Area=Triangles(Sheet).Sum(static Triangle=>Vector3.Cross(Triangle.B-Triangle.A,Triangle.C-Triangle.A).Length()/2);
        Measures["spreadAreaErrorPercent"]=100*MathF.Abs(Area/256-1);
        // 半分が乾く。使わなくなった点が、画面に残らない。
        Next(Spread);
        for(var Index=0;Index<64*64;Index++){
            if(Index%64>=32){ Spread.DepthValues[Index]=Spread.PreviousValues[Index]=0; }
        }
        Sheet.Update(Spread,1f,60,out _);
        foreach(var (A,B,C,_) in Triangles(Sheet)){
            if(MathF.Max(A.X,MathF.Max(B.X,C.X))>Cell*1.01f){ Wrong++; }
        }
        Measures["resizes"]=Resizes;
        Measures["leftBehind"]=Wrong;
    }
    /// <summary>128×128 マスの全部が揺れているときに、面を作り直す時間。</summary>
    private static void Speed(SortedDictionary<string,object>Measures){
        var Made=Picture(128,128,static(X,Z)=>0.05f*MathF.Sin(X*3+Z),static(X,Z)=>0.5f+0.05f*MathF.Sin(X*2)*MathF.Cos(Z*3),0.4f,0.3f);
        var Sheet=new WaterFlowSheet(Made);
        List<long>Times=[];
        for(var Step=0;Step<120;Step++){
            Next(Made);
            var From=Stopwatch.GetTimestamp();
            Sheet.Update(Made,0.5f,60,out _);
            Times.Add(Stopwatch.GetElapsedTime(From).Ticks);
        }
        Measures["sheetMilliseconds"]=Times.Min()/10000f;
    }
}
