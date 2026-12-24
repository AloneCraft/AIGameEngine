using System.Text.Json;
using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>体の動きの素材の、形の素材（glb）に入らない情報を集めた表（<c>Assets/動きの表.json</c>）を書く。</summary>
/// <remarks>足し合わせ用の動きの元の姿勢、途中の知らせ、いくつもの動きを混ぜる表（BlendSpace）、山場（AnimMontage）、骨格の移し方（IKRetargeter）。</remarks>
internal sealed class Motions(Source Source){
    /// <summary>表の素材が使う、ほかの動き。</summary>
    internal HashSet<string> Used { get; }=new(StringComparer.Ordinal);
    private static UnrealObject? Top(string File_)=>UnrealText.Parse(UnrealText.ReadFile(File_)).Children.FirstOrDefault();
    private static double Number(IReadOnlyDictionary<string,string> Row,string Name,double Fallback)=>UnrealText.Number(Row.GetValueOrDefault(Name),Fallback);
    private static JsonNode Round(double Value)=>Place.Round(Value);
    private string? Clip(string? Text){
        if(UnrealText.Reference(Text) is not{ }Path){ return null; }
        var Package=UnrealImport.Source.Package(Path);
        this.Used.Add(Package);
        return Package;
    }
    internal void Write(IEnumerable<string> Infos,IEnumerable<string> Texts){
        var (Clips,Spaces,Montages,Retargets)=(new JsonObject(),new JsonObject(),new JsonObject(),new JsonObject());
        foreach(var Package in Infos){
            if(this.Facts(Package) is{ }Row){ Clips[Package]=Row; }
        }
        foreach(var Package in Texts){
            var File_=Source.File(Package,".t3d");
            switch(Kind(File_)){
                case "BlendSpace" or "BlendSpace1D" or "AimOffsetBlendSpace" or "AimOffsetBlendSpace1D":
                    if(Top(File_) is{ }Space){ Spaces[Package]=this.Space(Space); }
                    break;
                case "AnimMontage":
                    if(Top(File_) is{ }Montage){ Montages[Package]=this.Montage(Montage); }
                    break;
                case "IKRetargeter":
                    if(Top(File_) is{ }Retarget){ Retargets[Package]=this.Retarget(Retarget); }
                    break;
            }
        }
        UnrealImport.Source.Write(Source.AssetFile("Assets/動きの表.json"),new JsonObject{ ["動き"]=Clips,["混ぜ"]=Spaces,["山場"]=Montages,["移し"]=Retargets });
    }
    private static string Kind(string File_){
        var Class=Code.Conversion.ClassOf(File_);
        return Class[(Class.LastIndexOf('.')+1)..];
    }
    /// <summary>ふつうの動きは、書く事がないので null。</summary>
    private JsonObject? Facts(string Package){
        using var Document=JsonDocument.Parse(File.ReadAllText(Source.File(Package,".anim.json")));
        var Root=Document.RootElement;
        string Text(string Name)=>Root.TryGetProperty(Name,out var Value)&&Value.ValueKind==JsonValueKind.String?Value.GetString()!:"";
        var Row=new JsonObject();
        var Kind=Text("additive_anim_type");
        if(!Kind.Contains("AAT_NONE",StringComparison.Ordinal)&&Kind.Length>0){
            Row["足す"]=Kind.Contains("MESH_SPACE",StringComparison.Ordinal)?"全体":"局所";
            var From=Text("ref_pose_type");
            var Frame=Root.GetProperty("ref_frame_index").GetInt32()/30.0;
            if(From.Contains("LOCAL_ANIM_FRAME",StringComparison.Ordinal)){ (Row["元"],Row["元の秒"])=(Package,Round(Frame)); } else if(!From.Contains("REF_POSE",StringComparison.Ordinal)&&this.Clip(Text("ref_pose_seq")) is{ }Base){
                Row["元"]=Base;
                // 動きの全体を元にするときは、同じ時刻の姿勢を引く。
                Row["元の秒"]=From.Contains("ANIM_SCALED",StringComparison.Ordinal)?-1:Round(Frame);
            }
        }
        var Rate=Root.TryGetProperty("rate_scale",out var Scale)?Scale.GetDouble():1;
        if(Rate!=1){ Row["速さ"]=Round(Rate); }
        var Notes=new JsonArray();
        foreach(var Note in Root.GetProperty("notifies").EnumerateArray()){ Notes.Add(new JsonArray(Round(Note.GetProperty("time").GetDouble()),Note.GetProperty("name").GetString())); }
        if(Notes.Count>0){ Row["知らせ"]=Notes; }
        if(Row.Count==0){ return null; }
        return Row;
    }
    private static IEnumerable<IReadOnlyDictionary<string,string>> Rows(UnrealObject Object,string Name){
        for(var Index=0;Object.Get($"{Name}({Index})") is{ }Text;Index++){ yield return UnrealText.Struct(Text); }
    }
    private JsonObject Space(UnrealObject Main){
        var Single=Main.Class.EndsWith("1D",StringComparison.Ordinal);
        var Axes=Enumerable.Range(0,2).Select(Index=>UnrealText.Struct(Main.Get($"BlendParameters({Index})"))).ToArray();
        var Points=new JsonArray();
        foreach(var Row in Rows(Main,"SampleData")){
            var At=UnrealText.Struct(Row.GetValueOrDefault("SampleValue"));
            Points.Add(new JsonArray(Round(Number(At,"X",0)),Round(Number(At,"Y",0)),this.Clip(Row.GetValueOrDefault("Animation"))??"",Round(Number(Row,"RateScale",1))));
        }
        var Result=new JsonObject{ ["点"]=Points,["寄る速さ"]=Round(UnrealText.Number(Main.Get("TargetWeightInterpolationSpeedPerSec"),0)) };
        if(Single){ return Result; }
        Result["軸"]=new JsonArray([.. Axes.Select(static Axis=>new JsonArray(Round(Number(Axis,"Min",0)),Round(Number(Axis,"Max",100)),(int)Number(Axis,"GridNum",4)))]);
        // 升目の角ごとの、動きの番号と重さ。UE が計算済みの値。
        var Count=Axes.Aggregate(1,static (Sum,Axis)=>Sum*((int)Number(Axis,"GridNum",4)+1));
        var Grid=new JsonArray();
        for(var Index=0;Index<Count;Index++){
            var Row=UnrealText.Struct(Main.Get($"GridSamples({Index})"));
            var Corner=new JsonArray();
            for(var Side=0;Side<3;Side++){
                var Weight=Number(Row,$"Weights[{Side}]",0);
                if(Weight>0){ Corner.Add(new JsonArray((int)Number(Row,$"Indices[{Side}]",0),Round(Weight))); }
            }
            Grid.Add(Corner);
        }
        Result["升目"]=Grid;
        return Result;
    }
    private JsonObject Montage(UnrealObject Main){
        double Blend(string Name)=>Number(UnrealText.Struct(Main.Get(Name)),"BlendTime",0.25);
        var Slots=new JsonObject();
        foreach(var Track in Rows(Main,"SlotAnimTracks")){
            var Segments=new JsonArray();
            foreach(var Item in UnrealText.Struct(UnrealText.Struct(Track.GetValueOrDefault("AnimTrack")).GetValueOrDefault("AnimSegments")).Values){
                var Row=UnrealText.Struct(Item);
                if(this.Clip(Row.GetValueOrDefault("AnimReference")) is not{ }Clip){ continue; }
                Segments.Add(new JsonArray(Round(Number(Row,"StartPos",0)),Clip,Round(Number(Row,"AnimStartTime",0)),Round(Number(Row,"AnimEndTime",0)),Round(Number(Row,"AnimPlayRate",1)),(int)Number(Row,"LoopingCount",1)));
            }
            Slots[UnrealText.Unquote(Track.GetValueOrDefault("SlotName","DefaultSlot"))]=Segments;
        }
        var Notes=new JsonArray();
        foreach(var Row in Rows(Main,"Notifies")){ Notes.Add(new JsonArray(Round(Number(Row,"LinkValue",0)),UnrealText.Unquote(Row.GetValueOrDefault("NotifyName","")))); }
        var Sections=new JsonObject();
        foreach(var Row in Rows(Main,"CompositeSections")){ Sections[UnrealText.Unquote(Row.GetValueOrDefault("SectionName",""))]=Round(Number(Row,"LinkValue",0)); }
        return new(){ ["長さ"]=Round(UnrealText.Number(Main.Get("SequenceLength"),0)),["入り"]=Round(Blend("BlendIn")),["出"]=Round(Blend("BlendOut")),["口"]=Slots,["知らせ"]=Notes,["区切り"]=Sections };
    }
    /// <summary>骨のつながりの組。[移す先の始め, 終わり, 元の始め, 終わり]。</summary>
    private JsonObject Retarget(UnrealObject Main){
        Dictionary<string,(string Start,string End)> Chains(string Name,out string Hip){
            var Result=new Dictionary<string,(string,string)>(StringComparer.Ordinal);
            Hip="";
            if(UnrealText.Reference(Main.Get(Name)) is not{ }Path||!File.Exists(Source.File(UnrealImport.Source.Package(Path),".t3d"))||Top(Source.File(UnrealImport.Source.Package(Path),".t3d")) is not{ }Rig){ return Result; }
            var Definition=UnrealText.Struct(Rig.Get("RetargetDefinition"));
            Hip=UnrealText.Unquote(Definition.GetValueOrDefault("PelvisBone",Definition.GetValueOrDefault("RootBone","")));
            foreach(var Item in UnrealText.Struct(Definition.GetValueOrDefault("BoneChains")).Values){
                var Row=UnrealText.Struct(Item);
                string Bone(string Key)=>UnrealText.Unquote(UnrealText.Struct(Row.GetValueOrDefault(Key)).GetValueOrDefault("BoneName",""));
                Result[UnrealText.Unquote(Row.GetValueOrDefault("ChainName",""))]=(Bone("StartBone"),Bone("EndBone"));
            }
            return Result;
        }
        var (From,To)=(Chains("SourceIKRigAsset",out var FromHip),Chains("TargetIKRigAsset",out var ToHip));
        var Pairs=new JsonArray();
        if(FromHip.Length>0&&ToHip.Length>0){ Pairs.Add(new JsonArray(ToHip,ToHip,FromHip,FromHip)); }
        foreach(var Item in Main.All()){
            if(!Item.Name.StartsWith("RetargetChainSettings",StringComparison.Ordinal)||Item.Get("TargetChain") is not{ }Target||Item.Get("SourceChain") is not{ }Chain){ continue; }
            if(To.TryGetValue(UnrealText.Unquote(Target),out var A)&&From.TryGetValue(UnrealText.Unquote(Chain),out var B)){ Pairs.Add(new JsonArray(A.Start,A.End,B.Start,B.End)); }
        }
        return new(){ ["組"]=Pairs };
    }
}
