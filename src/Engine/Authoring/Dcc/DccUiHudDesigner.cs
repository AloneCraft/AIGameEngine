using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccUiPreset{
    TitleScreen,
    ActionHud,
    DialogueWindow,
    InventoryMenu
}

public enum DccUiMotionKind{
    None,
    /// <summary>横から滑って出る。</summary>
    SlideIn,
    /// <summary>少し小さい所から、ふくらんで出る。</summary>
    PopScale,
    /// <summary>値が減ったときに揺れる。値の無い部品では、出たときに揺れる。</summary>
    HitShake,
    /// <summary>ゆっくり濃くなる。</summary>
    FadePulse
}

/// <summary>
/// 画面の部品 1 つ。場所は「画面のどこを基準にするか」と、そこからのずれで持つ。長さは、短い辺を 1080 とした画面での値で、見た目ファイルと同じ。
/// </summary>
public sealed class DccUiElementDef{
    public const string Words="text",Item="item",Gauge="gauge",Image="image";
    public static readonly string[] Kinds=[Words,Item,Gauge,Image];
    public static readonly string[] Places=["top-left","top","top-right","left","center","right","bottom-left","bottom","bottom-right"];
    /// <summary>色の代わりに書くと、塗らない。</summary>
    public const string NoFill="none";

    public required string Name{get;set;}
    public string Kind{get;set;}=Item;
    public string Text{get;set;}="";
    /// <summary>言葉の表から引く文の名前。空なら <see cref="Text"/> をそのまま出す。</summary>
    public string TextKey{get;set;}="";
    public string Place{get;set;}="center";
    public float X{get;set;}
    public float Y{get;set;}
    public float Width{get;set;}=560f;
    public float Height{get;set;}=96f;
    /// <summary>面の色。空なら種類ごとの色。</summary>
    public string FillHex{get;set;}="";
    public string TextHex{get;set;}="#F5F4FC";
    public float TextSize{get;set;}=36f;
    /// <summary>字を中央にそろえる。中央にそろえた字は折り返さない。</summary>
    public bool Centered{get;set;}=true;
    /// <summary>押したときの合図。C# のイベントの名前になる。</summary>
    public string ActionEvent{get;set;}="";
    /// <summary>押すと、この画面を閉じる。</summary>
    public bool ClosesScreen{get;set;}
    /// <summary>目盛りの今の値と上限。数か、ゲームの部品の <c>{型.項目}</c>。</summary>
    public string Value{get;set;}="100";
    public string Maximum{get;set;}="100";
    /// <summary>絵のファイル（<c>Assets/….png</c>）。</summary>
    public string Source{get;set;}="";
    public DccUiMotionKind Motion{get;set;}=DccUiMotionKind.SlideIn;
}

/// <summary>画面 1 枚の編集データ。ゲームが読む <c>.cgeui</c>、<c>.cgeuitheme</c>、C# は、ここから書き出す。</summary>
public sealed class DccUiHudRecipe{
    public const string Folder="Assets/Ui",Suffix=".ui.json";

    public required string Name{get;set;}
    public DccUiPreset Preset{get;set;}=DccUiPreset.TitleScreen;
    public string AccentHex{get;set;}="#8C5CFF";
    public string PanelHex{get;set;}="#221E30E0";
    /// <summary>目盛りが残り少ないときの色。</summary>
    public string LowHex{get;set;}="#E5484D";
    /// <summary>画面全体に敷く色。空なら敷かない。</summary>
    public string BackgroundHex{get;set;}="";
    /// <summary>字体。空なら、字が全部そろっている物をゲームの中から選び、無ければ入れる。</summary>
    public string FontPath{get;set;}="";
    /// <summary>言葉の表（<c>Assets/Text/….json</c>）。</summary>
    public string TextTable{get;set;}="";
    public float ClickSoundPitchHz{get;set;}=660f;
    public float CancelSoundPitchHz{get;set;}=330f;
    public bool OpensAtStart{get;set;}=true;
    /// <summary>この合図を受けると開く。ほかの画面の、押した合図の名前を書く。</summary>
    public string OpenEvent{get;set;}="";
    /// <summary>「戻る」のボタンで閉じる。</summary>
    public bool CancelCloses{get;set;}
    /// <summary>開いている間、ゲームを止める。</summary>
    public bool PausesGame{get;set;}
    /// <summary>重ねる順。大きいほど手前。</summary>
    public int Layer{get;set;}=100;
    public List<DccUiElementDef> Elements{get;set;}=[];
    /// <summary>最後に書き出した画面と見た目の印。道具の外で直されたかを見分ける。</summary>
    public string WrittenMark{get;set;}="";

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccUiHudRecipe);

    public static DccUiHudRecipe ReadJson(string Json){
        var Recipe=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccUiHudRecipe);
        if(Recipe is null||string.IsNullOrWhiteSpace(Recipe.Name)){
            throw new InvalidDataException(T("画面の編集データに名前がありません。","The screen edit data has no name.","Los datos de edición de la pantalla no tienen nombre.","画面编辑数据没有名称。","화면 편집 데이터에 이름이 없습니다."));
        }
        return Recipe;
    }

    /// <summary>見本は短い辺を 1080 とした画面で作ってある。ドット絵の画面のゲームでは、その点の数に合わせて縮める。</summary>
    internal DccUiHudRecipe FitTo(System.Numerics.Vector2 Canvas){
        var Share=MathF.Min(Canvas.X/1080f,Canvas.Y/1080f);
        if(Share>=1f){return this;}
        foreach(var Element in this.Elements){
            Element.X=MathF.Round(Element.X*Share);
            Element.Y=MathF.Round(Element.Y*Share);
            Element.Width=MathF.Round(Element.Width*Share);
            Element.TextSize=MathF.Max(8f,MathF.Round(Element.TextSize*Share));
            Element.Height=MathF.Max(MathF.Round(Element.Height*Share),Element.TextSize*2.2f);
        }
        return this;
    }

    /// <summary>見本の名前を読む。知らない名前は断る。</summary>
    public static DccUiPreset ParsePreset(string Preset)=>(Preset??"").Trim().ToLowerInvariant() switch{
        "title" or "titlescreen" or "title_screen" or "タイトル" or "título" or "标题" or "타이틀"=>DccUiPreset.TitleScreen,
        "action_hud" or "actionhud" or "hud"=>DccUiPreset.ActionHud,
        "dialogue" or "dialoguewindow" or "dialogue_window" or "会話" or "diálogo" or "对话" or "대화"=>DccUiPreset.DialogueWindow,
        "inventory" or "inventorymenu" or "inventory_menu" or "インベントリ" or "inventario" or "物品栏" or "背包" or "인벤토리"=>DccUiPreset.InventoryMenu,
        _=>throw new InvalidOperationException(T($"画面の見本「{Preset}」はありません。title、action_hud、dialogue、inventory のどれかを指定してください。",$"There is no screen sample “{Preset}”. Specify title, action_hud, dialogue or inventory.",$"No existe la muestra de pantalla «{Preset}». Indique title, action_hud, dialogue o inventory.",$"没有画面样本“{Preset}”。请指定 title、action_hud、dialogue 或 inventory。",$"화면 견본 ‘{Preset}’이(가) 없습니다. title, action_hud, dialogue, inventory 중 하나를 지정하세요."))
    };

    public static DccUiHudRecipe CreatePreset(DccUiPreset Preset,string? CustomName=null)=>Preset switch{
        DccUiPreset.ActionHud=>new DccUiHudRecipe{
            Name=CustomName??"ActionHud",Preset=Preset,AccentHex="#1F7A52",
            Elements=[
                new(){Name="HpBar",Kind="gauge",Text="HP",Place="top-left",X=80,Y=90,Width=560,Height=72,TextSize=32,Motion=DccUiMotionKind.HitShake},
                new(){Name="MpBar",Kind="gauge",Text="MP",Place="top-left",X=80,Y=176,Width=480,Height=64,TextSize=28,Value="60",Maximum="60",Motion=DccUiMotionKind.FadePulse},
                new(){Name="SkillSlot",Text=T("必殺技","Special","Especial","必杀技","필살기"),Place="bottom-right",X=-80,Y=-120,Width=340,Height=96,ActionEvent="CastSpecial",Motion=DccUiMotionKind.PopScale}
            ]
        },
        DccUiPreset.DialogueWindow=>new DccUiHudRecipe{
            Name=CustomName??"DialogueWindow",Preset=Preset,AccentHex="#9A6CFF",
            Elements=[
                new(){Name="SpeakerName",Kind="text",Text=T("賢者","Sage","Sabio","贤者","현자"),Place="bottom",X=-300,Y=-370,Width=320,Height=72},
                new(){Name="MessageBody",Kind="text",Text=T("古代の門が開く刻が近づいている。","The hour of the ancient gate draws near.","Se acerca la hora en que se abrirá la puerta antigua.","古代之门开启的时刻临近了。","고대의 문이 열릴 때가 다가오고 있다."),Place="bottom",Y=-150,Width=920,Height=210,Centered=false,Motion=DccUiMotionKind.FadePulse},
                new(){Name="NextButton",Text=T("次へ","Next","Siguiente","下一步","다음"),Place="bottom",X=340,Y=-120,Width=220,Height=72,TextSize=32,ActionEvent="AdvanceDialogue",Motion=DccUiMotionKind.PopScale}
            ]
        },
        DccUiPreset.InventoryMenu=>new DccUiHudRecipe{
            Name=CustomName??"InventoryMenu",Preset=Preset,AccentHex="#8A5F14",BackgroundHex="#0E0C16CC",CancelCloses=true,PausesGame=true,
            Elements=[
                new(){Name="Header",Kind="text",Text=T("もちもの","Items","Objetos","物品","소지품"),Y=-360,Width=560,Height=96,TextSize=44},
                new(){Name="ItemPotion",Text=T("回復薬 3個","Potion x3","Poción x3","回复药 3个","회복약 3개"),Y=-160,Width=640,ActionEvent="UsePotion",Motion=DccUiMotionKind.PopScale},
                new(){Name="ItemSword",Text=T("光の剣（装備中）","Sword of light (equipped)","Espada de luz (equipada)","光之剑（装备中）","빛의 검(장비 중)"),Y=-40,Width=640,ActionEvent="EquipSword",Motion=DccUiMotionKind.PopScale},
                new(){Name="CloseMenu",Text=T("閉じる","Close","Cerrar","关闭","닫기"),Y=300,Width=420,ActionEvent="CloseInventory",ClosesScreen=true}
            ]
        },
        _=>new DccUiHudRecipe{
            Name=CustomName??"TitleScreen",Preset=DccUiPreset.TitleScreen,AccentHex="#8C5CFF",BackgroundHex="#0E0C16B0",
            Elements=[
                new(){Name="GameLogo",Kind="text",Text=T("ゲームの題名","Game title","Título del juego","游戏标题","게임 제목"),Y=-260,Width=920,Height=170,TextSize=88,FillHex=DccUiElementDef.NoFill,Motion=DccUiMotionKind.FadePulse},
                new(){Name="StartGame",Text=T("はじめから","New game","Nueva partida","新游戏","처음부터"),Y=60,ActionEvent="StartNewGame",ClosesScreen=true,Motion=DccUiMotionKind.PopScale},
                new(){Name="ContinueGame",Text=T("つづきから","Continue","Continuar","继续","이어하기"),Y=180,ActionEvent="ContinueGame"},
                new(){Name="Settings",Text=T("せってい","Settings","Ajustes","设置","설정"),Y=300,ActionEvent="OpenSettings"}
            ]
        }
    };
}

public sealed record DccUiAudioResult(float[] ConfirmPcm,float[] CancelPcm,int SampleRate,DccAiEarReport ConfirmEar,DccAiEarReport CancelEar);

public static partial class DccUiHudEngine{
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
