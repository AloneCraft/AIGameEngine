using System.Numerics;
using System.Security.Cryptography;
using System.Text;
namespace CSharpGameEngine.Runtime.Physics;
/// <summary>
/// すでに割ってある形から、壊れる物の素材を作る（UE で割った Geometry Collection や、道具で割った形）。
/// 破片ごとの点の集まりを凸の形で包み、近くにある破片どうしをつなぐ。離れた塊が残れば、いちばん近い組をつないで 1 つにまとめる。
/// </summary>
public static class PrefractureAssembler {
    public const int MaximumPieces=PrefractureArtifact.MaximumFragments;
    /// <summary>この距離（m）より近い破片は、触れているとみなす。</summary>
    private static readonly LogicalScalar Touching=LogicalScalar.FromRatio(1,200);
    /// <summary>体積のない破片に付ける厚みの半分（m）。</summary>
    private const float ThinHalf=0.005f;
    private static readonly LogicalScalar MinimumArea=LogicalScalar.FromRatio(1,10_000);
    private sealed record Piece(Logical.Vector3[]Vertices,int[]Indices,Logical.Vector3 Center,LogicalScalar Volume,Side[]Sides,Logical.Vector3 Low,Logical.Vector3 High);
    private readonly record struct Side(Logical.Vector3 Normal,LogicalScalar Distance,LogicalScalar Area);
    /// <param name="Pieces">破片ごとの頂点。壊れる物の座標で書く（m）。</param>
    /// <param name="SourceHash">元の形を表す名前。中身が違えば、違う名前にする。</param>
    public static bool TryAssemble(IReadOnlyList<Vector3[]>Pieces,string SourceHash,in PrefractureCookSettings Settings,out PrefractureAsset?Asset,out string Error){
        ArgumentNullException.ThrowIfNull(Pieces);
        ArgumentException.ThrowIfNullOrWhiteSpace(SourceHash);
        Asset=null;
        Error=string.Empty;
        if(Pieces.Count is <2 or >MaximumPieces){
            Error=$"FRACTURE010: A pre-cut source has {Pieces.Count} pieces; it needs 2 to {MaximumPieces}.";
            return false;
        }
        if(Settings.Density<=LogicalScalar.Zero||Settings.BondStrengthPerArea<=LogicalScalar.Zero||Settings.ClusterCount<0
            ||Settings.ClusterLevels is <1 or >PrefractureCookSettings.MaximumClusterLevels){
            Error="FRACTURE002: Prefracture settings require positive density and bond strength, a cluster count of 0 or more and 1 to 4 cluster levels.";
            return false;
        }
        var Made=new Piece[Pieces.Count];
        for(var Index=0;Index<Made.Length;Index++){
            if(!TryMake(Pieces[Index],out Made[Index])){
                Error=$"FRACTURE011: The piece {Index} of the pre-cut source has no usable vertices.";
                return false;
            }
        }
        var Prefix=SourceHash[..Math.Min(16,SourceHash.Length)];
        var Fragments=new FractureFragment[Made.Length];
        var Meshes=new FractureMesh[Made.Length];
        var Shapes=new PhysicsShapeAsset[Made.Length];
        for(var Index=0;Index<Made.Length;Index++){
            var Item=Made[Index];
            var Id=$"{Prefix}.precut.{Index}";
            Fragments[Index]=new(Index,Id,Item.Center,Item.Volume*Settings.Density);
            Meshes[Index]=new(Item.Vertices,Item.Indices,new byte[Item.Indices.Length/3]);
            try { Shapes[Index]=PhysicsShapeAsset.CreateConvexPolyhedron(Id,Item.Vertices,Item.Indices); }
            catch(ArgumentException Failure){
                Error=$"FRACTURE012: The piece {Index} of the pre-cut source gave no usable collision shape: {Failure.Message}";
                return false;
            }
        }
        var Bonds=Connect(Made,Settings.BondStrengthPerArea);
        var Levels=PrefractureCooker.BuildClusterLevels(Made.Length,Bonds,Settings.ClusterCount,Settings.ClusterLevels);
        PrefractureAsset Result=new(){
            SourceHash=SourceHash,Seed=Settings.Seed,Fragments=Fragments,Bonds=Bonds,Meshes=Meshes,CollisionShapes=Shapes,
            Sites=[.. Fragments.Select(static Fragment=>Fragment.LocalCenter)],Clusters=Levels[0],SubClusters=[.. Levels.Skip(1)],
            Density=Settings.Density,BondStrengthPerArea=Settings.BondStrengthPerArea,
        };
        if(!Result.IsCanonicalArtifact()){
            Error="FRACTURE013: The pre-cut source did not give a canonical asset.";
            return false;
        }
        Asset=Result;
        return true;
    }
    private static bool TryMake(Vector3[]Points,out Piece Made){
        Made=null!;
        if(Points.Length==0){ return false; }
        if(!ConvexHull.TryBuild(Points,out var Cells,out var Indices)){
            // 平らな破片は、少し厚みのある箱で代える。
            var Low=Points.Aggregate(Vector3.Min);
            var High=Points.Aggregate(Vector3.Max);
            var Middle=(Low+High)*0.5f;
            var Half=Vector3.Max((High-Low)*0.5f,new(ThinHalf));
            Vector3[]Corners=[.. Enumerable.Range(0,8).Select(Corner=>Middle+Half*new Vector3((Corner&1)*2-1,(Corner>>1&1)*2-1,(Corner>>2&1)*2-1))];
            if(!ConvexHull.TryBuild(Corners,out Cells,out Indices)){ return false; }
        }
        var (Center,Volume)=Measure(Cells,Indices);
        if(Volume<=LogicalScalar.Zero){ return false; }
        Logical.Vector3[]Vertices=[.. Cells.Select(Cell=>(Cell-Center).ToPoint())];
        var Place=Center.ToPoint();
        Made=new(Vertices,Indices,Place,Volume,SidesOf(Vertices,Indices,Place),Bound(Vertices,Place,true),Bound(Vertices,Place,false));
        return true;
    }
    private static Logical.Vector3 Bound(Logical.Vector3[]Vertices,Logical.Vector3 Place,bool Low){
        LogicalScalar Pick(Func<Logical.Vector3,LogicalScalar>Axis){
            var Values=Vertices.Select(Axis);
            if(Low){ return Values.Min(); }
            return Values.Max();
        }
        return Place+new Logical.Vector3(Pick(static Vertex=>Vertex.R),Pick(static Vertex=>Vertex.U),Pick(static Vertex=>Vertex.F));
    }
    /// <summary>重心（升目に丸める）と体積。最初の頂点から見た四面体に分けて足す。</summary>
    private static (ConvexHull.Cell Center,LogicalScalar Volume)Measure(ConvexHull.Cell[]Cells,int[]Indices){
        var Six=LogicalScalar.Zero;
        var Weighted=Logical.Vector3.Zero;
        for(var Index=0;Index<Indices.Length;Index+=3){
            var A=(Cells[Indices[Index]]-Cells[0]).ToPoint();
            var B=(Cells[Indices[Index+1]]-Cells[0]).ToPoint();
            var C=(Cells[Indices[Index+2]]-Cells[0]).ToPoint();
            var Part=Logical.Vector3.Dot(A,Logical.Vector3.Cross(B,C));
            Six+=Part;
            Weighted+=(A+B+C)*Part;
        }
        if(Six<=LogicalScalar.Zero){ return (default,LogicalScalar.Zero); }
        var Offset=Weighted/(Six*LogicalScalar.FromInt64(4));
        long ToGrid(LogicalScalar Value)=>LogicalNumeric.FloorToInt64(Value*LogicalScalar.FromInt64(ConvexHull.Grid)+LogicalScalar.FromRatio(1,2));
        return (new(Cells[0].R+ToGrid(Offset.R),Cells[0].U+ToGrid(Offset.U),Cells[0].F+ToGrid(Offset.F)),Six/LogicalScalar.FromInt64(6));
    }
    /// <summary>同じ向きの三角形をまとめた面。</summary>
    private static Side[]SidesOf(Logical.Vector3[]Vertices,int[]Indices,Logical.Vector3 Place){
        List<Side>Sides=[];
        var Same=LogicalScalar.FromRatio(9999,10_000);
        for(var Index=0;Index<Indices.Length;Index+=3){
            var A=Vertices[Indices[Index]];
            var Cross=Logical.Vector3.Cross(Vertices[Indices[Index+1]]-A,Vertices[Indices[Index+2]]-A);
            if(!Cross.TryNormalize(out var Normal)){ continue; }
            var Area=Logical.Vector3.Dot(Cross,Normal)/LogicalScalar.FromInt64(2);
            var Known=Sides.FindIndex(Item=>Logical.Vector3.Dot(Item.Normal,Normal)>Same);
            if(Known>=0){ Sides[Known]=Sides[Known] with { Area=Sides[Known].Area+Area }; } else { Sides.Add(new(Normal,Logical.Vector3.Dot(Normal,A+Place),Area)); }
        }
        return [.. Sides];
    }
    private static FractureBond[]Connect(Piece[]Pieces,LogicalScalar Strength){
        List<FractureBond>Bonds=[];
        int[]Groups=[.. Enumerable.Range(0,Pieces.Length)];
        int Find(int Value){
            while(Groups[Value]!=Value){ Value=Groups[Value]=Groups[Groups[Value]]; }
            return Value;
        }
        void Add(int First,int Second,LogicalScalar Area){
            if(Area<MinimumArea){ Area=MinimumArea; }
            Bonds.Add(new(First,Second,Area*Strength,Area));
            Groups[Find(Second)]=Find(First);
        }
        for(var First=0;First<Pieces.Length;First++){
            for(var Second=First+1;Second<Pieces.Length;Second++){
                if(!Near(Pieces[First],Pieces[Second])){ continue; }
                var (Gap,Area)=Separation(Pieces[First],Pieces[Second]);
                if(Gap<=Touching){ Add(First,Second,Area); }
            }
        }
        // 離れた塊を、中心のいちばん近い組でつなぐ。割れるまでは 1 つの物として動くため。
        while(true){
            (int First,int Second,LogicalScalar Distance)Best=(-1,-1,default);
            for(var First=0;First<Pieces.Length;First++){
                for(var Second=First+1;Second<Pieces.Length;Second++){
                    if(Find(First)==Find(Second)){ continue; }
                    var Distance=(Pieces[First].Center-Pieces[Second].Center).LengthSquared;
                    if(Best.First<0||Distance<Best.Distance){ Best=(First,Second,Distance); }
                }
            }
            if(Best.First<0){ break; }
            Add(Best.First,Best.Second,MinimumArea);
        }
        return [.. Bonds.OrderBy(static Bond=>Bond.FirstFragment).ThenBy(static Bond=>Bond.SecondFragment)];
    }
    private static bool Near(Piece First,Piece Second)=>
        First.Low.R<=Second.High.R+Touching&&Second.Low.R<=First.High.R+Touching
        &&First.Low.U<=Second.High.U+Touching&&Second.Low.U<=First.High.U+Touching
        &&First.Low.F<=Second.High.F+Touching&&Second.Low.F<=First.High.F+Touching;
    /// <summary>どちらかの面から見た、いちばん大きなすき間（重なっていれば負）と、その面で触れる面積の見積もり。</summary>
    private static (LogicalScalar Gap,LogicalScalar Area)Separation(Piece First,Piece Second){
        var Gap=LogicalScalar.MinValue;
        var Area=MinimumArea;
        foreach(var (From,To) in (ReadOnlySpan<(Piece,Piece)>)[(First,Second),(Second,First)]){
            foreach(var Item in From.Sides){
                var Closest=To.Vertices.Min(Vertex=>Logical.Vector3.Dot(Item.Normal,Vertex+To.Center))-Item.Distance;
                if(Closest<=Gap){ continue; }
                Gap=Closest;
                var Facing=To.Sides.MinBy(Other=>Logical.Vector3.Dot(Other.Normal,Item.Normal)).Area;
                Area=Item.Area;
                if(Facing<Area){ Area=Facing; }
            }
        }
        return (Gap,Area);
    }
    /// <summary>元の素材を <paramref name="Scale"/> 倍した素材。重さは体積、つなぎの強さは面積に合わせて変わる。</summary>
    public static PrefractureAsset Scale(PrefractureAsset Asset,in Logical.Vector3 Scale){
        ArgumentNullException.ThrowIfNull(Asset);
        if(Scale==Logical.Vector3.One){ return Asset; }
        var Size=Scale;
        Logical.Vector3 Apply(Logical.Vector3 Value)=>new(Value.R*Size.R,Value.U*Size.U,Value.F*Size.F);
        static LogicalScalar Positive(LogicalScalar Value){
            if(Value<LogicalScalar.Zero){ return -Value; }
            return Value;
        }
        var (R,U,F)=(Positive(Size.R),Positive(Size.U),Positive(Size.F));
        if(R.IsZero||U.IsZero||F.IsZero){ throw new ArgumentOutOfRangeException(nameof(Scale),"A fracture cannot have a scale of zero."); }
        var Volume=R*U*F;
        var Surface=(R*U+U*F+F*R)/LogicalScalar.FromInt64(3);
        // 裏返す大きさでは、三角形の回り方も裏返す。
        var Mirrored=(Size.R<LogicalScalar.Zero)^(Size.U<LogicalScalar.Zero)^(Size.F<LogicalScalar.Zero);
        var Hash=Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{Asset.SourceHash}|{Size}")));
        var Fragments=new FractureFragment[Asset.Fragments.Count];
        var Meshes=new FractureMesh[Fragments.Length];
        var Shapes=new PhysicsShapeAsset[Fragments.Length];
        for(var Index=0;Index<Fragments.Length;Index++){
            var Item=Asset.Fragments[Index];
            var Mesh=Asset.Meshes[Index];
            var Id=$"{Hash[..16]}.scaled.{Index}";
            Logical.Vector3[]Vertices=[.. Mesh.Vertices.Select(Apply)];
            int[]Indices=[.. Mesh.Indices];
            if(Mirrored){
                for(var Corner=0;Corner<Indices.Length;Corner+=3){ (Indices[Corner+1],Indices[Corner+2])=(Indices[Corner+2],Indices[Corner+1]); }
            }
            Fragments[Index]=new(Index,Id,Apply(Item.LocalCenter),Item.Mass*Volume);
            Meshes[Index]=new(Vertices,Indices,[.. Mesh.Slots]);
            Shapes[Index]=PhysicsShapeAsset.CreateConvexPolyhedron(Id,Vertices,Indices);
        }
        return new(){
            SourceHash=Hash,Seed=Asset.Seed,Fragments=Fragments,Meshes=Meshes,CollisionShapes=Shapes,
            Bonds=[.. Asset.Bonds.Select(Bond=>Bond with { Strength=Bond.Strength*Surface,Area=Bond.Area*Surface })],
            Sites=[.. Asset.Sites.Select(Apply)],Clusters=Asset.Clusters,SubClusters=Asset.SubClusters,
            Density=Asset.Density,BondStrengthPerArea=Asset.BondStrengthPerArea,
        };
    }
}
