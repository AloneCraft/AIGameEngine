using System.Globalization;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring;

/// <summary>道具がシーンや素材に付ける名前。作るときは表示言語の名前にする。<c>{0}</c> には番号や作った物の名前が入る。</summary>
internal sealed record ToolName(string Japanese,string English,string Spanish,string Chinese,string Korean){
    public string Text=>T(this.Japanese,this.English,this.Spanish,this.Chinese,this.Korean);
    public string With(object Value)=>string.Format(CultureInfo.InvariantCulture,this.Text,Value);

    /// <summary>どれかの言語の名前に当たれば、<c>{0}</c> の中身を返す。当たらなければ null。</summary>
    public string? Match(string Name){
        foreach(var Form in (ReadOnlySpan<string>)[this.Japanese,this.English,this.Spanish,this.Chinese,this.Korean]){
            var At=Form.IndexOf("{0}",StringComparison.Ordinal);
            if(At<0){
                if(Name==Form){return "";}
                continue;
            }
            var Before=Form.AsSpan(0,At);
            var After=Form.AsSpan(At+3);
            if(Name.Length>Before.Length+After.Length&&Name.AsSpan().StartsWith(Before,StringComparison.Ordinal)&&Name.AsSpan().EndsWith(After,StringComparison.Ordinal)){
                return Name[Before.Length..^After.Length];
            }
        }
        return null;
    }
}

/// <summary>同じ名前で探して書き換える物の一覧。表示言語を替えて作り直しても増えないよう、5 言語のどの名前も同じ物とみなす。</summary>
internal static class ToolNames{
    public static readonly ToolName FocusAuto=new("ピント（自動）","Focus (auto)","Enfoque (auto)","对焦（自动）","초점(자동)");
    public static readonly ToolName Doors=new("扉（自動）","Doors (auto)","Puertas (auto)","门（自动）","문(자동)");
    public static readonly ToolName Torches=new("松明（自動）","Torches (auto)","Antorchas (auto)","火把（自动）","횃불(자동)");
    public static readonly ToolName Door=new("扉 {0}","Door {0}","Puerta {0}","门 {0}","문 {0}");
    public static readonly ToolName Torch=new("松明 {0}","Torch {0}","Antorcha {0}","火把 {0}","횃불 {0}");
    public static readonly ToolName Scatter=new("散布物（自動）","Scatter (auto)","Elementos dispersos (auto)","散布物（自动）","배치물(자동)");
    public static readonly ToolName Water=new("水面（自動）","Water (auto)","Agua (auto)","水面（自动）","수면(자동)");
    public static readonly ToolName Music=new("曲 {0}","Music {0}","Música {0}","乐曲 {0}","곡 {0}");
    public static readonly ToolName Reverb=new("響き {0}","Reverb {0}","Reverberación {0}","混响 {0}","잔향 {0}");
    public static readonly ToolName BaseLayer=new("基本の音","Base","Base","基本音轨","기본 음");
    public static readonly ToolName CombatLayer=new("戦闘の音","Combat","Combate","战斗音轨","전투 음");
    public static readonly ToolName DangerLayer=new("ピンチの音","Danger","Peligro","危机音轨","위기 음");
    public static readonly ToolName Boss=new("ボス {0}","Boss {0}","Jefe {0}","首领 {0}","보스 {0}");
    public static readonly ToolName Body=new("体","Body","Cuerpo","身体","몸");
    public static readonly ToolName Front=new("正面","Front","Frente","正面","정면");
    public static readonly ToolName Expression=new("表情 {0}","Expression {0}","Expresión {0}","表情 {0}","표정 {0}");
    public static readonly ToolName Headgear=new("頭の飾り","Headgear","Tocado","头饰","머리 장식");
    public static readonly ToolName Weapon=new("武器","Weapon","Arma","武器","무기");
    public static readonly ToolName Cape=new("マント","Cape","Capa","披风","망토");
    public static readonly ToolName Skirt=new("腰の布","Waist cloth","Tela de cintura","腰布","허리 천");
    public static readonly ToolName Hair=new("髪","Hair","Pelo","头发","머리카락");
    public static readonly ToolName Strands=new("毛","Strands","Mechones","发丝","머리털");
    public static readonly ToolName Shape=new("形","Shape","Forma","形状","형태");
    public static readonly ToolName Character=new("キャラクター {0}","Character {0}","Personaje {0}","角色 {0}","캐릭터 {0}");
    public static readonly ToolName SequenceSound=new("演出 {0} の音と字幕","Sequence {0} sound and subtitles","Sonido y subtítulos de la secuencia {0}","演出 {0} 的声音和字幕","연출 {0}의 소리와 자막");
    public static readonly ToolName Language=new("遊ぶ言語","Play language","Idioma de juego","游戏语言","플레이 언어");
    public static readonly ToolName PerformanceVoice=new("演技の声_{0}","Performance voice_{0}","Voz de actuación_{0}","表演语音_{0}","연기 음성_{0}");

    private static readonly ToolName[] All=[FocusAuto,Doors,Torches,Door,Torch,Scatter,Water,Music,Reverb,BaseLayer,CombatLayer,DangerLayer,Boss,Body,Front,Expression,
        Headgear,Weapon,Cape,Skirt,Hair,Strands,Shape,Character,SequenceSound,Language,PerformanceVoice];

    /// <summary>同じ名前か、道具が付ける同じ物の別の言語の名前なら真。</summary>
    public static bool Same(string? Name,string Wanted){
        if(Name==Wanted){return true;}
        if(Name is null){return false;}
        foreach(var Entry in All){
            if(Entry.Match(Wanted) is {} Value){return Entry.Match(Name)==Value;}
        }
        return false;
    }
}
