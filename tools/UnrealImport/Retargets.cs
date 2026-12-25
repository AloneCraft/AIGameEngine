using System.Text.Json.Nodes;
namespace AIGameEngine.UnrealImport;
/// <summary>骨格の移し方（IKRetargeter）を、段階の並びと、その設定の表に直す。</summary>
/// <remarks>設定は UE の項目の名前のまま書く。長さは cm、軸は UE のまま。</remarks>
internal static class Retargets{
    internal static JsonObject Write(Source Source,UnrealObject Main){
        var Steps=new JsonArray();
        for(var Index=0;Main.Get($"RetargetOps({Index})") is { Length:>0 }Text;Index++){
            var Open=Text.IndexOf('(',StringComparison.Ordinal);
            if(Open<0){ continue; }
            var Values=UnrealText.Struct(Text[Open..]);
            var Settings=UnrealText.Struct(Values.GetValueOrDefault("Settings"));
            var Step=new JsonObject{
                ["種類"]=Text[(Text.LastIndexOf('.',Open)+1)..Open],
                ["名"]=Word(Values,"Name"),
                ["親"]=Word(Values,"ParentOpName"),
            };
            if(UnrealText.Reference(Settings.GetValueOrDefault("IKRigAsset")) is { }Rig){ Step["骨組み"]=UnrealImport.Source.Package(Rig); }
            var Pairs=new JsonObject();
            foreach(var Item in UnrealText.Struct(UnrealText.Struct(Values.GetValueOrDefault("ChainMapping",Settings.GetValueOrDefault("ChainMapping",""))).GetValueOrDefault("ChainMap")).Values){
                var Row=UnrealText.Struct(Item);
                if(Word(Row,"SourceChainName") is { Length:>0 }From){ Pairs[Word(Row,"TargetChainName")]=From; }
            }
            if(Pairs.Count>0){ Step["組"]=Pairs; }
            var Written=new JsonObject();
            foreach(var (Name,Value) in Settings){
                if(Name is not("IKRigAsset" or "ChainMapping")&&!Name.Contains("Draw",StringComparison.Ordinal)){ Written[Name]=Value_(Value); }
            }
            Step["設定"]=Written;
            Steps.Add(Step);
        }
        return new(){ ["元"]=Side(Source,Main,"Source"),["先"]=Side(Source,Main,"Target"),["段"]=Steps };
    }
    /// <summary>移す元か先の、骨のつながりと、基準にする構え。</summary>
    private static JsonObject Side(Source Source,UnrealObject Main,string Which){
        var (Chains,Poses)=(new JsonObject(),new JsonObject());
        var Result=new JsonObject{ ["鎖"]=Chains,["構え"]=UnrealText.Unquote(Main.Get("Current"+Which+"RetargetPose")??"Default Pose"),["構えたち"]=Poses };
        if(UnrealText.Reference(Main.Get(Which+"IKRigAsset")) is { }Path&&File.Exists(Source.File(UnrealImport.Source.Package(Path),".t3d"))){
            var Rig=UnrealText.Parse(UnrealText.ReadFile(Source.File(UnrealImport.Source.Package(Path),".t3d"))).Children[0];
            foreach(var Item in UnrealText.Struct(UnrealText.Struct(Rig.Get("RetargetDefinition")).GetValueOrDefault("BoneChains")).Values){
                var Row=UnrealText.Struct(Item);
                string Bone(string Key)=>Word(UnrealText.Struct(Row.GetValueOrDefault(Key)),"BoneName");
                Chains[Word(Row,"ChainName")]=new JsonArray(Bone("StartBone"),Bone("EndBone"),Word(Row,"IKGoalName"));
            }
        }
        foreach(var Item in UnrealText.Struct(Main.Get(Which+"RetargetPoses")).Values){
            // 組は（名前, 中身）。
            var Pair=UnrealText.Struct(Item).Values.ToArray();
            if(Pair.Length<2){ continue; }
            var Values=UnrealText.Struct(Pair[1]);
            var Turns=new JsonObject();
            foreach(var Row in UnrealText.Struct(Values.GetValueOrDefault("BoneRotationOffsets")).Values){
                var Turn=UnrealText.Struct(Row).Values.ToArray();
                if(Turn.Length>1){ Turns[UnrealText.Unquote(Turn[0])]=Value_(Turn[1]); }
            }
            var Pose=new JsonObject{ ["回り"]=Turns };
            if(Values.TryGetValue("RootTranslationOffset",out var Offset)){ Pose["ずれ"]=Value_(Offset); }
            Poses[UnrealText.Unquote(Pair[0])]=Pose;
        }
        return Result;
    }
    private static string Word(Dictionary<string,string> Values,string Name)=>UnrealText.Unquote(Values.GetValueOrDefault(Name,""));
    /// <summary>UE の値の書き方を、同じ形の JSON に直す。名前の付いた組は物、付かない組は並び。</summary>
    private static JsonNode? Value_(string Text){
        if(Text.StartsWith('(')){
            var Parts=UnrealText.Struct(Text);
            if(Parts.Count>0&&Parts.Keys.All(static Key=>!char.IsAsciiDigit(Key[0]))){
                var Row=new JsonObject();
                foreach(var (Name,Item) in Parts){ Row[Name]=Value_(Item); }
                return Row;
            }
            return new JsonArray([.. Parts.Values.Select(Value_)]);
        }
        if(Text.StartsWith('"')){ return UnrealText.Unquote(Text); }
        if(Text is "True" or "False"){ return Text=="True"; }
        var Value=UnrealText.Number(Text,double.NaN);
        if(double.IsNaN(Value)){ return Text; }
        return Value;
    }
}
