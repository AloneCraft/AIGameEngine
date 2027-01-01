using System.Numerics;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>ダンジョンの間取りから、床・壁・階段・松明の柱・扉の形を作る。</summary>
public static class DccDungeonMesh{
    private const float DoorThickness=0.1f;
    private const float DoorGap=0.03f;

    private sealed class Shape{
        private readonly List<Vector3> Positions=[];
        private readonly List<Vector3> Normals=[];
        private readonly List<Vector2> Uvs=[];
        private readonly List<int> Indices=[];

        /// <param name="Right">面の横の辺。<paramref name="Up"/> との外積が表の向きになる。</param>
        internal void Quad(Vector3 Corner,Vector3 Right,Vector3 Up){
            var First=this.Positions.Count;
            var Normal=Vector3.Normalize(Vector3.Cross(Right,Up));
            this.Positions.AddRange([Corner,Corner+Right,Corner+Right+Up,Corner+Up]);
            this.Normals.AddRange([Normal,Normal,Normal,Normal]);
            // 1m で画像 1 枚分。マスの大きさを変えても、模様の大きさは変わらない。
            var (U,V)=(Right.Length(),Up.Length());
            this.Uvs.AddRange([new(0,0),new(U,0),new(U,V),new(0,V)]);
            this.Indices.AddRange([First,First+1,First+2,First,First+2,First+3]);
        }

        internal void Box(Vector3 Low,Vector3 Size,bool Bottom=true){
            var (X,Y,Z)=(new Vector3(Size.X,0,0),new Vector3(0,Size.Y,0),new Vector3(0,0,Size.Z));
            this.Quad(Low+Y,Z,X);
            if(Bottom){this.Quad(Low,X,Z);}
            this.Quad(Low+Z,X,Y);
            this.Quad(Low+X,-X,Y);
            this.Quad(Low+X+Z,-Z,Y);
            this.Quad(Low,Z,Y);
        }

        internal bool Empty=>this.Indices.Count==0;
        internal DccMeshData ToMesh()=>new(){Positions=[..this.Positions],Normals=[..this.Normals],Uvs=[..this.Uvs],Indices=[..this.Indices]};
    }

    internal static IReadOnlyList<DccMeshPart> Build(DccDungeonCellKind[] Cells,int W,int H,float Cell,float WallHeight,DccArchitectureTheme Theme,IReadOnlyList<DccDungeonDoor> Doors){
        var (Floor,Wall,Wood)=(new Shape(),new Shape(),new Shape());
        bool Solid(int X,int Y)=>X>=0&&Y>=0&&X<W&&Y<H&&Cells[Y*W+X]==DccDungeonCellKind.Wall;
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                var Kind=Cells[Y*W+X];
                var Low=new Vector3((X-W*0.5f)*Cell,0f,(Y-H*0.5f)*Cell);
                var (Ex,Ey,Ez)=(new Vector3(Cell,0,0),new Vector3(0,WallHeight,0),new Vector3(0,0,Cell));
                if(Kind==DccDungeonCellKind.Wall){
                    Wall.Quad(Low+Ey,Ez,Ex);
                    // 隣も壁の面は見えないので作らない。
                    if(!Solid(X,Y+1)){Wall.Quad(Low+Ez,Ex,Ey);}
                    if(!Solid(X,Y-1)){Wall.Quad(Low+Ex,-Ex,Ey);}
                    if(!Solid(X+1,Y)){Wall.Quad(Low+Ex+Ez,-Ez,Ey);}
                    if(!Solid(X-1,Y)){Wall.Quad(Low,Ez,Ey);}
                    continue;
                }
                if(!DccDungeonGenerator.IsWalkable(Kind)){continue;}
                Floor.Quad(Low,Ez,Ex);
                if(Kind==DccDungeonCellKind.Stairs){
                    for(var Step=0;Step<4;Step++){
                        var Near=Cell*(0.2f+0.15f*Step);
                        Floor.Box(Low+new Vector3(Cell*0.15f,0f,Near),new Vector3(Cell*0.7f,0.2f*(Step+1),Cell*0.8f-Near),Bottom:false);
                    }
                }else if(Kind==DccDungeonCellKind.Torch){
                    Wood.Box(Low+new Vector3(0.2f,0f,0.2f),new Vector3(0.12f,1.6f,0.12f),Bottom:false);
                }
            }
        }
        var DoorTop=DoorHeight(WallHeight);
        if(WallHeight>DoorTop){
            foreach(var Door in Doors){
                Wall.Box(new Vector3((Door.X-W*0.5f)*Cell,DoorTop,(Door.Y-H*0.5f)*Cell),new Vector3(Cell,WallHeight-DoorTop,Cell));
            }
        }
        var (FloorColor,WallColor)=Theme switch{
            DccArchitectureTheme.CastleHall=>(new Vector3(0.22f,0.19f,0.16f),new Vector3(0.46f,0.42f,0.36f)),
            DccArchitectureTheme.VillageHouse=>(new Vector3(0.24f,0.14f,0.07f),new Vector3(0.62f,0.55f,0.43f)),
            DccArchitectureTheme.RuinedTemple=>(new Vector3(0.30f,0.28f,0.20f),new Vector3(0.52f,0.48f,0.36f)),
            _=>(new Vector3(0.15f,0.15f,0.16f),new Vector3(0.26f,0.25f,0.25f))
        };
        var Parts=new List<DccMeshPart>();
        if(!Floor.Empty){Parts.Add(new("Floor",Floor.ToMesh(),FloorColor));}
        if(!Wall.Empty){Parts.Add(new("Wall",Wall.ToMesh(),WallColor));}
        if(!Wood.Empty){Parts.Add(new("TorchPost",Wood.ToMesh(),new(0.10f,0.06f,0.03f)));}
        return Parts;
    }

    public static float DoorHeight(float WallHeight)=>MathF.Min(2.2f,WallHeight);
    /// <summary>扉の板の大きさ。X が幅、Y が高さ、Z が厚さ。</summary>
    public static Vector3 DoorSize(float Cell,float WallHeight)=>new(Cell-DoorGap*2f,DoorHeight(WallHeight)-DoorGap*2f,DoorThickness);

    /// <summary>蝶番の位置。扉の板は、ここから X か Z の正の方向へ広がる。</summary>
    internal static Vector3 HingePoint(DccDungeonDoor Door,int W,int H,float Cell){
        var Low=new Vector3((Door.X-W*0.5f)*Cell,DoorGap,(Door.Y-H*0.5f)*Cell);
        if(Door.AlongX){return Low+new Vector3(Cell*0.5f,0f,DoorGap);}
        return Low+new Vector3(DoorGap,0f,Cell*0.5f);
    }

    /// <summary>蝶番を原点にした扉の形。</summary>
    internal static DccMeshPart DoorPart(float Cell,float WallHeight,bool AlongX){
        var Size=DoorSize(Cell,WallHeight);
        var Shape=new Shape();
        if(AlongX){Shape.Box(new(-Size.Z*0.5f,0f,0f),new(Size.Z,Size.Y,Size.X));}
        else{Shape.Box(new(0f,0f,-Size.Z*0.5f),Size);}
        return new("Door",Shape.ToMesh(),new(0.19f,0.10f,0.045f),0.7f);
    }

    internal static DccMeshData Merge(IReadOnlyList<DccMeshPart> Parts){
        var Indices=new List<int>();
        var Offset=0;
        foreach(var Part in Parts){
            foreach(var Index in Part.Mesh.Indices){Indices.Add(Index+Offset);}
            Offset+=Part.Mesh.Positions.Length;
        }
        return new(){
            Positions=[..Parts.SelectMany(static Part=>Part.Mesh.Positions)],
            Normals=[..Parts.SelectMany(static Part=>Part.Mesh.Normals)],
            Uvs=[..Parts.SelectMany(static Part=>Part.Mesh.Uvs)],
            Indices=[..Indices]
        };
    }
}
