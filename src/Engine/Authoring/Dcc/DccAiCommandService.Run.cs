using System.Globalization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <param name="AssetPath">作った物の、ゲームのフォルダーからの場所。</param>
/// <param name="Summary">利用者に出す文。</param>
public sealed record DccAiRunResult(string AssetPath,string Summary);

/// <summary>文の指示を、作成の処理につなぐ。画面がなくても同じ結果になる。</summary>
public static partial class DccAiCommandService{
    /// <summary>文の指示から、道具への指示を読み取る。普通の依頼なら空。</summary>
    public static IReadOnlyList<DccAiParsedCommand> TryParseNaturalCommands(string Prompt)=>DccAiRequestParser.Parse(Prompt);

    public static DccAiParsedCommand? TryParseNaturalCommand(string Prompt)=>TryParseNaturalCommands(Prompt).FirstOrDefault();

    /// <summary>文の指示で使える機能の一覧。</summary>
    public static string DescribeCommands()=>string.Join("\n",DccAiFeature.All.Select(static Feature=>Feature.Help()))
        +T("\n/dcc undo、/dcc redo、/dcc undo-ai：道具の履歴を戻す、やり直す、AI の変更を取り消す","\n/dcc undo, /dcc redo, /dcc undo-ai: undo or redo the tool history, or undo AI changes","\n/dcc undo, /dcc redo, /dcc undo-ai: deshacer o rehacer el historial de herramientas, o deshacer cambios de la IA","\n/dcc undo、/dcc redo、/dcc undo-ai：撤销、重做工具历史，取消 AI 的更改","\n/dcc undo, /dcc redo, /dcc undo-ai: 도구 기록 되돌리기, 다시 실행, AI 변경 취소")
        +T("\n書き方: /dcc 機能 名前 種類 指定=値。シーンに置くかは place=yes か place=no で選べます。","\nFormat: /dcc feature name kind option=value. Choose whether to place it in the scene with place=yes or place=no.","\nFormato: /dcc función nombre tipo opción=valor. Elige si colocarlo en la escena con place=yes o place=no.","\n写法: /dcc 功能 名称 种类 指定=值。用 place=yes 或 place=no 选择是否放入场景。","\n작성법: /dcc 기능 이름 종류 지정=값. 씬에 배치할지는 place=yes 또는 place=no로 고릅니다.");

    /// <summary>履歴や画面に出す、機能の名前。</summary>
    public static string LabelOf(DccAiCommandKind Kind)=>DccAiFeature.All.FirstOrDefault(Feature=>Feature.Kind==Kind)?.Label??Kind.ToString();

    /// <summary>作る指示を 1 つ実行する。</summary>
    /// <returns>調べるだけの機能など、ここで扱わない指示なら null。</returns>
    public static DccAiRunResult? RunCreate(GameWorkspace Workspace,string GameName,DccAiParsedCommand Command,DccOpenScenePlacer? OpenScene=null){
        ArgumentNullException.ThrowIfNull(Command);
        if(Command.Problem.Length>0){throw new InvalidOperationException(Command.Problem);}
        var (Name,Variant,Place)=(Command.AssetName,Command.Variant,Command.PlaceInScene);
        switch(Command.Kind){
            case DccAiCommandKind.Geometry:{
                var Made=GenerateGeometry(Workspace,GameName,Name,Variant,Number(Command,"scale",1f,0.25f,4f),Number(Command,"blend",0.22f,0.02f,0.6f),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.Material:{
                var (Tag,Hex,Roughness,Metallic)=MaterialOf(Variant);
                var Color=DccColor.ToLinear(DccColor.Parse(Command.ColorHex??Hex));
                var Made=GenerateMaterial(Workspace,GameName,Name,Color.X,Color.Y,Color.Z,Number(Command,"roughness",Roughness,0f,1f),Number(Command,"metallic",Metallic,0f,1f),
                    Tag,Tag,Whole(Command,"toon",0,0,3),AddWeatheringLayer:Metallic<0.5f);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.ShaderGraph:{
                var Made=GenerateShaderGraph(Workspace,GameName,Name,Variant);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.PostProcess:{
                var Made=GeneratePostProcess(Workspace,GameName,Name,Variant,Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.Localization:{
                var Made=GenerateLocalization(Workspace,GameName,Name,AutoFixOverflow:Variant=="autofix",PlaceInScene:Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.SeamlessTexture:{
                var Made=GenerateSeamlessTexture(Workspace,GameName,Name,Variant,Whole(Command,"size",64,16,1024));
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.Sprite:{
                var Made=GenerateSprite(Workspace,GameName,Name,Variant,Command.ColorHex??SpriteColor(Variant),Whole(Command,"size",16,8,64),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.Music:{
                var Made=GenerateMusic(Workspace,GameName,Name,Whole(Command,"bpm",120,40,220),Variant,Number(Command,"seconds",16f,1f,180f),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.AdaptiveAudio:{
                var Made=GenerateAdaptiveAudio(Workspace,GameName,Name,Variant,Text(Command,"reverb","cave"),Whole(Command,"bpm",124,40,220),Text(Command,"source",""),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.Vfx:{
                float? Intensity=null;
                if(Command.Options?.ContainsKey("intensity")==true){Intensity=Number(Command,"intensity",1f,0.2f,8f);}
                var Made=GenerateVfx(Workspace,GameName,Name,Variant,Command.ColorHex,Intensity,Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.WorldTerrain:{
                var Made=GenerateWorldTerrain(Workspace,GameName,Name,Whole(Command,"grid",20,8,64),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.DungeonLayout:{
                var Made=GenerateDungeonLayout(Workspace,GameName,Name,Variant,Whole(Command,"rooms",4,2,8),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.DialogueCutscene:{
                var Made=GenerateDialogueCutscene(Workspace,GameName,Name,Variant,Text(Command,"lines",""),Place,OpenScene:OpenScene);
                return new(Made.SequenceRelativePath,Made.Summary);
            }
            case DccAiCommandKind.CinematicCamera:{
                var Made=GenerateCinematicCamera(Workspace,GameName,Name,Variant,Text(Command,"subject",""),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.TimelineExport:{
                var Seconds=0f;
                if(Command.Options?.ContainsKey("seconds")==true){Seconds=Number(Command,"seconds",1f,0.1f,3600f);}
                var Made=ExportTimelineSequence(Workspace,GameName,Name,(int)MathF.Round(Seconds*60f),Place,OpenScene:OpenScene);
                return new(Made.SequenceRelativePath,Made.Summary);
            }
            case DccAiCommandKind.CharacterRig:{
                var Made=GenerateCharacterRig(Workspace,GameName,Name,Text(Command,"model",""),Number(Command,"height",0f,0f,100f),PlaceInScene:Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.LocomotionGraph:{
                var Made=GenerateLocomotionGraph(Workspace,GameName,Name,Variant,Text(Command,"model",""),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.CharacterLook:{
                var Made=GenerateCharacterLook(Workspace,GameName,Name,Variant,Text(Command,"model",""),Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.GameFeel:{
                var Made=GenerateGameFeel(Workspace,GameName,Name,Variant);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.LookdevPreset:{
                var Made=GenerateLookdevPreset(Workspace,GameName,Name,Variant,Place,OpenScene:OpenScene);
                return new(Made.RelativePath,Made.Summary);
            }
            case DccAiCommandKind.UiHud:{
                var Made=GenerateUiHud(Workspace,GameName,Name,Variant,Place,OpenScene:OpenScene);
                return new(Made.UiRelativePath,Made.Summary);
            }
            default:return null;
        }
    }

    /// <summary>色を言われなかったときの、材質ごとの色とざらつきと金属らしさ。</summary>
    private static (string Tag,string Hex,float Roughness,float Metallic) MaterialOf(string Variant)=>Variant switch{
        "Metal"=>("Metal","#B8BCC4",0.28f,0.9f),
        "Gold"=>("Metal","#E8B84A",0.25f,1f),
        "Wood"=>("Wood","#8C6239",0.7f,0f),
        "Grass"=>("Grass","#4C8A3F",0.9f,0f),
        "Sand"=>("Sand","#CDB380",0.92f,0f),
        "Dirt"=>("Dirt","#6B4F38",0.95f,0f),
        _=>("Stone","#8C8A84",0.78f,0f)
    };

    private static string SpriteColor(string Motif)=>Motif switch{
        "heart"=>"#E0485A",
        "sword"=>"#B8C4D4",
        "shield"=>"#4A78C8",
        "potion"=>"#E05A6E",
        _=>"#9A6CFF"
    };

    private static string Text(DccAiParsedCommand Command,string Key,string Fallback)=>Command.Options?.GetValueOrDefault(Key)??Fallback;

    private static float Number(DccAiParsedCommand Command,string Key,float Fallback,float Minimum,float Maximum){
        if(Command.Options?.GetValueOrDefault(Key) is not {} Written){return Fallback;}
        if(!float.TryParse(Written,NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)||!(Value>=Minimum&&Value<=Maximum)){
            var (Least,Most)=(Minimum.ToString(CultureInfo.InvariantCulture),Maximum.ToString(CultureInfo.InvariantCulture));
            throw new InvalidOperationException(T($"{LabelOf(Command.Kind)}の {Key} は {Least} から {Most} までの数にしてください。指定された値: {Written}",$"{Key} of {LabelOf(Command.Kind)} must be a number from {Least} to {Most}. Given: {Written}",$"{Key} de {LabelOf(Command.Kind)} debe ser un número de {Least} a {Most}. Valor indicado: {Written}",$"{LabelOf(Command.Kind)}的 {Key} 请设为 {Least} 到 {Most} 的数。指定的值: {Written}",$"{LabelOf(Command.Kind)}의 {Key}은(는) {Least}에서 {Most}까지의 수로 하세요. 지정한 값: {Written}"));
        }
        return Value;
    }

    private static int Whole(DccAiParsedCommand Command,string Key,int Fallback,int Minimum,int Maximum){
        var Value=Number(Command,Key,Fallback,Minimum,Maximum);
        if(Value!=MathF.Truncate(Value)){throw new InvalidOperationException(T($"{LabelOf(Command.Kind)}の {Key} は整数にしてください。指定された値: {Value.ToString(CultureInfo.InvariantCulture)}",$"{Key} of {LabelOf(Command.Kind)} must be an integer. Given: {Value.ToString(CultureInfo.InvariantCulture)}",$"{Key} de {LabelOf(Command.Kind)} debe ser un entero. Valor indicado: {Value.ToString(CultureInfo.InvariantCulture)}",$"{LabelOf(Command.Kind)}的 {Key} 请设为整数。指定的值: {Value.ToString(CultureInfo.InvariantCulture)}",$"{LabelOf(Command.Kind)}의 {Key}은(는) 정수로 하세요. 지정한 값: {Value.ToString(CultureInfo.InvariantCulture)}"));}
        return (int)Value;
    }
}
