using CSharpGameEngine.Authoring;
using CSharpGameEngine.Entities;
using CSharpGameEngine.Ui;

namespace CSharpGameEngine.Runtime.Windows;

/// <summary>遊ぶ言語。場面に 1 つ置く。無ければ、文の表の 1 つ目の言語を使う。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,40)]
public struct TextLanguage{
    /// <summary>言語の名前（<c>ja</c>、<c>en</c>、<c>en-GB</c>）。</summary>
    public string Language="";
    public TextLanguage(){}
}

/// <summary>同じ Entity の <see cref="ScreenText"/> に、今の言語の文を出す。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,41)]
public struct LocalizedText{
    /// <summary>文の表の道（<c>Assets/Text/Game.json</c>）。</summary>
    public string Table="";
    /// <summary>表の中の文の名前。</summary>
    public string Key="";
    public LocalizedText(){}
}

/// <summary>同じ Entity の <see cref="AudioSource"/> の再生の位置に合わせて、<see cref="ScreenText"/> に字幕を出す。</summary>
[SceneComponentOrder(SceneComponentCategory.Rendering,42)]
public struct Subtitles{
    /// <summary>文の表の道。</summary>
    public string Table="";
    /// <summary>出す区間。<c>開始秒-終了秒=文の名前;...</c>。</summary>
    public string Cues="";
    public Subtitles(){}
}

/// <summary>文の表と字幕の区間を、1 度だけ読む。</summary>
public sealed class Localization{
    private readonly Func<string,byte[]?>ReadFile;
    private readonly Dictionary<string,TextTable?>Tables=new(StringComparer.Ordinal);
    private readonly Dictionary<string,SubtitleCues>CueLists=new(StringComparer.Ordinal);
    internal Localization(Func<string,byte[]?>ReadFile)=>this.ReadFile=ReadFile;
    /// <summary>今の言語。<see cref="TextLanguage"/> から毎フレーム写す。</summary>
    public string Language{get;internal set;}="";
    /// <summary>今の言語の文。表か文が無ければ、名前をそのまま返す。</summary>
    public string Get(string Table,string Key){
        if(string.IsNullOrEmpty(Key)){return "";}
        return this.Load(Table)?.Get(this.Language,Key)??Key;
    }
    internal SubtitleCues CuesOf(string Text){
        if(this.CueLists.TryGetValue(Text,out var Cues)){return Cues;}
        // 区間を書き換え続けても、覚えておく数が増え続けないようにする。
        if(this.CueLists.Count>=256){this.CueLists.Clear();}
        this.CueLists.Add(Text,Cues=SubtitleCues.Parse(Text));
        return Cues;
    }
    private TextTable?Load(string Path){
        if(string.IsNullOrWhiteSpace(Path)){return null;}
        if(this.Tables.TryGetValue(Path,out var Cached)){return Cached;}
        TextTable?Table=null;
        try{
            if(this.ReadFile(Path) is {}Data){Table=TextTable.Parse(Data);}
            else{Console.Error.WriteLine($"CGE-TEXT-TABLE-MISSING path={Path}");}
        }catch(Exception Error) when(Error is FormatException or IOException or UnauthorizedAccessException){
            Console.Error.WriteLine($"CGE-TEXT-TABLE-REJECTED path={Path} reason={Error.Message}");
        }
        this.Tables[Path]=Table;
        return Table;
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(AudioSourceSync))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct TextLanguageSync:ISystem{
    public void Update(in TextLanguage Language,EngineHost Host){
        Host.Texts.Language=Language.Language??"";
    }
}

[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TextLanguageSync))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct LocalizedTextSync:ISystem{
    public void Update(in LocalizedText Source,ref ScreenText Text,EngineHost Host){
        Text.Text=Host.Texts.Get(Source.Table,Source.Key);
    }
}

/// <summary>音源の位置が区間の中にある間だけ、字幕を見せる。</summary>
[SystemPhase(SystemPhase.Presentation)]
[RunsAfter(typeof(TextLanguageSync))]
[RunsBefore(typeof(ScreenTextCollect))]
internal struct SubtitleSync:ISystem{
    public void Update(in Subtitles Source,in AudioSource Sound,ref ScreenText Text,EngineHost Host){
        var Key=Sound.Playing?Host.Texts.CuesOf(Source.Cues??"").At(Sound.Elapsed):null;
        Text.Visible=Key is not null;
        if(Key is not null){Text.Text=Host.Texts.Get(Source.Table,Key);}
    }
}
