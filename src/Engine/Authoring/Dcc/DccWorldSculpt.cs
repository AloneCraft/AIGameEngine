using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccTerrainBrushKind{
    Raise,
    Lower,
    Smooth,
    Flatten
}

public enum DccWorldPathKind{
    Road,
    River,
    Cliff
}

public sealed record DccWorldPoint2(float X,float Z);

public sealed class DccWorldPathCurve{
    public required string Name{get;set;}
    public DccWorldPathKind Kind{get;set;}=DccWorldPathKind.Road;
    public float WidthMeters{get;set;}=2.4f;
    public float StrengthMeters{get;set;}=0.65f;
    public List<DccWorldPoint2> Points{get;set;}=[];
}

public sealed class DccWorldScatterRule{
    public required string AssetName{get;set;}
    public float DensityPer100Sqm{get;set;}=4.0f;
    public float MinSlopeDegrees{get;set;}=0f;
    public float MaxSlopeDegrees{get;set;}=28f;
    public float MinScale{get;set;}=0.85f;
    public float MaxScale{get;set;}=1.35f;
    public bool AvoidPaths{get;set;}=true;
    public uint Seed{get;set;}=1u;
}

public sealed record DccWorldScatterInstance(
    string AssetName,
    DccFixedMillimeters3 PositionMm,
    float YawDegrees,
    float Scale,
    DccFixedBoxCollider Collider);

public sealed record DccWorldScatterOutput(
    IReadOnlyList<DccWorldScatterInstance> Instances,
    int RiverCellCount,
    int RoadCellCount,
    DccStyleAuditReport StyleAudit,
    DccWorldSurface Surface);

/// <summary>編集データの高さに、道・川・崖を重ねた結果。編集データは変えないので、何度求めても同じになる。</summary>
public sealed record DccWorldSurface(float[] Heights,bool[] RoadMask,bool[] RiverMask);

/// <summary>
/// ワールド・スカルプト（地形ハイトマップ＋3D カーブ道/川/崖＋自動散布＋固定小数点コライダー）の非破壊レシピ。
/// </summary>
public sealed class DccWorldSculptRecipe{
    public required string Name{get;set;}
    public int GridSize{get;set;}=24;
    public float CellSizeMeters{get;set;}=1.0f;
    public float[] Heights{get;set;}=[];
    public List<DccWorldPathCurve> PathCurves{get;set;}=[];
    public List<DccWorldScatterRule> ScatterRules{get;set;}=[];
    public string StyleGuideName{get;set;}="ToonFantasy";
    /// <summary>真なら、<see cref="WaterLevelMeters"/> より低い所に水を張る。</summary>
    public bool HasWater{get;set;}=true;
    public float WaterLevelMeters{get;set;}=-0.15f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccWorldSculptRecipe);

    public static DccWorldSculptRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccWorldSculptRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("World sculpt recipe JSON is invalid.");
        }
        // 大きさと高さの数が合わないまま直すと、地形が黙って平らになる。
        if(Recipe.GridSize is <8 or >64||Recipe.Heights is null||Recipe.Heights.Length!=Recipe.GridSize*Recipe.GridSize
            ||Recipe.Heights.Any(static H=>!float.IsFinite(H))||!(Recipe.CellSizeMeters>0f)||!float.IsFinite(Recipe.CellSizeMeters)
            ||Recipe.PathCurves is null||Recipe.ScatterRules is null||!float.IsFinite(Recipe.WaterLevelMeters)){
            throw new InvalidDataException(T("地形の編集データが壊れています。格子の大きさと高さの数が合いません。","The terrain edit data is corrupted. The grid size and the number of heights do not match.","Los datos de edición del terreno están dañados. El tamaño de la cuadrícula y el número de alturas no coinciden.","地形编辑数据已损坏。网格大小与高度数量不一致。","지형 편집 데이터가 손상되었습니다. 격자 크기와 높이 수가 맞지 않습니다."));
        }
        return Recipe;
    }

    public static DccWorldSculptRecipe CreateDefault(string Name="EmeraldValley",int GridSize=24,float CellSizeMeters=1.0f){
        var N=Math.Clamp(GridSize,8,64);
        var Heights=new float[N*N];
        var Half=(N-1)*0.5f;
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Nx=(X-Half)/Math.Max(1f,Half);
                var Nz=(Z-Half)/Math.Max(1f,Half);
                // なだらかな丘陵の初期地形
                Heights[Z*N+X]=0.45f*MathF.Sin(Nx*2.2f)*MathF.Cos(Nz*1.8f)+0.25f*MathF.Max(0f,1f-(Nx*Nx+Nz*Nz));
            }
        }
        var HalfWorld=(N-1)*CellSizeMeters*0.5f;
        return new DccWorldSculptRecipe{
            Name=Name,
            GridSize=N,
            CellSizeMeters=Math.Clamp(CellSizeMeters,0.25f,8.0f),
            Heights=Heights,
            PathCurves=[
                new DccWorldPathCurve{
                    Name="MainRoad",
                    Kind=DccWorldPathKind.Road,
                    WidthMeters=2.2f,
                    StrengthMeters=0.35f,
                    Points=[
                        new(-HalfWorld*0.85f,-HalfWorld*0.2f),
                        new(-HalfWorld*0.2f,0.2f),
                        new(HalfWorld*0.35f,-0.1f),
                        new(HalfWorld*0.85f,HalfWorld*0.3f)
                    ]
                },
                new DccWorldPathCurve{
                    Name="CrystalRiver",
                    Kind=DccWorldPathKind.River,
                    WidthMeters=2.0f,
                    StrengthMeters=0.75f,
                    Points=[
                        new(-HalfWorld*0.25f,-HalfWorld*0.85f),
                        new(0.15f,-HalfWorld*0.25f),
                        new(-0.2f,HalfWorld*0.25f),
                        new(HalfWorld*0.3f,HalfWorld*0.85f)
                    ]
                }
            ],
            ScatterRules=[
                new DccWorldScatterRule{AssetName="stone_pillar",DensityPer100Sqm=2.5f,MaxSlopeDegrees=22f,MinScale=0.9f,MaxScale=1.25f,Seed=11u},
                new DccWorldScatterRule{AssetName="pine_tree",DensityPer100Sqm=5.0f,MaxSlopeDegrees=30f,MinScale=0.8f,MaxScale=1.4f,Seed=29u},
                new DccWorldScatterRule{AssetName="moss_rock",DensityPer100Sqm=4.0f,MaxSlopeDegrees=38f,MinScale=0.6f,MaxScale=1.2f,Seed=47u}
            ]
        };
    }
}

public static class DccWorldSculptEngine{
    public static void EnsureHeights(DccWorldSculptRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        Recipe.GridSize=Math.Clamp(Recipe.GridSize,8,64);
        var Expected=Recipe.GridSize*Recipe.GridSize;
        if(Recipe.Heights is null||Recipe.Heights.Length!=Expected){
            Recipe.Heights=new float[Expected];
        }
    }

    public static void ApplyBrush(
        DccWorldSculptRecipe Recipe,
        float WorldX,
        float WorldZ,
        float RadiusMeters,
        float Strength,
        DccTerrainBrushKind Brush){
        EnsureHeights(Recipe);
        var N=Recipe.GridSize;
        var Cell=Math.Max(0.1f,Recipe.CellSizeMeters);
        var Half=(N-1)*Cell*0.5f;
        var R=Math.Clamp(RadiusMeters,Cell*0.5f,Half*1.5f);
        var Amp=Math.Clamp(Strength,0.02f,3.0f);

        var TargetFlattenHeight=SampleHeight(Recipe,WorldX,WorldZ);
        var Snapshot=Brush==DccTerrainBrushKind.Smooth?(float[])Recipe.Heights.Clone():null;

        for(var Z=0;Z<N;Z++){
            var Pz=Z*Cell-Half;
            for(var X=0;X<N;X++){
                var Px=X*Cell-Half;
                var Dist=Hypot(Px-WorldX,Pz-WorldZ);
                if(Dist>R){continue;}
                var T=1f-Dist/R;
                var Falloff=T*T*(3f-2f*T);
                var Idx=Z*N+X;
                if(Brush==DccTerrainBrushKind.Raise){
                    Recipe.Heights[Idx]=Math.Clamp(Recipe.Heights[Idx]+Amp*Falloff,-8f,16f);
                }else if(Brush==DccTerrainBrushKind.Lower){
                    Recipe.Heights[Idx]=Math.Clamp(Recipe.Heights[Idx]-Amp*Falloff,-8f,16f);
                }else if(Brush==DccTerrainBrushKind.Flatten){
                    Recipe.Heights[Idx]=Recipe.Heights[Idx]+(TargetFlattenHeight-Recipe.Heights[Idx])*Math.Clamp(Falloff*Amp,0f,1f);
                }else if(Brush==DccTerrainBrushKind.Smooth&&Snapshot!=null){
                    var Sum=0f;
                    var Cnt=0;
                    for(var Dz=-1;Dz<=1;Dz++){
                        var Nz=Math.Clamp(Z+Dz,0,N-1);
                        for(var Dx=-1;Dx<=1;Dx++){
                            var Nx=Math.Clamp(X+Dx,0,N-1);
                            Sum+=Snapshot[Nz*N+Nx];
                            Cnt++;
                        }
                    }
                    var Avg=Sum/Cnt;
                    Recipe.Heights[Idx]=Recipe.Heights[Idx]+(Avg-Recipe.Heights[Idx])*Math.Clamp(Falloff*Amp,0f,1f);
                }
            }
        }
    }

    /// <summary>画面の中央に正方形で出した地図の上の位置を、地形の位置（m）に直す。地図の外なら false。</summary>
    public static bool TryMapToWorld(DccWorldSculptRecipe Recipe,double PointX,double PointY,double ViewWidth,double ViewHeight,out float WorldX,out float WorldZ){
        ArgumentNullException.ThrowIfNull(Recipe);
        (WorldX,WorldZ)=(0f,0f);
        var Side=Math.Min(ViewWidth,ViewHeight);
        if(!(Side>0)){return false;}
        var U=(PointX-(ViewWidth-Side)*0.5)/Side;
        var V=(PointY-(ViewHeight-Side)*0.5)/Side;
        if(U is not (>=0 and <=1)||V is not (>=0 and <=1)){return false;}
        var Span=(Recipe.GridSize-1)*Recipe.CellSizeMeters;
        WorldX=(float)((U-0.5)*Span);
        WorldZ=(float)((V-0.5)*Span);
        return true;
    }

    public static DccWorldSurface EvaluateSurface(DccWorldSculptRecipe Recipe){
        EnsureHeights(Recipe);
        var N=Recipe.GridSize;
        var Cell=Math.Max(0.1f,Recipe.CellSizeMeters);
        var Half=(N-1)*Cell*0.5f;
        var Heights=(float[])Recipe.Heights.Clone();
        var RoadMask=new bool[N*N];
        var RiverMask=new bool[N*N];

        foreach(var Curve in Recipe.PathCurves){
            if(Curve.Points.Count<2){continue;}
            var HalfW=Math.Max(Cell*0.5f,Curve.WidthMeters*0.5f);
            for(var Z=0;Z<N;Z++){
                var Pz=Z*Cell-Half;
                for(var X=0;X<N;X++){
                    var Px=X*Cell-Half;
                    var MinDist=DistanceToPolyline(Px,Pz,Curve.Points);
                    if(MinDist>HalfW*1.35f){continue;}
                    var Idx=Z*N+X;
                    var Blend=1f-Math.Clamp(MinDist/(HalfW*1.35f),0f,1f);
                    Blend=Blend*Blend*(3f-2f*Blend);
                    if(Curve.Kind==DccWorldPathKind.Road){
                        // 道を平坦にならす
                        var FlatTarget=Curve.StrengthMeters*0.25f;
                        Heights[Idx]=Heights[Idx]+(FlatTarget-Heights[Idx])*Blend*0.75f;
                        if(MinDist<=HalfW){RoadMask[Idx]=true;}
                    }else if(Curve.Kind==DccWorldPathKind.River){
                        // 川床を掘り下げて浅水流体と連動させる
                        Heights[Idx]=Math.Min(Heights[Idx],-Math.Abs(Curve.StrengthMeters)*Blend);
                        if(MinDist<=HalfW){RiverMask[Idx]=true;}
                    }else if(Curve.Kind==DccWorldPathKind.Cliff){
                        Heights[Idx]=Math.Clamp(Heights[Idx]+Math.Abs(Curve.StrengthMeters)*Blend,-8f,16f);
                    }
                }
            }
        }
        return new DccWorldSurface(Heights,RoadMask,RiverMask);
    }

    public static float SampleHeight(DccWorldSculptRecipe Recipe,float WorldX,float WorldZ){
        EnsureHeights(Recipe);
        return SampleHeight(Recipe.Heights,Recipe.GridSize,Recipe.CellSizeMeters,WorldX,WorldZ);
    }

    private static float SampleHeight(float[] Heights,int N,float CellSize,float WorldX,float WorldZ){
        var Cell=Math.Max(0.1f,CellSize);
        var Half=(N-1)*Cell*0.5f;
        var Fx=Math.Clamp((WorldX+Half)/Cell,0f,N-1.0001f);
        var Fz=Math.Clamp((WorldZ+Half)/Cell,0f,N-1.0001f);
        var X0=(int)MathF.Floor(Fx);
        var Z0=(int)MathF.Floor(Fz);
        var X1=Math.Min(N-1,X0+1);
        var Z1=Math.Min(N-1,Z0+1);
        var Tx=Fx-X0;
        var Tz=Fz-Z0;
        var H10=Heights[Z0*N+X1];
        var H01=Heights[Z1*N+X0];
        // 四角は、右上と左下を結ぶ線で 2 つの三角形に分けて描く。物が浮かないよう、同じ面の高さを返す。
        if(Tx+Tz<=1f){
            var H00=Heights[Z0*N+X0];
            return H00+(H10-H00)*Tx+(H01-H00)*Tz;
        }
        var H11=Heights[Z1*N+X1];
        return H11+(H01-H11)*(1f-Tx)+(H10-H11)*(1f-Tz);
    }

    private static float SampleSlopeDegrees(float[] Heights,int N,float CellSize,float WorldX,float WorldZ){
        var Step=Math.Max(0.15f,CellSize*0.5f);
        var Dx=(SampleHeight(Heights,N,CellSize,WorldX+Step,WorldZ)-SampleHeight(Heights,N,CellSize,WorldX-Step,WorldZ))/(2f*Step);
        var Dz=(SampleHeight(Heights,N,CellSize,WorldX,WorldZ+Step)-SampleHeight(Heights,N,CellSize,WorldX,WorldZ-Step))/(2f*Step);
        return MathF.Atan(Hypot(Dx,Dz))*(180f/MathF.PI);
    }

    public static DccWorldScatterOutput EvaluateAndScatter(DccWorldSculptRecipe Recipe){
        var Surface=EvaluateSurface(Recipe);
        var (Heights,RoadMask,RiverMask)=Surface;
        var RoadCells=RoadMask.Count(static M=>M);
        var RiverCells=RiverMask.Count(static M=>M);
        var WorldSpan=(Recipe.GridSize-1)*Recipe.CellSizeMeters;
        var Half=WorldSpan*0.5f;
        var AreaSqm=WorldSpan*WorldSpan;
        var Instances=new List<DccWorldScatterInstance>();

        foreach(var Rule in Recipe.ScatterRules){
            var TargetCount=Math.Clamp((int)Math.Round(AreaSqm/100.0*Math.Clamp(Rule.DensityPer100Sqm,0.1f,25f)),1,48);
            var Rng=new DccRandom(Rule.Seed,701u);
            var Attempts=TargetCount*6;
            var Added=0;
            for(var Try=0;Try<Attempts&&Added<TargetCount;Try++){
                var X=(float)((Rng.NextUnit()*2.0-1.0)*(Half*0.92f));
                var Z=(float)((Rng.NextUnit()*2.0-1.0)*(Half*0.92f));
                if(Rule.AvoidPaths&&IsNearAnyPath(Recipe,X,Z)){continue;}
                var Slope=SampleSlopeDegrees(Heights,Recipe.GridSize,Recipe.CellSizeMeters,X,Z);
                if(Slope<Rule.MinSlopeDegrees||Slope>Rule.MaxSlopeDegrees){continue;}
                var Y=SampleHeight(Heights,Recipe.GridSize,Recipe.CellSizeMeters,X,Z);
                if(Recipe.HasWater&&Y<Recipe.WaterLevelMeters){continue;}
                var Scale=Rule.MinScale+(float)Rng.NextUnit()*Math.Max(0f,Rule.MaxScale-Rule.MinScale);
                var Yaw=(float)(Rng.NextUnit()*360.0);
                var PosMm=DccFixedMillimeters3.FromMeters(new Vector3(X,Y,Z));
                var HalfExtent=0.45f*Scale;
                var Height=1.6f*Scale;
                var Collider=new DccFixedBoxCollider(
                    DccFixedMillimeters3.FromMeters(new Vector3(X-HalfExtent,Y,Z-HalfExtent)),
                    DccFixedMillimeters3.FromMeters(new Vector3(X+HalfExtent,Y+Height,Z+HalfExtent)));
                Instances.Add(new DccWorldScatterInstance(Rule.AssetName,PosMm,Yaw,Scale,Collider));
                Added++;
            }
        }

        // 世界観チェッカーで配置密度とコントラストを自動監査
        var DensityPerMeter=Instances.Count/Math.Max(1.0,WorldSpan);
        var Guide=new DccStyleGuide(
            Recipe.StyleGuideName,
            MinSaturation:0.15,MaxSaturation:0.80,
            MinLuminance:0.15,MaxLuminance:0.88,
            MinOutlineWidthMm:1.0,MaxOutlineWidthMm:4.0,
            MaxDetailDensityPerMeter:25.0,
            MinLoudnessLufs:-24.0,MaxLoudnessLufs:-12.0,
            MinReverbWet:0.0,MaxReverbWet:0.50);
        var Metrics=new DccAssetStyleMetrics(
            Recipe.Name,
            DccDomain.Geometry3D,
            Saturation:0.46,
            Luminance:0.54,
            OutlineWidthMm:2.0,
            DetailDensityPerMeter:DensityPerMeter);
        var Audit=DccStyleDirector.Audit(Guide,Metrics);
        return new DccWorldScatterOutput(Instances,RiverCells,RoadCells,Audit,Surface);
    }

    public static DccMeshData BuildTerrainMesh(DccWorldSculptRecipe Recipe){
        var Heights=EvaluateSurface(Recipe).Heights;
        var N=Recipe.GridSize;
        var Cell=Math.Max(0.1f,Recipe.CellSizeMeters);
        var Half=(N-1)*Cell*0.5f;
        var Positions=new Vector3[N*N];
        var Normals=new Vector3[N*N];
        var Uvs=new Vector2[N*N];

        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Idx=Z*N+X;
                var Px=X*Cell-Half;
                var Pz=Z*Cell-Half;
                Positions[Idx]=new Vector3(Px,Heights[Idx],Pz);
                Uvs[Idx]=new Vector2((float)X/(N-1),(float)Z/(N-1));
            }
        }
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Hl=Heights[Z*N+Math.Max(0,X-1)];
                var Hr=Heights[Z*N+Math.Min(N-1,X+1)];
                var Hd=Heights[Math.Max(0,Z-1)*N+X];
                var Hu=Heights[Math.Min(N-1,Z+1)*N+X];
                Normals[Z*N+X]=Vector3.Normalize(new Vector3(Hl-Hr,2f*Cell,Hd-Hu));
            }
        }

        var Indices=new List<int>((N-1)*(N-1)*6);
        for(var Z=0;Z<N-1;Z++){
            for(var X=0;X<N-1;X++){
                var I00=Z*N+X;
                var I10=I00+1;
                var I01=(Z+1)*N+X;
                var I11=I01+1;
                Indices.Add(I00);Indices.Add(I01);Indices.Add(I10);
                Indices.Add(I10);Indices.Add(I01);Indices.Add(I11);
            }
        }
        return new DccMeshData{
            Positions=Positions,
            Normals=Normals,
            Uvs=Uvs,
            Indices=[..Indices]
        };
    }

    /// <summary>地面を、草地、道、川底に分けた形。色を分けて保存するために使う。</summary>
    public static IReadOnlyList<DccMeshPart> BuildTerrainParts(DccWorldSculptRecipe Recipe){
        var Surface=EvaluateSurface(Recipe);
        var Whole=BuildTerrainMesh(Recipe);
        var N=Recipe.GridSize;
        var Kinds=new List<int>[3];
        for(var Kind=0;Kind<Kinds.Length;Kind++){Kinds[Kind]=[];}
        for(var Z=0;Z<N-1;Z++){
            for(var X=0;X<N-1;X++){
                var At=Z*N+X;
                int Corners(bool[] Mask)=>(Mask[At]?1:0)+(Mask[At+1]?1:0)+(Mask[At+N]?1:0)+(Mask[At+N+1]?1:0);
                var Kind=0;
                // 道と川が重なる所は、水が通る川を優先する。
                if(Corners(Surface.RiverMask)>=2){Kind=2;}
                else if(Corners(Surface.RoadMask)>=2){Kind=1;}
                var First=(Z*(N-1)+X)*6;
                for(var I=0;I<6;I++){Kinds[Kind].Add(Whole.Indices[First+I]);}
            }
        }
        (string Name,Vector3 Color)[] Looks=[("Grass",new(0.10f,0.22f,0.06f)),("Road",new(0.35f,0.25f,0.14f)),("RiverBed",new(0.20f,0.17f,0.12f))];
        var Parts=new List<DccMeshPart>();
        for(var Kind=0;Kind<Kinds.Length;Kind++){
            if(Kinds[Kind].Count>0){Parts.Add(new(Looks[Kind].Name,Whole.Subset(Kinds[Kind]),Looks[Kind].Color));}
        }
        return Parts;
    }

    private static bool IsNearAnyPath(DccWorldSculptRecipe Recipe,float X,float Z){
        foreach(var Curve in Recipe.PathCurves){
            if(Curve.Points.Count<2){continue;}
            if(DistanceToPolyline(X,Z,Curve.Points)<=Curve.WidthMeters*0.75f){return true;}
        }
        return false;
    }

    private static float DistanceToPolyline(float X,float Z,IReadOnlyList<DccWorldPoint2> Points){
        var Best=float.MaxValue;
        for(var I=0;I<Points.Count-1;I++){
            var D=DistancePointToSegment(X,Z,Points[I].X,Points[I].Z,Points[I+1].X,Points[I+1].Z);
            if(D<Best){Best=D;}
        }
        return Best;
    }

    private static float DistancePointToSegment(float Px,float Pz,float Ax,float Az,float Bx,float Bz){
        var Abx=Bx-Ax;
        var Abz=Bz-Az;
        var LenSq=Abx*Abx+Abz*Abz;
        if(LenSq<=1e-6f){return Hypot(Px-Ax,Pz-Az);}
        var T=Math.Clamp(((Px-Ax)*Abx+(Pz-Az)*Abz)/LenSq,0f,1f);
        var Cx=Ax+Abx*T;
        var Cz=Az+Abz*T;
        return Hypot(Px-Cx,Pz-Cz);
    }

    private static float Hypot(float A,float B)=>MathF.Sqrt(A*A+B*B);
}
