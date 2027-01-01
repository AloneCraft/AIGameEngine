using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using AIGameEngine.Authoring.Dcc;
using AIGameEngine.Runtime.Behaviour;
using EngineDocument=AIGameEngine.Authoring.Document;

namespace AuthoringTests;

/// <summary>演出の役。同じ名前の扉が 2 つある門の場面で、外から見える結果だけを調べる。</summary>
public sealed class DccTimelineRolesSpec{
    private const string TargetType="AIGameEngine.Runtime.Behaviour.SequenceTarget";
    private static readonly EngineDocument Scene=new("Scenes/Gate.json","""
        {"schemaVersion":3,"namespace":"Test","className":"Gate","root":{"id":"root","name":"Gate","components":[],"children":[
          {"id":"left","name":"扉","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":-2,"U":0,"F":0}}},
            {"type":"AIGameEngine.Runtime.Windows.PrimitiveMaterial","members":{"ColorR":0.5}}],"children":[
            {"id":"knob","name":"取っ手","components":[{"type":"AIGameEngine.Entities.Transform","members":{}}],"children":[]}]},
          {"id":"right","name":"扉","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{"Position":{"R":2,"U":0,"F":0}}}],"children":[]},
          {"id":"hero","name":"主人公","components":[
            {"type":"AIGameEngine.Entities.Transform","members":{}},
            {"type":"AIGameEngine.Runtime.Animation.AnimationPlayer","members":{"Clip":"Assets/Walk.glb"}}],"children":[]},
          {"id":"rule","name":"規則","components":[],"children":[]},
          {"id":"room","name":"部屋","scene":"Scenes/Room.json","components":[{"type":"AIGameEngine.Entities.Transform","members":{}}],"children":[]}
        ]}}
        ""","r1");

    private static DccTimelineDocument New()=>new(){Sequence=new(){SequenceId="開門",LengthTicks=180}};
    private static JsonObject Node(string Text,string Id)=>All(JsonNode.Parse(Text)!["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id);
    private static IEnumerable<JsonObject> All(JsonObject Node)=>Node["children"]!.AsArray().OfType<JsonObject>().SelectMany(All).Prepend(Node);
    private static string? Mark(string Text,string Id)=>(string?)Node(Text,Id)["components"]!.AsArray().SingleOrDefault(Part=>(string?)Part!["type"]==TargetType)?["members"]!["Name"];
    private static double Value(string Text,string Id,string Member,string Axis)=>
        (double?)Node(Text,Id)["components"]!.AsArray().Single(static Part=>(string?)Part!["type"]=="AIGameEngine.Entities.Transform")!["members"]![Member]?[Axis]??0;
    private static string With(string Text,string Id,Action<JsonObject> Change){
        var Root=JsonNode.Parse(Text)!;
        Change(All(Root["root"]!.AsObject()).Single(Item=>(string?)Item["id"]==Id));
        return Root.ToJsonString();
    }
    private static string Moved(string Text,string Id,double Up)=>With(Text,Id,Item=>Item["components"]![0]!["members"]!["Position"]!["U"]=Up);
    private static string Drop(ref string Text,DccTimelineDocument Document,string Id){
        var Found=DccTimelineRoles.Assign(Scene with{Text=Text},Document,Id);
        Text=Found.Text;
        DccTimelineRoles.Add(Document,Found.Name);
        return Found.Name;
    }

    [Fact,Trait("Category","Unit")]public void Assign(){
        {
            //落としただけではキーはできず、目印のほかは何も変わらない
            var (Text,Document)=(Scene.Text,New());
            Assert.Equal("扉",Drop(ref Text,Document,"left"));
            Assert.Equal(["扉"],DccTimelineRoles.Of(Document));
            Assert.Empty(Document.Sequence.ScalarTracks);
            Assert.Empty(Document.Sequence.Notifies);
            Assert.Equal("扉",Mark(Text,"left"));
            var Without=With(Text,"left",static Item=>{
                var Parts=Item["components"]!.AsArray();
                Parts.Remove(Parts.Single(static Part=>(string?)Part!["type"]==TargetType));
            });
            Assert.True(JsonNode.DeepEquals(JsonNode.Parse(Scene.Text),JsonNode.Parse(Without)));
        }
        {
            //同じ名前の物は別の役になり、どちらを先に落としても、落とした方だけに付く
            foreach(var (First,Second) in new[]{("left","right"),("right","left")}){
                var (Text,Document)=(Scene.Text,New());
                Assert.Equal("扉",Drop(ref Text,Document,First));
                Assert.Equal("扉 2",Drop(ref Text,Document,Second));
                Assert.Equal(["扉","扉 2"],DccTimelineRoles.Of(Document));
                Assert.Equal(("扉","扉 2"),(Mark(Text,First),Mark(Text,Second)));
            }
        }
        {
            //古い演出が名前で指している物と、同じ名前の別の物を混ぜない
            var (Text,Document)=(Scene.Text,New());
            DccTimelineScene.SetKey(Document,"扉","Position",0,[-2,0,0]);
            Assert.Equal("扉 2",Drop(ref Text,Document,"right"));
            Assert.Equal("扉",Drop(ref Text,Document,"left"));
        }
        {
            //もう目印のある物は、シーンを変えない。2 度落としても増えない
            var (Text,Document)=(Scene.Text,New());
            Drop(ref Text,Document,"hero");
            var Again=DccTimelineRoles.Assign(Scene with{Text=Text},Document,"hero");
            Assert.Equal((Text,"主人公",""),(Again.Text,Again.Name,Again.Note));
            Assert.False(DccTimelineRoles.Add(Document,Again.Name));
        }
        {
            //複製して目印まで同じになった物は、別の役にして知らせる
            var (Text,Document)=(Scene.Text,New());
            Drop(ref Text,Document,"hero");
            var (Doubled,Copy)=SceneEditing.DuplicateNode(Scene with{Text=Text},"hero");
            var Found=DccTimelineRoles.Assign(Scene with{Text=Doubled},Document,Copy);
            Assert.Equal("主人公 2",Found.Name);
            Assert.NotEmpty(Found.Note);
            Assert.Equal(("主人公","主人公 2"),(Mark(Found.Text,"hero"),Mark(Found.Text,Copy)));
        }
        {
            //動かせない物は、理由を出して断る
            foreach(var Id in new[]{"root","rule","room"}){
                Assert.NotEmpty(Assert.Throws<InvalidOperationException>(()=>DccTimelineRoles.Assign(Scene,New(),Id)).Message);
            }
        }
    }

    [Fact,Trait("Category","Unit")]public void KeyNow(){
        {
            //扉の U を 1 秒で 0 m、3 秒で 3 m にすると、2 秒では 1.5 m。同じ名前のもう 1 つの扉は動かない
            var (Text,Document)=(Scene.Text,New());
            var Role=Drop(ref Text,Document,"right");
            DccTimelineRoles.KeyNow(Document,Text,Role,"Position",60);
            DccTimelineRoles.KeyNow(Document,Moved(Text,"right",3),Role,"Position",180);
            var Shown=DccTimelineScene.ApplyAt(Text,Document,120).Text;
            Assert.Equal((2d,1.5,0d),(Value(Shown,"right","Position","R"),Value(Shown,"right","Position","U"),Value(Shown,"right","Position","F")));
            Assert.Equal(-2d,Value(Shown,"left","Position","R"));
            Assert.Equal(0d,Value(Shown,"left","Position","U"));
            Assert.Equal(0d,Value(Text,"right","Position","U"));
        }
        {
            //物の名前を変えても、同じ役のまま動く
            var (Text,Document)=(Scene.Text,New());
            var Role=Drop(ref Text,Document,"left");
            DccTimelineRoles.KeyNow(Document,Moved(Text,"left",3),Role,"Position",0);
            Text=With(Text,"left",static Item=>Item["name"]="正面の扉");
            Assert.Equal(3d,Value(DccTimelineScene.ApplyAt(Text,Document,0).Text,"left","Position","U"));
            Assert.Equal("扉",DccTimelineRoles.RoleAt(Text,Document,"left"));
            Assert.Null(DccTimelineRoles.RoleAt(Text,Document,"right"));
        }
        {
            //170 度から 190 度へは、20 度だけ回る
            var (Text,Document)=(Scene.Text,New());
            var Role=Drop(ref Text,Document,"left");
            foreach(var (Tick,Turn) in new[]{(0L,170/360d),(60L,-170/360d)}){
                DccTimelineRoles.KeyNow(Document,With(Text,"left",Item=>Item["components"]![0]!["members"]!["Rotation"]=new JsonObject{["EulerRuf"]=new JsonObject{["R"]=0,["U"]=Turn,["F"]=0}}),Role,"Rotation",Tick);
            }
            var Keys=Document.Sequence.ScalarTracks.Single(static Track=>Track.TargetPath.EndsWith(".Rotation.U",StringComparison.Ordinal)).Keys;
            Assert.Equal(20,Keys[1].Value-Keys[0].Value,2);
        }
        {
            //その役にない項目は断る
            var (Text,Document)=(Scene.Text,New());
            var Role=Drop(ref Text,Document,"left");
            Assert.Throws<InvalidOperationException>(()=>DccTimelineRoles.KeyNow(Document,Text,Role,"Light",0));
            Assert.Empty(Document.Sequence.ScalarTracks);
        }
    }

    [Fact,Trait("Category","Unit")]public void ReadJson(){
        {
            //キーのない役も、保存して戻る
            var Document=New();
            DccTimelineRoles.Add(Document,"扉");
            DccTimelineRoles.Add(Document,"主人公");
            var Back=DccTimelineDocument.ReadJson(Document.ToJson());
            Assert.Equal(["扉","主人公"],DccTimelineRoles.Of(Back));
            Assert.Equal(Document.ToJson(),Back.ToJson());
        }
        {
            //役の一覧がない古いファイルは、キーと動きの名前から役が分かり、書き直しても同じ文になる
            var Old=New();
            DccTimelineScene.SetKey(Old,"扉","Position",0,[0,0,0]);
            DccTimelineEdits.SetKey(Old.Sequence,"賢者.MouthOpen",0,1);
            DccTimelineEdits.AddNotify(Old.Sequence,new(0,"Clip:主人公","Assets/Walk.glb"));
            var Text=Old.ToJson();
            Assert.DoesNotContain("roles",Text,StringComparison.Ordinal);
            var Back=DccTimelineDocument.ReadJson(Text);
            Assert.Equal(["扉","賢者","主人公"],DccTimelineRoles.Of(Back));
            Assert.Equal(Text,Back.ToJson());
        }
        {
            //名前のない役のあるファイルは断る
            var Broken=JsonNode.Parse(New().ToJson())!;
            Broken["roles"]=new JsonArray(new JsonObject{["name"]=" "});
            Assert.Throws<InvalidDataException>(()=>DccTimelineDocument.ReadJson(Broken.ToJsonString()));
        }
    }

    [Fact,Trait("Category","Unit")]public void Rows(){
        var (Text,Document)=(Scene.Text,New());
        var Door=Drop(ref Text,Document,"left");
        var Hero=Drop(ref Text,Document,"hero");
        string Shown(Func<string,bool> Open)=>string.Join(",",DccTimelineRoles.Rows(Document,Text,Open).Select(static Row=>$"{Row.Role}:{Row.Item}:{Row.Tracks.Count}"));
        {
            //開いた役には、その物で動かせる項目が全部出る。閉じた役には、キーのある項目だけが出る
            Assert.Equal("扉::0,扉:Position:0,扉:Rotation:0,扉:Scale:0,扉:Color:0,扉:Emissive:0,主人公::0",Shown(Role=>Role==Door));
            Assert.Equal("扉::0,主人公::0,主人公:Position:0,主人公:Rotation:0,主人公:Scale:0,主人公:Clip:0",Shown(Role=>Role==Hero));
            DccTimelineRoles.KeyNow(Document,Text,Door,"Position",30);
            Assert.Equal("扉::0,扉:Position:3,主人公::0",Shown(static _=>false));
        }
        {
            //名前を変えた物は今の名前を、シーンから消えた役は、ないことを知らせる
            var Renamed=With(Text,"left",static Item=>Item["name"]="正面の扉");
            Assert.Equal("正面の扉",DccTimelineRoles.Rows(Document,Renamed,static _=>false)[0].Note);
            var Gone=SceneEditing.RemoveNode(Scene with{Text=Text},"hero");
            Assert.Contains("ありません",DccTimelineRoles.Rows(Document,Gone,static _=>false).Single(Row=>Row.Role==Hero).Note,StringComparison.Ordinal);
        }
        {
            //シーンがなくても、キーのある行は出る。ゲームで動かせないトラックも隠さない
            DccTimelineEdits.SetKey(Document.Sequence,"空.Exposure",0,1);
            var Without=DccTimelineRoles.Rows(Document,null,static _=>true);
            Assert.Contains(Without,static Row=>Row is {Role:"扉",Item:"Position",Tracks.Count:3});
            Assert.Contains(Without,static Row=>Row is {Role:"",Item:"空.Exposure",Tracks.Count:1});
        }
    }

    [Fact,Trait("Category","Unit")]public void PoseItems(){
        var (Text,Document)=(Scene.Text,New());
        var Role=Drop(ref Text,Document,"left");
        {
            //まだ動かしていない役は、位置、回転、大きさ
            Assert.Equal(["Position","Rotation","Scale"],DccTimelineRoles.PoseItems(Document,Text,Role));
        }
        {
            //動かしている項目があれば、それだけ
            DccTimelineRoles.KeyNow(Document,Text,Role,"Color",0);
            Assert.Equal(["Color"],DccTimelineRoles.PoseItems(Document,Text,Role));
        }
    }

    [Fact,Trait("Category","Unit")]public void Move(){
        var (Text,Document)=(Scene.Text,New());
        var Role=Drop(ref Text,Document,"left");
        var First=DccTimelineRoles.KeyNow(Document,Text,Role,"Position",30);
        DccTimelineRoles.KeyNow(Document,Moved(Text,"left",3),Role,"Position",90);
        DccTimelineRoles.KeyNow(Document,Text,Role,"Scale",30);
        {
            //3 つの軸が一緒に動き、ほかの項目のキーは動かない。同じ時刻のキーは、動かした方に置き換わる
            var Keys=DccTimelineRoles.Together(Document,First.Track,First.Key);
            Assert.Equal(3,Keys.Count);
            var Now=DccTimelineRoles.Move(Document,Keys,90);
            Assert.Equal((First.Track,0),Now);
            foreach(var Track in Document.Sequence.ScalarTracks){
                var Expected=90L;
                if(Track.TargetPath.Contains("Scale",StringComparison.Ordinal)){Expected=30;}
                Assert.Equal([Expected],Track.Keys.Select(static Key=>Key.Tick));
            }
            Assert.Equal(0d,Document.Sequence.ScalarTracks.Single(static Track=>Track.TargetPath=="扉.Position.U").Keys[0].Value);
        }
    }

    [Fact,Trait("Category","Unit")]public void RemoveKeys(){
        {
            //3 つの軸をまとめて消し、キーがなくなっても役は残る
            var Document=New();
            DccTimelineScene.SetKey(Document,"扉","Position",0,[0,0,0]);
            DccTimelineRoles.RemoveKeys(Document,DccTimelineRoles.Together(Document,1,0));
            Assert.Empty(Document.Sequence.ScalarTracks);
            Assert.Equal(["扉"],DccTimelineRoles.Of(Document));
        }
        {
            //役を外すと、その役のキーと動きだけが消える
            var Document=New();
            DccTimelineScene.SetKey(Document,"扉","Position",0,[0,0,0]);
            DccTimelineScene.SetKey(Document,"扉 2","Position",0,[0,0,0]);
            DccTimelineEdits.AddNotify(Document.Sequence,new(0,"Clip:扉","Assets/Open.glb"));
            Assert.Equal(4,DccTimelineRoles.Remove(Document,"扉"));
            Assert.Equal(["扉 2"],DccTimelineRoles.Of(Document));
            Assert.Equal(3,Document.Sequence.ScalarTracks.Count);
            Assert.Empty(Document.Sequence.Notifies);
        }
    }
}
