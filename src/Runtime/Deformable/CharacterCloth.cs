using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>部品ごとの布の設定。</summary>
/// <param name="SimulationPoints">粗くした部品で計算する点の数。点がこの 2 倍以上ある部品は、粗い面を計算して、細かい面を付いて動かす。0 なら粗くしない。</param>
internal readonly record struct ClothSettings(float Pinned,float Looseness,float Stiffness,float BendStiffness,float Damping,float Gravity,float Thickness,bool SelfContact,float BodyScale,int SimulationPoints=0);
/// <summary>布にする部品。座標は骨を結び付けた時のモデルの座標。</summary>
internal sealed record ClothPart(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<Vector4>Tangents,IReadOnlyList<int>Indices,
    IReadOnlyList<ushort>Joints,IReadOnlyList<float>Weights,ClothSettings Settings,Vector3?PinPlace=null);
/// <summary>
/// 1 人のキャラクターの布にする部品をまとめて動かす。部品どうしも重ならないように、1 つの計算にする。
/// 点の多い部品は、粗い面（<see cref="CoarseMesh"/>）を計算し、描く細かい面を付いて動かす。
/// 「計算する点」は粗い面の点、「描く点」は元の面の点である。粗くしない部品は、2 つが同じになる。
/// </summary>
internal sealed class CharacterCloth {
    internal const int Influences=8;
    private const float Step=1f/120f;
    private const int MostSteps=4;
    private const int Iterations=4;
    /// <summary>1 フレームで体がこれより動いたら、瞬間移動とみなして置き直す（m）。</summary>
    private const float Jump=0.5f;
    /// <summary>粗い面が骨の形からこれ以上離れたら、描く面の細かい形は元の形から作る（m）。</summary>
    private const float Loose=0.02f;
    private readonly record struct Link(int A,int B,float Length,float Strength);
    /// <summary>描く点を、計算する三角形の 3 点と、その中の重みに結び付ける。</summary>
    private readonly record struct Binding(int A,int B,int C,Vector3 Weight);
    private readonly ClothPart[]Parts;
    /// <summary>部品ごとの描く面と、その点の始まりの番号。</summary>
    private readonly SurfaceMesh[]Meshes;
    private readonly int[]First;
    /// <summary>部品ごとの、計算する点の範囲と、粗くしたか。</summary>
    private readonly (int Start,int Count,bool Coarse)[]Ranges;
    private readonly Vector3[]ShownRest;
    private readonly ushort[]ShownJoints;
    private readonly float[]ShownWeights;
    private readonly bool[]ShownPinned;
    private readonly float[]ShownMaximum;
    private readonly int[]ShownGroup;
    private readonly Binding[]Bindings;
    /// <summary>粗くした部品の描く点と体の形ごとの、近づける最も短い距離。</summary>
    private readonly float[]ShownAllowed;
    /// <summary>描く点の、骨に付けただけの場所と、布として動いた場所。</summary>
    private readonly Vector3[]ShownWanted;
    private readonly Vector3[]ShownPlace;
    /// <summary>粗くした部品の計算する点ごとの、面の向きと、その回り方。</summary>
    private readonly Vector3[]Was;
    private readonly Vector3[]Is;
    private readonly Quaternion[]Turns;
    /// <summary>元の形から今の形への向きの変化と、それを決めるための元の面の向き、隣の点。</summary>
    private readonly Quaternion[]Frames;
    private readonly Vector3[]RestNormals;
    private readonly int[]Beside;
    private readonly Vector3[]Rest;
    private readonly int[]Group;
    private readonly ushort[]Joints;
    private readonly float[]Weights;
    private readonly bool[]Pinned;
    private readonly float[]MaximumDistance;
    private readonly int[]Triangles;
    private readonly Link[]Links;
    private readonly Capsule[]Body;
    /// <summary>点と体の形ごとの、近づける最も短い距離。元から体に沿う服は、その近さを保つ。</summary>
    private readonly float[]Allowed;
    private readonly SurfaceContacts Contacts;
    private readonly float LongestMove;
    private readonly Vector3[]Place;
    private readonly Vector3[]Last;
    private readonly Vector3[]Start;
    private readonly Vector3[]Target;
    private readonly Vector3[]Wanted;
    private Capsule[]Now=[];
    private Capsule[]Before=[];
    private Capsule[]Between=[];
    private float Owed;
    private bool Started;
    private Matrix4x4[]Pose=[];
    /// <summary>最後に刻みを進めた時の骨の行列と、今の刻みの間の骨ごとの動き。</summary>
    private Matrix4x4[]Prior=[];
    private Matrix4x4[]Deltas=[];
    /// <summary>通り抜けを止めきれない点を戻す先と、点ごとの付け根の骨。</summary>
    private readonly Vector3[]Carried;
    private readonly ushort[]Anchors;
    internal CharacterCloth(IReadOnlyList<ClothPart>Parts,Capsule[]Body){
        this.Parts=[.. Parts];
        this.Body=Body;
        this.Meshes=[.. Parts.Select(static Part=>new SurfaceMesh(Part.Positions,Part.Indices))];
        this.First=new int[this.Meshes.Length];
        this.Ranges=new (int,int,bool)[this.Meshes.Length];
        var Shown=0;
        for(var Part=0;Part<this.Meshes.Length;Part++){
            this.First[Part]=Shown;
            Shown+=this.Meshes[Part].Rest.Length;
        }
        this.ShownRest=new Vector3[Shown];
        this.ShownJoints=new ushort[Shown*Influences];
        this.ShownWeights=new float[Shown*Influences];
        this.ShownPinned=new bool[Shown];
        this.ShownMaximum=new float[Shown];
        this.ShownGroup=new int[Shown];
        this.Bindings=new Binding[Shown];
        List<Vector3>Rest=[];List<int>Group=[];List<ushort>Joints=[];List<float>Weights=[];List<bool>Pinned=[];List<float>Maximum=[];List<float>Thickness=[];
        List<int>Triangles=[];List<int>Edges=[];List<Link>Links=[];
        for(var Part=0;Part<this.Meshes.Length;Part++){
            var Fine=this.Meshes[Part];
            var Source=this.Parts[Part];
            var Shift=this.First[Part];
            for(var Point=0;Point<Fine.Rest.Length;Point++){
                this.ShownRest[Shift+Point]=Fine.Rest[Point];
                this.ShownGroup[Shift+Point]=Part;
                for(var Slot=0;Slot<Influences;Slot++){
                    this.ShownJoints[(Shift+Point)*Influences+Slot]=Source.Joints[Fine.VertexOfPoint[Point]*Influences+Slot];
                    this.ShownWeights[(Shift+Point)*Influences+Slot]=Source.Weights[Fine.VertexOfPoint[Point]*Influences+Slot];
                }
            }
            this.Hold(Fine,Source,Shift);
            // 点が多ければ、残した点だけで計算する面を作る。
            var Mesh=Fine;
            int[]Kept=[.. Enumerable.Range(0,Fine.Rest.Length)];
            var Limit=Source.Settings.SimulationPoints;
            CoarseMesh?Coarse=null;
            // 描く面が計算する面より十分に細かくないと、描く辺が波打つ粗い面を横切る。点が 2 倍以上ある部品だけを粗くする。
            if(Limit>0&&Fine.Rest.Length>=Limit*2){
                Coarse=new(Fine.Rest,Fine.Triangles,[.. this.ShownPinned.AsSpan(Shift,Fine.Rest.Length)],Limit);
                Kept=Coarse.Kept;
                Mesh=new([.. Kept.Select(Point=>Fine.Rest[Point])],Coarse.Triangles);
            }
            var Offset=Rest.Count;
            this.Ranges[Part]=(Offset,Mesh.Rest.Length,Coarse is not null);
            var Thick=MathF.Max(Source.Settings.Thickness,0.0005f);
            float[]Padding=Coarse is null?new float[Mesh.Rest.Length]:this.Bind(Fine,Mesh,Coarse,Shift,Offset);
            for(var Point=0;Point<Mesh.Rest.Length;Point++){
                var Origin=Shift+Kept[Point];
                if(Coarse is null){ this.Bindings[Origin]=new(Offset+Point,Offset+Point,Offset+Point,Vector3.UnitX); }
                Rest.Add(Mesh.Rest[Point]);
                Group.Add(Part);
                // 描く面が粗い面から出る分だけ、粗い面どうしを離す。広げすぎると当たる組が増えて重くなる。
                Thickness.Add(Thick+Padding[Point]);
                Pinned.Add(this.ShownPinned[Origin]);
                Maximum.Add(this.ShownMaximum[Origin]);
                for(var Slot=0;Slot<Influences;Slot++){
                    Joints.Add(this.ShownJoints[Origin*Influences+Slot]);
                    Weights.Add(this.ShownWeights[Origin*Influences+Slot]);
                }
            }
            Triangles.AddRange(Mesh.Triangles.Select(Point=>Offset+Point));
            Edges.AddRange(Mesh.Edges.Select(Point=>Offset+Point));
            var Stretch=Math.Clamp(Source.Settings.Stiffness,0f,1f);
            for(var Edge=0;Edge<Mesh.Edges.Length;Edge+=2){
                var A=Mesh.Edges[Edge];var B=Mesh.Edges[Edge+1];
                Links.Add(new(Offset+A,Offset+B,Vector3.Distance(Mesh.Rest[A],Mesh.Rest[B]),Stretch));
            }
            var Bend=Math.Clamp(Source.Settings.BendStiffness,0f,1f)*0.5f;
            if(Bend>0f){
                foreach(var (A,B) in Mesh.Bends){ Links.Add(new(Offset+A,Offset+B,Vector3.Distance(Mesh.Rest[A],Mesh.Rest[B]),Bend)); }
            }
        }
        var Count=Rest.Count;
        this.Rest=[.. Rest];
        this.Group=[.. Group];
        this.Joints=[.. Joints];
        this.Weights=[.. Weights];
        this.Pinned=[.. Pinned];
        this.MaximumDistance=[.. Maximum];
        this.Triangles=[.. Triangles];
        this.Links=[.. Links];
        this.Contacts=new(this.Rest,this.Triangles,[.. Edges],[.. this.MaximumDistance.Select(static Value=>Value>0f)],[.. Thickness],this.Group,[.. this.Parts.Select(static Part=>Part.Settings.SelfContact)]);
        var Sum=0f;
        for(var Edge=0;Edge<Edges.Count;Edge+=2){ Sum+=Vector3.Distance(this.Rest[Edges[Edge]],this.Rest[Edges[Edge+1]]); }
        this.LongestMove=MathF.Max(Edges.Count>0?Sum/(Edges.Count/2)*0.75f:0.02f,0.008f);
        this.Allowed=new float[Count*Body.Length];
        for(var Point=0;Point<Count;Point++){ this.Measure(this.Allowed,Point,this.Rest[Point],this.Group[Point],Thickness[Point]); }
        this.ShownAllowed=this.Ranges.Any(static Range=>Range.Coarse)?new float[Shown*Body.Length]:[];
        for(var Point=0;Point<Shown&&this.ShownAllowed.Length>0;Point++){
            this.Measure(this.ShownAllowed,Point,this.ShownRest[Point],this.ShownGroup[Point],MathF.Max(this.Parts[this.ShownGroup[Point]].Settings.Thickness,0.0005f));
        }
        this.Place=new Vector3[Count];
        this.Last=new Vector3[Count];
        this.Start=new Vector3[Count];
        this.Target=new Vector3[Count];
        this.Wanted=new Vector3[Count];
        this.Carried=new Vector3[Count];
        this.Anchors=new ushort[Count];
        this.Anchor(Edges);
        this.ShownWanted=new Vector3[Shown];
        this.ShownPlace=new Vector3[Shown];
        this.Was=new Vector3[Count];
        this.Is=new Vector3[Count];
        this.Turns=new Quaternion[Count];
        this.Frames=new Quaternion[Count];
        this.RestNormals=new Vector3[Count];
        for(var Triangle=0;Triangle<this.Triangles.Length;Triangle+=3){
            var A=this.Triangles[Triangle];var B=this.Triangles[Triangle+1];var C=this.Triangles[Triangle+2];
            var Normal=Vector3.Cross(this.Rest[B]-this.Rest[A],this.Rest[C]-this.Rest[A]);
            this.RestNormals[A]+=Normal;this.RestNormals[B]+=Normal;this.RestNormals[C]+=Normal;
        }
        this.Beside=[.. Enumerable.Range(0,Count)];
        for(var Edge=0;Edge<Edges.Count;Edge+=2){
            var A=Edges[Edge];var B=Edges[Edge+1];
            if(this.Beside[A]==A){ this.Beside[A]=B; }
            if(this.Beside[B]==B){ this.Beside[B]=A; }
        }
    }
    /// <summary>点が体の形に近づける最も短い距離を、元の形から決める。</summary>
    private void Measure(float[]Result,int Point,Vector3 Place,int Part,float Thickness){
        var Settings=this.Parts[Part].Settings;
        for(var Index=0;Index<this.Body.Length;Index++){
            var Capsule=this.Body[Index];
            var Full=Capsule.Radius*MathF.Max(Settings.BodyScale,0f)+Thickness;
            var Apart=Vector3.Distance(Place,OnCapsule(in Capsule,Place));
            // 骨に付かない形は、今の座標で渡されるので、元の形とは比べない。
            Result[Point*this.Body.Length+Index]=Capsule.Joint<0?Full:MathF.Min(Full,MathF.Max(Apart-0.001f,0f));
        }
    }
    /// <summary>描く点を、まとめられた先の周りの粗い三角形のうち、最も近いものに結び付ける。粗い点ごとの、描く面が出る高さを返す。</summary>
    private float[]Bind(SurfaceMesh Fine,SurfaceMesh Mesh,CoarseMesh Coarse,int Shift,int Offset){
        var Around=new List<int>[Mesh.Rest.Length];
        for(var Point=0;Point<Mesh.Rest.Length;Point++){ Around[Point]=[]; }
        for(var Triangle=0;Triangle<Mesh.Triangles.Length;Triangle+=3){
            for(var Corner=0;Corner<3;Corner++){ Around[Mesh.Triangles[Triangle+Corner]].Add(Triangle); }
        }
        var Sum=0f;
        for(var Edge=0;Edge<Mesh.Edges.Length;Edge+=2){ Sum+=Vector3.Distance(Mesh.Rest[Mesh.Edges[Edge]],Mesh.Rest[Mesh.Edges[Edge+1]]); }
        var Highest=Mesh.Edges.Length>0?Sum/(Mesh.Edges.Length/2)*0.25f:0f;
        var Padding=new float[Mesh.Rest.Length];
        HashSet<int>Near=[];
        for(var Point=0;Point<Fine.Rest.Length;Point++){
            var Here=Fine.Rest[Point];
            var Root=Coarse.Representative[Point];
            var Best=float.MaxValue;
            var Chosen=new Binding(Offset+Root,Offset+Root,Offset+Root,Vector3.UnitX);
            var Height=0f;
            var Corners=(Root,Root,Root);
            // まとめ先の周りから始め、近づく限り隣の三角形へ進む。面でつながった先だけを見るので、重なった別の層を取り違えない。
            Near.Clear();
            Near.UnionWith(Around[Root]);
            for(var Improved=true;Improved;){
                Improved=false;
                foreach(var Triangle in Near){
                    var A=Mesh.Triangles[Triangle];var B=Mesh.Triangles[Triangle+1];var C=Mesh.Triangles[Triangle+2];
                    var Weight=Nearest.OnTriangle(Here,Mesh.Rest[A],Mesh.Rest[B],Mesh.Rest[C]);
                    var Away=Here-(Mesh.Rest[A]*Weight.X+Mesh.Rest[B]*Weight.Y+Mesh.Rest[C]*Weight.Z);
                    var Distance=Away.LengthSquared();
                    if(Distance>=Best-1e-12f){ continue; }
                    Improved=true;
                    Best=Distance;
                    Chosen=new(Offset+A,Offset+B,Offset+C,Weight);
                    var Normal=Vector3.Cross(Mesh.Rest[B]-Mesh.Rest[A],Mesh.Rest[C]-Mesh.Rest[A]);
                    Height=Normal.LengthSquared()>1e-20f?MathF.Abs(Vector3.Dot(Away,Vector3.Normalize(Normal))):0f;
                    Corners=(A,B,C);
                }
                if(Improved){
                    Near.Clear();
                    foreach(var Corner in (ReadOnlySpan<int>)[Corners.Item1,Corners.Item2,Corners.Item3]){ Near.UnionWith(Around[Corner]); }
                }
            }
            this.Bindings[Shift+Point]=Chosen;
            Height=MathF.Min(Height,Highest);
            foreach(var Corner in (ReadOnlySpan<int>)[Corners.Item1,Corners.Item2,Corners.Item3]){ Padding[Corner]=MathF.Max(Padding[Corner],Height); }
        }
        return Padding;
    }
    /// <summary>描く形の点の数。</summary>
    internal int PointCount=>this.ShownRest.Length;
    /// <summary>実際に計算する点の数。粗くした部品は、<see cref="PointCount"/> より少ない。</summary>
    internal int SimulationPointCount=>this.Rest.Length;
    /// <summary>骨に付いて動くだけの点か。</summary>
    internal bool IsPinned(int Point)=>this.ShownPinned[Point];
    internal int PointOfVertex(int Part,int Vertex)=>this.First[Part]+this.Meshes[Part].PointOfVertex[Vertex];
    /// <summary>今の描く点の場所。座標はモデルの座標。</summary>
    internal ReadOnlySpan<Vector3>Positions=>this.ShownPlace;
    /// <summary>つながった面ごとに、上（または指定の場所に近い方）の割合を骨に付け、そこから面に沿って遠いほど大きく離れてよいことにする。</summary>
    private void Hold(SurfaceMesh Mesh,ClothPart Source,int Offset){
        var Count=Mesh.Rest.Length;
        var Neighbours=new List<(int To,float Length)>[Count];
        for(var Point=0;Point<Count;Point++){ Neighbours[Point]=[]; }
        for(var Edge=0;Edge<Mesh.Edges.Length;Edge+=2){
            var A=Mesh.Edges[Edge];var B=Mesh.Edges[Edge+1];
            var Length=Vector3.Distance(Mesh.Rest[A],Mesh.Rest[B]);
            Neighbours[A].Add((B,Length));
            Neighbours[B].Add((A,Length));
        }
        float Rank(int Point)=>Source.PinPlace is { } Place?Vector3.Distance(Mesh.Rest[Point],Place):-Mesh.Rest[Point].Y;
        var Visited=new bool[Count];
        var Far=new float[Count];
        Array.Fill(Far,float.MaxValue);
        PriorityQueue<int,float>Queue=new();
        List<int>Island=[];
        Stack<int>Open=[];
        for(var Seed=0;Seed<Count;Seed++){
            if(Visited[Seed]){ continue; }
            Island.Clear();
            Open.Push(Seed);
            Visited[Seed]=true;
            while(Open.TryPop(out var Point)){
                Island.Add(Point);
                foreach(var (To,_) in Neighbours[Point]){
                    if(!Visited[To]){ Visited[To]=true;Open.Push(To); }
                }
            }
            var Low=Island.Min(Rank);
            var High=Island.Max(Rank);
            foreach(var Point in Island){
                var Order=High-Low>1e-4f?(Rank(Point)-Low)/(High-Low):0f;
                if(Order<=Math.Clamp(Source.Settings.Pinned,0f,1f)+1e-4f){
                    this.ShownPinned[Offset+Point]=true;
                    Far[Point]=0f;
                    Queue.Enqueue(Point,0f);
                }
            }
        }
        while(Queue.TryDequeue(out var Point,out var Distance)){
            if(Distance>Far[Point]){ continue; }
            foreach(var (To,Length) in Neighbours[Point]){
                var Next=Distance+Length;
                if(Next<Far[To]){ Far[To]=Next;Queue.Enqueue(To,Next); }
            }
        }
        for(var Point=0;Point<Count;Point++){
            this.ShownMaximum[Offset+Point]=this.ShownPinned[Offset+Point]||Far[Point]==float.MaxValue?0f:Far[Point]*MathF.Max(Source.Settings.Looseness,0f);
        }
    }
    /// <param name="Palette">骨ごとの、結び付けた形から今の形への行列。</param>
    /// <param name="Moved">前のフレームのモデルの座標から今の座標への変換。</param>
    /// <param name="Down">重力の加速度（モデルの座標、m/s²）。</param>
    /// <param name="Extra">骨に付けず、今の座標で渡す体の形。</param>
    internal void Advance(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved,Vector3 Down,float Seconds,IReadOnlyList<Capsule>?Extra=null){
        this.Simulate(Palette,in Moved,Down,Seconds,Extra);
        this.Show();
    }
    private void Simulate(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved,Vector3 Down,float Seconds,IReadOnlyList<Capsule>?Extra){
        if(this.Pose.Length!=Palette.Length){
            this.Pose=new Matrix4x4[Palette.Length];
            this.Prior=Palette.ToArray();
            this.Deltas=new Matrix4x4[Palette.Length];
        }
        Palette.CopyTo(this.Pose);
        Skin(Palette,this.Rest,this.Joints,this.Weights,this.Wanted,0,this.Rest.Length);
        var Outside=Extra?.Count??0;
        if(this.Now.Length!=this.Body.Length+Outside){
            this.Now=new Capsule[this.Body.Length+Outside];
            this.Before=new Capsule[this.Now.Length];
            this.Between=new Capsule[this.Now.Length];
            this.PlaceBody(Palette,Extra,this.Before);
        }
        this.PlaceBody(Palette,Extra,this.Now);
        if(!this.Started){
            this.Started=true;
            this.Reset();
            return;
        }
        if(Moved!=Matrix4x4.Identity){
            for(var Point=0;Point<this.Place.Length;Point++){
                this.Place[Point]=Vector3.Transform(this.Place[Point],Moved);
                this.Last[Point]=Vector3.Transform(this.Last[Point],Moved);
                this.Target[Point]=Vector3.Transform(this.Target[Point],Moved);
            }
            for(var Index=0;Index<this.Body.Length;Index++){
                var Capsule=this.Before[Index];
                this.Before[Index]=Capsule with { Start=Vector3.Transform(Capsule.Start,Moved),End=Vector3.Transform(Capsule.End,Moved) };
            }
        }
        for(var Point=0;Point<this.Place.Length;Point++){
            if(Vector3.DistanceSquared(this.Wanted[Point],this.Target[Point])>Jump*Jump){
                this.Reset();
                return;
            }
        }
        this.Owed=MathF.Min(this.Owed+MathF.Max(Seconds,0f),Step*MostSteps);
        var Steps=(int)(this.Owed/Step+1e-3f);
        if(Steps<=0){ return; }
        this.Owed=MathF.Max(this.Owed-Steps*Step,0f);
        // 前の姿勢を、今のモデルの座標で表す。
        for(var Joint=0;Joint<this.Pose.Length;Joint++){ this.Prior[Joint]*=Moved; }
        for(var Index=1;Index<=Steps;Index++){
            var Blend=Index/(float)Steps;
            for(var Capsule=0;Capsule<this.Now.Length;Capsule++){
                var From=this.Before[Capsule];var To=this.Now[Capsule];
                this.Between[Capsule]=To with { Start=Vector3.Lerp(From.Start,To.Start,Blend),End=Vector3.Lerp(From.End,To.End,Blend) };
            }
            this.Tick(Down,(Index-1)/(float)Steps,Blend);
        }
        this.Wanted.CopyTo(this.Target,0);
        this.Now.CopyTo(this.Before,0);
        this.Pose.CopyTo(this.Prior,0);
    }
    private void Reset(){
        this.Pose.CopyTo(this.Prior,0);
        this.Wanted.CopyTo(this.Place,0);
        this.Wanted.CopyTo(this.Last,0);
        this.Wanted.CopyTo(this.Target,0);
        this.Now.CopyTo(this.Before,0);
        this.Owed=0f;
    }
    private void PlaceBody(ReadOnlySpan<Matrix4x4>Palette,IReadOnlyList<Capsule>?Extra,Capsule[]Result){
        for(var Index=0;Index<this.Body.Length;Index++){
            var Capsule=this.Body[Index];
            var Matrix=Capsule.Joint>=0&&Capsule.Joint<Palette.Length?Palette[Capsule.Joint]:Matrix4x4.Identity;
            Result[Index]=Capsule with { Start=Vector3.Transform(Capsule.Start,Matrix),End=Vector3.Transform(Capsule.End,Matrix) };
        }
        for(var Index=this.Body.Length;Index<Result.Length;Index++){ Result[Index]=Extra![Index-this.Body.Length]; }
    }
    private static void Skin(ReadOnlySpan<Matrix4x4>Palette,Vector3[]Rest,ushort[]Joints,float[]Weights,Vector3[]Result,int From,int Count){
        for(var Point=From;Point<From+Count;Point++){
            var Sum=Vector3.Zero;
            var Total=0f;
            for(var Slot=0;Slot<Influences;Slot++){
                var Weight=Weights[Point*Influences+Slot];
                if(Weight<=0f){ continue; }
                Sum+=Vector3.Transform(Rest[Point],Palette[Joints[Point*Influences+Slot]])*Weight;
                Total+=Weight;
            }
            Result[Point]=Total>1e-5f?Sum/Total:Rest[Point];
        }
    }
    /// <summary>計算した点から、描く点の場所を作る。</summary>
    private void Show(){
        var Coarse=false;
        for(var Part=0;Part<this.Ranges.Length;Part++){
            if(this.Ranges[Part].Coarse){ Coarse=true; }
        }
        if(Coarse){ this.Turn(); }
        for(var Part=0;Part<this.Ranges.Length;Part++){
            var (Start,Count,Rough)=this.Ranges[Part];
            var Shift=this.First[Part];
            if(!Rough){
                Array.Copy(this.Wanted,Start,this.ShownWanted,Shift,Count);
                Array.Copy(this.Place,Start,this.ShownPlace,Shift,Count);
                continue;
            }
            var Shown=this.Meshes[Part].Rest.Length;
            Skin(this.Pose,this.ShownRest,this.ShownJoints,this.ShownWeights,this.ShownWanted,Shift,Shown);
            for(var Point=Shift;Point<Shift+Shown;Point++){
                var Goal=this.ShownWanted[Point];
                if(this.ShownMaximum[Point]<=0f){
                    this.ShownPlace[Point]=Goal;
                    continue;
                }
                var (A,B,C,Weight)=this.Bindings[Point];
                // 骨に付けた形のままの所は、骨の形でのずれを使う。離れた所は、元の形のずれを面の向きに合わせて使う。
                // 骨の付き方が急に変わる所の裂け目を、揺れている布へ持ち込まないためである。
                var Offset=Goal-(this.Wanted[A]*Weight.X+this.Wanted[B]*Weight.Y+this.Wanted[C]*Weight.Z);
                var Shape=this.ShownRest[Point]-(this.Rest[A]*Weight.X+this.Rest[B]*Weight.Y+this.Rest[C]*Weight.Z);
                var Free=Math.Clamp((Vector3.Distance(this.Place[A],this.Wanted[A])*Weight.X+Vector3.Distance(this.Place[B],this.Wanted[B])*Weight.Y
                    +Vector3.Distance(this.Place[C],this.Wanted[C])*Weight.Z)/Loose,0f,1f);
                var Here=this.Follow(A,Offset,Shape,Free)*Weight.X+this.Follow(B,Offset,Shape,Free)*Weight.Y+this.Follow(C,Offset,Shape,Free)*Weight.Z;
                // ここで離れてよい距離に切り詰めると面が崩れるので、距離は計算する点の側で守る。
                this.ShownPlace[Point]=this.Outside(Point,Here);
            }
        }
    }
    private Vector3 Follow(int Point,Vector3 Offset,Vector3 Shape,float Free)=>
        this.Place[Point]+Vector3.Lerp(Vector3.Transform(Offset,this.Turns[Point]),Vector3.Transform(Shape,this.Frames[Point]),Free);
    /// <summary>計算する点ごとに、面の向きが、骨に付けた形と元の形からそれぞれどれだけ回ったかを求める。</summary>
    private void Turn(){
        Array.Clear(this.Was);
        Array.Clear(this.Is);
        for(var Triangle=0;Triangle<this.Triangles.Length;Triangle+=3){
            var A=this.Triangles[Triangle];var B=this.Triangles[Triangle+1];var C=this.Triangles[Triangle+2];
            var Was=Vector3.Cross(this.Wanted[B]-this.Wanted[A],this.Wanted[C]-this.Wanted[A]);
            var Is=Vector3.Cross(this.Place[B]-this.Place[A],this.Place[C]-this.Place[A]);
            this.Was[A]+=Was;this.Was[B]+=Was;this.Was[C]+=Was;
            this.Is[A]+=Is;this.Is[B]+=Is;this.Is[C]+=Is;
        }
        for(var Point=0;Point<this.Turns.Length;Point++){
            this.Turns[Point]=ArcBetween(this.Was[Point],this.Is[Point]);
            // 面の向きを合わせてから、隣の点への向きがそろうように、面の中で回す。
            var Tilt=ArcBetween(this.RestNormals[Point],this.Is[Point]);
            var Length=this.Is[Point].Length();
            if(Length<1e-10f){
                this.Frames[Point]=Tilt;
                continue;
            }
            var Axis=this.Is[Point]/Length;
            var Before=Vector3.Transform(this.Rest[this.Beside[Point]]-this.Rest[Point],Tilt);
            var After=this.Place[this.Beside[Point]]-this.Place[Point];
            Before-=Axis*Vector3.Dot(Before,Axis);
            After-=Axis*Vector3.Dot(After,Axis);
            var Angle=MathF.Atan2(Vector3.Dot(Vector3.Cross(Before,After),Axis),Vector3.Dot(Before,After));
            this.Frames[Point]=Quaternion.CreateFromAxisAngle(Axis,Angle)*Tilt;
        }
    }
    /// <summary>粗くした部品の描く点が体に入っていたら、外へ出す。</summary>
    private Vector3 Outside(int Point,Vector3 Here){
        for(var Index=0;Index<this.Now.Length;Index++){
            var Capsule=this.Now[Index];
            var Reach=Index<this.Body.Length?this.ShownAllowed[Point*this.Body.Length+Index]:Capsule.Radius+this.Parts[this.ShownGroup[Point]].Settings.Thickness;
            var Away=Here-OnCapsule(in Capsule,Here);
            var Squared=Away.LengthSquared();
            if(Squared<Reach*Reach&&Squared>1e-12f){ Here+=Away*(Reach/MathF.Sqrt(Squared)-1f); }
        }
        return Here;
    }
    /// <summary>
    /// 通り抜けを止めきれない点を戻す先を作る。つながった面ごとに、付け根の骨の刻みの間の動きに乗せる。
    /// 骨の動きは回転と移動だけなので、面の全体を戻しても重なり方は変わらない。体が動かなければ、刻みの始めの場所になる。
    /// 骨の行列は、目標の場所と同じように、前の姿勢と今の姿勢の間を取る。
    /// </summary>
    private void Carry(float From,float To){
        for(var Joint=0;Joint<this.Pose.Length;Joint++){
            var Prior=this.Prior[Joint];var Pose=this.Pose[Joint];
            this.Deltas[Joint]=Prior!=Pose&&Matrix4x4.Invert(Matrix4x4.Lerp(Prior,Pose,From),out var Back)?Back*Matrix4x4.Lerp(Prior,Pose,To):Matrix4x4.Identity;
        }
        for(var Point=0;Point<this.Start.Length;Point++){
            this.Carried[Point]=this.MaximumDistance[Point]<=0f?this.Place[Point]:Vector3.Transform(this.Start[Point],this.Deltas[this.Anchors[Point]]);
        }
    }
    /// <summary>つながった面ごとに、付け根の点を最も強く動かす骨を選ぶ。付け根の点が無ければ、面の全部の点から選ぶ。</summary>
    private void Anchor(IReadOnlyList<int>Edges){
        var Root=Enumerable.Range(0,this.Rest.Length).ToArray();
        int Find(int Point){
            while(Root[Point]!=Point){ Point=Root[Point]=Root[Root[Point]]; }
            return Point;
        }
        for(var Edge=0;Edge<Edges.Count;Edge+=2){ Root[Find(Edges[Edge])]=Find(Edges[Edge+1]); }
        foreach(var Island in Enumerable.Range(0,this.Rest.Length).GroupBy(Find)){
            var Points=Island.Where(Point=>this.Pinned[Point]).ToList();
            if(Points.Count==0){ Points=[.. Island]; }
            Dictionary<ushort,float>Sums=[];
            foreach(var Point in Points){
                for(var Slot=0;Slot<Influences;Slot++){
                    var Weight=this.Weights[Point*Influences+Slot];
                    if(Weight>0f){ Sums[this.Joints[Point*Influences+Slot]]=Sums.GetValueOrDefault(this.Joints[Point*Influences+Slot])+Weight; }
                }
            }
            var Chosen=Sums.Count>0?Sums.OrderByDescending(static Pair=>Pair.Value).ThenBy(static Pair=>Pair.Key).First().Key:(ushort)0;
            foreach(var Point in Island){ this.Anchors[Point]=Chosen; }
        }
    }
    private void Tick(Vector3 Down,float Previous,float Blend){
        this.Place.CopyTo(this.Start,0);
        for(var Point=0;Point<this.Place.Length;Point++){
            var Goal=Vector3.Lerp(this.Target[Point],this.Wanted[Point],Blend);
            if(this.MaximumDistance[Point]<=0f){
                this.Place[Point]=Goal;
                continue;
            }
            var Settings=this.Parts[this.Group[Point]].Settings;
            // 部品ごとの設定は効き具合の倍率だけで、加速度そのものは呼び出し側が GravityQuery から読んで渡す。
            var Scale=Settings.Gravity;
            var Move=(this.Place[Point]-this.Last[Point])*MathF.Exp(-MathF.Max(Settings.Damping,0f)*Step)+Down*(Scale*Step*Step);
            var Length=Move.Length();
            if(Length>this.LongestMove){ Move*=this.LongestMove/Length; }
            this.Place[Point]+=Move;
        }
        for(var Pass=0;Pass<Iterations;Pass++){
            foreach(ref readonly var Link in this.Links.AsSpan()){
                var Wa=this.MaximumDistance[Link.A]>0f?1f:0f;
                var Wb=this.MaximumDistance[Link.B]>0f?1f:0f;
                if(Wa+Wb==0f){ continue; }
                var Along=this.Place[Link.B]-this.Place[Link.A];
                var Length=Along.Length();
                if(Length<1e-7f){ continue; }
                var Correction=Along*((Length-Link.Length)/Length*Link.Strength/(Wa+Wb));
                this.Place[Link.A]+=Correction*Wa;
                this.Place[Link.B]-=Correction*Wb;
            }
            this.Tether(Blend);
        }
        this.Keep();
        this.Carry(Previous,Blend);
        this.Contacts.Resolve(this.Start,this.Place,this.Carried);
        this.Start.CopyTo(this.Last,0);
    }
    /// <summary>骨に付けた形から離れすぎないようにする。</summary>
    private void Tether(float Blend){
        for(var Point=0;Point<this.Place.Length;Point++){
            var Most=this.MaximumDistance[Point];
            if(Most<=0f){ continue; }
            var Goal=Vector3.Lerp(this.Target[Point],this.Wanted[Point],Blend);
            var Away=this.Place[Point]-Goal;
            var Squared=Away.LengthSquared();
            if(Squared>Most*Most){ this.Place[Point]=Goal+Away*(Most/MathF.Sqrt(Squared)); }
        }
    }
    private static Vector3 OnCapsule(in Capsule Capsule,Vector3 Point){
        var Along=Capsule.End-Capsule.Start;
        var Length=Along.LengthSquared();
        return Length<1e-12f?Capsule.Start:Capsule.Start+Along*Math.Clamp(Vector3.Dot(Point-Capsule.Start,Along)/Length,0f,1f);
    }
    private float AllowedOf(int Point,int Index){
        if(Index<this.Body.Length){ return this.Allowed[Point*this.Body.Length+Index]; }
        return this.Between[Index].Radius+this.Parts[this.Group[Point]].Settings.Thickness;
    }
    /// <summary>体の形の外へ出す。点だけでなく、三角形の中ほどに体が入った場合も押し出す。</summary>
    private void Keep(){
        for(var Index=0;Index<this.Between.Length;Index++){
            var Capsule=this.Between[Index];
            var Widest=Capsule.Radius*2f+0.05f;
            var Low=Vector3.Min(Capsule.Start,Capsule.End)-new Vector3(Widest);
            var High=Vector3.Max(Capsule.Start,Capsule.End)+new Vector3(Widest);
            for(var Point=0;Point<this.Place.Length;Point++){
                if(this.MaximumDistance[Point]<=0f){ continue; }
                var Here=this.Place[Point];
                if(Here.X<Low.X||Here.Y<Low.Y||Here.Z<Low.Z||Here.X>High.X||Here.Y>High.Y||Here.Z>High.Z){ continue; }
                var Away=Here-OnCapsule(in Capsule,Here);
                var Reach=this.AllowedOf(Point,Index);
                var Squared=Away.LengthSquared();
                if(Squared>=Reach*Reach||Squared<1e-12f){ continue; }
                this.Place[Point]+=Away*(Reach/MathF.Sqrt(Squared)-1f);
            }
            for(var Triangle=0;Triangle<this.Triangles.Length;Triangle+=3){
                var A=this.Triangles[Triangle];var B=this.Triangles[Triangle+1];var C=this.Triangles[Triangle+2];
                var Pa=this.Place[A];var Pb=this.Place[B];var Pc=this.Place[C];
                var Min=Vector3.Min(Pa,Vector3.Min(Pb,Pc));var Max=Vector3.Max(Pa,Vector3.Max(Pb,Pc));
                if(Min.X>High.X||Min.Y>High.Y||Min.Z>High.Z||Max.X<Low.X||Max.Y<Low.Y||Max.Z<Low.Z){ continue; }
                this.KeepTriangle(Index,in Capsule,A,B,C);
            }
        }
    }
    private void KeepTriangle(int Index,in Capsule Capsule,int A,int B,int C){
        var Pa=this.Place[A];var Pb=this.Place[B];var Pc=this.Place[C];
        // 棒の中心線と三角形の、最も近い場所を、端と辺から探す。
        var Best=float.MaxValue;
        var Weight=Vector3.Zero;
        var Core=Vector3.Zero;
        void Take(Vector3 Weights,Vector3 OnCore){
            var Distance=Vector3.DistanceSquared(Pa*Weights.X+Pb*Weights.Y+Pc*Weights.Z,OnCore);
            if(Distance<Best){ Best=Distance;Weight=Weights;Core=OnCore; }
        }
        Take(Nearest.OnTriangle(Capsule.Start,Pa,Pb,Pc),Capsule.Start);
        Take(Nearest.OnTriangle(Capsule.End,Pa,Pb,Pc),Capsule.End);
        var (S0,T0)=Nearest.OnSegments(Capsule.Start,Capsule.End,Pa,Pb);
        Take(new(1f-T0,T0,0f),Vector3.Lerp(Capsule.Start,Capsule.End,S0));
        var (S1,T1)=Nearest.OnSegments(Capsule.Start,Capsule.End,Pb,Pc);
        Take(new(0f,1f-T1,T1),Vector3.Lerp(Capsule.Start,Capsule.End,S1));
        var (S2,T2)=Nearest.OnSegments(Capsule.Start,Capsule.End,Pc,Pa);
        Take(new(T2,0f,1f-T2),Vector3.Lerp(Capsule.Start,Capsule.End,S2));
        var Reach=this.AllowedOf(A,Index)*Weight.X+this.AllowedOf(B,Index)*Weight.Y+this.AllowedOf(C,Index)*Weight.Z;
        if(Best>=Reach*Reach||Best<1e-12f){ return; }
        var Away=Pa*Weight.X+Pb*Weight.Y+Pc*Weight.Z-Core;
        var Wa=this.MaximumDistance[A]>0f?Weight.X:0f;
        var Wb=this.MaximumDistance[B]>0f?Weight.Y:0f;
        var Wc=this.MaximumDistance[C]>0f?Weight.Z:0f;
        var Total=Wa*Wa+Wb*Wb+Wc*Wc;
        if(Total<1e-6f){ return; }
        var Push=Away*((Reach/MathF.Sqrt(Best)-1f)/MathF.Max(Total,0.25f));
        this.Place[A]+=Push*Wa;
        this.Place[B]+=Push*Wb;
        this.Place[C]+=Push*Wc;
    }
    /// <summary>
    /// 部品の頂点ごとの場所、法線、接線を書く。法線と接線は、元の向きを骨で回してから、布が曲がった分だけさらに回す。
    /// 元の法線の細工（顔や服の陰影の向き）を残すためである。
    /// </summary>
    internal void Write(int Part,Span<Vector3>Positions,Span<Vector3>Normals,Span<Vector4>Tangents){
        var Mesh=this.Meshes[Part];
        var Source=this.Parts[Part];
        var Offset=this.First[Part];
        var Skinned=new Vector3[Mesh.Rest.Length];
        var Bent=new Vector3[Mesh.Rest.Length];
        for(var Triangle=0;Triangle<Mesh.Triangles.Length;Triangle+=3){
            var A=Mesh.Triangles[Triangle];var B=Mesh.Triangles[Triangle+1];var C=Mesh.Triangles[Triangle+2];
            var Was=Vector3.Cross(this.ShownWanted[Offset+B]-this.ShownWanted[Offset+A],this.ShownWanted[Offset+C]-this.ShownWanted[Offset+A]);
            var Is=Vector3.Cross(this.ShownPlace[Offset+B]-this.ShownPlace[Offset+A],this.ShownPlace[Offset+C]-this.ShownPlace[Offset+A]);
            Skinned[A]+=Was;Skinned[B]+=Was;Skinned[C]+=Was;
            Bent[A]+=Is;Bent[B]+=Is;Bent[C]+=Is;
        }
        for(var Vertex=0;Vertex<Positions.Length;Vertex++){
            var Point=Mesh.PointOfVertex[Vertex];
            Positions[Vertex]=this.ShownPlace[Offset+Point];
            var Normal=Vector3.Zero;
            var Tangent=Vector3.Zero;
            var Handed=Source.Tangents[Vertex];
            for(var Slot=0;Slot<Influences;Slot++){
                var Weight=Source.Weights[Vertex*Influences+Slot];
                if(Weight<=0f){ continue; }
                var Matrix=this.Pose[Source.Joints[Vertex*Influences+Slot]];
                Normal+=Vector3.TransformNormal(Source.Normals[Vertex],Matrix)*Weight;
                Tangent+=Vector3.TransformNormal(new Vector3(Handed.X,Handed.Y,Handed.Z),Matrix)*Weight;
            }
            var Turn=ArcBetween(Skinned[Point],Bent[Point]);
            Normals[Vertex]=Unit(Vector3.Transform(Normal,Turn),Source.Normals[Vertex]);
            Tangents[Vertex]=new(Unit(Vector3.Transform(Tangent,Turn),new(1f,0f,0f)),Handed.W);
        }
    }
    private static Vector3 Unit(Vector3 Value,Vector3 Otherwise){
        var Length=Value.Length();
        return Length>1e-8f?Value/Length:Otherwise;
    }
    /// <summary><paramref name="From"/> の向きを <paramref name="To"/> の向きへ、最も少なく回す回転。</summary>
    private static Quaternion ArcBetween(Vector3 From,Vector3 To){
        if(From.LengthSquared()<1e-20f||To.LengthSquared()<1e-20f){ return Quaternion.Identity; }
        var A=Vector3.Normalize(From);var B=Vector3.Normalize(To);
        var Dot=Vector3.Dot(A,B);
        if(Dot<-0.999999f){
            var Axis=Vector3.Cross(MathF.Abs(A.X)<0.9f?Vector3.UnitX:Vector3.UnitY,A);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Axis),MathF.PI);
        }
        var Cross=Vector3.Cross(A,B);
        return Quaternion.Normalize(new(Cross.X,Cross.Y,Cross.Z,1f+Dot));
    }
}
