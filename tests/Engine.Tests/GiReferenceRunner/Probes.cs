using System.Text.Json.Nodes;

namespace AIGameEngine.GiReference;

/// <summary>機能票の検査が使う測定。値だけを返し、合否は決めない。期待値は機能票にある。</summary>
internal static class Probes{
    private const int Width=96,Height=54;

    /// <summary>
    /// 同じ種なら、スレッドの数を変えても、2 回に分けて足しても同じ絵になるか。<c>pictureHash</c> は OS が違っても同じになるはずの指紋。
    /// </summary>
    internal static JsonObject Repeat(){
        var Scene=SceneReader.Load("room-point");
        LinearImage Paint(ulong Seed,int Threads)=>Studio.Paint(Scene,Width,Height,64,Seed,0,Threads).Picture.Image(static Item=>Item.Total);
        var First=Paint(1,1);
        var Many=Paint(1,8);
        var Other=Paint(2,8);
        return new(){
            ["sameWithThreads"]=First.Hash()==Many.Hash(),
            ["otherSeedPercent"]=Math.Round(ImageComparison.MeanPercent(First,Other),3),
            ["pictureHash"]=First.Hash()
        };
    }

    /// <summary>比べる場面がすべて読め、場面の作りから分かる関係を満たすか。</summary>
    internal static JsonObject Scenes(){
        var Means=new Dictionary<string,Layers>();
        var Details=new JsonObject();
        foreach(var Name in SceneReader.Names){
            var (Picture,Rounds)=Studio.Paint(SceneReader.Load(Name),Width,Height,64);
            Layers Sum=default;
            for(var I=0;I<Width*Height;I++){Sum+=Picture.At(I);}
            Means[Name]=Sum*(1d/(Width*Height));
            Details[Name]=new JsonObject{["luminance"]=Means[Name].Total.Luminance,["noisePercent"]=Math.Round(Rounds[^1].NoisePercent,2)};
        }
        double Light(string Name)=>Means[Name].Total.Luminance;
        // 絵が真っ暗でも、測定を止めずに不合格の値を返す。
        static double Ratio(double A,double B){
            if(B==0){return 0;}
            return A/B;
        }
        double Redness(string Name)=>Ratio(Means[Name].Diffuse.X,Means[Name].Diffuse.Y);
        return new(){
            ["scenes"]=Means.Count,
            ["darkScenes"]=Means.Count(static Item=>Item.Value.Total.Luminance<=0),
            // 骨つきの形と箱は、同じ大きさ、同じ材質なので同じ絵になる。
            ["skinnedPercentOfBox"]=Math.Round(100*Ratio(Light("person-skin"),Light("person-box")),3),
            // 赤い箱を置くと、白い壁に赤みが付く。
            ["boxAddsRedness"]=Redness("person-box")>Redness("person-none")*1.01,
            ["closedDoorLeak"]=Light("door-closed"),
            ["openDoorBrighterThanAjar"]=Light("door-open")>Light("door-ajar")&&Light("door-ajar")>0,
            ["farOriginSame"]=SameFarAway(),
            ["details"]=Details
        };
    }

    /// <summary>場面の全体を原点から 1 兆 km 離しても、1 ビットも変わらないか。</summary>
    private static bool SameFarAway(){
        var Source=Path.Combine(Repository.Root,"tests","Engine.Tests","GiReferenceRunner","Scenes","ColorRoom.json");
        var Root=JsonNode.Parse(File.ReadAllText(Source))!;
        foreach(var Item in Root["root"]!["children"]!.AsArray()){
            var Position=Item!["components"]!.AsArray().Select(static Part=>Part!["members"]!["Position"]).First(static Part=>Part is not null)!.AsObject();
            foreach(var (Axis,Far) in new[]{("R",1_000_000_000_000_000m),("U",-250_000_000_000.5m),("F",123_456_789_012.25m)}){
                Position[Axis]=(Position[Axis]?.GetValue<decimal>()??0)+Far;
            }
        }
        var Moved=Path.GetTempFileName();
        try{
            File.WriteAllText(Moved,Root.ToJsonString());
            string Paint(string File)=>Studio.Paint(SceneReader.LoadFile(File,"room-panel"),Width,Height,16).Picture.Image(static Item=>Item.Total).Hash();
            return Paint(Source)==Paint(Moved);
        }finally{
            File.Delete(Moved);
        }
    }
}
