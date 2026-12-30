using System.Numerics;
using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// #3 レベルデザイン・動線（NavMesh）＆ヒートマップ解析レシピ。
/// ウェイポイントとリスポーン地点はエンジン不変条件に従い固定小数点 mm 座標（DccFixedMillimeters3）で出力する。
/// </summary>
public sealed class DccLevelFlowRecipe{
    public required string Name{get;set;}
    public int GridSize{get;set;}=16;
    public float CellSizeMeters{get;set;}=2.0f;
    public float MaxStepHeightMeters{get;set;}=1.25f;
    public int StartX{get;set;}=1;
    public int StartZ{get;set;}=1;
    public int GoalX{get;set;}=14;
    public int GoalZ{get;set;}=14;
    public int Seed{get;set;}=101;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccLevelFlowRecipe);

    public static DccLevelFlowRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccLevelFlowRecipe)
            ??throw new InvalidOperationException("レベル動線レシピの読み込みに失敗しました。");
    }

    public static DccLevelFlowRecipe CreateDefault(string Name="EmeraldStageFlow"){
        return new DccLevelFlowRecipe{
            Name=string.IsNullOrWhiteSpace(Name)?"EmeraldStageFlow":Name.Trim(),
            GridSize=16,CellSizeMeters=2.0f,MaxStepHeightMeters=1.25f,
            StartX=1,StartZ=1,GoalX=14,GoalZ=14,Seed=101
        };
    }
}

public sealed record DccLevelFlowReport(
    int GridSize,
    bool[] WalkableGrid,
    float[] HeatmapGrid,
    IReadOnlyList<(int X,int Z)> ShortestPath,
    IReadOnlyList<DccFixedMillimeters3> WaypointsMm,
    IReadOnlyList<DccFixedMillimeters3> RespawnPointsMm,
    bool GoalReachable,
    int BottleneckCellCount,
    float WalkableRatio,
    string Summary);

/// <summary>
/// 歩行可能グリッド（NavMesh）・最短動線・ボトルネック・通行ヒートマップ・固定小数点ウェイポイント解析器。
/// </summary>
public static class DccLevelFlowAnalyzer{
    public static DccLevelFlowReport Analyze(DccLevelFlowRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var N=Math.Clamp(Recipe.GridSize,8,32);
        var Walkable=new bool[N*N];
        var Height=new float[N*N];
        var Heat=new float[N*N];

        var Sx=Math.Clamp(Recipe.StartX,0,N-1);
        var Sz=Math.Clamp(Recipe.StartZ,0,N-1);
        var Gx=Math.Clamp(Recipe.GoalX,0,N-1);
        var Gz=Math.Clamp(Recipe.GoalZ,0,N-1);

        // 決定的なステージ起伏と障害物生成（スタート・ゴール周辺と主ルートは開通）
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Idx=Z*N+X;
                var H=MathF.Sin((X+Recipe.Seed*0.1f)*0.55f)*MathF.Cos((Z+Recipe.Seed*0.07f)*0.55f)*1.4f;
                var IsWall=(X==N/2&&Z>2&&Z<N-3&&Z!=N/2&&Z!=N/2+1)
                    ||(Z==N/3&&X>3&&X<N-4&&X!=N/2);
                Height[Idx]=IsWall?4.0f:H;
                Walkable[Idx]=!IsWall;
            }
        }
        Walkable[Sz*N+Sx]=true;
        Walkable[Gz*N+Gx]=true;
        Height[Sz*N+Sx]=0f;
        Height[Gz*N+Gx]=0f;

        // BFS で段差制約（MaxStepHeightMeters）付き最短経路を探索
        var Parent=new Dictionary<int,int>();
        var Queue=new Queue<int>();
        var StartIdx=Sz*N+Sx;
        var GoalIdx=Gz*N+Gx;
        Queue.Enqueue(StartIdx);
        Parent[StartIdx]=-1;
        int[] Dx=[1,-1,0,0];
        int[] Dz=[0,0,1,-1];

        while(Queue.Count>0){
            var Cur=Queue.Dequeue();
            if(Cur==GoalIdx){break;}
            var Cx=Cur%N;
            var Cz=Cur/N;
            for(var D=0;D<4;D++){
                var Nx=Cx+Dx[D];
                var Nz=Cz+Dz[D];
                if(Nx<0||Nx>=N||Nz<0||Nz>=N){continue;}
                var Ni=Nz*N+Nx;
                if(!Walkable[Ni]||Parent.ContainsKey(Ni)){continue;}
                if(MathF.Abs(Height[Ni]-Height[Cur])>Recipe.MaxStepHeightMeters){continue;}
                Parent[Ni]=Cur;
                Queue.Enqueue(Ni);
            }
        }

        var Path=new List<(int X,int Z)>();
        var Reachable=Parent.ContainsKey(GoalIdx);
        if(Reachable){
            var Cur=GoalIdx;
            while(Cur!=-1){
                Path.Add((Cur%N,Cur/N));
                Cur=Parent[Cur];
            }
            Path.Reverse();
        }

        // ヒートマップ（主経路ほど高温＋周囲へ減衰）とボトルネック（隣接歩行セル ≤ 2）計測
        var Bottlenecks=0;
        var WalkableCount=0;
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Idx=Z*N+X;
                if(!Walkable[Idx]){continue;}
                WalkableCount++;
                var Neighbors=0;
                for(var D=0;D<4;D++){
                    var Nx=X+Dx[D];var Nz=Z+Dz[D];
                    if(Nx>=0&&Nx<N&&Nz>=0&&Nz<N&&Walkable[Nz*N+Nx]){Neighbors++;}
                }
                if(Neighbors<=2){Bottlenecks++;}
                Heat[Idx]=0.15f;
            }
        }
        foreach(var (Px,Pz) in Path){
            for(var Oz=-1;Oz<=1;Oz++){
                for(var Ox=-1;Ox<=1;Ox++){
                    var Nx=Px+Ox;var Nz=Pz+Oz;
                    if(Nx<0||Nx>=N||Nz<0||Nz>=N||!Walkable[Nz*N+Nx]){continue;}
                    var Boost=(Ox==0&&Oz==0)?0.85f:0.35f;
                    Heat[Nz*N+Nx]=Math.Clamp(Heat[Nz*N+Nx]+Boost,0f,1f);
                }
            }
        }

        // 固定小数点 mm ウェイポイント＆リスポーン地点
        var Waypoints=new List<DccFixedMillimeters3>();
        var Respawns=new List<DccFixedMillimeters3>();
        for(var I=0;I<Path.Count;I++){
            var (Px,Pz)=Path[I];
            var PosMm=DccFixedMillimeters3.FromMeters(new Vector3(Px*Recipe.CellSizeMeters,Height[Pz*N+Px],Pz*Recipe.CellSizeMeters));
            if(I%3==0||I==Path.Count-1){Waypoints.Add(PosMm);}
            if(I==0||I==Path.Count/2){Respawns.Add(PosMm);}
        }

        var Ratio=WalkableCount/(float)(N*N);
        var Summary=$"動線 NavMesh 解析「{Recipe.Name}」: ゴール到達 {(Reachable?"OK":"不通")} / 最短 {Path.Count}歩 / 歩行率 {Ratio*100f:0.#}% / 狭隘 {Bottlenecks}箇所 / ウェイポイント {Waypoints.Count}点";
        return new DccLevelFlowReport(N,Walkable,Heat,Path,Waypoints,Respawns,Reachable,Bottlenecks,Ratio,Summary);
    }
}
