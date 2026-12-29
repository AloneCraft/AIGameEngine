using System.Numerics;
using System.Text;
namespace CSharpGameEngine.Rendering;
/// <summary>布 1 枚の硬さと重さ。長さは m、速さは m/s。硬さは 0（効かない）～1（まったく変わらない）。</summary>
public record struct GarmentSettings() {
    /// <summary>伸びにくさ、曲がりにくさ、形の面積の変わりにくさ。</summary>
    public float Edge=1f;
    public float Bend=1f;
    public float Area=1f;
    /// <summary>いちばん近い留めた点から、元の道のりの何倍まで離れてよいか。0 なら限らない。</summary>
    public float TetherScale=1f;
    /// <summary>重力の倍率。</summary>
    public float PullScale=1f;
    /// <summary>1/60 秒ごとに失う速さの割合。</summary>
    public float Damping=0.01f;
    /// <summary>1/60 秒ごとに失う、布全体の移動と回転から外れた速さの割合。揺れやしわだけを静める。</summary>
    public float LocalDamping=0f;
    /// <summary>風に引かれる強さと、面に垂直に押し上げられる強さ。</summary>
    public float Drag=0.035f;
    public float Lift=0.035f;
    /// <summary>当たる形との隙間（m）と、すべりにくさ（0～1）。</summary>
    public float Thickness=0.01f;
    public float Friction=0.8f;
    /// <summary>布どうしが近づける距離（m）。0 なら、布どうしは当たらない。</summary>
    public float SelfThickness=0f;
    /// <summary>体の移動と回転を、布がどれだけ遅れとして感じるか。0 なら体と一緒に動き、1 なら世界に取り残される。</summary>
    public float LinearLag=0.75f;
    public float AngularLag=0.75f;
    /// <summary>1/60 秒あたりの、つながりを直す回数。</summary>
    public int Iterations=1;
}
/// <summary>布の点 1 つ。場所と向きは、体の形を作ったとき（バインドの姿勢）の値。</summary>
/// <param name="Joints">付いて動く関節 4 つ（<see cref="ClothGarment.Joints"/> の番号）。</param>
/// <param name="Mass">重さ（kg）。0 なら留めた点で、体に付いて動く。</param>
/// <param name="Reach">体に付いた場所から離れてよい距離（m）。</param>
/// <param name="BackDistance">体の内側へ入ってよい深さ（m）。<paramref name="BackRadius"/> が 0 なら使わない。</param>
/// <param name="BackRadius">内側から押し返す球の半径（m）。</param>
/// <param name="Drive">体に付いた場所へ引き戻す強さ（0～1）。</param>
public readonly record struct GarmentPoint(Vector3 Position,Vector3 Normal,(int A,int B,int C,int D)Joints,Vector4 Weights,float Mass,float Reach,float BackDistance,float BackRadius,float Drive);
/// <summary>見せる形の頂点 1 つ。いちばん近い三角形の上の場所（重み A・B と、残り）と、面からの高さで表す。</summary>
/// <param name="Place">頂点の場所：重み A、重み B、面からの高さ（m）。</param>
/// <param name="NormalTip">頂点から法線の向きへ進んだ点を、同じ表し方で書いた物。</param>
/// <param name="TangentTip">頂点から接線の向きへ進んだ点。</param>
/// <param name="Side">従法線の向き（1 か -1）。</param>
public readonly record struct GarmentVertex(int Triangle,Vector3 Place,Vector3 NormalTip,Vector3 TangentTip,float Side,Vector2 Uv);
/// <summary>布が当たる形。関節に付いて動く。</summary>
/// <param name="Half">0 なら、<paramref name="Start"/>（半径 <paramref name="StartRadius"/>）から <paramref name="End"/> までの丸い棒。正なら、<paramref name="Start"/> を中心にした箱の半分の大きさ。</param>
/// <param name="Turn">箱の向き。</param>
public readonly record struct GarmentCollider(int Joint,Vector3 Start,Vector3 End,float StartRadius,float EndRadius,Vector3 Half,Quaternion Turn);
/// <summary>
/// 体に付いた布の素材（.cgecloth）。計算する粗い形と、見せる細かい形を持つ。座標は体（<c>SkeletalMesh</c>）から見た m。
/// </summary>
public sealed class ClothGarment {
    public const int MaximumPoints=20000;
    public const int MaximumVertices=200000;
    private const int Version=1;
    private static ReadOnlySpan<byte>Magic=>"CGEW"u8;
    public required string[]Joints { get;init; }
    /// <summary>体の動きの遅れを測る基の関節。</summary>
    public int Reference { get;init; }
    public GarmentSettings Settings { get;init; }=new();
    public required GarmentPoint[]Points { get;init; }
    /// <summary>計算する形の三角形。3 つで 1 枚。</summary>
    public required int[]Triangles { get;init; }
    public required GarmentVertex[]Vertices { get;init; }
    public required uint[]Indices { get;init; }
    public GarmentCollider[]Colliders { get;init; }=[];
    /// <summary>番号と値に誤りがあれば、その説明。</summary>
    public string?Problem(){
        if(this.Points.Length is 0 or >MaximumPoints||this.Vertices.Length is 0 or >MaximumVertices){ return $"A cloth needs 1 to {MaximumPoints} points and 1 to {MaximumVertices} vertices."; }
        if(this.Triangles.Length==0||this.Triangles.Length%3!=0||this.Indices.Length==0||this.Indices.Length%3!=0){ return "The number of triangle corners is not a multiple of 3."; }
        if((uint)this.Reference>=(uint)this.Joints.Length){ return "The reference joint is outside the joint list."; }
        if(Array.Exists(this.Triangles,Point=>(uint)Point>=(uint)this.Points.Length)||Array.Exists(this.Indices,Vertex=>Vertex>=(uint)this.Vertices.Length)){ return "A triangle names a point that does not exist."; }
        if(Array.Exists(this.Vertices,Vertex=>(uint)Vertex.Triangle>=(uint)(this.Triangles.Length/3))){ return "A vertex names a triangle that does not exist."; }
        foreach(ref readonly var Point in this.Points.AsSpan()){
            if(this.Outside(Point.Joints.A)||this.Outside(Point.Joints.B)||this.Outside(Point.Joints.C)||this.Outside(Point.Joints.D)){ return "A point names a joint that does not exist."; }
            if(!float.IsFinite(Point.Position.LengthSquared()+Point.Normal.LengthSquared()+Point.Weights.LengthSquared()+Point.Reach+Point.BackDistance+Point.BackRadius+Point.Drive)||!(Point.Mass>=0f)||!float.IsFinite(Point.Mass)){ return "A point has a value that is not finite."; }
        }
        if(Array.Exists(this.Colliders,Shape=>this.Outside(Shape.Joint))){ return "A collider names a joint that does not exist."; }
        return null;
    }
    private bool Outside(int Joint)=>(uint)Joint>=(uint)this.Joints.Length;
    public byte[]ToBytes(){
        if(this.Problem() is { }Problem){ throw new InvalidOperationException(Problem); }
        using var Stream=new MemoryStream();
        using(var Writer=new BinaryWriter(Stream,Encoding.UTF8,true)){
            Writer.Write(Magic);
            Writer.Write(Version);
            Writer.Write(this.Joints.Length);
            foreach(var Joint in this.Joints){ Writer.Write(Joint); }
            Writer.Write(this.Reference);
            var Settings=this.Settings;
            foreach(var Value in (ReadOnlySpan<float>)[Settings.Edge,Settings.Bend,Settings.Area,Settings.TetherScale,Settings.PullScale,Settings.Damping,Settings.LocalDamping,Settings.Drag,Settings.Lift,Settings.Thickness,Settings.Friction,Settings.SelfThickness,Settings.LinearLag,Settings.AngularLag]){ Writer.Write(Value); }
            Writer.Write(Settings.Iterations);
            Writer.Write(this.Points.Length);
            foreach(ref readonly var Point in this.Points.AsSpan()){
                Write(Writer,Point.Position);
                Write(Writer,Point.Normal);
                foreach(var Joint in (ReadOnlySpan<int>)[Point.Joints.A,Point.Joints.B,Point.Joints.C,Point.Joints.D]){ Writer.Write((ushort)Joint); }
                foreach(var Value in (ReadOnlySpan<float>)[Point.Weights.X,Point.Weights.Y,Point.Weights.Z,Point.Weights.W,Point.Mass,Point.Reach,Point.BackDistance,Point.BackRadius,Point.Drive]){ Writer.Write(Value); }
            }
            Writer.Write(this.Triangles.Length);
            foreach(var Point in this.Triangles){ Writer.Write(Point); }
            Writer.Write(this.Vertices.Length);
            foreach(ref readonly var Vertex in this.Vertices.AsSpan()){
                Writer.Write(Vertex.Triangle);
                Write(Writer,Vertex.Place);
                Write(Writer,Vertex.NormalTip);
                Write(Writer,Vertex.TangentTip);
                Writer.Write(Vertex.Side);
                Writer.Write(Vertex.Uv.X);
                Writer.Write(Vertex.Uv.Y);
            }
            Writer.Write(this.Indices.Length);
            foreach(var Index in this.Indices){ Writer.Write(Index); }
            Writer.Write(this.Colliders.Length);
            foreach(ref readonly var Shape in this.Colliders.AsSpan()){
                Writer.Write(Shape.Joint);
                Write(Writer,Shape.Start);
                Write(Writer,Shape.End);
                Writer.Write(Shape.StartRadius);
                Writer.Write(Shape.EndRadius);
                Write(Writer,Shape.Half);
                foreach(var Value in (ReadOnlySpan<float>)[Shape.Turn.X,Shape.Turn.Y,Shape.Turn.Z,Shape.Turn.W]){ Writer.Write(Value); }
            }
        }
        return Stream.ToArray();
    }
    /// <exception cref="FormatException">この形ではない、または途中で切れている。</exception>
    public static ClothGarment Parse(byte[]Bytes){
        ArgumentNullException.ThrowIfNull(Bytes);
        try {
            using var Reader=new BinaryReader(new MemoryStream(Bytes,false),Encoding.UTF8);
            if(!Reader.ReadBytes(Magic.Length).AsSpan().SequenceEqual(Magic)||Reader.ReadInt32()!=Version){ throw new FormatException("The file is not a cloth asset of a known version."); }
            var Joints=new string[Count(Reader,1)];
            foreach(ref var Joint in Joints.AsSpan()){ Joint=Reader.ReadString(); }
            var Reference=Reader.ReadInt32();
            var Settings=new GarmentSettings {
                Edge=Reader.ReadSingle(),Bend=Reader.ReadSingle(),Area=Reader.ReadSingle(),TetherScale=Reader.ReadSingle(),PullScale=Reader.ReadSingle(),Damping=Reader.ReadSingle(),LocalDamping=Reader.ReadSingle(),Drag=Reader.ReadSingle(),Lift=Reader.ReadSingle(),
                Thickness=Reader.ReadSingle(),Friction=Reader.ReadSingle(),SelfThickness=Reader.ReadSingle(),LinearLag=Reader.ReadSingle(),AngularLag=Reader.ReadSingle(),Iterations=Reader.ReadInt32(),
            };
            var Points=new GarmentPoint[Count(Reader,68)];
            foreach(ref var Point in Points.AsSpan()){
                Point=new(Vector(Reader),Vector(Reader),(Reader.ReadUInt16(),Reader.ReadUInt16(),Reader.ReadUInt16(),Reader.ReadUInt16()),new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle()),
                    Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle());
            }
            var Triangles=new int[Count(Reader,4)];
            foreach(ref var Point in Triangles.AsSpan()){ Point=Reader.ReadInt32(); }
            var Vertices=new GarmentVertex[Count(Reader,52)];
            foreach(ref var Vertex in Vertices.AsSpan()){ Vertex=new(Reader.ReadInt32(),Vector(Reader),Vector(Reader),Vector(Reader),Reader.ReadSingle(),new(Reader.ReadSingle(),Reader.ReadSingle())); }
            var Indices=new uint[Count(Reader,4)];
            foreach(ref var Index in Indices.AsSpan()){ Index=Reader.ReadUInt32(); }
            var Colliders=new GarmentCollider[Count(Reader,64)];
            foreach(ref var Shape in Colliders.AsSpan()){
                Shape=new(Reader.ReadInt32(),Vector(Reader),Vector(Reader),Reader.ReadSingle(),Reader.ReadSingle(),Vector(Reader),new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle()));
            }
            var Result=new ClothGarment { Joints=Joints,Reference=Reference,Settings=Settings,Points=Points,Triangles=Triangles,Vertices=Vertices,Indices=Indices,Colliders=Colliders };
            if(Result.Problem() is { }Problem){ throw new FormatException(Problem); }
            return Result;
        } catch(EndOfStreamException Error){
            throw new FormatException("The cloth asset is cut short.",Error);
        }
    }
    /// <summary>並びの数。残りの長さに入らない数は、読む前に誤りとする。</summary>
    private static int Count(BinaryReader Reader,int Size){
        var Result=Reader.ReadInt32();
        if(Result<0||(long)Result*Size>Reader.BaseStream.Length-Reader.BaseStream.Position){ throw new FormatException("The cloth asset has a wrong size."); }
        return Result;
    }
    private static Vector3 Vector(BinaryReader Reader)=>new(Reader.ReadSingle(),Reader.ReadSingle(),Reader.ReadSingle());
    private static void Write(BinaryWriter Writer,Vector3 Value){
        Writer.Write(Value.X);
        Writer.Write(Value.Y);
        Writer.Write(Value.Z);
    }
    /// <summary>三角形の並びから求めた法線が、点の法線と同じ側を向くなら 1、逆なら -1。</summary>
    public static float FacingOf(ClothGarment Asset){
        ArgumentNullException.ThrowIfNull(Asset);
        var Places=Array.ConvertAll(Asset.Points,static Point=>Point.Position);
        var Normals=new Vector3[Places.Length];
        Smooth(Places,Asset.Triangles,1f,Normals);
        var Same=0f;
        for(var Index=0;Index<Normals.Length;Index++){ Same+=Vector3.Dot(Normals[Index],Asset.Points[Index].Normal); }
        if(Same<0f){ return -1f; }
        return 1f;
    }
    /// <summary>三角形の向きを、広さの重みで混ぜた、点ごとの法線。</summary>
    public static void Smooth(ReadOnlySpan<Vector3>Places,ReadOnlySpan<int>Triangles,float Facing,Span<Vector3>Result){
        Result.Clear();
        for(var Corner=0;Corner<Triangles.Length;Corner+=3){
            var (A,B,C)=(Triangles[Corner],Triangles[Corner+1],Triangles[Corner+2]);
            var Face=Vector3.Cross(Places[B]-Places[A],Places[C]-Places[A])*Facing;
            Result[A]+=Face;
            Result[B]+=Face;
            Result[C]+=Face;
        }
        foreach(ref var Normal in Result){
            if(Normal.LengthSquared()>1e-24f){ Normal=Vector3.Normalize(Normal); }
        }
    }
    /// <summary>三角形の上の表し方から、場所へ戻す。</summary>
    public static Vector3 At(Vector3 Place,Vector3 A,Vector3 B,Vector3 C,Vector3 NormalA,Vector3 NormalB,Vector3 NormalC){
        var Rest=1f-Place.X-Place.Y;
        var Normal=NormalA*Place.X+NormalB*Place.Y+NormalC*Rest;
        if(Normal.LengthSquared()>1e-16f){ Normal=Vector3.Normalize(Normal); }
        return A*Place.X+B*Place.Y+C*Rest+Normal*Place.Z;
    }
    /// <summary><paramref name="Point"/> を、三角形の上の表し方（<see cref="At"/> で戻る値）にする。高さは、混ぜた法線の向きに測る。</summary>
    public static Vector3 On(Vector3 Point,Vector3 A,Vector3 B,Vector3 C,Vector3 NormalA,Vector3 NormalB,Vector3 NormalC){
        var Face=Vector3.Cross(B-A,C-A);
        var Area=Face.LengthSquared();
        if(Area<1e-20f){ return new(1f,0f,0f); }
        Face/=MathF.Sqrt(Area);
        var Result=new Vector3(1f/3f,1f/3f,0f);
        // 面から法線の向きに離れた点の、足元の場所を探す。法線は場所で変わるので、数回で合わせる。
        for(var Pass=0;Pass<8;Pass++){
            var Normal=NormalA*Result.X+NormalB*Result.Y+NormalC*(1f-Result.X-Result.Y);
            var Along=0f;
            if(Normal.LengthSquared()>1e-16f){
                Normal=Vector3.Normalize(Normal);
                Along=Vector3.Dot(Normal,Face);
            }
            if(MathF.Abs(Along)<0.2f){
                Normal=Face;
                Along=1f;
            }
            var Height=Vector3.Dot(Point-A,Face)/Along;
            var Foot=Point-Normal*Height;
            var Length=MathF.Sqrt(Area);
            Result=new(Vector3.Dot(Vector3.Cross(C-B,Foot-B),Face)/Length,Vector3.Dot(Vector3.Cross(A-C,Foot-C),Face)/Length,Height);
        }
        return Result;
    }
}
