using System.Text.Json.Nodes;
using Target=AIGameEngine.GiReference.SceneReader;

namespace AIGameEngine.GiReference.Tests;

public sealed class SceneReader{
    private static readonly string Source=Path.Combine(Repository.Root,"tests","Engine.Tests","GiReferenceRunner","Scenes","ColorRoom.json");

    private static LoadedScene Changed(Action<JsonArray> Change){
        var Root=JsonNode.Parse(File.ReadAllText(Source))!;
        Change(Root["root"]!["children"]!.AsArray());
        var Name=Path.GetTempFileName();
        try{
            File.WriteAllText(Name,Root.ToJsonString());
            return Target.LoadFile(Name,"room-panel");
        }finally{
            File.Delete(Name);
        }
    }

    private static JsonObject Part(JsonArray Children,string Kind)=>Children.SelectMany(static Item=>Item!["components"]!.AsArray()).First(Item=>((string)Item!["type"]!).EndsWith("."+Kind,StringComparison.Ordinal))!["members"]!.AsObject();

    [Fact,Trait("Category","Unit")]
    public void Load(){
        {
            //一覧の場面は、すべて読める
            Assert.Equal(18,Target.Names.Length);
            Assert.All(Target.Names,static Name=>Assert.NotEmpty(Target.Load(Name).Purpose));
        }
        {
            //無い名前は、使える名前を付けて知らせる
            Assert.Contains("room-point",Assert.Throws<ArgumentException>(static ()=>Target.Load("nothing")).Message);
        }
    }

    [Fact,Trait("Category","Unit")]
    public void LoadFile(){
        {
            //手を加えなければ読める
            Assert.NotNull(Changed(static _=>{}));
        }
        {
            //光束 3600π lm の点の光は光度 900 cd。3 m 先では 900 ÷ 9 = 100 lx に、届く長さ 10 m の弱まり方を掛けた値になる
            var Name=Path.GetTempFileName();
            try{
                File.WriteAllText(Name,"""
                    {"root":{"components":[
                        {"type":"X.PostProcessVolume","members":{"ExposureMethod":"Manual","MinEv100":7,"MaxEv100":7,"ExposureCompensation":0,"ToneMapper":"Legacy"}}],"children":[
                        {"components":[{"type":"X.Transform","members":{"Position":{"R":1000000000000000.25,"U":5}}},{"type":"X.Camera"}]},
                        {"components":[{"type":"X.Transform","members":{"Position":{"R":1000000000000003.25,"U":5}}},{"type":"X.PointLight","members":{"Flux":{"Lumens":11309.733552923255},"Range":{"Meters":10}}}]}]}}
                    """);
                var Scene=Target.LoadFile(Name).Scene;
                Assert.True(Assert.Single(Scene.Lights).TryPick(Vector.Zero,0.5,0.5,out var Incoming));
                Assert.Equal(3,Incoming.Distance,12);
                Assert.Equal(1,Incoming.Direction.X,12);
                Assert.Equal(100*Math.Pow(1-Math.Pow(0.3,4),2),Incoming.Light.X,9);
            }finally{
                File.Delete(Name);
            }
        }
        {
            //知らない部品がある場面は、黙って飛ばさずに止める
            Assert.Contains("VolumetricFog",Assert.Throws<InvalidDataException>(static ()=>Changed(static Children=>Children[0]!["components"]!.AsArray().Add(new JsonObject{["type"]="AIGameEngine.Runtime.VolumetricFog",["members"]=new JsonObject()}))).Message);
        }
        {
            //露出が自動の場面は、正しい答えの明るさが決まらないので止める
            Assert.Throws<InvalidDataException>(static ()=>Changed(static Children=>Part(Children,"PostProcessVolume")["ExposureMethod"]="Histogram"));
        }
        {
            //カメラが 2 つある場面は、どちらを使うか決められないので止める
            Assert.Throws<InvalidDataException>(static ()=>Changed(static Children=>Children.Add(Children.First(static Item=>Item!["components"]!.AsArray().Any(static Part=>((string)Part!["type"]!).EndsWith(".Camera",StringComparison.Ordinal)))!.DeepClone())));
        }
    }
}
