using System.Text.Json;

namespace AIGameEngine.Authoring.Dcc;

public enum DccUiPreset{
    TitleScreen,
    ActionHud,
    DialogueWindow,
    InventoryMenu
}

public enum DccUiMotionKind{
    SlideIn,
    PopScale,
    HitShake,
    FadePulse
}

public sealed class DccUiElementDef{
    public required string Name{get;set;}
    public string Kind{get;set;}="item";
    public string Text{get;set;}="";
    public float AnchorX{get;set;}=0.5f;
    public float AnchorY{get;set;}=0.5f;
    public float WidthRatio{get;set;}=0.35f;
    public float HeightRatio{get;set;}=0.10f;
    public string ActionEvent{get;set;}="";
    public DccUiMotionKind Motion{get;set;}=DccUiMotionKind.SlideIn;
}

/// <summary>
/// #1 ゲーム内 UI / HUD＆UI モーションの非破壊レシピ。
/// AIGameEngine 本体の .cgeui (cge-ui/1) および .cgeuitheme (cge-ui-theme/2) を直接出力する。
/// </summary>
public sealed class DccUiHudRecipe{
    public required string Name{get;set;}
    public DccUiPreset Preset{get;set;}=DccUiPreset.TitleScreen;
    public string AccentHex{get;set;}="#8C5CFF";
    public string BackgroundHex{get;set;}="#12101A";
    public string FontPath{get;set;}="Assets/Fonts/NotoSansJP.cgefont";
    public float ClickSoundPitchHz{get;set;}=660f;
    public float CancelSoundPitchHz{get;set;}=330f;
    public List<DccUiElementDef> Elements{get;set;}=[];

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccUiHudRecipe);

    public static DccUiHudRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccUiHudRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException("UI/HUD recipe JSON is invalid.");
        }
        return Recipe;
    }

    public static DccUiHudRecipe CreatePreset(DccUiPreset Preset,string? CustomName=null)=>Preset switch{
        DccUiPreset.ActionHud=>new DccUiHudRecipe{
            Name=CustomName??"ActionHud",
            Preset=Preset,
            AccentHex="#46D696",
            Elements=[
                new(){Name="HpBar",Kind="text",Text="HP 100 / 100",AnchorX=0.22f,AnchorY=0.12f,WidthRatio=0.30f,HeightRatio=0.08f,Motion=DccUiMotionKind.HitShake},
                new(){Name="MpBar",Kind="text",Text="MP 60 / 60",AnchorX=0.22f,AnchorY=0.22f,WidthRatio=0.26f,HeightRatio=0.07f,Motion=DccUiMotionKind.FadePulse},
                new(){Name="SkillSlot",Kind="item",Text="必殺技 [Q]",AnchorX=0.82f,AnchorY=0.86f,WidthRatio=0.22f,HeightRatio=0.09f,ActionEvent="CastSpecial",Motion=DccUiMotionKind.PopScale}
            ]
        },
        DccUiPreset.DialogueWindow=>new DccUiHudRecipe{
            Name=CustomName??"DialogueWindow",
            Preset=Preset,
            AccentHex="#9A6CFF",
            Elements=[
                new(){Name="SpeakerName",Kind="text",Text="賢者",AnchorX=0.22f,AnchorY=0.68f,WidthRatio=0.22f,HeightRatio=0.08f,Motion=DccUiMotionKind.SlideIn},
                new(){Name="MessageBody",Kind="text",Text="古代の門が開く刻が近づいている。",AnchorX=0.50f,AnchorY=0.80f,WidthRatio=0.78f,HeightRatio=0.16f,Motion=DccUiMotionKind.FadePulse},
                new(){Name="NextButton",Kind="item",Text="次へ ▶",AnchorX=0.82f,AnchorY=0.88f,WidthRatio=0.16f,HeightRatio=0.08f,ActionEvent="AdvanceDialogue",Motion=DccUiMotionKind.PopScale}
            ]
        },
        DccUiPreset.InventoryMenu=>new DccUiHudRecipe{
            Name=CustomName??"InventoryMenu",
            Preset=Preset,
            AccentHex="#E8B85C",
            Elements=[
                new(){Name="Header",Kind="text",Text="もちもの",AnchorX=0.50f,AnchorY=0.14f,WidthRatio=0.40f,HeightRatio=0.09f,Motion=DccUiMotionKind.SlideIn},
                new(){Name="ItemPotion",Kind="item",Text="回復薬 ×3",AnchorX=0.35f,AnchorY=0.40f,WidthRatio=0.34f,HeightRatio=0.10f,ActionEvent="UsePotion",Motion=DccUiMotionKind.PopScale},
                new(){Name="ItemSword",Kind="item",Text="光の剣（装備中）",AnchorX=0.35f,AnchorY=0.54f,WidthRatio=0.34f,HeightRatio=0.10f,ActionEvent="EquipSword",Motion=DccUiMotionKind.PopScale},
                new(){Name="CloseMenu",Kind="item",Text="閉じる",AnchorX=0.50f,AnchorY=0.82f,WidthRatio=0.28f,HeightRatio=0.10f,ActionEvent="CloseInventory",Motion=DccUiMotionKind.SlideIn}
            ]
        },
        _=>new DccUiHudRecipe{
            Name=CustomName??"TitleScreen",
            Preset=DccUiPreset.TitleScreen,
            AccentHex="#8C5CFF",
            Elements=[
                new(){Name="GameLogo",Kind="text",Text="AIGameEngine Adventure",AnchorX=0.50f,AnchorY=0.26f,WidthRatio=0.64f,HeightRatio=0.14f,Motion=DccUiMotionKind.FadePulse},
                new(){Name="StartGame",Kind="item",Text="はじめから",AnchorX=0.50f,AnchorY=0.56f,WidthRatio=0.34f,HeightRatio=0.10f,ActionEvent="StartNewGame",Motion=DccUiMotionKind.PopScale},
                new(){Name="ContinueGame",Kind="item",Text="つづきから",AnchorX=0.50f,AnchorY=0.70f,WidthRatio=0.34f,HeightRatio=0.10f,ActionEvent="ContinueGame",Motion=DccUiMotionKind.SlideIn},
                new(){Name="Settings",Kind="item",Text="せってい",AnchorX=0.50f,AnchorY=0.84f,WidthRatio=0.34f,HeightRatio=0.10f,ActionEvent="OpenSettings",Motion=DccUiMotionKind.SlideIn}
            ]
        }
    };
}

public sealed record DccUiSafeAreaReport(bool Passed,bool IsPortrait,IReadOnlyList<string> Issues);

public sealed record DccUiAudioResult(float[] ConfirmPcm,float[] CancelPcm,int SampleRate,DccAiEarReport ConfirmEar,DccAiEarReport CancelEar);

public static class DccUiHudEngine{
    private static readonly JsonSerializerOptions PrettyOptions=new(){WriteIndented=true};

    /// <summary>AIGameEngine 本体の Runtime.Ui が直接読める cge-ui/1 形式を出力する。</summary>
    public static string ExportCgeUiJson(DccUiHudRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Children=new List<object>(Recipe.Elements.Count);
        foreach(var Elem in Recipe.Elements){
            if(Elem.Kind=="item"&&!string.IsNullOrWhiteSpace(Elem.ActionEvent)){
                Children.Add(new{
                    kind="item",
                    name=Elem.Name,
                    text=Elem.Text,
                    action=new{@event=Elem.ActionEvent}
                });
            }else{
                Children.Add(new{
                    kind=Elem.Kind=="item"?"item":"text",
                    name=Elem.Name,
                    text=Elem.Text
                });
            }
        }
        return JsonSerializer.Serialize(new{
            schema="cge-ui/1",
            kind="screen",
            name=Recipe.Name,
            children=Children
        },PrettyOptions)+"\n";
    }

    /// <summary>AIGameEngine 本体の Runtime.Ui が直接読める cge-ui-theme/2 形式を出力する。</summary>
    public static string ExportCgeUiThemeJson(DccUiHudRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Font=string.IsNullOrWhiteSpace(Recipe.FontPath)?"Assets/Fonts/NotoSansJP.cgefont":Recipe.FontPath;
        return JsonSerializer.Serialize(new{
            schema="cge-ui-theme/2",
            rules=new{
                menu=new{layout="column",submenu="beside"},
                item=new{font=Font},
                toggle=new{font=Font},
                text=new{font=Font}
            }
        },PrettyOptions)+"\n";
    }

    public static DccUiSafeAreaReport AuditSafeArea(DccUiHudRecipe Recipe,bool IsPortrait){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Issues=new List<string>();
        var MarginX=IsPortrait?0.05f:0.04f;
        var MarginY=IsPortrait?0.06f:0.04f;
        foreach(var E in Recipe.Elements){
            var Left=E.AnchorX-E.WidthRatio*0.5f;
            var Right=E.AnchorX+E.WidthRatio*0.5f;
            var Top=E.AnchorY-E.HeightRatio*0.5f;
            var Bottom=E.AnchorY+E.HeightRatio*0.5f;
            if(Left<MarginX||Right>1f-MarginX||Top<MarginY||Bottom>1f-MarginY){
                Issues.Add($"{E.Name} がセーフエリア外にはみ出しています。");
            }
            if(E.Kind=="item"&&E.HeightRatio<0.06f){
                Issues.Add($"{E.Name} のタップ高さが小さすぎます ({E.HeightRatio:0.00})。");
            }
        }
        return new DccUiSafeAreaReport(Issues.Count==0,IsPortrait,Issues);
    }

    public static DccUiAudioResult SynthesizeUiSounds(DccUiHudRecipe Recipe,int SampleRate=DccAudioSynthEngine.DefaultSampleRate){
        ArgumentNullException.ThrowIfNull(Recipe);
        var ConfirmPatch=new DccAudioPatch(DccWaveKind.Triangle,Math.Clamp(Recipe.ClickSoundPitchHz,220f,1800f),0.004f,0.04f,0.35f,0.07f,3600f,Loop:false,Seed:701u);
        var CancelPatch=new DccAudioPatch(DccWaveKind.Sine,Math.Clamp(Recipe.CancelSoundPitchHz,120f,900f),0.005f,0.05f,0.30f,0.08f,1800f,Loop:false,Seed:709u);
        var Confirm=DccAudioSynthEngine.Render(ConfirmPatch,0.16f,SampleRate);
        var Cancel=DccAudioSynthEngine.Render(CancelPatch,0.18f,SampleRate);
        return new DccUiAudioResult(
            Confirm,
            Cancel,
            SampleRate,
            DccAiEarInspector.Inspect(Confirm,SampleRate,ExpectLoop:false),
            DccAiEarInspector.Inspect(Cancel,SampleRate,ExpectLoop:false));
    }
}
