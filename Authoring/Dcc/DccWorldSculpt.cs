using System.Numerics;
using System.Text.Json;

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
    DccStyleAuditReport StyleAudit);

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

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccWorldSculptRecipe);

    public static DccWorldSculptRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccWorldSculptRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("World sculpt recipe JSON is invalid.");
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

    public static (int RoadCells,int RiverCells) ApplyPathCurves(DccWorldSculptRecipe Recipe){
        EnsureHeights(Recipe);
        var N=Recipe.GridSize;
        var Cell=Math.Max(0.1f,Recipe.CellSizeMeters);
        var Half=(N-1)*Cell*0.5f;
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
                        Recipe.Heights[Idx]=Recipe.Heights[Idx]+(FlatTarget-Recipe.Heights[Idx])*Blend*0.75f;
                        if(MinDist<=HalfW){RoadMask[Idx]=true;}
                    }else if(Curve.Kind==DccWorldPathKind.River){
                        // 川床を掘り下げて浅水流体と連動させる
                        Recipe.Heights[Idx]=Math.Min(Recipe.Heights[Idx],-Math.Abs(Curve.StrengthMeters)*Blend);
                        if(MinDist<=HalfW){RiverMask[Idx]=true;}
                    }else if(Curve.Kind==DccWorldPathKind.Cliff){
                        Recipe.Heights[Idx]=Math.Clamp(Recipe.Heights[Idx]+Math.Abs(Curve.StrengthMeters)*Blend,-8f,16f);
                    }
                }
            }
        }
        var RoadCount=RoadMask.Count(static M=>M);
        var RiverCount=RiverMask.Count(static M=>M);
        return (RoadCount,RiverCount);
    }

    public static float SampleHeight(DccWorldSculptRecipe Recipe,float WorldX,float WorldZ){
        EnsureHeights(Recipe);
        var N=Recipe.GridSize;
        var Cell=Math.Max(0.1f,Recipe.CellSizeMeters);
        var Half=(N-1)*Cell*0.5f;
        var Fx=Math.Clamp((WorldX+Half)/Cell,0f,N-1.0001f);
        var Fz=Math.Clamp((WorldZ+Half)/Cell,0f,N-1.0001f);
        var X0=(int)MathF.Floor(Fx);
        var Z0=(int)MathF.Floor(Fz);
        var X1=Math.Min(N-1,X0+1);
        var Z1=Math.Min(N-1,Z0+1);
        var Tx=Fx-X0;
        var Tz=Fz-Z0;
        var H00=Recipe.Heights[Z0*N+X0];
        var H10=Recipe.Heights[Z0*N+X1];
        var H01=Recipe.Heights[Z1*N+X0];
        var H11=Recipe.Heights[Z1*N+X1];
        var H0=H00+(H10-H00)*Tx;
        var H1=H01+(H11-H01)*Tx;
        return H0+(H1-H0)*Tz;
    }

    public static float SampleSlopeDegrees(DccWorldSculptRecipe Recipe,float WorldX,float WorldZ){
        var Step=Math.Max(0.15f,Recipe.CellSizeMeters*0.5f);
        var Hx0=SampleHeight(Recipe,WorldX-Step,WorldZ);
        var Hx1=SampleHeight(Recipe,WorldX+Step,WorldZ);
        var Hz0=SampleHeight(Recipe,WorldX,WorldZ-Step);
        var Hz1=SampleHeight(Recipe,WorldX,WorldZ+Step);
        var Dx=(Hx1-Hx0)/(2f*Step);
        var Dz=(Hz1-Hz0)/(2f*Step);
        var Grad=Hypot(Dx,Dz);
        return MathF.Atan(Grad)*(180f/MathF.PI);
    }

    public static DccWorldScatterOutput EvaluateAndScatter(DccWorldSculptRecipe Recipe){
        EnsureHeights(Recipe);
        var (RoadCells,RiverCells)=ApplyPathCurves(Recipe);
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
                var Slope=SampleSlopeDegrees(Recipe,X,Z);
                if(Slope<Rule.MinSlopeDegrees||Slope>Rule.MaxSlopeDegrees){continue;}
                var Y=SampleHeight(Recipe,X,Z);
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
        return new DccWorldScatterOutput(Instances,RiverCells,RoadCells,Audit);
    }

    public static DccMeshData BuildTerrainMesh(DccWorldSculptRecipe Recipe){
        EnsureHeights(Recipe);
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
                Positions[Idx]=new Vector3(Px,Recipe.Heights[Idx],Pz);
                Uvs[Idx]=new Vector2((float)X/(N-1),(float)Z/(N-1));
            }
        }
        for(var Z=0;Z<N;Z++){
            for(var X=0;X<N;X++){
                var Hl=Recipe.Heights[Z*N+Math.Max(0,X-1)];
                var Hr=Recipe.Heights[Z*N+Math.Min(N-1,X+1)];
                var Hd=Recipe.Heights[Math.Max(0,Z-1)*N+X];
                var Hu=Recipe.Heights[Math.Min(N-1,Z+1)*N+X];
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
