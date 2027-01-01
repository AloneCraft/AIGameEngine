using System.Numerics;
namespace AIGameEngine.Rendering;
/// <summary>布の外にあって、布を押しのける丸い棒。座標は体から見た値。</summary>
/// <param name="Velocity">動く速さ（m/s）。</param>
public readonly record struct GarmentBody(Vector3 Start,Vector3 End,float Radius,Vector3 Velocity);
/// <summary>体に付いた布の動き。座標は体から見た m で、速さは世界に対する速さを体の向きで書いた物。見た目だけに使う。</summary>
public sealed partial class GarmentSimulation{
    /// <summary>1 回の刻みの長さの上限（秒）と、1 フレームの刻みの上限。</summary>
    private const float LongestStep=1f/120f;
    private const int MaximumSteps=12;
    /// <summary>硬さの値を、1/120 秒に 1 回直すときの割合へ直す式の底。小さい値でも違いが分かるようにする。</summary>
    private const float StiffnessBase=1000f;
    private const float AirDensity=1.225f;
    private readonly record struct Link(int A,int B,float Length);
    /// <summary>点 <paramref name="Tip"/> と、向かいの辺の上の点（A に <paramref name="Share"/>、B に残り）の間隔。</summary>
    private readonly record struct Strut(int Tip,int A,int B,float Share,float Length);
    /// <summary>このフレームの終わりに布が当たる形。<paramref name="Carried"/> なら体に付いて動き、<paramref name="Back"/> で前のフレームの場所へ戻る。</summary>
    private readonly record struct Shape(Vector3 Start,Vector3 End,float StartRadius,float EndRadius,Vector3 Half,Quaternion Turn,Matrix4x4 Back,Vector3 Velocity,bool Carried);
    private readonly ClothGarment Asset;
    private readonly float[]Loose;
    private readonly Vector3[]Place;
    private readonly Vector3[]Speed;
    private readonly Vector3[]Next;
    private readonly Vector3[]Goal;
    private readonly Vector3[]GoalNormal;
    private readonly Vector3[]GoalLast;
    private readonly Vector3[]Target;
    private readonly Vector3[]Normal;
    private readonly Vector3[]Push;
    private readonly Link[]Edges;
    private readonly Link[]Bends;
    private readonly Strut[]Struts;
    private readonly Link[]Tethers;
    private readonly float Facing;
    private readonly Matrix4x4[]Last;
    private readonly List<Shape>Shapes=[];
    /// <summary>近い点を探すための、ます目の引き出し。同じ引き出しの点を、鎖でつなぐ。</summary>
    private readonly int[]Heads;
    private readonly int[]Chain;
    private readonly (int X,int Y,int Z)[]Homes;
    private readonly List<(int Point,int Triangle,float Side)>Near=[];
    private bool Started;
    /// <summary>見せる形の頂点。<see cref="Advance"/> のたびに書き直す。</summary>
    public StageDynamicVertex[]Vertices{get;}
    /// <summary>最初に渡す形。</summary>
    public StageMeshCreateInfo Mesh{get;}
    /// <summary>計算している点の、今の場所。</summary>
    public ReadOnlySpan<Vector3>Points=>this.Place;
    internal int[]Triangles=>this.Asset.Triangles;
    public GarmentSimulation(ClothGarment Asset){
        ArgumentNullException.ThrowIfNull(Asset);
        this.Asset=Asset;
        var Count=Asset.Points.Length;
        this.Place=[..Asset.Points.Select(static Point=>Point.Position)];
        this.Speed=new Vector3[Count];
        this.Next=new Vector3[Count];
        this.Goal=[..this.Place];
        this.GoalLast=[..this.Place];
        this.Target=[..this.Place];
        this.GoalNormal=[..Asset.Points.Select(static Point=>Point.Normal)];
        this.Normal=new Vector3[Count];
        this.Push=new Vector3[Count];
        this.Heads=new int[BitOperations.RoundUpToPowerOf2((uint)Math.Max(Count,1))*2];
        this.Chain=new int[Count];
        this.Homes=new(int,int,int)[Count];
        this.Loose=[..Asset.Points.Select(static Point=>{
            if(Point.Mass>0f){return 1f/Point.Mass;}
            return 0f;
        })];
        this.Last=new Matrix4x4[Asset.Joints.Length];
        this.Earlier=[..this.Place];
        (this.RingStarts,this.Rings)=RingsOf(Asset.Triangles,Count);
        (this.Edges,this.Bends,this.Struts)=Links(Asset,this.Place);
        this.Tethers=[..Ropes(this.Place,this.Loose,this.Edges)];
        this.MeanEdge=this.Edges.Average(static Edge=>Edge.Length);
        this.Facing=ClothGarment.FacingOf(Asset);
        ClothGarment.Smooth(this.Place,Asset.Triangles,this.Facing,this.Normal);
        this.Vertices=new StageDynamicVertex[Asset.Vertices.Length];
        this.Write();
        this.Mesh=new(){
            Positions=[..this.Vertices.Select(static Vertex=>Vertex.Position)],Normals=[..this.Vertices.Select(static Vertex=>Vertex.Normal)],Tangents=[..this.Vertices.Select(static Vertex=>Vertex.Tangent)],
            Uvs=[..this.Vertices.Select(static Vertex=>Vertex.Uv)],Indices=Asset.Indices,
        };
    }
    private static (Link[]Edges,Link[]Bends,Strut[]Struts) Links(ClothGarment Asset,Vector3[]Rest){
        var Triangles=Asset.Triangles;
        // 辺ごとに、向かいの点を集める。2 つあれば、折れ目になる。
        var Sides=new Dictionary<(int,int),int>();
        var Edges=new List<Link>();
        var Bends=new List<Link>();
        var Struts=new List<Strut>();
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            for(var Turn=0;Turn<3;Turn++){
                var (A,B,Tip)=(Triangles[Corner+Turn],Triangles[Corner+(Turn+1)%3],Triangles[Corner+(Turn+2)%3]);
                var Key=(Math.Min(A,B),Math.Max(A,B));
                if(Sides.TryGetValue(Key,out var Other)){
                    if(Other>=0&&Other!=Tip){Bends.Add(new(Other,Tip,Vector3.Distance(Rest[Other],Rest[Tip])));}
                    Sides[Key]=-1;
                }else{
                    Sides.Add(Key,Tip);
                    Edges.Add(new(A,B,Vector3.Distance(Rest[A],Rest[B])));
                }
            }
            // 面積は、いちばん長い辺と、その向かいの点の間隔で保つ。
            var Longest=0;
            var Length=-1f;
            for(var Turn=0;Turn<3;Turn++){
                var Now=Vector3.DistanceSquared(Rest[Triangles[Corner+Turn]],Rest[Triangles[Corner+(Turn+1)%3]]);
                if(Now>Length){(Longest,Length)=(Turn,Now);}
            }
            if(Length<1e-16f){continue;}
            var (P,Q,Peak)=(Triangles[Corner+Longest],Triangles[Corner+(Longest+1)%3],Triangles[Corner+(Longest+2)%3]);
            var Share=1f-Math.Clamp(Vector3.Dot(Rest[Peak]-Rest[P],Rest[Q]-Rest[P])/Length,0f,1f);
            Struts.Add(new(Peak,P,Q,Share,Vector3.Distance(Rest[Peak],Rest[P]*Share+Rest[Q]*(1f-Share))));
        }
        return ([..Edges],[..Bends],[..Struts]);
    }
    /// <summary>留めた点から、布の上をたどった道のりがいちばん短い組。</summary>
    private static IEnumerable<Link> Ropes(Vector3[]Rest,float[]Loose,Link[]Edges){
        var Neighbours=new List<(int Point,float Length)>[Rest.Length];
        foreach(ref var List in Neighbours.AsSpan()){List=[];}
        foreach(var Edge in Edges){
            Neighbours[Edge.A].Add((Edge.B,Edge.Length));
            Neighbours[Edge.B].Add((Edge.A,Edge.Length));
        }
        var Way=new float[Rest.Length];
        var From=new int[Rest.Length];
        Array.Fill(Way,float.MaxValue);
        var Waiting=new PriorityQueue<int,float>();
        for(var Index=0;Index<Rest.Length;Index++){
            if(Loose[Index]!=0f){continue;}
            Way[Index]=0f;
            From[Index]=Index;
            Waiting.Enqueue(Index,0f);
        }
        while(Waiting.TryDequeue(out var Point,out var Length)){
            if(Length>Way[Point]){continue;}
            foreach(var (Other,More) in Neighbours[Point]){
                if(Length+More>=Way[Other]){continue;}
                Way[Other]=Length+More;
                From[Other]=From[Point];
                Waiting.Enqueue(Other,Way[Other]);
            }
        }
        for(var Index=0;Index<Rest.Length;Index++){
            if(Loose[Index]!=0f&&Way[Index]<float.MaxValue){yield return new(From[Index],Index,Way[Index]);}
        }
    }
    /// <summary>硬さ（0～1）を、1 回の直しで縮める割合へ直す。</summary>
    internal static float Share(float Stiffness,float Seconds,int Passes){
        if(!(Stiffness>0f)){return 0f;}
        if(Stiffness>=1f){return 1f;}
        var Fit=(MathF.Pow(StiffnessBase,Stiffness)-1f)/(StiffnessBase-1f);
        return 1f-MathF.Pow(1f-Fit,Seconds*120f/Passes);
    }
    /// <summary>今の場所を捨てて、次の <see cref="Advance"/> で体に付いた形から始める。</summary>
    public void Reset()=>this.Started=false;
    /// <param name="Palette">素材の関節の順に並べた、バインドの姿勢から今の姿勢への行列。</param>
    /// <param name="Moved">体が世界の中で動いた分。前のフレームの体から見た座標を、今の体から見た座標へ直す。</param>
    /// <param name="Pull">重力（m/s²）と風（m/s）。体から見た向き。</param>
    /// <param name="Inside">同じ体の、この布より内側の布。このフレームの分を先に進めておく。この布は、その表（点の法線の向き）の外側を通る。</param>
    public void Advance(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved,float Seconds,Vector3 Pull,Vector3 Wind,ReadOnlySpan<GarmentBody>Bodies,ReadOnlySpan<GarmentSimulation>Inside=default){
        if(Palette.Length!=this.Last.Length){throw new ArgumentException("The palette does not have one matrix per joint of the cloth.",nameof(Palette));}
        this.Pose(Palette);
        this.Wear(Inside);
        if(!this.Started){
            this.Started=true;
            this.Goal.CopyTo(this.Place,0);
            this.Goal.CopyTo(this.GoalLast,0);
            Array.Clear(this.Speed);
            Palette.CopyTo(this.Last);
            this.StartOutside();
            this.Rest();
        }else if(Seconds>0f){
            this.Carry(Palette,in Moved);
            this.Rest();
            var Steps=Math.Clamp((int)MathF.Ceiling(Seconds/LongestStep-1e-3f),1,MaximumSteps);
            this.Collect(Palette,Bodies);
            for(var Step=1;Step<=Steps;Step++){this.Run(Seconds/Steps,Step/(float)Steps,Steps,Pull,Wind);}
            this.Goal.CopyTo(this.GoalLast,0);
            Palette.CopyTo(this.Last);
        }else{
            this.Rest();
        }
        ClothGarment.Smooth(this.Place,this.Asset.Triangles,this.Facing,this.Normal);
        this.Write();
    }
    private void Pose(ReadOnlySpan<Matrix4x4>Palette){
        for(var Index=0;Index<this.Goal.Length;Index++){
            ref readonly var Point=ref this.Asset.Points[Index];
            var (Position,Normal)=(Vector3.Zero,Vector3.Zero);
            void Add(in Matrix4x4 Joint,float Weight,in GarmentPoint Point){
                if(Weight==0f){return;}
                Position+=Vector3.Transform(Point.Position,Joint)*Weight;
                Normal+=Vector3.TransformNormal(Point.Normal,Joint)*Weight;
            }
            Add(in Palette[Point.Joints.A],Point.Weights.X,in Point);
            Add(in Palette[Point.Joints.B],Point.Weights.Y,in Point);
            Add(in Palette[Point.Joints.C],Point.Weights.Z,in Point);
            Add(in Palette[Point.Joints.D],Point.Weights.W,in Point);
            this.Goal[Index]=Position;
            if(Normal.LengthSquared()>1e-16f){this.GoalNormal[Index]=Vector3.Normalize(Normal);}
        }
    }
    /// <summary>前のフレームの値を今の座標へ直し、体の動きのうち遅れない分だけ、布を体と一緒に動かす。</summary>
    private void Carry(ReadOnlySpan<Matrix4x4>Palette,in Matrix4x4 Moved){
        var Total=Moved;
        var Before=this.Last[this.Asset.Reference]*Moved;
        var After=Palette[this.Asset.Reference];
        if(Matrix4x4.Decompose(Before,out _,out var Old,out _)&&Matrix4x4.Decompose(After,out _,out var New,out _)){
            var Pivot=this.Asset.Points[0].Position;
            var From=Vector3.Transform(Pivot,Before);
            var To=Vector3.Transform(Pivot,After);
            var Turn=Quaternion.Slerp(Quaternion.Identity,Quaternion.Normalize(New*Quaternion.Conjugate(Old)),1f-Math.Clamp(this.Asset.Settings.AngularLag,0f,1f));
            Total=Moved*Matrix4x4.CreateTranslation(-From)*Matrix4x4.CreateFromQuaternion(Turn)*Matrix4x4.CreateTranslation(From+(To-From)*(1f-Math.Clamp(this.Asset.Settings.LinearLag,0f,1f)));
        }
        for(var Index=0;Index<this.Place.Length;Index++){
            this.Place[Index]=Vector3.Transform(this.Place[Index],Total);
            this.GoalLast[Index]=Vector3.Transform(this.GoalLast[Index],Total);
            this.Speed[Index]=Vector3.TransformNormal(this.Speed[Index],Total);
        }
        foreach(ref var Joint in this.Last.AsSpan()){Joint*=Total;}
    }
    private void Collect(ReadOnlySpan<Matrix4x4>Palette,ReadOnlySpan<GarmentBody>Bodies){
        this.Shapes.Clear();
        foreach(ref readonly var Item in this.Asset.Colliders.AsSpan()){
            var Joint=Palette[Item.Joint];
            if(!Matrix4x4.Invert(Joint,out var Back)||!Matrix4x4.Decompose(Joint,out var Scale,out var Turn,out _)){continue;}
            var Size=MathF.Max(MathF.Abs(Scale.X),MathF.Max(MathF.Abs(Scale.Y),MathF.Abs(Scale.Z)));
            this.Shapes.Add(new(Vector3.Transform(Item.Start,Joint),Vector3.Transform(Item.End,Joint),Item.StartRadius*Size,Item.EndRadius*Size,Item.Half*Size,Quaternion.Normalize(Turn*Item.Turn),Back*this.Last[Item.Joint],Vector3.Zero,true));
        }
        foreach(ref readonly var Body in Bodies){this.Shapes.Add(new(Body.Start,Body.End,Body.Radius,Body.Radius,Vector3.Zero,Quaternion.Identity,Matrix4x4.Identity,Body.Velocity,false));}
    }
    private void Run(float Step,float Along,int Steps,Vector3 Pull,Vector3 Wind){
        var Settings=this.Asset.Settings;
        for(var Index=0;Index<this.Target.Length;Index++){this.Target[Index]=Vector3.Lerp(this.GoalLast[Index],this.Goal[Index],Along);}
        this.Settle(1f-MathF.Pow(1f-Math.Clamp(Settings.LocalDamping,0f,1f),Step*60f));
        this.Blow(Settings,Wind);
        var Keep=MathF.Pow(1f-Math.Clamp(Settings.Damping,0f,1f),Step*60f);
        for(var Index=0;Index<this.Next.Length;Index++){
            if(this.Loose[Index]==0f){
                this.Next[Index]=this.Target[Index];
                continue;
            }
            var Air=this.Push[Index]*this.Loose[Index]*Step;
            // 軽い点が、風より速くなって暴れないようにする。
            var Fastest=(Wind-this.Speed[Index]).Length();
            if(Air.LengthSquared()>Fastest*Fastest){Air*=Fastest/Air.Length();}
            this.Speed[Index]=(this.Speed[Index]+Pull*(Settings.PullScale*Step)+Air)*Keep;
            this.Next[Index]=this.Place[Index]+this.Speed[Index]*Step;
        }
        var Passes=Math.Clamp((Settings.Iterations+1)/2,1,16);
        var Edge=Share(Settings.Edge,Step,Passes);
        var Bend=Share(Settings.Bend,Step,Passes);
        var Area=Share(Settings.Area,Step,Passes);
        this.FindNear(Settings.SelfThickness,Step);
        this.FindUnder(Along);
        for(var Pass=0;Pass<Passes;Pass++){
            foreach(ref readonly var Link in this.Edges.AsSpan()){this.Hold(in Link,Edge);}
            foreach(ref readonly var Link in this.Bends.AsSpan()){this.Hold(in Link,Bend);}
            foreach(ref readonly var Strut in this.Struts.AsSpan()){this.Hold(in Strut,Area);}
            this.Limit(Settings,Step,Passes);
            this.Separate(Settings);
            this.Touch(Settings,Step,Along,Steps);
            this.Cover();
        }
        // 1 つの組を離すと隣の組が少し戻るので、最後にもう一度そろえる。
        this.Cover();
        for(var Index=0;Index<this.Next.Length;Index++){
            this.Speed[Index]=(this.Next[Index]-this.Place[Index])/Step;
            this.Place[Index]=this.Next[Index];
        }
    }
    /// <summary>布全体の移動と回転を残して、そこから外れた速さを減らす。</summary>
    private void Settle(float Share){
        if(!(Share>0f)){return;}
        var (Mass,Centre,Mean)=(0f,Vector3.Zero,Vector3.Zero);
        for(var Index=0;Index<this.Place.Length;Index++){
            var Weight=this.Asset.Points[Index].Mass;
            Mass+=Weight;
            Centre+=this.Place[Index]*Weight;
            Mean+=this.Speed[Index]*Weight;
        }
        if(!(Mass>0f)){return;}
        Centre/=Mass;
        Mean/=Mass;
        // 回りにくさの表の 3 行と、回る勢い。
        var (RowX,RowY,RowZ,Spin)=(Vector3.Zero,Vector3.Zero,Vector3.Zero,Vector3.Zero);
        for(var Index=0;Index<this.Place.Length;Index++){
            var Weight=this.Asset.Points[Index].Mass;
            var Arm=this.Place[Index]-Centre;
            var Squared=Arm.LengthSquared();
            RowX+=(new Vector3(Squared,0f,0f)-Arm*Arm.X)*Weight;
            RowY+=(new Vector3(0f,Squared,0f)-Arm*Arm.Y)*Weight;
            RowZ+=(new Vector3(0f,0f,Squared)-Arm*Arm.Z)*Weight;
            Spin+=Vector3.Cross(Arm,this.Speed[Index])*Weight;
        }
        var Turn=Vector3.Zero;
        var Side=Vector3.Cross(RowY,RowZ);
        var Volume=Vector3.Dot(RowX,Side);
        var Size=(RowX.X+RowY.Y+RowZ.Z)/3f;
        // 点が一直線に並ぶと解けないので、そのときは回転を考えない。
        if(Volume>Size*Size*Size*1e-6f){Turn=(Side*Spin.X+Vector3.Cross(RowZ,RowX)*Spin.Y+Vector3.Cross(RowX,RowY)*Spin.Z)/Volume;}
        for(var Index=0;Index<this.Place.Length;Index++){
            if(this.Loose[Index]==0f){continue;}
            this.Speed[Index]+=(Mean+Vector3.Cross(Turn,this.Place[Index]-Centre)-this.Speed[Index])*Share;
        }
    }
    /// <summary>三角形ごとに、風と布の速さの差から、引く力と持ち上げる力を求める。</summary>
    private void Blow(in GarmentSettings Settings,Vector3 Wind){
        Array.Clear(this.Push);
        if(Settings.Drag<=0f&&Settings.Lift<=0f){return;}
        var Triangles=this.Asset.Triangles;
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            var (A,B,C)=(Triangles[Corner],Triangles[Corner+1],Triangles[Corner+2]);
            var Face=Vector3.Cross(this.Place[B]-this.Place[A],this.Place[C]-this.Place[A]);
            var Twice=Face.Length();
            if(Twice<1e-12f){continue;}
            Face/=Twice;
            var Air=Wind-(this.Speed[A]+this.Speed[B]+this.Speed[C])/3f;
            var Through=Vector3.Dot(Air,Face);
            if(Through<0f){(Face,Through)=(-Face,-Through);}
            var Force=(Air*((Settings.Drag-Settings.Lift)*Through)+Face*(Settings.Lift*Air.LengthSquared()))*(AirDensity*Twice/12f);
            this.Push[A]+=Force;
            this.Push[B]+=Force;
            this.Push[C]+=Force;
        }
    }
    private void Hold(in Link Link,float Share){
        var (LooseA,LooseB)=(this.Loose[Link.A],this.Loose[Link.B]);
        var Sum=LooseA+LooseB;
        if(Sum==0f||Share==0f){return;}
        var Along=this.Next[Link.B]-this.Next[Link.A];
        var Length=Along.Length();
        if(Length<1e-9f){return;}
        var Correction=Along*((Length-Link.Length)/Length*Share/Sum);
        this.Next[Link.A]+=Correction*LooseA;
        this.Next[Link.B]-=Correction*LooseB;
    }
    private void Hold(in Strut Strut,float Share){
        var Rest=1f-Strut.Share;
        var (Tip,LooseA,LooseB)=(this.Loose[Strut.Tip],this.Loose[Strut.A],this.Loose[Strut.B]);
        var Sum=Tip+LooseA*Strut.Share*Strut.Share+LooseB*Rest*Rest;
        if(Sum==0f||Share==0f){return;}
        var Along=this.Next[Strut.A]*Strut.Share+this.Next[Strut.B]*Rest-this.Next[Strut.Tip];
        var Length=Along.Length();
        if(Length<1e-9f){return;}
        var Correction=Along*((Length-Strut.Length)/Length*Share/Sum);
        this.Next[Strut.Tip]+=Correction*Tip;
        this.Next[Strut.A]-=Correction*(LooseA*Strut.Share);
        this.Next[Strut.B]-=Correction*(LooseB*Rest);
    }
    /// <summary>留めた点と、体に付いた場所からの、離れすぎを戻す。</summary>
    private void Limit(in GarmentSettings Settings,float Step,int Passes){
        if(Settings.TetherScale>0f){
            foreach(ref readonly var Rope in this.Tethers.AsSpan()){
                var Along=this.Next[Rope.B]-this.Next[Rope.A];
                var Length=Along.Length();
                var Longest=Rope.Length*Settings.TetherScale;
                if(Length>Longest){this.Next[Rope.B]=this.Next[Rope.A]+Along*(Longest/Length);}
            }
        }
        for(var Index=0;Index<this.Next.Length;Index++){
            if(this.Loose[Index]==0f){continue;}
            ref readonly var Point=ref this.Asset.Points[Index];
            var Home=this.Target[Index];
            if(Point.Drive>0f){this.Next[Index]=Vector3.Lerp(this.Next[Index],Home,Share(Point.Drive,Step,Passes));}
            var Away=this.Next[Index]-Home;
            var Length=Away.Length();
            if(Length>Point.Reach){this.Next[Index]=Home+Away*(Point.Reach/Length);}
            if(!(Point.BackRadius>0f)){continue;}
            // 体の内側に、点を押し返す球を置く。
            var Centre=Home-this.GoalNormal[Index]*(Point.BackRadius+Point.BackDistance);
            Away=this.Next[Index]-Centre;
            Length=Away.Length();
            if(Length<Point.BackRadius&&Length>1e-9f){this.Next[Index]=Centre+Away*(Point.BackRadius/Length);}
        }
    }
    /// <summary>体に付いた形を、フレームの途中の場所へ戻す。終わりの場所へ一度に飛ばすと、布を飛び越えて反対側へ押し出す。</summary>
    private static Shape Midway(in Shape Shape,float Along){
        if(!Shape.Carried||Along>=1f){return Shape;}
        var Turn=Shape.Turn;
        if(Shape.Half!=Vector3.Zero&&Matrix4x4.Decompose(Shape.Back,out _,out var Before,out _)){Turn=Quaternion.Slerp(Quaternion.Normalize(Before*Turn),Turn,Along);}
        return Shape with{Start=Vector3.Lerp(Vector3.Transform(Shape.Start,Shape.Back),Shape.Start,Along),End=Vector3.Lerp(Vector3.Transform(Shape.End,Shape.Back),Shape.End,Along),Turn=Turn};
    }
    private void Touch(in GarmentSettings Settings,float Step,float Along,int Steps){
        foreach(var Final in this.Shapes){
            var Shape=Midway(in Final,Along);
            for(var Index=0;Index<this.Next.Length;Index++){
                if(this.Loose[Index]==0f){continue;}
                var Point=this.Next[Index];
                Vector3 Normal;
                float Depth;
                if(Shape.Half!=Vector3.Zero){Depth=InBox(in Shape,Point,Settings.Thickness,out Normal);}else{Depth=InRod(in Shape,Point,Settings.Thickness,out Normal);}
                if(!(Depth>0f)){continue;}
                Point+=Normal*Depth;
                // 触れている面が、この刻みで動いた分。
                var Surface=Shape.Velocity*Step;
                if(Shape.Carried){Surface=(Point-Vector3.Transform(Point,Shape.Back))/Steps;}
                var Slide=Point-this.Place[Index]-Surface;
                Slide-=Normal*Vector3.Dot(Slide,Normal);
                var Length=Slide.Length();
                if(Length>1e-9f){Point-=Slide*MathF.Min(1f,Settings.Friction*Depth/Length);}
                this.Next[Index]=Point;
            }
        }
    }
    private static float InRod(in Shape Shape,Vector3 Point,float Gap,out Vector3 Normal){
        var Along=Shape.End-Shape.Start;
        var Squared=Along.LengthSquared();
        var Share=0f;
        if(Squared>1e-12f){Share=Math.Clamp(Vector3.Dot(Point-Shape.Start,Along)/Squared,0f,1f);}
        Normal=Point-(Shape.Start+Along*Share);
        var Length=Normal.Length();
        if(Length<1e-9f){
            Normal=Vector3.UnitY;
            return 0f;
        }
        Normal/=Length;
        return Shape.StartRadius+(Shape.EndRadius-Shape.StartRadius)*Share+Gap-Length;
    }
    private static float InBox(in Shape Shape,Vector3 Point,float Gap,out Vector3 Normal){
        var Inside=Vector3.Transform(Point-Shape.Start,Quaternion.Conjugate(Shape.Turn));
        var Room=Shape.Half+new Vector3(Gap)-Vector3.Abs(Inside);
        Normal=Vector3.UnitY;
        if(Room.X<=0f||Room.Y<=0f||Room.Z<=0f){return 0f;}
        // いちばん近い面から出す。
        var (Depth,Axis,Side)=(Room.X,Vector3.UnitX,Inside.X);
        if(Room.Y<Depth){(Depth,Axis,Side)=(Room.Y,Vector3.UnitY,Inside.Y);}
        if(Room.Z<Depth){(Depth,Axis,Side)=(Room.Z,Vector3.UnitZ,Inside.Z);}
        if(Side<0f){Axis=-Axis;}
        Normal=Vector3.Transform(Axis,Shape.Turn);
        return Depth;
    }
    /// <summary>この刻みで近づくかもしれない、点と三角形の組を集める。</summary>
    private void FindNear(float Gap,float Step){
        this.Near.Clear();
        if(!(Gap>0f)){return;}
        var Mean=0f;
        foreach(ref readonly var Edge in this.Edges.AsSpan()){Mean+=Edge.Length;}
        var Size=MathF.Max(Mean/this.Edges.Length,Gap)*1.5f;
        (int X,int Y,int Z)Cell(Vector3 Point)=>((int)MathF.Floor(Point.X/Size),(int)MathF.Floor(Point.Y/Size),(int)MathF.Floor(Point.Z/Size));
        var Mask=this.Heads.Length-1;
        int Drawer(int X,int Y,int Z)=>(X*73856093^Y*19349663^Z*83492791)&Mask;
        // 点を、ますごとの鎖につなぐ。違うますが同じ引き出しに入ることがあるので、読むときにますを比べる。
        Array.Fill(this.Heads,-1);
        for(var Index=0;Index<this.Place.Length;Index++){
            this.Homes[Index]=Cell(this.Place[Index]);
            ref var Head=ref this.Heads[Drawer(this.Homes[Index].X,this.Homes[Index].Y,this.Homes[Index].Z)];
            this.Chain[Index]=Head;
            Head=Index;
        }
        var Triangles=this.Asset.Triangles;
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            var (A,B,C)=(Triangles[Corner],Triangles[Corner+1],Triangles[Corner+2]);
            var (PlaceA,PlaceB,PlaceC)=(this.Place[A],this.Place[B],this.Place[C]);
            var Face=Vector3.Cross(PlaceB-PlaceA,PlaceC-PlaceA);
            var Twice=Face.Length();
            if(Twice<1e-10f){continue;}
            Face/=Twice;
            var (Least,Most)=(Vector3.Min(PlaceA,Vector3.Min(PlaceB,PlaceC)),Vector3.Max(PlaceA,Vector3.Max(PlaceB,PlaceC)));
            var (Low,High)=(Cell(Least-new Vector3(Gap)),Cell(Most+new Vector3(Gap)));
            if(High.X-Low.X>8||High.Y-Low.Y>8||High.Z-Low.Z>8){continue;}
            for(var X=Low.X;X<=High.X;X++){
                for(var Y=Low.Y;Y<=High.Y;Y++){
                    for(var Z=Low.Z;Z<=High.Z;Z++){
                        for(var Point=this.Heads[Drawer(X,Y,Z)];Point>=0;Point=this.Chain[Point]){
                            if(this.Homes[Point]!=(X,Y,Z)||Point==A||Point==B||Point==C){continue;}
                            var From=this.Place[Point];
                            // この刻みで届く所までに、入る物だけを残す。
                            var Room=Gap+(this.Speed[Point]-this.Speed[A]).Length()*Step;
                            var Height=Vector3.Dot(From-PlaceA,Face);
                            if(MathF.Abs(Height)>Room||Vector3.Max(Least-From,From-Most) is var Out&&MathF.Max(Out.X,MathF.Max(Out.Y,Out.Z))>Room||this.AlwaysNear(Point,A,B,C,Gap)){continue;}
                            var Side=1f;
                            if(Height<0f){Side=-1f;}
                            this.Near.Add((Point,Corner,Side));
                        }
                    }
                }
            }
        }
    }
    /// <summary>元の形でも近い組は、離さない。</summary>
    private bool AlwaysNear(int Point,int A,int B,int C,float Gap){
        var Points=this.Asset.Points;
        var From=Points[Point].Position;
        var Closest=MathF.Min(Vector3.DistanceSquared(From,Points[A].Position),MathF.Min(Vector3.DistanceSquared(From,Points[B].Position),Vector3.DistanceSquared(From,Points[C].Position)));
        return Closest<Gap*Gap*1.44f;
    }
    /// <summary>布どうしを、決めた間隔まで離す。</summary>
    private void Separate(in GarmentSettings Settings){
        var Triangles=this.Asset.Triangles;
        foreach(var (Point,Corner,Side) in this.Near){
            var (A,B,C)=(Triangles[Corner],Triangles[Corner+1],Triangles[Corner+2]);
            var (PlaceA,PlaceB,PlaceC)=(this.Next[A],this.Next[B],this.Next[C]);
            var Face=Vector3.Cross(PlaceB-PlaceA,PlaceC-PlaceA);
            var Twice=Face.Length();
            if(Twice<1e-12f){continue;}
            Face*=Side/Twice;
            var From=this.Next[Point]-PlaceA;
            var Height=Vector3.Dot(From,Face);
            if(Height>=Settings.SelfThickness||Height<-Settings.SelfThickness){continue;}
            var Foot=this.Next[Point]-Face*Height;
            var ShareA=Vector3.Dot(Vector3.Cross(PlaceC-PlaceB,Foot-PlaceB),Face)*Side/Twice;
            var ShareB=Vector3.Dot(Vector3.Cross(PlaceA-PlaceC,Foot-PlaceC),Face)*Side/Twice;
            var ShareC=1f-ShareA-ShareB;
            if(ShareA<0f||ShareB<0f||ShareC<0f){continue;}
            var Sum=this.Loose[Point]+this.Loose[A]*ShareA*ShareA+this.Loose[B]*ShareB*ShareB+this.Loose[C]*ShareC*ShareC;
            if(Sum==0f){continue;}
            var Correction=Face*((Settings.SelfThickness-Height)/Sum);
            this.Next[Point]+=Correction*this.Loose[Point];
            this.Next[A]-=Correction*(this.Loose[A]*ShareA);
            this.Next[B]-=Correction*(this.Loose[B]*ShareB);
            this.Next[C]-=Correction*(this.Loose[C]*ShareC);
        }
    }
    private void Write(){
        var Triangles=this.Asset.Triangles;
        for(var Index=0;Index<this.Vertices.Length;Index++){
            ref readonly var Vertex=ref this.Asset.Vertices[Index];
            var (A,B,C)=(Triangles[Vertex.Triangle*3],Triangles[Vertex.Triangle*3+1],Triangles[Vertex.Triangle*3+2]);
            Vector3 At(Vector3 Place)=>ClothGarment.At(Place,this.Place[A],this.Place[B],this.Place[C],this.Normal[A],this.Normal[B],this.Normal[C]);
            var Position=At(Vertex.Place);
            this.Vertices[Index]=new(Position,Unit(At(Vertex.NormalTip)-Position,Vector3.UnitY),new(Unit(At(Vertex.TangentTip)-Position,Vector3.UnitX),Vertex.Side),Vertex.Uv);
        }
    }
    private static Vector3 Unit(Vector3 Value,Vector3 Otherwise){
        if(!(Value.LengthSquared()>1e-20f)){return Otherwise;}
        return Vector3.Normalize(Value);
    }
}
