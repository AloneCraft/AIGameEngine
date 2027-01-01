using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using AIGameEngine.Ui;

namespace AIGameEngine.Authoring.Dcc;

public static partial class DccUiHudEngine{
    /// <summary>ゲームが読む時の道。フォルダーの大文字と小文字は、ゲームに既にある物に合わせる。</summary>
    internal sealed record Paths(string Folder,string Stem){
        internal string Screen=>$"{this.Folder}/{this.Stem}.cgeui";
        internal string Look=>$"{this.Folder}/{this.Stem}.cgeuitheme";
        internal string Confirm=>$"{this.Folder}/{this.Stem}_confirm.wav";
        internal string Cancel=>$"{this.Folder}/{this.Stem}_cancel.wav";
    }
    private static readonly JsonSerializerOptions Pretty=new(){WriteIndented=true,NewLine="\n",Encoder=JavaScriptEncoder.UnsafeRelaxedJsonEscaping};

    internal static Paths PathsOf(DccUiHudRecipe Recipe,string Folder=DccUiHudRecipe.Folder)=>new(Folder,DccAssetBridge.SanitizeFileStem(Recipe.Name,"dcc_ui"));
    /// <summary>字の枠の名前。字の部品は、枠の中に入れて中央へそろえる。</summary>
    internal static string FrameName(DccUiElementDef Element){
        if(Element.Kind==DccUiElementDef.Words){return Element.Name+" 枠";}
        return Element.Name;
    }
    private static string FrameKey(DccUiElementDef Element){
        if(Element.Kind==DccUiElementDef.Words){return "group#"+FrameName(Element);}
        return Element.Kind+"#"+Element.Name;
    }
    /// <summary>画面に出す字。言葉の表から引く文は、書き出した C# の部品から読む。</summary>
    private static string TextOf(DccUiHudRecipe Recipe,DccUiElementDef Element){
        if(Element.TextKey.Length==0){return Element.Text;}
        return $"{{{DccUiHudSource.ValuesType(Recipe)}.{DccUiHudSource.TextMember(Element)}}}";
    }

    /// <summary>ゲームが読む画面ファイル（<c>cge-ui/1</c>）。</summary>
    public static string ExportCgeUiJson(DccUiHudRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Children=new JsonArray();
        foreach(var Element in Recipe.Elements){Children.Add((JsonNode)PartOf(Recipe,Element));}
        var Root=new JsonObject{["schema"]=UiScreenDocument.Schema,["kind"]="screen",["name"]=Recipe.Name};
        if(Recipe.PausesGame){Root["pause"]=true;}
        if(Recipe.CancelCloses){Root["cancel"]=DccUiHudSource.CancelEvent(Recipe);}
        Root["children"]=Children;
        return Root.ToJsonString(Pretty)+"\n";
    }
    private static JsonObject PartOf(DccUiHudRecipe Recipe,DccUiElementDef Element){
        var Text=TextOf(Recipe,Element);
        switch(Element.Kind){
            case DccUiElementDef.Item:
                // 字を中央にそろえるため、見えない部品を左右に置いて、余りを半分ずつ渡す。
                if(Element.Centered){return new(){["kind"]="item",["name"]=Element.Name,["text"]=Text,["help"]=" ",["value"]=0,["action"]=Element.ActionEvent};}
                return new(){["kind"]="item",["name"]=Element.Name,["text"]=Text,["action"]=Element.ActionEvent};
            case DccUiElementDef.Gauge:
                var Gauge=new JsonObject{["kind"]="gauge",["name"]=Element.Name};
                if(Text.Length>0){Gauge["text"]=Text;}
                Gauge["value"]=DccUiHudSource.Binding(Recipe,Element,"",Element.Value);
                Gauge["max"]=DccUiHudSource.Binding(Recipe,Element,"Max",Element.Maximum);
                return Gauge;
            case DccUiElementDef.Image:
                return new(){["kind"]="image",["name"]=Element.Name,["source"]=Element.Source};
            default:
                var Words=new JsonObject{["kind"]="text",["name"]=Element.Name,["text"]=Text};
                if(Element.Centered){Words=new(){["kind"]="group",["name"]=Element.Name+" 中",["children"]=new JsonArray(Words)};}
                return new(){["kind"]="group",["name"]=FrameName(Element),["children"]=new JsonArray(Words)};
        }
    }

    /// <summary>ゲームが読む見た目ファイル（<c>cge-ui-theme/2</c>）。</summary>
    public static string ExportCgeUiThemeJson(DccUiHudRecipe Recipe)=>ExportCgeUiThemeJson(Recipe,Recipe.FontPath,PathsOf(Recipe));
    internal static string ExportCgeUiThemeJson(DccUiHudRecipe Recipe,string Font,Paths Served){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Rules=new JsonObject{["screen"]=ScreenRule(Recipe)};
        foreach(var Kind in Recipe.Elements.Select(static Element=>Element.Kind).Distinct(StringComparer.Ordinal)){AddKindRules(Rules,Recipe,Kind,Font);}
        var Clips=new JsonObject();
        foreach(var Element in Recipe.Elements){
            Rules[FrameKey(Element)]=ElementRule(Recipe,Element);
            if(Element.Kind==DccUiElementDef.Words){AddWordRules(Rules,Element);}
            AddMotion(Rules,Clips,Element);
            if(Element.Kind==DccUiElementDef.Item&&!Element.ClosesScreen){
                Clips["押す "+Element.Name]=new JsonObject{["on"]=$"item#{Element.Name}:activated",["length"]=0.1,["sound"]=Served.Confirm};
            }
        }
        if(Recipe.CancelCloses||Recipe.Elements.Any(static Element=>Element.ClosesScreen)){
            Clips["閉じる"]=new JsonObject{["on"]="screen:closed",["length"]=0.1,["sound"]=Served.Cancel};
        }
        var Root=new JsonObject{["schema"]=UiLook.Schema,["rules"]=Rules};
        if(Clips.Count>0){Root["clips"]=Clips;}
        return Root.ToJsonString(Pretty)+"\n";
    }
    private static JsonObject ScreenRule(DccUiHudRecipe Recipe){
        // 矢印キーの向きを、押す部品の並びに合わせる。
        var Items=Recipe.Elements.Where(static Element=>Element.Kind==DccUiElementDef.Item).ToArray();
        var Layout="column";
        if(Items.Length>1&&Items.Max(static Item=>Item.X)-Items.Min(static Item=>Item.X)>Items.Max(static Item=>Item.Y)-Items.Min(static Item=>Item.Y)){Layout="row";}
        var Rule=new JsonObject{["layout"]=Layout};
        if(Recipe.BackgroundHex.Length>0){
            Rule["fill"]=Recipe.BackgroundHex;
            Rule["width"]="full";
            Rule["height"]="full";
        }
        return Rule;
    }
    private static void AddKindRules(JsonObject Rules,DccUiHudRecipe Recipe,string Kind,string Font){
        switch(Kind){
            case DccUiElementDef.Item:
                Rules["item"]=new JsonObject{["font"]=Font};
                Rules["item:hover"]=new JsonObject{["line"]=new JsonObject{["color"]="#FFFFFF90",["width"]=3}};
                Rules["item:selected"]=new JsonObject{["line"]=new JsonObject{["color"]="#FFFFFF",["width"]=5},["motion"]=new JsonObject{["time"]=0.08}};
                Rules["item:pressed"]=new JsonObject{["scale"]=0.96};
                Rules["item:disabled"]=new JsonObject{["opacity"]=0.45};
                break;
            case DccUiElementDef.Gauge:
                Rules["gauge"]=new JsonObject{["font"]=Font,["gap"]=MathF.Min(14f,GaugeHeight(Recipe)*0.2f),["bar"]=new JsonObject{["fill"]=Recipe.AccentHex},["low"]=0.25};
                Rules["gauge:low"]=new JsonObject{["bar"]=new JsonObject{["fill"]=Recipe.LowHex}};
                break;
            case DccUiElementDef.Image:
                Rules["image"]=new JsonObject{["opacity"]=1};
                break;
            default:
                Rules["group"]=new JsonObject{["layout"]="row",["align"]="center"};
                Rules["text"]=new JsonObject{["font"]=Font};
                break;
        }
    }
    private static float GaugeHeight(DccUiHudRecipe Recipe)=>Recipe.Elements.Where(static Element=>Element.Kind==DccUiElementDef.Gauge).Min(static Element=>Element.Height);
    private static float PaddingOf(DccUiElementDef Element)=>MathF.Min(20f,MathF.Min(Element.Width,Element.Height)*0.15f);
    private static JsonObject ElementRule(DccUiHudRecipe Recipe,DccUiElementDef Element){
        var Rule=new JsonObject{["place"]=Element.Place,["x"]=Element.X,["y"]=Element.Y,["width"]=Element.Width,["height"]=Element.Height};
        if(Element.Kind==DccUiElementDef.Image){return Rule;}
        Rule["padding"]=PaddingOf(Element);
        if(Element.FillHex!=DccUiElementDef.NoFill){
            Rule["fill"]=FillOf(Recipe,Element);
            Rule["line"]=new JsonObject{["color"]=Recipe.AccentHex,["width"]=2};
        }
        if(Element.Kind==DccUiElementDef.Words){return Rule;}
        Rule["size"]=Element.TextSize;
        Rule["color"]=Element.TextHex;
        // 棒の長さを書かなければ余りを埋めるが、200 より短くはならない。小さい部品では、枠から出ない長さを書く。
        if(Element.Kind==DccUiElementDef.Gauge&&Element.Width<400f){Rule["bar"]=new JsonObject{["width"]=MathF.Round(Element.Width*0.45f)};}
        if(Element.Kind==DccUiElementDef.Item){
            Rule["parts"]=new JsonArray("label");
            if(Element.Centered){
                Rule["parts"]=new JsonArray("help","label","value");
                Rule["help"]=new JsonObject{["size"]=1,["grow"]=1};
                Rule["value"]=new JsonObject{["size"]=1,["grow"]=1,["opacity"]=0};
            }
        }
        return Rule;
    }
    internal static string FillOf(DccUiHudRecipe Recipe,DccUiElementDef Element){
        if(Element.FillHex.Length>0){return Element.FillHex;}
        if(Element.Kind==DccUiElementDef.Item){return Recipe.AccentHex;}
        return Recipe.PanelHex;
    }
    private static void AddWordRules(JsonObject Rules,DccUiElementDef Element){
        var Rule=new JsonObject{["size"]=Element.TextSize,["color"]=Element.TextHex};
        if(Element.Centered){Rules[$"group#{Element.Name} 中"]=new JsonObject{["layout"]="column",["align"]="center",["grow"]=1};}
        else{Rule["width"]=Element.Width-PaddingOf(Element)*2f;}
        Rules["text#"+Element.Name]=Rule;
    }
    private static void AddMotion(JsonObject Rules,JsonObject Clips,DccUiElementDef Element){
        JsonObject Closed;
        switch(Element.Motion){
            case DccUiMotionKind.None:return;
            case DccUiMotionKind.SlideIn:Closed=new(){["opacity"]=0,["shift"]=new JsonArray(-80,0),["motion"]=new JsonObject{["time"]=0.2,["ease"]="out"}};break;
            case DccUiMotionKind.PopScale:Closed=new(){["opacity"]=0,["scale"]=0.8,["motion"]=new JsonObject{["time"]=0.15,["ease"]="out"}};break;
            case DccUiMotionKind.FadePulse:Closed=new(){["opacity"]=0,["motion"]=new JsonObject{["time"]=0.5,["ease"]="smooth"}};break;
            default:
                var When="opened";
                if(Element.Kind==DccUiElementDef.Gauge){When="changed";}
                Clips["揺れ "+Element.Name]=new JsonObject{
                    ["on"]=FrameKey(Element)+":"+When,["length"]=0.3,
                    ["tracks"]=new JsonArray(new JsonObject{["property"]="shift",["keys"]=new JsonArray(
                        Key(0,0),Key(0.05,-14),Key(0.12,12),Key(0.2,-6),Key(0.3,0))})
                };
                return;
        }
        Rules[FrameKey(Element)+":closed"]=Closed;
        static JsonArray Key(double Time,int Shift)=>new(Time,new JsonArray(Shift,0));
    }
}
