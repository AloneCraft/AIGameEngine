using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using Xunit;

namespace AIGameEngine.AuthoringTests;

public sealed class DccLevelFlowTests{
    private static DccLevelFlowReport Check(DccLevelFlowRecipe Recipe,params JsonNode[] Nodes){
        var Scene=DccSceneSolids.Read(TestScenes.Empty(Nodes).Text,Path.GetTempPath());
        Recipe.Guess(Scene);
        return DccLevelFlowAnalyzer.Analyze(Recipe,Scene);
    }
    private static JsonNode[] Room(params JsonNode[] More)=>[TestScenes.Box("床",0,-0.5f,0,20,1,10),TestScenes.Character("主人公",-8,0.9f,0),TestScenes.Node("ゴール",8,0.5f,0),..More];

    [Fact]
    public void Analyze(){
        {
            //何もない床は、まっすぐ歩ける
            var Report=Check(DccLevelFlowRecipe.CreateDefault(),Room());
            Assert.Equal(DccFlowAnswer.Reached,Report.Answer);
            Assert.InRange(Report.LengthMeters!.Value,15.8f,16.6f);
            Assert.Empty(Report.Narrows);
            Assert.Empty(Report.Islands);
            Assert.InRange(Report.ReachedSquareMeters,160f,200f);
        }
        {
            //壁でふさぐと着けず、向こう側が行けない場所になる
            var Report=Check(DccLevelFlowRecipe.CreateDefault(),Room(TestScenes.Box("壁",0,1,0,1,2,10)));
            Assert.Equal(DccFlowAnswer.NotReached,Report.Answer);
            Assert.Null(Report.LengthMeters);
            Assert.True(Assert.Single(Report.Islands,static Island=>!Island.IsRaised).Place.X>0);
            //壁の上は、別に数える
            Assert.InRange(Assert.Single(Report.Islands,static Island=>Island.IsRaised).RiseMeters,1.9f,2.1f);
        }
        {
            //1.1m のすき間は通れて、狭い所として出る。太い人は通れない
            JsonNode[] Gap()=>Room(TestScenes.Box("壁 1",0,1,-2.775f,1,2,4.45f),TestScenes.Box("壁 2",0,1,2.775f,1,2,4.45f));
            var Report=Check(DccLevelFlowRecipe.CreateDefault(),Gap());
            Assert.Equal(DccFlowAnswer.Reached,Report.Answer);
            Assert.InRange(Assert.Single(Report.Narrows).WidthMeters,0.7f,1.3f);
            var Wide=DccLevelFlowRecipe.CreateDefault();
            Wide.WalkerRadiusMeters=0.8f;
            Assert.Equal(DccFlowAnswer.NotReached,Check(Wide,Gap()).Answer);
        }
        {
            //終点がなければ、道のりは調べない
            Assert.Equal(DccFlowAnswer.NoGoal,Check(DccLevelFlowRecipe.CreateDefault(),TestScenes.Box("床",0,-0.5f,0,20,1,10),TestScenes.Character("主人公",-8,0.9f,0)).Answer);
        }
        {
            //床や始点がなければ、理由を出して断る
            Assert.Throws<InvalidOperationException>(()=>Check(DccLevelFlowRecipe.CreateDefault(),TestScenes.Character("主人公",0,0,0)));
            Assert.Throws<InvalidOperationException>(()=>Check(DccLevelFlowRecipe.CreateDefault(),TestScenes.Box("床",0,-0.5f,0,20,1,10)));
        }
    }

    [Fact]
    public void AnalyzeSample(){
        using var Folder=new TemporaryFolder();
        var Report=DccLevelFlowAnalyzer.AnalyzeSample();
        Assert.True(Report.IsSample);
        Assert.Equal(DccFlowAnswer.Reached,Report.Answer);
        Assert.NotEmpty(Report.Narrows);
        Assert.Single(Report.Islands,static Island=>!Island.IsRaised);
        //見本の結果は、本物として残せない
        var Recipe=DccLevelFlowRecipe.CreateDefault();
        Assert.Throws<InvalidOperationException>(()=>DccAssetBridge.SaveLevelFlowAsset(Folder.Path,Recipe,Report));
    }

    [Fact]
    public void Place(){
        var Doc=TestScenes.Empty(Room());
        var Scene=DccSceneSolids.Read(Doc.Text,Path.GetTempPath());
        var Recipe=DccLevelFlowRecipe.CreateDefault("広場");
        Recipe.Guess(Scene);
        var Report=DccLevelFlowAnalyzer.Analyze(Recipe,Scene);
        var First=DccLevelFlowScene.Place(Doc,Recipe,Report);
        var Second=DccLevelFlowScene.Place(TestScenes.Of(First.Text),Recipe,Report);
        Assert.Equal(First.Text,Second.Text);
        Assert.Contains("NavMeshBounds",First.Text);
        // ゲームのビルドが読む書き方。坂は 1 を 1 周とする数で、度で書くとビルドが止まる。
        var Members=SceneEditing.Walk(JsonNode.Parse(First.Text)!["root"]!.AsObject()).Select(static Entry=>SceneEditing.MembersOf(Entry.Node,"AIGameEngine.Navigation.NavMeshBounds")).First(static Found=>Found!=null)!;
        Assert.Equal(Recipe.WalkerSlopeDegrees/360f,(float)Members["AgentMaxSlope"]!,4);
        Assert.Null(Members["AgentMaxSlopeDegrees"]);
    }
}
