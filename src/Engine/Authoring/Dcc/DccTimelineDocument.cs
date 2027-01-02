using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>演出の中で鳴らす音。録音した WAV か、合成の設定のどちらかを持つ。</summary>
public sealed class DccTimelineSound{
    public required string Name{get;set;}
    public DccAudioTrackKind Kind{get;set;}=DccAudioTrackKind.Voice;
    public long StartTick{get;set;}
    /// <summary>ゲームのフォルダーから見た WAV の場所。空なら <see cref="Patch"/> で合成する。</summary>
    public string WavPath{get;set;}="";
    public DccAudioPatch? Patch{get;set;}
    /// <summary>合成する長さ（秒）。</summary>
    public float Seconds{get;set;}
    public float Gain{get;set;}=1f;
    public float Pan{get;set;}
}

/// <summary>保存する形。古い版の演出のファイルと同じ項目に、音と動画の設定を足した物。</summary>
internal sealed class DccTimelineFile{
    public string SequenceId{get;set;}="";
    public long LengthTicks{get;set;}=180;
    /// <summary>役の一覧。なければ書かない。役のない古いファイルでは、キーの名前が役になる。</summary>
    public List<DccTimelineRole>? Roles{get;set;}
    public List<DccScalarTrack> ScalarTracks{get;set;}=[];
    public List<DccMotionNotify> Notifies{get;set;}=[];
    public List<DccCameraCut> CameraCuts{get;set;}=[];
    public List<DccTimelineSound> Sounds{get;set;}=[];
    public List<DccVfxRecipe> VfxRecipes{get;set;}=[];
    public int VideoWidth{get;set;}=1280;
    public int VideoHeight{get;set;}=720;
}

/// <summary>演出の編集データ。キー、カット、合図、音をまとめて保存し、開き直す。ゲームが読む形は <see cref="DccTimelineRuntime"/> が作る。</summary>
public sealed class DccTimelineDocument{
    public const string Folder="Assets/Sequences";
    public const string Suffix=".timeline.json";
    public const string RuntimeSuffix=".sequence.json";
    public const int TickRate=60;

    public DccSequenceAsset Sequence{get;set;}=new(){SequenceId=T("演出","Sequence","Secuencia","演出","연출"),LengthTicks=180};
    /// <summary>演出に出る役。古いファイルの役も含めて知るときは <see cref="DccTimelineRoles.Of"/> を使う。</summary>
    public List<DccTimelineRole> Roles{get;}=[];
    public List<DccCameraCut> CameraCuts{get;}=[];
    public List<DccTimelineSound> Sounds{get;}=[];
    public Dictionary<string,DccVfxRecipe> VfxRecipes{get;}=new(StringComparer.Ordinal);
    public int VideoWidth{get;set;}=1280;
    public int VideoHeight{get;set;}=720;

    public double LengthSeconds=>this.Sequence.LengthTicks/(double)TickRate;

    public bool IsEmpty=>this.Sequence.ScalarTracks.All(static Track=>Track.Keys.Count==0)&&this.Sequence.Notifies.Count==0&&this.CameraCuts.Count==0&&this.Sounds.Count==0;

    /// <summary>名前を変える。中身はそのまま使う。</summary>
    public void Rename(string Name){
        if(string.IsNullOrWhiteSpace(Name)){throw new InvalidOperationException(T("演出の名前を入力してください。","Enter a name for the sequence.","Escriba un nombre para la secuencia.","请输入演出名称。","연출 이름을 입력하세요."));}
        this.Sequence=new(){SequenceId=Name.Trim(),LengthTicks=this.Sequence.LengthTicks,ScalarTracks=this.Sequence.ScalarTracks,Notifies=this.Sequence.Notifies};
    }

    private List<DccTimelineRole>? RolesToWrite{
        get{
            if(this.Roles.Count==0){return null;}
            return this.Roles;
        }
    }

    public string ToJson()=>JsonSerializer.Serialize(new DccTimelineFile{
        SequenceId=this.Sequence.SequenceId,
        LengthTicks=this.Sequence.LengthTicks,
        Roles=this.RolesToWrite,
        ScalarTracks=this.Sequence.ScalarTracks,
        Notifies=this.Sequence.Notifies,
        CameraCuts=this.CameraCuts,
        Sounds=this.Sounds,
        VfxRecipes=[..this.VfxRecipes.Values],
        VideoWidth=this.VideoWidth,
        VideoHeight=this.VideoHeight
    },DccRecipeJsonContext.Default.DccTimelineFile);

    public static DccTimelineDocument ReadJson(string Json){
        var File_=JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccTimelineFile);
        if(File_==null||string.IsNullOrWhiteSpace(File_.SequenceId)){throw new InvalidDataException(T("演出の編集データではありません。","This is not sequence edit data.","No son datos de edición de secuencias.","这不是演出编辑数据。","연출 편집 데이터가 아닙니다."));}
        if(File_.LengthTicks<=0){throw new InvalidDataException(T("演出の長さが 0 以下です。","The sequence length is 0 or less.","La duración de la secuencia es 0 o menor.","演出长度为 0 或更小。","연출 길이가 0 이하입니다."));}
        if(File_.ScalarTracks.Any(static Track=>string.IsNullOrWhiteSpace(Track.TargetPath)||Track.Keys.Any(static Key=>!double.IsFinite(Key.Value)))){throw new InvalidDataException(T("キーの中身が正しくありません。","The contents of a key are invalid.","El contenido de una clave no es válido.","关键帧内容不正确。","키의 내용이 올바르지 않습니다."));}
        if(File_.Roles?.Any(static Role=>string.IsNullOrWhiteSpace(Role?.Name))==true){throw new InvalidDataException(T("名前のない役があります。","There is a role without a name.","Hay un papel sin nombre.","有没有名称的角色。","이름 없는 역할이 있습니다."));}
        if(File_.Roles?.Any(static Role=>Role.Turn is {} Turn&&(Turn.Length!=3||!Turn.All(double.IsFinite)))==true){throw new InvalidDataException(T("役の向きには 3 つの数が要ります。","A role direction needs three numbers.","La dirección de un papel necesita tres números.","角色朝向需要 3 个数值。","역할의 방향에는 숫자 3개가 필요합니다."));}
        var Result=new DccTimelineDocument{
            Sequence=new(){SequenceId=File_.SequenceId,LengthTicks=File_.LengthTicks,ScalarTracks=File_.ScalarTracks,Notifies=File_.Notifies},
            VideoWidth=File_.VideoWidth,
            VideoHeight=File_.VideoHeight
        };
        Result.Roles.AddRange((File_.Roles??[]).DistinctBy(static Role=>Role.Name));
        // 古いデータには重なったカットがある。後から足した方を見せる。
        foreach(var Cut in File_.CameraCuts){DccTimelineEdits.InsertCut(Result.CameraCuts,Cut);}
        Result.Sounds.AddRange(File_.Sounds);
        foreach(var Recipe in File_.VfxRecipes){Result.VfxRecipes[Recipe.Name]=Recipe;}
        return Result;
    }
}

/// <summary>演出の編集の操作。画面、履歴、AI が同じ規則を使う。</summary>
public static class DccTimelineEdits{
    /// <summary>その時刻の値を決める。同じ時刻のキーは置き換える。</summary>
    /// <returns>トラックとキーの番号。</returns>
    public static (int Track,int Key) SetKey(DccSequenceAsset Sequence,string TargetPath,long Tick,double Value){
        ArgumentNullException.ThrowIfNull(Sequence);
        ArgumentException.ThrowIfNullOrWhiteSpace(TargetPath);
        if(!double.IsFinite(Value)){throw new ArgumentOutOfRangeException(nameof(Value));}
        var Index=Sequence.ScalarTracks.FindIndex(Track=>Track.TargetPath==TargetPath);
        if(Index<0){
            Sequence.ScalarTracks.Add(new(){TargetPath=TargetPath});
            Index=Sequence.ScalarTracks.Count-1;
        }
        var Keys=Sequence.ScalarTracks[Index].Keys;
        Keys.RemoveAll(Key=>Key.Tick==Tick);
        var Added=new DccScalarKey(Tick,Value);
        Keys.Add(Added);
        Keys.Sort(static (A,B)=>A.Tick.CompareTo(B.Tick));
        return (Index,Keys.IndexOf(Added));
    }

    /// <summary>合図を足す。同じ時刻の同じ名前の合図だけを置き換え、ほかの合図は残す。</summary>
    /// <returns>足した合図の番号。</returns>
    public static int AddNotify(DccSequenceAsset Sequence,DccMotionNotify Notify){
        ArgumentNullException.ThrowIfNull(Sequence);
        ArgumentNullException.ThrowIfNull(Notify);
        if(string.IsNullOrWhiteSpace(Notify.Name)){throw new InvalidOperationException(T("合図の名前を入力してください。","Enter a name for the cue.","Escriba un nombre para la señal.","请输入信号名称。","신호 이름을 입력하세요."));}
        Sequence.Notifies.RemoveAll(Old=>Old.Tick==Notify.Tick&&Old.Name==Notify.Name);
        var Index=Sequence.Notifies.FindIndex(Old=>Old.Tick>Notify.Tick);
        if(Index<0){Index=Sequence.Notifies.Count;}
        Sequence.Notifies.Insert(Index,Notify);
        return Index;
    }

    /// <summary>カットを入れる。前からあるカットと重なる所は、新しいカットにする。</summary>
    /// <returns>入れたカットの番号。</returns>
    public static int InsertCut(List<DccCameraCut> Cuts,DccCameraCut Added){
        ArgumentNullException.ThrowIfNull(Cuts);
        ArgumentNullException.ThrowIfNull(Added);
        if(string.IsNullOrWhiteSpace(Added.CameraName)){throw new InvalidOperationException(T("カメラの名前を入力してください。","Enter a name for the camera.","Escriba un nombre para la cámara.","请输入相机名称。","카메라 이름을 입력하세요."));}
        if(Added.StartTick<0||Added.EndTick<=Added.StartTick){throw new InvalidOperationException(T("カットの終わりは、始まりより後にしてください。","The cut must end after it starts.","El final del corte debe ser posterior al inicio.","镜头切换的结束须晚于开始。","컷의 끝은 시작보다 뒤여야 합니다."));}
        if(!(Added.FovDegrees>0f&&Added.FovDegrees<180f)){throw new InvalidOperationException(T("カットの画角は、0 度より大きく 180 度より小さくしてください。","The cut's field of view must be greater than 0 and less than 180 degrees.","El campo de visión del corte debe ser mayor que 0 y menor que 180 grados.","镜头视角须大于 0 度且小于 180 度。","컷의 화각은 0도보다 크고 180도보다 작아야 합니다."));}
        for(var Index=Cuts.Count-1;Index>=0;Index--){
            var Old=Cuts[Index];
            if(Old.EndTick<=Added.StartTick||Old.StartTick>=Added.EndTick){continue;}
            Cuts.RemoveAt(Index);
            if(Old.EndTick>Added.EndTick){Cuts.Insert(Index,Old with{StartTick=Added.EndTick});}
            if(Old.StartTick<Added.StartTick){Cuts.Insert(Index,Old with{EndTick=Added.StartTick});}
        }
        var Place=Cuts.FindIndex(Old=>Old.StartTick>Added.StartTick);
        if(Place<0){Place=Cuts.Count;}
        Cuts.Insert(Place,Added);
        return Place;
    }

    /// <summary>その時刻のカット。なければ null。</summary>
    public static DccCameraCut? CutAt(IReadOnlyList<DccCameraCut> Cuts,long Tick)=>Cuts.LastOrDefault(Cut=>Tick>=Cut.StartTick&&Tick<Cut.EndTick);

    /// <summary>演出の長さを変える。外に出たキー、合図、カットは消さずに残す。</summary>
    /// <returns>長さの外にある物の数。</returns>
    public static int SetLength(DccTimelineDocument Document,long LengthTicks){
        ArgumentNullException.ThrowIfNull(Document);
        if(LengthTicks<1){throw new InvalidOperationException(T("長さは 1 以上にしてください。","The length must be 1 or more.","La duración debe ser 1 o más.","长度须为 1 以上。","길이는 1 이상이어야 합니다."));}
        Document.Sequence.LengthTicks=LengthTicks;
        return Document.Sequence.ScalarTracks.Sum(Track=>Track.Keys.Count(Key=>Key.Tick>LengthTicks))
            +Document.Sequence.Notifies.Count(Notify=>Notify.Tick>LengthTicks)
            +Document.CameraCuts.Count(Cut=>Cut.StartTick>=LengthTicks)
            +Document.Sounds.Count(Sound=>Sound.StartTick>=LengthTicks);
    }
}

/// <summary>字幕。合図 <c>Sub:話者</c> の中身に「日本語 | 英語 | 秒」と書く。英語と秒は省ける。</summary>
public static class DccTimelineSubtitles{
    public const string Prefix="Sub:";

    public static DccMotionNotify Create(long Tick,string Speaker,string TextJa,string TextEn,double Seconds)=>
        new(Tick,Prefix+Speaker,$"{Clean(TextJa)} | {Clean(TextEn)} | {Seconds.ToString("0.###",System.Globalization.CultureInfo.InvariantCulture)}");

    /// <summary>字幕を出す区間。終わりは、書いた秒数、次の字幕、演出の終わりのうち、一番早い時刻。</summary>
    public static IReadOnlyList<DccDialogueSubtitleEntry> Read(DccSequenceAsset Sequence){
        ArgumentNullException.ThrowIfNull(Sequence);
        var Cues=Sequence.Notifies.Where(Notify=>Notify.Name.StartsWith(Prefix,StringComparison.Ordinal)&&Notify.Tick<Sequence.LengthTicks&&!string.IsNullOrWhiteSpace(Notify.Payload))
            .OrderBy(static Notify=>Notify.Tick).ToList();
        var Result=new List<DccDialogueSubtitleEntry>();
        for(var Index=0;Index<Cues.Count;Index++){
            var Parts=Cues[Index].Payload.Split('|',StringSplitOptions.TrimEntries);
            var End=Sequence.LengthTicks;
            if(Parts.Length>=3&&double.TryParse(Parts[2],System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out var Seconds)&&Seconds>0){
                End=Math.Min(End,Cues[Index].Tick+Math.Max(1L,(long)Math.Round(Seconds*DccTimelineDocument.TickRate)));
            }
            var Next=Cues.FindIndex(Index,Notify=>Notify.Tick>Cues[Index].Tick);
            if(Next>=0){End=Math.Min(End,Cues[Next].Tick);}
            var En=Parts[0];
            if(Parts.Length>=2&&Parts[1].Length>0){En=Parts[1];}
            Result.Add(new(Cues[Index].Tick,End,Cues[Index].Name[Prefix.Length..],Parts[0],En,DccDialogueEmotion.Neutral));
        }
        return Result;
    }

    /// <summary>その時刻に出す文。なければ空。</summary>
    public static string At(IReadOnlyList<DccDialogueSubtitleEntry> Entries,long Tick,string Language){
        var Shown=Entries.Where(Entry=>Tick>=Entry.StartTick&&Tick<Entry.EndTick);
        return string.Join("\n",Shown.Select(Entry=>{
            var Text=Entry.TextJa;
            if(Language=="en"){Text=Entry.TextEn;}
            if(Entry.Speaker.Length==0){return Text;}
            // 字体に日本語がないゲームでも読めるように、英数字だけの文は半角の記号にする。
            if(Entry.Speaker.All(char.IsAscii)&&Text.All(char.IsAscii)){return Entry.Speaker+": "+Text;}
            return Entry.Speaker+"："+Text;
        }));
    }

    private static string Clean(string Text)=>Text.Replace('|','／').ReplaceLineEndings(" ").Trim();
}
