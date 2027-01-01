using System.Numerics;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccBossTests{
    private static DccBossPatternRecipe One(DccBossAttackAction Action)=>new(){Name="試し",Phases=[new(){Name="1",Actions=[Action]}]};

    [Fact]
    public void AuditFairness(){
        {
            //届く範囲が広いほど、長い予備動作が要る
            float Needed(float Range){
                var Verdict=DccBossPatternEngine.AuditFairness(One(new(){Name="なぎ払い",Kind=DccBossAttackKind.MeleeArc,TelegraphSeconds=0.05f,RangeMeters=Range,ArcDegrees=360f})).Verdicts[0];
                Assert.False(Verdict.Avoidable);
                return Verdict.NeededTelegraphSeconds!.Value;
            }
            var Near=Needed(3f);
            Assert.InRange(Near,0.5f,1.2f);
            Assert.True(Needed(6f)>Near+0.3f);
        }
        {
            //予備動作が十分なら避けられ、速さの倍率を上げると避けられなくなる
            var Recipe=One(new(){Name="落下",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=1.2f,RangeMeters=3f,ProjectileCount=0});
            Assert.True(DccBossPatternEngine.AuditFairness(Recipe).IsFair);
            Recipe.Phases[0].SpeedMultiplier=3f;
            Assert.False(DccBossPatternEngine.AuditFairness(Recipe).IsFair);
        }
        {
            //走る速さと反応の遅さで変わる
            var Recipe=One(new(){Name="落下",Kind=DccBossAttackKind.JumpSlam,TelegraphSeconds=1f,RangeMeters=3f,ProjectileCount=0});
            Assert.True(DccBossPatternEngine.AuditFairness(Recipe).IsFair);
            Recipe.PlayerDodgeWindowSeconds=0.8f;
            Assert.False(DccBossPatternEngine.AuditFairness(Recipe).IsFair);
        }
        {
            //弾のすき間がなければ、どれだけ待っても避けられない
            var Verdict=DccBossPatternEngine.AuditFairness(One(new(){Name="弾",Kind=DccBossAttackKind.RadialBarrage,TelegraphSeconds=0.3f,ProjectileCount=400,ProjectileSpeed=10f,RangeMeters=40f,FarMeters=5f})).Verdicts[0];
            Assert.False(Verdict.Avoidable);
            Assert.Null(Verdict.NeededTelegraphSeconds);
        }
        {
            //短い隙、出ない技、空の段階
            var Recipe=One(new(){Name="突き",TelegraphSeconds=2f,RecoverySeconds=0.1f,NearMeters=5f,FarMeters=5f});
            Recipe.Phases.Add(new(){Name="2",HpThresholdRatio=1f,Actions=[]});
            var Report=DccBossPatternEngine.AuditFairness(Recipe);
            Assert.True(Report.Issues.Count>=4);
        }
    }

    [Fact]
    public void AutoMakeFair(){
        foreach(var Preset in new[]{"dragon_knight","bullet_witch"}){
            var Recipe=DccBossPatternRecipe.CreatePreset(Preset);
            //見本は、初めから避けられる
            Assert.Equal(0,DccBossPatternEngine.AutoMakeFair(Recipe));
            Recipe.Phases[0].Actions[0].TelegraphSeconds=0f;
            Recipe.Phases[1].Actions[0].RangeMeters=40f;
            Recipe.Phases[1].Actions[1].RecoverySeconds=0f;
            Assert.True(DccBossPatternEngine.AutoMakeFair(Recipe)>=2);
            var Report=DccBossPatternEngine.AuditFairness(Recipe);
            Assert.True(Report.IsFair,string.Join('/',Report.Issues));
            Assert.Equal(0,DccBossPatternEngine.AutoMakeFair(Recipe));
            Assert.Equal(Recipe.ToJson(),DccBossPatternRecipe.ReadJson(Recipe.ToJson()).ToJson());
        }
    }

    [Fact]
    public void SampleProjectiles(){
        var Ring=new DccBossAttackAction{Name="弾",Kind=DccBossAttackKind.RadialBarrage,ProjectileCount=8,ProjectileSpeed=5f,RangeMeters=10f};
        var Shots=DccBossPatternEngine.SampleProjectiles(Ring,1f);
        Assert.Equal(8,Shots.Count);
        Assert.All(Shots,static Shot=>Assert.Equal(5f,Shot.Position.Length(),3));
        Assert.Empty(DccBossPatternEngine.SampleProjectiles(Ring,2.1f));
        Assert.Empty(DccBossPatternEngine.SampleProjectiles(Ring,-0.1f));
        //落ちた所から出る
        Ring.Kind=DccBossAttackKind.JumpSlam;
        Assert.All(DccBossPatternEngine.SampleProjectiles(Ring,1f,new(3,4)),static Shot=>Assert.Equal(5f,Vector2.Distance(Shot.Position,new(3,4)),3));
    }

    [Fact]
    public void SaveAndPlace(){
        using var Folder=new TemporaryFolder();
        var Recipe=DccBossPatternRecipe.CreatePreset();
        var Saved=DccAssetBridge.SaveBossPatternAsset(Folder.Path,Recipe);
        Assert.Equal(Recipe.ToJson(),DccBossPatternRecipe.ReadJson(File.ReadAllText(Saved.FullPath)).ToJson());
        Assert.All(Saved.SidecarRelativePaths,Relative=>Assert.True(File.Exists(Path.Combine(Folder.Path,Relative))));
        var First=DccBossScene.Place(TestScenes.Empty(),Recipe,Folder.Path,out var Note);
        var Edited=First.Text.Replace("\"ShowMarks\": true","\"ShowMarks\": false");
        var Second=DccBossScene.Place(TestScenes.Of(Edited),Recipe,Folder.Path,out _);
        Assert.Equal(First.Id,Second.Id);
        Assert.Equal(Edited,Second.Text);
        //地面がなければ知らせる
        Assert.Equal(DccBossScene.NoGround,Note);
    }

    [Fact]
    public void PlaceOnGround(){
        using var Folder=new TemporaryFolder();
        // 床は右の奥の半分だけで、始まりの場所のすぐ奥には壁がある。
        var Scene=TestScenes.Empty(TestScenes.Box("床",10,-0.5f,10,20,1,20),TestScenes.Box("壁",4,2,10,8,4,2),TestScenes.Character("人",4,0.9f,4));
        var Placed=DccBossScene.Place(Scene,DccBossPatternRecipe.CreatePreset(),Folder.Path,out var Note);
        Assert.Equal("",Note);
        var Boss=DccSceneSolids.Read(Placed.Text,Folder.Path).Points.Single(static Point=>Point.Kind==DccScenePointKind.Boss).Place;
        Assert.Equal(1.2f,Boss.Y,3);
        Assert.InRange(Vector2.Distance(new(Boss.X,Boss.Z),new(4,4)),5.9f,14.1f);
        Assert.InRange(Boss.X,1f,19f);
        Assert.InRange(Boss.Z,1f,19f);
        Assert.False(Boss.X<8.5f&&Boss.Z is >8.5f and <11.5f);
    }
}
