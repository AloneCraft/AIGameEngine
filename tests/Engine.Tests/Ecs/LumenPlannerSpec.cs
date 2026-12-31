using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Rendering.Pipeline;

namespace AIGameEngine.ECSのテスト;

public sealed class LumenPlannerSpec{
    [Fact]
    public void CardAtlasAllocatesFreesAndReclaimsPages(){
        var Atlas=new LumenCardAtlas(256);
        Assert.Equal(4,Atlas.PageCount);
        Assert.Equal(4,Atlas.FreePageCount);
        Assert.True(Atlas.TryAllocate(64,64,out var X0,out var Y0));
        Assert.True(Atlas.TryAllocate(64,64,out var X1,out var Y1));
        Assert.Equal(3,Atlas.FreePageCount);
        Assert.NotEqual((X0,Y0),(X1,Y1));
        Atlas.Free(X0,Y0,64,64);
        Assert.Equal(3,Atlas.FreePageCount);
        Atlas.Free(X1,Y1,64,64);
        Assert.Equal(4,Atlas.FreePageCount);
    }

    [Fact]
    public void CardBudgetScalesDownFitWhenAtlasIsTight(){
        var Objects=new(float Distance,Vector3 Size)[64];
        for(var I=0;I<Objects.Length;I++){
            Objects[I]=(5f+I*0.5f,new Vector3(16f,16f,16f));
        }
        var Plan=LumenCardBudget.Plan(Objects,TexelsPerMeter:8f,MaximumTexels:128,PageCount:16,LumenCardPlan.Full);
        Assert.True(Plan.Fit<1f);
    }

    [Fact]
    public void BoxReach(){
        static float Largest(Vector3 Value)=>MathF.Max(MathF.Abs(Value.X),MathF.Max(MathF.Abs(Value.Y),MathF.Abs(Value.Z)));
        {
            //軸がそろった物は、縮尺や 90 度の向きが違っても 1
            var Matrix=Matrix4x4.CreateScale(0.1f,3f,20f)*Matrix4x4.CreateRotationY(MathF.PI/2f)*Matrix4x4.CreateTranslation(5f,-2f,9f);
            Assert.True(Matrix4x4.Invert(Matrix,out var Inverse));
            Assert.Equal(1f,LumenObjectGrid.BoxReach(Matrix,Inverse),4);
        }
        {
            //斜めの物は、世界の軸で測った距離が、物の軸で測った距離のこの比を超えない（超えると、光線の近くの物を見落とす）
            var Random=new Random(7);
            float Next(float Low,float High)=>Low+(High-Low)*Random.NextSingle();
            for(var Index=0;Index<2000;Index++){
                var Matrix=Matrix4x4.CreateScale(Next(0.05f,20f),Next(0.05f,20f),Next(0.05f,20f))
                    *Matrix4x4.CreateFromYawPitchRoll(Next(-3f,3f),Next(-3f,3f),Next(-3f,3f));
                Assert.True(Matrix4x4.Invert(Matrix,out var Inverse));
                var Reach=LumenObjectGrid.BoxReach(Matrix,Inverse);
                var World=new Vector3(Next(-1f,1f),Next(-1f,1f),Next(-1f,1f));
                var Local=Vector3.TransformNormal(World,Inverse);
                // Lumen.hlsl の BoxDistance と同じ、軸ごとの世界の長さ。
                var Along=new Vector3(Local.X/new Vector3(Inverse.M11,Inverse.M21,Inverse.M31).Length(),Local.Y/new Vector3(Inverse.M12,Inverse.M22,Inverse.M32).Length(),Local.Z/new Vector3(Inverse.M13,Inverse.M23,Inverse.M33).Length());
                Assert.True(Largest(World)<=Largest(Along)*Reach*1.001f,$"{Index}: {Largest(World)} > {Largest(Along)} * {Reach}");
                Assert.InRange(Reach,0.999f,1.7331f);
            }
        }
    }

    [Fact]
    public void CardsCaptureProjectionMapsBoxCenterToOriginAndDepthHalf(){
        var (Min,Max)=LumenCards.CardBox(new Vector3(-1f,-2f,-3f),new Vector3(1f,2f,3f));
        var Center=(Min+Max)*0.5f;
        for(var Face=0;Face<LumenCards.FaceCount;Face++){
            var Projection=LumenCards.CaptureProjection(Face,Min,Max);
            var Clip=Vector4.Transform(new Vector4(Center,1f),Projection);
            Assert.Equal(0f,Clip.X,precision:4);
            Assert.Equal(0f,Clip.Y,precision:4);
            Assert.Equal(0.5f,Clip.Z,precision:4);
            Assert.Equal(1f,Clip.W,precision:4);
        }
    }

    [Fact]
    public void ResolveTierDifferentiatesHighAndEpic(){
        var Settings=LumenSettings.Unreal;
        var High=LumenTier.Resolve(Settings,RenderScalability.High);
        var Epic=LumenTier.Resolve(Settings,RenderScalability.Epic);
        Assert.True(Epic.CacheLevels>High.CacheLevels);
        Assert.True(Epic.CacheResolution>High.CacheResolution);
        Assert.True(Epic.MaximumCardTexels>High.MaximumCardTexels);
        Assert.True(Epic.CardTexelsPerFrame>High.CardTexelsPerFrame);
    }

    [Fact]
    public void RadianceCacheSchedulerPrioritizesFreshProbesAndRespectsBudget(){
        var Tier=LumenTier.Resolve(LumenSettings.Unreal,RenderScalability.High);
        var Scheduler=new LumenRadianceCacheScheduler();
        Scheduler.Reset(Tier.CacheLevels,Tier.CacheResolution);
        var Field=GlobalDistanceFieldSettings.Default;
        var Origins=new Vector4[GlobalDistanceFieldSettings.MaximumClipmapCount];
        var Slots=new uint[GlobalDistanceFieldSettings.MaximumClipmapCount*4];
        var Scales=new Vector4[GlobalDistanceFieldSettings.MaximumClipmapCount];

        var FreshFirst=Scheduler.Schedule(Field,Tier,Origins,Slots,Scales);
        Assert.True(FreshFirst>0);
        Assert.Equal(Tier.CacheProbesPerFrame,Scheduler.Work.Count);
        Assert.All(Scheduler.Work,Item=>Assert.Equal(0u,Item.HadData));
        Scheduler.MarkScheduledProbesValid();

        // 同じ原点のまま次フレームを実行すると新規プローブは 0 になり、ラウンドロビン更新へ移行する。
        var FreshSecond=Scheduler.Schedule(Field,Tier,Origins,Slots,Scales);
        Assert.Equal(0,FreshSecond);
        Assert.Equal(Tier.CacheProbesPerFrame,Scheduler.Work.Count);
    }
}
