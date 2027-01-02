using System.Text.Json.Nodes;

namespace AIGameEngine.Authoring;

public static partial class SceneEditing{
    private const string PostProcessType="AIGameEngine.Runtime.Lighting.PostProcessVolume";
    private static string FocusName=>ToolNames.FocusAuto.Text;

    /// <summary>
    /// カメラの中だけで効く、ピントとぼけの設定を付ける。明るさや色は、シーン全体の設定を写して変えない。
    /// </summary>
    /// <returns>シーン全体の設定（PostProcessVolume）がないか、カメラがなければ、変えずに false。</returns>
    public static (string Text,bool Placed) PlaceCameraFocus(Document Doc,string CameraName,decimal FocusDistanceMeters,decimal ApertureFStop){
        var Scene=Parse(Doc);
        var Root=Scene["root"]!.AsObject();
        var Camera=FindSequenceTarget(Root,CameraName);
        var Source=Walk(Root).Select(static Entry=>Entry.Node).Where(static Node=>!ToolNames.Same((string?)Node["name"],FocusName)).Select(static Node=>MembersOf(Node,PostProcessType)).FirstOrDefault(static Members=>Members!=null);
        if(Camera==null||Source==null){return (Doc.Text,false);}
        var Members=Source.DeepClone().AsObject();
        Members["FocusDistanceMeters"]=FocusDistanceMeters;
        Members["ApertureFStop"]=ApertureFStop;
        Members["SensorWidthMillimeters"]=36;
        Members["Unbound"]=false;
        Members["HalfExtent"]=new JsonObject{["R"]=0.05,["U"]=0.05,["F"]=0.05};
        Members["BlendDistanceMeters"]=0;
        Members["BlendWeight"]=1;
        Members["Priority"]=Number(Source["Priority"],0)+100;
        var Node=NamedOrNew(ChildrenOf(Camera),FocusName);
        Node["components"]=new JsonArray(TransformComponent(0,0,0),Component(PostProcessType,Members));
        return (Format(Scene),true);
    }
}
