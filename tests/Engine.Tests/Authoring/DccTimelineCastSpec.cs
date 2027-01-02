using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Runtime.Behaviour;
using EngineDocument=AIGameEngine.Authoring.Document;

namespace AuthoringTests;

/// <summary>置いた演出ごとの、役の割り当て。扉が 2 枚ある門の場面で、シーンの中身と、ある時刻の姿だけを調べる。</summary>
public sealed class DccTimelineCastSpec:IDisposable{
    private const string TargetType="AIGameEngine.Runtime.Behaviour.SequenceTarget";
    /// <summary>左の扉は前を、右の扉は右へ 1/4 回転した方を向いている。</summary>
    private static readonly EngineDocument Gate=new("Scenes/Gate.json","""
        {"schemaVersion":3,"namespace":"Test","className":"Gate","root":{"id":"root","name":"Gate","components":[],"children":[
          {"id":"left","name":"扉","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":-2,"U":0,"F":0}}},
            {"type":"AIGameEngine.Runtime.Windows.PrimitiveMaterial","members":{"ColorR":0.5}}],"children":[]},
          {"id":"right","name":"扉","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":6,"U":1,"F":4},"Rotation":{"EulerRuf":{"R":0,"U":0.25,"F":0}}}}],"children":[]},
          {"id":"sage","name":"賢者","components":[{"type":"AIGameEngine.Entities.Transform","members":{}}],"children":[
            {"id":"sage-jaw","name":"顔","components":[{"type":"AIGameEngine.Runtime.Windows.MorphWeight","members":{"Name":"jawOpen"}}],"children":[]}]},
          {"id":"elder","name":"長老","components":[{"type":"AIGameEngine.Entities.Transform","members":{}}],"children":[
            {"id":"elder-jaw","name":"顔","components":[{"type":"AIGameEngine.Runtime.Windows.MorphWeight","members":{"Name":"jawOpen"}}],"children":[]}]}
        ]}}
        ""","r1");
    private readonly string GameDir=Directory.CreateTempSubdirectory("aige_timeline_cast_").FullName;
    public void Dispose()=>Directory.Delete(this.GameDir,recursive:true);

    private static IEnumerable<JsonObject> All(JsonObject Node)=>Node["children"]!.AsArray().OfType<JsonObject>().SelectMany(All).Prepend(Node);
    private static JsonObject Node(string Text,string Id)=>All(JsonNode.Parse(Text)!["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id);
    private static string? Mark(string Text,string Id)=>(string?)Node(Text,Id)["components"]!.AsArray().SingleOrDefault(static Part=>(string?)Part!["type"]==TargetType)?["members"]!["Name"];
    private static string With(string Text,string Id,Action<JsonObject> Change){
        var Root=JsonNode.Parse(Text)!;
        Change(All(Root["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id));
        return Root.ToJsonString();
    }
    private static JsonObject Member(JsonObject Item)=>Item["components"]![0]!["members"]!.AsObject();
    /// <summary>位置 3 つと、縦の軸の角度（度）。</summary>
    private static string Pose(string Text,string Id){
        var Values=SceneEditing.ReadSequenceValue(Node(Text,Id),"Position")!.Append(SceneEditing.ReadSequenceValue(Node(Text,Id),"Rotation")![1]);
        return string.Join(" ",Values.Select(static Value=>(Math.Round(Value,2)+0).ToString(CultureInfo.InvariantCulture)));
    }
    /// <summary>置いた演出の役を「役→相手の ID」で並べる。</summary>
    private static string Cast(string Text,string Player)=>string.Join(",",SceneEditing.SequenceRolesOf(Text,Player).Select(static Role=>$"{Role.Role}→{Role.ActorId}{(Role.FromStart?"*":"")}"));
    private static string PoseAt(string Text,DccTimelineDocument Document,long Tick,string Player,string Id)=>Pose(DccTimelineScene.ApplyAt(Text,Document,Tick,Player).Text,Id);

    private ScenePlacedSequence Put(string Text,DccTimelineDocument Document,string? Player=null)=>
        DccTimelineScene.Place(Gate with{Text=Text},this.GameDir,Document,DccAssetBridge.SaveTimelineAsset(this.GameDir,Document),PlayerId:Player);
    /// <summary>左の扉が 1 秒で右へ 2 m 動き、縦の軸で 90 度回る演出を置く。</summary>
    private (string Text,DccTimelineDocument Document,string Player) Opened(){
        var Document=new DccTimelineDocument{Sequence=new(){SequenceId="開門",LengthTicks=120}};
        var Placed=this.Put(Gate.Text,Document);
        var Found=DccTimelineRoles.Assign(Gate with{Text=Placed.Text},Document,"left",Placed.Id);
        DccTimelineRoles.Add(Document,Found.Name);
        DccTimelineRoles.SetKey(Document,Found.Name,"Position",0,[-2,0,0]);
        DccTimelineRoles.SetKey(Document,Found.Name,"Position",60,[0,0,0]);
        DccTimelineRoles.SetKey(Document,Found.Name,"Rotation",0,[0,0,0]);
        DccTimelineRoles.SetKey(Document,Found.Name,"Rotation",60,[0,90,0]);
        return (this.Put(Found.Text,Document,Placed.Id).Text,Document,Placed.Id);
    }
    /// <summary>同じ時間割の演出を複製し、右の扉を役にする。</summary>
    private static (string Text,string Second,DccRoleAssignment Found) Again(string Text,DccTimelineDocument Document,string Player){
        var (Copied,Second)=SceneEditing.DuplicateNode(Gate with{Text=Text},Player);
        var Found=DccTimelineCast.Recast(Gate with{Text=Copied},Document,Second,"扉","right");
        return (Found.Text,Second,Found);
    }

    [Fact,Trait("Category","Unit")]public void Assign(){
        {
            //落とすと、演出の下に役が 1 つ並ぶ。相手の物には目印だけが付く
            var (Text,_,Player)=this.Opened();
            Assert.Equal("扉→left",Cast(Text,Player));
            Assert.Equal("扉",Mark(Text,"left"));
            Assert.Null(Mark(Text,"right"));
            Assert.Equal(["扉"],Node(Text,Player)["children"]!.AsArray().Select(static Child=>(string?)Child!["name"]));
        }
        {
            //もう役をやっている物は、増えない
            var (Text,Document,Player)=this.Opened();
            var Found=DccTimelineRoles.Assign(Gate with{Text=Text},Document,"left",Player);
            Assert.Equal(("扉",Text),(Found.Name,Found.Text));
        }
        {
            //同じ名前の別の物は、別の役になる
            var (Text,Document,Player)=this.Opened();
            var Found=DccTimelineRoles.Assign(Gate with{Text=Text},Document,"right",Player);
            Assert.Equal("扉 2",Found.Name);
            Assert.Equal("扉→left,扉 2→right",Cast(Found.Text,Player));
        }
        {
            //複製した物には同じ目印が付いているが、やるのは元の 1 つだけ。複製した方を落とすと、別の役になる
            var (Text,Document,Player)=this.Opened();
            var (Copied,Copy)=SceneEditing.DuplicateNode(Gate with{Text=Text},"left");
            Assert.Equal("扉→left",Cast(Copied,Player));
            Assert.Null(DccTimelineRoles.RoleAt(Copied,Document,Copy,Player));
            var Found=DccTimelineRoles.Assign(Gate with{Text=Copied},Document,Copy,Player);
            Assert.Equal($"扉→left,扉 2→{Copy}",Cast(Found.Text,Player));
        }
        {
            //ほかの演出の目印が付いた物も、目印を替えずに役になる
            var (Text,_,_)=this.Opened();
            var Other=new DccTimelineDocument{Sequence=new(){SequenceId="揺れる",LengthTicks=60}};
            DccTimelineScene.SetKey(Other,"扉","Position",0,[0,0,0]);
            var Placed=this.Put(Text,Other);
            var Found=DccTimelineRoles.Assign(Gate with{Text=Placed.Text},Other,"right",Placed.Id);
            Assert.Equal("扉",Mark(Found.Text,"left"));
            Assert.Equal("扉→left,扉 2→right",Cast(Found.Text,Placed.Id));
        }
        {
            //相手のいない役と同じ名前の物を落とすと、その役になる
            var (Text,Document,Player)=this.Opened();
            Text=DccTimelineCast.Release(Gate with{Text=Text},Player,"扉");
            var Found=DccTimelineRoles.Assign(Gate with{Text=Text},Document,"left",Player);
            Assert.Equal("扉",Found.Name);
            Assert.Equal("扉→left",Cast(Found.Text,Player));
        }
    }

    [Fact,Trait("Category","Unit")]public void Recast(){
        {
            //同じ時間割の 2 つの演出が、別々の扉を動かす。2 つ目は、その扉の向きから見て動く
            var (Text,Document,First)=this.Opened();
            var (Both,Second,Found)=Again(Text,Document,First);
            Assert.Equal("扉",Found.Name);
            Assert.NotEqual("",Found.Note);
            Assert.Equal("扉→left",Cast(Both,First));
            Assert.Equal("扉→right*",Cast(Both,Second));
            Assert.Equal(("-1 0 0 45","6 1 4 90"),(PoseAt(Both,Document,30,First,"left"),PoseAt(Both,Document,30,First,"right")));
            Assert.Equal(("-2 0 0 0","6 1 3 135"),(PoseAt(Both,Document,30,Second,"left"),PoseAt(Both,Document,30,Second,"right")));
            Assert.Equal("6 1 4 90",PoseAt(Both,Document,0,Second,"right"));
            //保存し直しても、どちらの割り当ても残る
            foreach(var Player in new[]{First,Second}){
                var Saved=this.Put(Both,Document,Player);
                Assert.Equal(Player,Saved.Id);
                Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Both),JsonNode.Parse(Saved.Text)));
            }
        }
        {
            //向きのキーがなくても、手本の扉の向きを覚えて、向きの違う扉に合わせる
            var (Text,Document,Player)=this.Opened();
            DccTimelineRoles.Clear(Document,"扉","Rotation");
            var Turned=With(Text,"left",static Item=>Member(Item)["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=0,["U"]=-0.25,["F"]=0}});
            var (Both,Second,_)=Again(Turned,Document,Player);
            //手本は -90 度、相手は 90 度。半回転するので、右への 1 m は左への 1 m になる
            Assert.Equal("5 1 4 90",PoseAt(Both,Document,30,Second,"right"));
            //ゲームが読む時間割にも、手本の向きが入る
            Assert.Equal("5 1 4 90",Pose(SceneEditing.ApplySequence(Both,SequenceAsset.Parse(DccTimelineRuntime.Export(DccTimelineDocument.ReadJson(Document.ToJson())).Json),0.5,Second).Text,"right"));
        }
        {
            //キーのない役の相手を替えるだけなら、基準は変えない
            var (Text,Document,Player)=this.Opened();
            DccTimelineRoles.Clear(Document,"扉","Position");
            DccTimelineRoles.Clear(Document,"扉","Rotation");
            Assert.Equal("扉→right",Cast(DccTimelineCast.Recast(Gate with{Text=Text},Document,Player,"扉","right").Text,Player));
        }
        {
            //顔の動きも、新しい相手の顔へ移る
            var Document=new DccTimelineDocument{Sequence=new(){SequenceId="話す",LengthTicks=60}};
            DccTimelineRoles.SetKey(Document,"賢者","MouthOpen",0,[0.7]);
            var Placed=this.Put(Gate.Text,Document);
            Assert.Equal("賢者→sage,賢者/口→sage-jaw",Cast(Placed.Text,Placed.Id));
            var Found=DccTimelineCast.Recast(Gate with{Text=Placed.Text},Document,Placed.Id,"賢者","elder");
            var Shown=DccTimelineScene.ApplyAt(Found.Text,Document,0,Placed.Id).Text;
            Assert.Equal(0.7,SceneEditing.ReadSequenceValue(Node(Shown,"elder-jaw"),"Morph")![0],3);
            Assert.Equal(0,SceneEditing.ReadSequenceValue(Node(Shown,"sage-jaw"),"Morph")![0]);
        }
        {
            //同じ演出で、1 つの物に 2 つの役はやらせない。演出や、別のシーンを置いた物も断る
            var (Text,Document,Player)=this.Opened();
            var Found=DccTimelineRoles.Assign(Gate with{Text=Text},Document,"right",Player);
            DccTimelineRoles.Add(Document,Found.Name);
            Assert.Throws<InvalidOperationException>(()=>DccTimelineCast.Recast(Gate with{Text=Found.Text},Document,Player,"扉","right"));
            Assert.Throws<InvalidOperationException>(()=>DccTimelineCast.Recast(Gate with{Text=Found.Text},Document,Player,"扉",Player));
        }
    }

    [Fact,Trait("Category","Unit")]public void Release(){
        var (Text,Document,Player)=this.Opened();
        var Free=DccTimelineCast.Release(Gate with{Text=Text},Player,"扉");
        //時間割のキーは残り、だれも動かない。役と同じ名前の物がいても、保存でまた付くことはない
        Assert.Equal("扉→",Cast(Free,Player));
        Assert.Equal("-2 0 0 0",PoseAt(Free,Document,60,Player,"left"));
        Assert.Equal("扉→",Cast(this.Put(Free,Document,Player).Text,Player));
        Assert.Equal(4,Document.Sequence.ScalarTracks.Where(static Track=>Track.TargetPath.EndsWith(".R",StringComparison.Ordinal)).Sum(static Track=>Track.Keys.Count));
        Assert.Contains("決まっていません",DccTimelineRoles.Rows(Document,Free,static _=>false,Player)[0].Note,StringComparison.Ordinal);
    }

    [Fact,Trait("Category","Unit")]public void SetStart(){
        var (Text,Document,Player)=this.Opened();
        var Lifted=With(Text,"left",static Item=>Member(Item)["Position"]!["U"]=5);
        //書いた値のままなら高さ 0 へ戻り、始まりの姿からなら、上げた高さのまま動く
        Assert.Equal("0 0 0 90",PoseAt(Lifted,Document,60,Player,"left"));
        var Start=DccTimelineCast.SetStart(Gate with{Text=Lifted},Document,Player,"扉",true);
        Assert.Equal("扉→left*",Cast(Start,Player));
        Assert.Equal("0 5 0 90",PoseAt(Start,Document,60,Player,"left"));
        Assert.Equal("扉→left",Cast(DccTimelineCast.SetStart(Gate with{Text=Start},Document,Player,"扉",false),Player));
    }

    [Fact,Trait("Category","Unit")]public void KeyNow(){
        //2 つ目の扉を見ながら直しても、見えたとおりになる。0 秒の姿は、どちらの扉でも動かない
        var (Text,Document,First)=this.Opened();
        var (Both,Second,_)=Again(Text,Document,First);
        foreach(var Tick in new[]{30L,90L}){
            var Seen=With(Both,"right",static Item=>{
                Member(Item)["Position"]=new JsonObject{["R"]=7,["U"]=3,["F"]=2};
                Member(Item)["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=0,["U"]=0.5,["F"]=0}};
            });
            foreach(var Item in new[]{"Position","Rotation"}){DccTimelineRoles.KeyNow(Document,Seen,"扉",Item,Tick,Second,Both);}
            Assert.Equal("7 3 2 180",PoseAt(Both,Document,Tick,Second,"right").Replace("-180","180",StringComparison.Ordinal));
        }
        //右の扉から見た「右へ 2 m、上へ 2 m、前へ 1 m」が、手本の扉の向きで入る
        Assert.Equal("0 2 1 90",PoseAt(Both,Document,30,First,"left"));
        Assert.Equal(("-2 0 0 0","6 1 4 90"),(PoseAt(Both,Document,0,First,"left"),PoseAt(Both,Document,0,Second,"right")));
        {
            //0 秒にキーのない役でも、後の時刻のキーで始まりの姿がずれない
            var (Later,Other)=(DccTimelineDocument.ReadJson(Document.ToJson()),Both);
            foreach(var Track in Later.Sequence.ScalarTracks){Track.Keys.RemoveAll(static Key=>Key.Tick<60);}
            var Before=PoseAt(Other,Later,0,Second,"right");
            var Seen=With(Other,"right",static Item=>Member(Item)["Position"]=new JsonObject{["R"]=6,["U"]=9,["F"]=4});
            DccTimelineRoles.KeyNow(Later,Seen,"扉","Position",20,Second,Other);
            Assert.Equal(Before,PoseAt(Other,Later,0,Second,"right"));
            Assert.Equal("6 9 4 90",PoseAt(Other,Later,20,Second,"right"));
        }
    }

    [Fact,Trait("Category","Unit")]public void Renew(){
        {
            //役の一覧がない古いファイルは、キーから役を書き出し、手本の向きを覚える。キーは変えない
            var Old=new DccTimelineDocument{Sequence=new(){SequenceId="古い",LengthTicks=60}};
            DccTimelineScene.SetKey(Old,"扉","Position",0,[0,0,0]);
            DccTimelineScene.SetKey(Old,"扉","Position",60,[1,0,0]);
            var Before=DccTimelineRuntime.Export(Old);
            var Text=With(With(Gate.Text,"left",static Item=>Item["name"]="左"),"right",static Item=>Item["name"]="扉");
            DccTimelineCast.Renew(Old,Text,null);
            Assert.Equal(["扉"],Old.Roles.Select(static Role=>Role.Name));
            Assert.Equal(90,Old.Roles[0].Turn![1],3);
            Assert.Equal(JsonNode.Parse(Before.Json)!["tracks"]!.ToJsonString(),JsonNode.Parse(DccTimelineRuntime.Export(Old).Json)!["tracks"]!.ToJsonString());
            Assert.Equal(Old.ToJson(),DccTimelineDocument.ReadJson(Old.ToJson()).ToJson());
            //一度覚えた向きは、後で手本を回しても変わらない
            DccTimelineCast.Renew(Old,Gate.Text,null);
            Assert.Equal(90,Old.Roles[0].Turn![1],3);
            //位置のキーがなくなったら、忘れる
            DccTimelineRoles.Clear(Old,"扉","Position");
            DccTimelineCast.Renew(Old,Gate.Text,null);
            Assert.Null(Old.Roles[0].Turn);
        }
        {
            //壊れた向きのファイルは断る
            var Broken=JsonNode.Parse(new DccTimelineDocument().ToJson())!;
            Broken["roles"]=new JsonArray(new JsonObject{["name"]="扉",["turn"]=new JsonArray(0,1)});
            Assert.Throws<InvalidDataException>(()=>DccTimelineDocument.ReadJson(Broken.ToJsonString()));
        }
    }

    [Fact,Trait("Category","Unit")]public void Place(){
        {
            //古い置き方のシーンは、保存で役が付く。どの時刻の、どの物の姿も、前と変わらない
            var Document=new DccTimelineDocument{Sequence=new(){SequenceId="古い",LengthTicks=60}};
            DccTimelineScene.SetKey(Document,"扉","Position",0,[0,0,0]);
            DccTimelineScene.SetKey(Document,"扉","Position",60,[4,0,0]);
            DccTimelineRoles.SetKey(Document,"賢者","MouthOpen",30,[0.5]);
            var New=this.Put(Gate.Text,Document);
            var Old=With(New.Text,New.Id,static Item=>Item["children"]=new JsonArray());
            Assert.Equal("",Cast(Old,New.Id));
            var Placed=this.Put(Old,Document);
            Assert.Equal(New.Id,Placed.Id);
            Assert.Equal("扉→left,賢者→sage,賢者/口→sage-jaw",Cast(Placed.Text,Placed.Id));
            Assert.Contains(Placed.Notes,static Note=>Note.Contains("役",StringComparison.Ordinal));
            foreach(var Tick in new[]{0L,15L,30L,60L}){
                var (A,B)=(DccTimelineScene.ApplyAt(Old,Document,Tick).Text,DccTimelineScene.ApplyAt(Placed.Text,Document,Tick,Placed.Id).Text);
                foreach(var Id in new[]{"left","right","sage","sage-jaw","elder"}){Assert.Equal(Node(A,Id).ToJsonString(),Node(B,Id).ToJsonString());}
            }
            //もう一度保存しても、何も変わらず、同じ知らせも出ない
            var Twice=this.Put(Placed.Text,Document);
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Placed.Text),JsonNode.Parse(Twice.Text)));
            Assert.DoesNotContain(Twice.Notes,static Note=>Note.Contains("役",StringComparison.Ordinal));
        }
        {
            //同じ目印の物がいくつもある古いシーンでは、いっしょに動くのを止めない
            var (Text,Document,Player)=this.Opened();
            var Old=With(SceneEditing.DuplicateNode(Gate with{Text=Text},"left").Text,Player,static Item=>Item["children"]=new JsonArray());
            var Placed=this.Put(Old,Document);
            Assert.Equal("",Cast(Placed.Text,Player));
            Assert.Contains(Placed.Notes,static Note=>Note.Contains("いっしょに動きます",StringComparison.Ordinal));
        }
        {
            //演出に役を足すと、同じ時間割の別の演出では、相手のいない役になる
            var (Text,Document,First)=this.Opened();
            var (Both,Second,_)=Again(Text,Document,First);
            var Found=DccTimelineRoles.Assign(Gate with{Text=Both},Document,"sage",First);
            DccTimelineRoles.Add(Document,Found.Name);
            var Placed=this.Put(Found.Text,Document,First);
            Assert.Equal("扉→left,賢者→sage",Cast(Placed.Text,First));
            Assert.Equal("扉→right*,賢者→",Cast(Placed.Text,Second));
            Assert.Contains(Placed.Notes,static Note=>Note.Contains("賢者",StringComparison.Ordinal));
            //演出から外した役は、どちらの演出からも消える
            DccTimelineRoles.Remove(Document,"賢者");
            var Less=this.Put(Placed.Text,Document,First);
            Assert.Equal(("扉→left","扉→right*"),(Cast(Less.Text,First),Cast(Less.Text,Second)));
        }
        {
            //カットのカメラも、置いた演出ごとの役になる
            var (Text,Document,Player)=this.Opened();
            DccTimelineEdits.InsertCut(Document.CameraCuts,new(0,60,"引き",50f));
            var Placed=this.Put(Text,Document,Player);
            Assert.Equal(2,SceneEditing.SequenceRolesOf(Placed.Text,Player).Count);
            Assert.Equal("引き",SceneEditing.SequenceRolesOf(Placed.Text,Player).Single(static Role=>Role.Role=="引き").Target);
        }
        {
            //時間割を別の名前で保存すると、選んでいた演出の相手と基準を引き継ぐ。元の演出は変わらない
            var (Text,Document,Player)=this.Opened();
            var (Both,Second,_)=Again(Text,Document,Player);
            Document.Rename("裏門");
            var Placed=this.Put(Both,Document,Second);
            Assert.NotEqual(Second,Placed.Id);
            Assert.Equal("扉→right*",Cast(Placed.Text,Placed.Id));
            Assert.Equal("扉→left",Cast(Placed.Text,Player));
            Assert.Equal("扉→right*",Cast(Placed.Text,Second));
            Assert.Equal(6,new[]{Player,Second,Placed.Id}.SelectMany(Id=>All(Node(Placed.Text,Id))).Select(static Item=>(string?)Item["id"]).Distinct().Count());
        }
    }

    [Fact,Trait("Category","Unit")]public void Rows(){
        //行には、その演出での相手の名前が出る
        var (Text,Document,First)=this.Opened();
        var (Both,Second,_)=Again(With(Text,"right",static Item=>Item["name"]="裏の扉"),Document,First);
        Assert.Equal(("",false),(DccTimelineRoles.Rows(Document,Both,static _=>false,First)[0].Note,DccTimelineRoles.Rows(Document,Both,static _=>false,First)[0].FromStart));
        Assert.Equal(("裏の扉",true),(DccTimelineRoles.Rows(Document,Both,static _=>false,Second)[0].Note,DccTimelineRoles.Rows(Document,Both,static _=>false,Second)[0].FromStart));
        Assert.Equal(("left","right"),(DccTimelineRoles.NodeIdOf(Both,"扉",First),DccTimelineRoles.NodeIdOf(Both,"扉",Second)));
        Assert.Equal("扉",DccTimelineRoles.RoleAt(Both,Document,"right",Second));
        Assert.Null(DccTimelineRoles.RoleAt(Both,Document,"left",Second));
    }
}
