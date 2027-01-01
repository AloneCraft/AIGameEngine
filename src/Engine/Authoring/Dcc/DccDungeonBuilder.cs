using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccArchitectureTheme{
    StoneDungeon,
    CastleHall,
    VillageHouse,
    RuinedTemple
}

public enum DccDungeonCellKind{
    Void,
    Floor,
    Wall,
    Door,
    Stairs,
    Torch
}

/// <summary>
/// 建築・ダンジョン・室内の間取りを作る元のデータ。
/// </summary>
public sealed class DccDungeonRecipe{
    public required string Name{get;set;}
    public DccArchitectureTheme Theme{get;set;}=DccArchitectureTheme.StoneDungeon;
    public int WidthCells{get;set;}=16;
    public int HeightCells{get;set;}=12;
    public float CellSizeMeters{get;set;}=2.0f;
    public float WallHeightMeters{get;set;}=3.2f;
    public int RoomCount{get;set;}=4;
    public uint Seed{get;set;}=42u;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccDungeonRecipe);

    public static DccDungeonRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccDungeonRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("Dungeon recipe JSON is invalid.");
        }
        return Recipe;
    }

    public static DccDungeonRecipe CreatePreset(DccArchitectureTheme Theme,string? CustomName=null)=>Theme switch{
        DccArchitectureTheme.CastleHall=>new DccDungeonRecipe{Name=CustomName??"CastleHall",Theme=Theme,WidthCells=18,HeightCells=12,CellSizeMeters=2.4f,WallHeightMeters=4.5f,RoomCount=3,Seed=77u},
        DccArchitectureTheme.VillageHouse=>new DccDungeonRecipe{Name=CustomName??"VillageHouse",Theme=Theme,WidthCells=12,HeightCells=10,CellSizeMeters=1.8f,WallHeightMeters=2.8f,RoomCount=3,Seed=105u},
        DccArchitectureTheme.RuinedTemple=>new DccDungeonRecipe{Name=CustomName??"RuinedTemple",Theme=Theme,WidthCells=16,HeightCells=14,CellSizeMeters=2.2f,WallHeightMeters=3.8f,RoomCount=5,Seed=211u},
        _=>new DccDungeonRecipe{Name=CustomName??"StoneDungeon",Theme=DccArchitectureTheme.StoneDungeon,WidthCells=16,HeightCells=12,CellSizeMeters=2.0f,WallHeightMeters=3.2f,RoomCount=4,Seed=42u}
    };
}

public sealed record DccDungeonCellCoord(int X,int Y);

public sealed record DccDungeonBuildResult(
    int Width,
    int Height,
    DccDungeonCellKind[] Cells,
    int RoomCount,
    int DoorCount,
    int TorchCount,
    DccDungeonCellCoord StartCell,
    DccDungeonCellCoord GoalCell,
    bool IsPathReachable,
    int ShortestPathLength,
    IReadOnlyList<DccFixedBoxCollider> Colliders,
    IReadOnlyList<DccFixedHingeJoint> DoorJoints,
    DccMeshData Mesh,
    IReadOnlyList<DccMeshPart> Parts,
    IReadOnlyList<DccDungeonDoor> Doors,
    float CellSize,
    float WallHeight);

/// <param name="AlongX">通路が X 方向に通り、扉の板が Z 方向に広がるか。</param>
public sealed record DccDungeonDoor(int X,int Y,bool AlongX);

public static class DccDungeonGenerator{
    public static DccDungeonBuildResult Build(DccDungeonRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var W=Math.Clamp(Recipe.WidthCells,8,32);
        var H=Math.Clamp(Recipe.HeightCells,8,24);
        var Cell=Math.Clamp(Recipe.CellSizeMeters,1.0f,5.0f);
        var WallH=Math.Clamp(Recipe.WallHeightMeters,2.0f,8.0f);
        var Cells=new DccDungeonCellKind[W*H];
        var Rng=new DccRandom(Recipe.Seed,907u);

        var Rooms=new List<(int X,int Y,int Rw,int Rh)>();
        var TargetRooms=Math.Clamp(Recipe.RoomCount,2,8);
        for(var Attempt=0;Attempt<TargetRooms*8&&Rooms.Count<TargetRooms;Attempt++){
            var Rw=3+(int)(Rng.NextUnit()*3);
            var Rh=3+(int)(Rng.NextUnit()*3);
            var Rx=1+(int)(Rng.NextUnit()*Math.Max(1,W-Rw-2));
            var Ry=1+(int)(Rng.NextUnit()*Math.Max(1,H-Rh-2));
            Rooms.Add((Rx,Ry,Rw,Rh));
            for(var Y=Ry;Y<Ry+Rh;Y++){
                for(var X=Rx;X<Rx+Rw;X++){
                    Cells[Y*W+X]=DccDungeonCellKind.Floor;
                }
            }
        }
        if(Rooms.Count==0){
            Rooms.Add((1,1,4,4));
            for(var Y=1;Y<5;Y++){for(var X=1;X<5;X++){Cells[Y*W+X]=DccDungeonCellKind.Floor;}}
        }

        // 部屋同士を L 字廊下で接続する
        var Corridors=new List<List<(int X,int Y)>>();
        for(var I=0;I<Rooms.Count-1;I++){
            var A=Rooms[I];
            var B=Rooms[I+1];
            var Ax=A.X+A.Rw/2;
            var Ay=A.Y+A.Rh/2;
            var Bx=B.X+B.Rw/2;
            var By=B.Y+B.Rh/2;

            var Corridor=new List<(int X,int Y)>();
            Corridors.Add(Corridor);
            var Cx=Ax;
            while(Cx!=Bx){
                if(Cells[Ay*W+Cx]==DccDungeonCellKind.Void){Cells[Ay*W+Cx]=DccDungeonCellKind.Floor;}
                Corridor.Add((Cx,Ay));
                Cx+=Cx<Bx?1:-1;
            }
            var Cy=Ay;
            while(Cy!=By){
                if(Cells[Cy*W+Bx]==DccDungeonCellKind.Void){Cells[Cy*W+Bx]=DccDungeonCellKind.Floor;}
                Corridor.Add((Bx,Cy));
                Cy+=Cy<By?1:-1;
            }
        }

        // 両側が壁になる所だけに扉を付ける。部屋の中に扉だけが立つのを避ける。
        var Doors=new List<DccDungeonDoor>();
        foreach(var Corridor in Corridors){
            var Found=Corridor.Select((Cell_,Index)=>(Door:DoorAt(Cells,W,H,Cell_.X,Cell_.Y),Far:Math.Abs(Index-Corridor.Count/2)))
                .Where(static Entry=>Entry.Door!=null).OrderBy(static Entry=>Entry.Far).FirstOrDefault().Door;
            if(Found==null){continue;}
            Doors.Add(Found);
            Cells[Found.Y*W+Found.X]=DccDungeonCellKind.Door;
        }
        var DoorCount=Doors.Count;
        var DoorJoints=Doors.Select((Door,Index)=>new DccFixedHingeJoint($"Door_{Index+1}",
            DccFixedMillimeters3.FromMeters(DccDungeonMesh.HingePoint(Door,W,H,Cell)),new DccFixedMillimeters3(0,1000,0),-90000,90000)).ToList();

        // 入口・ゴール階段・松明を配置
        var StartRoom=Rooms[0];
        var GoalRoom=Rooms[^1];
        var Start=new DccDungeonCellCoord(StartRoom.X+StartRoom.Rw/2,StartRoom.Y+StartRoom.Rh/2);
        var Goal=new DccDungeonCellCoord(GoalRoom.X+GoalRoom.Rw/2,GoalRoom.Y+GoalRoom.Rh/2);
        Cells[Goal.Y*W+Goal.X]=DccDungeonCellKind.Stairs;

        var TorchCount=0;
        foreach(var R in Rooms){
            if(Cells[R.Y*W+R.X]==DccDungeonCellKind.Floor){
                Cells[R.Y*W+R.X]=DccDungeonCellKind.Torch;
                TorchCount++;
            }
        }

        // 床に隣接する Void を Wall に変換
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                if(Cells[Y*W+X]!=DccDungeonCellKind.Void){continue;}
                var TouchesFloor=false;
                for(var Dy=-1;Dy<=1&&!TouchesFloor;Dy++){
                    for(var Dx=-1;Dx<=1;Dx++){
                        var Nx=X+Dx;
                        var Ny=Y+Dy;
                        if(Nx>=0&&Nx<W&&Ny>=0&&Ny<H&&IsWalkable(Cells[Ny*W+Nx])){
                            TouchesFloor=true;
                            break;
                        }
                    }
                }
                if(TouchesFloor){Cells[Y*W+X]=DccDungeonCellKind.Wall;}
            }
        }

        // BFS で入口→ゴール到達性を検証
        var (Reachable,PathLen)=CheckPathReachability(W,H,Cells,Start,Goal);

        var Colliders=new List<DccFixedBoxCollider>();
        for(var Y=0;Y<H;Y++){
            for(var X=0;X<W;X++){
                if(Cells[Y*W+X]!=DccDungeonCellKind.Wall){continue;}
                var Corner=new Vector3((X-W*0.5f)*Cell,0f,(Y-H*0.5f)*Cell);
                Colliders.Add(new DccFixedBoxCollider(DccFixedMillimeters3.FromMeters(Corner),DccFixedMillimeters3.FromMeters(Corner+new Vector3(Cell,WallH,Cell))));
            }
        }
        var Parts=DccDungeonMesh.Build(Cells,W,H,Cell,WallH,Recipe.Theme,Doors);
        return new DccDungeonBuildResult(W,H,Cells,Rooms.Count,DoorCount,TorchCount,Start,Goal,Reachable,PathLen,Colliders,DoorJoints,
            DccDungeonMesh.Merge(Parts),Parts,Doors,Cell,WallH);
    }

    /// <summary>片方向にだけ通れる、両側がふさがったマスなら扉を返す。</summary>
    private static DccDungeonDoor? DoorAt(DccDungeonCellKind[] Cells,int W,int H,int X,int Y){
        if(X<1||Y<1||X>=W-1||Y>=H-1||Cells[Y*W+X]!=DccDungeonCellKind.Floor){return null;}
        var (Left,Right,Up,Down)=(IsWalkable(Cells[Y*W+X-1]),IsWalkable(Cells[Y*W+X+1]),IsWalkable(Cells[(Y-1)*W+X]),IsWalkable(Cells[(Y+1)*W+X]));
        if(Left&&Right&&!Up&&!Down){return new(X,Y,AlongX:true);}
        if(Up&&Down&&!Left&&!Right){return new(X,Y,AlongX:false);}
        return null;
    }

    internal static bool IsWalkable(DccDungeonCellKind Kind)=>Kind is DccDungeonCellKind.Floor or DccDungeonCellKind.Door or DccDungeonCellKind.Stairs or DccDungeonCellKind.Torch;

    private static (bool Reachable,int Distance) CheckPathReachability(int W,int H,DccDungeonCellKind[] Cells,DccDungeonCellCoord Start,DccDungeonCellCoord Goal){
        var Dist=new int[W*H];
        Array.Fill(Dist,-1);
        var Queue=new Queue<(int X,int Y)>();
        Dist[Start.Y*W+Start.X]=0;
        Queue.Enqueue((Start.X,Start.Y));
        int[] Dx=[1,-1,0,0];
        int[] Dy=[0,0,1,-1];
        while(Queue.Count>0){
            var (X,Y)=Queue.Dequeue();
            if(X==Goal.X&&Y==Goal.Y){return (true,Dist[Y*W+X]);}
            var NextDist=Dist[Y*W+X]+1;
            for(var D=0;D<4;D++){
                var Nx=X+Dx[D];
                var Ny=Y+Dy[D];
                if(Nx<0||Nx>=W||Ny<0||Ny>=H){continue;}
                var Idx=Ny*W+Nx;
                if(Dist[Idx]>=0||!IsWalkable(Cells[Idx])){continue;}
                Dist[Idx]=NextDist;
                Queue.Enqueue((Nx,Ny));
            }
        }
        return (false,-1);
    }
}
