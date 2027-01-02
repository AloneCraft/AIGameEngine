using System.Numerics;
using AIGameEngine.Rendering;
using AIGameEngine.Runtime.Windows;
using AIGameEngine.Ui;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>
/// 画面が使う素材を、ゲームが読む時と同じ道で読む。字体がゲームに無ければ、入れる予定の物として持ち、保存するときに写す。
/// </summary>
internal sealed class DccUiHudFiles:IUiAssets{
    private const string FontSuffix=".cgefont",EngineFont="Fonts/Roboto-Regular.cgefont",BundledFont="NotoSansJP";
    private readonly string GameDirectory;
    private readonly string? EngineRoot;
    /// <summary>まだゲームに無い素材。ゲームの中の道と、写す元。</summary>
    private readonly Dictionary<string,string> Pending=new(StringComparer.Ordinal);
    private readonly Dictionary<string,FontAtlas?> Fonts=new(StringComparer.Ordinal);
    /// <summary>まだ保存していない中身。</summary>
    private readonly Dictionary<string,byte[]> Drafts=new(StringComparer.Ordinal);

    internal DccUiHudFiles(string GameDirectory,string? EngineRoot){
        this.GameDirectory=GameDirectory;
        this.EngineRoot=EngineRoot;
        this.Canvas=DccUiHudScene.CanvasOf(GameDirectory);
        this.Measure=new UiScreenMeasure(new ScreenUi(this.Read));
    }
    /// <summary>画面を並べる大きさ。</summary>
    internal Vector2 Canvas{get;}
    internal bool IsPixelScreen=>this.Canvas!=DccUiHudScene.Usual;
    /// <summary>ゲームと同じ計算で、字と絵の大きさを測る。</summary>
    internal IUiMeasure Measure{get;}

    internal string? Find(string Served){
        if(this.Pending.TryGetValue(Served,out var Source)){return Source;}
        // エンジンに付いてくる字体は、ゲームのビルドで Fonts に入る。
        if(Served.StartsWith("Fonts/",StringComparison.Ordinal)){
            if(this.EngineRoot==null){return null;}
            return Existing(Path.Combine(this.EngineRoot,"assets",Served));
        }
        return Existing(Path.Combine(this.GameDirectory,Served));
    }
    private static string? Existing(string Full){
        if(File.Exists(Full)){return Full;}
        return null;
    }
    /// <summary>ファイルには書かずに、この中身だとして読ませる。</summary>
    internal void Draft(string Served,byte[] Bytes)=>this.Drafts[Served]=Bytes;
    internal void DropDraft(string Served)=>this.Drafts.Remove(Served);
    internal byte[]? Read(string Served){
        if(this.Drafts.TryGetValue(Served,out var Draft)){return Draft;}
        if(this.Find(Served) is not {} Full){return null;}
        return File.ReadAllBytes(Full);
    }
    public bool Exists(string Path_)=>this.Find(Path_)!=null;
    public UiFontFacts? Font(string Path_){
        if(this.Atlas(Path_) is not {} Atlas){return null;}
        return new(Atlas.SpreadEm,Letter=>Atlas.TryGetGlyph(Letter,out _));
    }
    internal FontAtlas? Atlas(string Served){
        if(this.Fonts.TryGetValue(Served,out var Known)){return Known;}
        FontAtlas? Made=null;
        if(this.Read(Served) is {} Bytes){
            try{Made=FontAtlas.Parse(Bytes);}
            catch(FormatException){
                // 読めない字体は「無い」と同じに扱う。検査が、読めないことを知らせる。
            }
        }
        // 無い字体は覚えない。後からゲームに入ることがある。
        if(Made!=null){this.Fonts.Add(Served,Made);}
        return Made;
    }
    /// <summary>その字体に無い字。</summary>
    internal string MissingLetters(string Served,string Letters){
        if(this.Atlas(Served) is not {} Found){return Letters;}
        return string.Concat(Letters.EnumerateRunes().Where(Letter=>Letter.Value>=' '&&!Found.TryGetGlyph(Letter.Value,out _)).Distinct());
    }

    /// <summary>ゲームの中の字体。</summary>
    internal static IReadOnlyList<string> FontsIn(string GameDirectory){
        var Assets=Path.Combine(GameDirectory,"Assets");
        if(!Directory.Exists(Assets)){return [];}
        return [..Directory.EnumerateFiles(Assets,"*"+FontSuffix,SearchOption.AllDirectories)
            .Select(Full=>Path.GetRelativePath(GameDirectory,Full).Replace('\\','/')).Order(StringComparer.Ordinal)];
    }

    /// <summary>使う字体を決める。指定があればそれを使い、無ければ字が全部そろっている物を選ぶ。</summary>
    internal string ChooseFont(string Written,string Letters){
        if(Written.Length>0){
            if(!this.Exists(Written)){throw new InvalidOperationException(T($"字体「{Written}」がゲームにありません。字体を「自動」にするか、ある物を選んでください。",$"The game has no font “{Written}”. Set the font to “Auto” or pick an existing one.",$"El juego no tiene la fuente «{Written}». Ponga la fuente en «Automática» o elija una existente.",$"游戏中没有字体“{Written}”。请将字体设为“自动”或选择现有字体。",$"게임에 글꼴 ‘{Written}’이(가) 없습니다. 글꼴을 ‘자동’으로 하거나 있는 것을 고르세요."));}
            return Written;
        }
        foreach(var Own in FontsIn(this.GameDirectory)){
            if(this.MissingLetters(Own,Letters).Length==0){return Own;}
        }
        if(this.Exists(EngineFont)&&this.MissingLetters(EngineFont,Letters).Length==0){return EngineFont;}
        if(this.BundledAt() is {} Bundled){
            var Served="Assets/Fonts/"+BundledFont+FontSuffix;
            this.Pending[Served]=Bundled.Font;
            this.Pending["Assets/Fonts/"+Path.GetFileName(Bundled.License)]=Bundled.License;
            this.Fonts.Remove(Served);
            return Served;
        }
        throw new InvalidOperationException(T("日本語を出せる字体がありません。エンジンの Cge font で作った .cgefont を、ゲームの Assets/Fonts に入れてください。","There is no font that can show Japanese. Put a .cgefont made with the engine's Cge font into the game's Assets/Fonts.","No hay ninguna fuente que muestre japonés. Ponga en Assets/Fonts del juego un .cgefont creado con Cge font del motor.","没有可显示日语的字体。请将用引擎的 Cge font 制作的 .cgefont 放入游戏的 Assets/Fonts。","일본어를 표시할 수 있는 글꼴이 없습니다. 엔진의 Cge font로 만든 .cgefont를 게임의 Assets/Fonts에 넣으세요."));
    }
    /// <summary>文をゲームの画面に出す字体を用意する。ゲームになければ、エンジンの持つ日本語の字体を写す。</summary>
    /// <param name="Note">字が出ないときの知らせ。なければ空。</param>
    /// <returns>字体の道。1 つもなければ空。</returns>
    internal static string PrepareFont(string GameDirectory,string? EngineRoot,string Letters,out string Note){
        var Files=new DccUiHudFiles(GameDirectory,EngineRoot);
        Note="";
        try{
            var Font=Files.ChooseFont("",Letters);
            Files.CopyPending(Font);
            return Font;
        }catch(InvalidOperationException){
            // 字が全部そろう字体はない。ある物を使い、出ない字を知らせる。
        }
        if(FontsIn(GameDirectory) is not [var Own,..]){
            Note=T("字体（.cgefont）が Assets にないため、ゲームの画面に文は出ません。日本語の字体を Assets に入れて、もう一度置いてください","There is no font (.cgefont) in Assets, so no text will appear on the game screen. Add a Japanese font to Assets and place it again","No hay fuente (.cgefont) en Assets, así que no saldrá texto en la pantalla. Añada una fuente japonesa a Assets y vuelva a colocarla","Assets 中没有字体（.cgefont），游戏画面不会显示文字。请将日语字体放入 Assets 后重新放置","Assets에 글꼴(.cgefont)이 없어 게임 화면에 글이 나오지 않습니다. 일본어 글꼴을 Assets에 넣고 다시 배치하세요");
            return "";
        }
        var Missing=Files.MissingLetters(Own,Letters);
        Note=T($"字体「{Own}」には、次の字がないため、ゲームの画面に出ません。「{string.Concat(Missing.EnumerateRunes().Take(20))}」",$"Font “{Own}” lacks the following characters, so they will not appear on the game screen. “{string.Concat(Missing.EnumerateRunes().Take(20))}”",$"La fuente «{Own}» carece de estos caracteres, así que no aparecerán en pantalla. «{string.Concat(Missing.EnumerateRunes().Take(20))}»",$"字体“{Own}”缺少以下字符，游戏画面中不会显示。“{string.Concat(Missing.EnumerateRunes().Take(20))}”",$"글꼴 ‘{Own}’에 다음 글자가 없어 게임 화면에 나오지 않습니다. ‘{string.Concat(Missing.EnumerateRunes().Take(20))}’");
        return Own;
    }
    /// <summary>エンジンと一緒に配られる見本のゲームから、自由に使える日本語の字体と、その許諾の文を探す。</summary>
    private (string Font,string License)? BundledAt(){
        if(this.EngineRoot==null){return null;}
        var Games=Path.Combine(this.EngineRoot,"Games");
        if(!Directory.Exists(Games)){return null;}
        foreach(var Game in Directory.EnumerateDirectories(Games).Order(StringComparer.Ordinal)){
            var Font=Path.Combine(Game,"Assets","Fonts",BundledFont+FontSuffix);
            var License=Path.Combine(Game,"Assets","Fonts","OFL-"+BundledFont+".txt");
            if(File.Exists(Font)&&File.Exists(License)){return (Font,License);}
        }
        return null;
    }
    /// <summary>入れる予定の素材のうち、この画面が使う物をゲームへ写す。写した物の道を返す。</summary>
    internal IReadOnlyList<string> CopyPending(string Font){
        if(!this.Pending.ContainsKey(Font)){return [];}
        foreach(var (Served,Source) in this.Pending){
            var Target=Path.Combine(this.GameDirectory,Served);
            Directory.CreateDirectory(Path.GetDirectoryName(Target)!);
            if(!File.Exists(Target)){File.Copy(Source,Target);}
        }
        return [..this.Pending.Keys];
    }
}
