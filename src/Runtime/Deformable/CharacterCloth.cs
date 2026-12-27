using System.Numerics;
namespace CSharpGameEngine.Runtime.Deformable;
/// <summary>部品ごとの布の設定。</summary>
internal readonly record struct ClothSettings(float Pinned,float Looseness,float Stiffness,float BendStiffness,float Damping,float Gravity,float Thickness,bool SelfContact,float BodyScale);
/// <summary>布にする部品。座標は骨を結び付けた時のモデルの座標。</summary>
internal sealed record ClothPart(IReadOnlyList<Vector3>Positions,IReadOnlyList<Vector3>Normals,IReadOnlyList<Vector4>Tangents,IReadOnlyList<int>Indices,
    IReadOnlyList<ushort>Joints,IReadOnlyList<float>Weights,ClothSettings Settings,Vector3?PinPlace=null);
/// <summary>1 人のキャラクターの布にする部品をまとめて動かす。部品どうしも重ならないように、1 つの計算にする。</summary>
internal sealed class CharacterCloth {
    internal const int Influences=8;
    private const float Step=1f/120f;
    private const int MostSteps=4;
    private const int Iterations=4;
    /// <summary>1 フレームで体がこれより動いたら、瞬間移動とみなして置き直す（m）。</summary>
    private const float Jump=0.5f;
    private readonly record struct Link(int A,int B,float Length,float Strength);
    private readonly ClothPart[]Parts;
    private readonly SurfaceMesh[]Meshes;
    private readonly int[]First;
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
    internal CharacterCloth(IReadOnlyList<ClothPart>Parts,Capsule[]Body){
        this.Parts=[.. Parts];
        this.Body=Body;
        this.Meshes=[.. Parts.Select(static Part=>new SurfaceMesh(Part.Positions,Part.Indices))];
        this.First=new int[this.Meshes.Length];
        var Count=0;
        for(var Part=0;Part<this.Meshes.Length;Part++){
            this.First[Part]=Count;
            Count+=this.Meshes[Part].Rest.Length;
        }
        this.Rest=new Vector3[Count];
        this.Group=new int[Count];
        this.Joints=new ushort[Count*Influences];
        this.Weights=new float[Count*Influences];
        this.Pinned=new bool[Count];
        this.MaximumDistance=new float[Count];
        var Thickness=new float[Count];
        List<int>Triangles=[];List<int>Edges=[];List<Link>Links=[];
        for(var Part=0;Part<this.Meshes.Length;Part++){
            var Mesh=this.Meshes[Part];
            var Source=this.Parts[Part];
            var Offset=this.First[Part];
            for(var Point=0;Point<Mesh.Rest.Length;Point++){
                this.Rest[Offset+Point]=Mesh.Rest[Point];
                this.Group[Offset+Point]=Part;
                Thickness[Offset+Point]=MathF.Max(Source.Settings.Thickness,0.0005f);
                for(var Slot=0;Slot<Influences;Slot++){
                    this.Joints[(Offset+Point)*Influences+Slot]=Source.Joints[Mesh.VertexOfPoint[Point]*Influences+Slot];
                    this.Weights[(Offset+Point)*Influences+Slot]=Source.Weights[Mesh.VertexOfPoint[Point]*Influences+Slot];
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
            this.Hold(Mesh,Source,Offset);
        }
        this.Triangles=[.. Triangles];
        this.Links=[.. Links];
        this.Contacts=new(this.Rest,this.Triangles,[.. Edges],[.. this.MaximumDistance.Select(static Value=>Value>0f)],Thickness,this.Group,[.. this.Parts.Select(static Part=>Part.Settings.SelfContact)]);
        var Sum=0f;
        for(var Edge=0;Edge<Edges.Count;Edge+=2){ Sum+=Vector3.Distance(this.Rest[Edges[Edge]],this.Rest[Edges[Edge+1]]); }
        this.LongestMove=MathF.Max(Edges.Count>0?Sum/(Edges.Count/2)*0.75f:0.02f,0.008f);
        this.Allowed=new float[Count*Body.Length];
        for(var Point=0;Point<Count;Point++){
            var Settings=this.Parts[this.Group[Point]].Settings;
            for(var Index=0;Index<Body.Length;Index++){
                var Capsule=Body[Index];
                var Full=Capsule.Radius*MathF.Max(Settings.BodyScale,0f)+Thickness[Point];
                var Apart=Vector3.Distance(this.Rest[Point],OnCapsule(in Capsule,this.Rest[Point]));
                // 骨に付かない形は、今の座標で渡されるので、元の形とは比べない。
                this.Allowed[Point*Body.Length+Index]=Capsule.Joint<0?Full:MathF.Min(Full,MathF.Max(Apart-0.001f,0f));
            }
        }
        this.Place=new Vector3[Count];
        this.Last=new Vector3[Count];
        this.Start=new Vector3[Count];
        this.Target=new Vector3[Count];
        this.Wanted=new Vector3[Count];
    }
    /// <summary>点の数。</summary>
    internal int PointCount=>this.Rest.Length;
    /// <summary>骨に付いて動くだけの点か。</summary>
    internal bool IsPinned(int Point)=>this.Pinned[Point];
    internal int PointOfVertex(int Part,int Vertex)=>this.First[Part]+this.Meshes[Part].PointOfVertex[Vertex];
    /// <summary>今の点の場所。座標はモデルの座標。</summary>
    internal ReadOnlySpan<Vector3>Positions=>this.Place;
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
                    this.Pinned[Offset+Point]=true;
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
            this.MaximumDistance[Offset+Point]=this.Pinned[Offset+Point]||Far[Point]==float.MaxValue?0f:Far[Point]*MathF.Max(Source.Settings.Looseness,0f);
        }
    }
    /// <param name="Palette">骨ごとの、結び付けた形から今の形への行列。</param>
    /// <param name="Moved">前のフレームのモデルの座標から今の座標への変換。</param>
    /// <param name="Down">重力の加速度（モデルの座標、m/s²）。</param>
    /// <param name="Extra">骨に付けず、今の座標で渡す体の形。</param>
    internal void Advance(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved,Vector3 Down,float Seconds,IReadOnlyList<Capsule>?Extra=null){
        if(this.Pose.Length!=Palette.Length){ this.Pose=new Matrix4x4[Palette.Length]; }
        Palette.CopyTo(this.Pose);
        this.Skin(Palette,this.Wanted);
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
        for(var Index=1;Index<=Steps;Index++){
            var Blend=Index/(float)Steps;
            for(var Capsule=0;Capsule<this.Now.Length;Capsule++){
                var From=this.Before[Capsule];var To=this.Now[Capsule];
                this.Between[Capsule]=To with { Start=Vector3.Lerp(From.Start,To.Start,Blend),End=Vector3.Lerp(From.End,To.End,Blend) };
            }
            this.Tick(Down,Blend);
        }
        this.Wanted.CopyTo(this.Target,0);
        this.Now.CopyTo(this.Before,0);
    }
    private void Reset(){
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
    private void Skin(ReadOnlySpan<Matrix4x4>Palette,Span<Vector3>Result){
        for(var Point=0;Point<Result.Length;Point++){
            var Sum=Vector3.Zero;
            var Total=0f;
            for(var Slot=0;Slot<Influences;Slot++){
                var Weight=this.Weights[Point*Influences+Slot];
                if(Weight<=0f){ continue; }
                Sum+=Vector3.Transform(this.Rest[Point],Palette[this.Joints[Point*Influences+Slot]])*Weight;
                Total+=Weight;
            }
            Result[Point]=Total>1e-5f?Sum/Total:this.Rest[Point];
        }
    }
    private void Tick(Vector3 Down,float Blend){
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
        this.Contacts.Resolve(this.Start,this.Place);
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
            var Was=Vector3.Cross(this.Wanted[Offset+B]-this.Wanted[Offset+A],this.Wanted[Offset+C]-this.Wanted[Offset+A]);
            var Is=Vector3.Cross(this.Place[Offset+B]-this.Place[Offset+A],this.Place[Offset+C]-this.Place[Offset+A]);
            Skinned[A]+=Was;Skinned[B]+=Was;Skinned[C]+=Was;
            Bent[A]+=Is;Bent[B]+=Is;Bent[C]+=Is;
        }
        for(var Vertex=0;Vertex<Positions.Length;Vertex++){
            var Point=Mesh.PointOfVertex[Vertex];
            Positions[Vertex]=this.Place[Offset+Point];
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
