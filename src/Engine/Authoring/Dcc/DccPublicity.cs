using System.Numerics;
using System.Text;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

/// <summary>広報素材の設定。ゲームの中身ではないので、書き出し先のフォルダーに置く。</summary>
public sealed class DccPublicityRecipe{
    private const string SettingsFile=DccReleaseAudit.Folder+"/広報の設定.json";

    public required string Title{get;set;}
    /// <summary>題名の下に入れるひと言。空なら入れない。</summary>
    public string Tagline{get;set;}="";
    /// <summary>看板を描く、シーンのカメラの名前。空なら、今の 3D 画面の視点。まだ選んでいなければ null。</summary>
    public string? Camera{get;set;}
    /// <summary>予告に使う、保存した演出の名前。空なら、看板の視点からゆっくり動く映像にする。</summary>
    public string Timeline{get;set;}="";
    /// <summary>演出を使わないときの、映像の長さ。</summary>
    public int Seconds{get;set;}=6;
    /// <summary>映像の始めに題名を出す秒数。0 なら出さない。</summary>
    public float TitleSeconds{get;set;}=2.5f;
    public int TargetFps{get;set;}=60;

    public void Validate(){
        if(string.IsNullOrWhiteSpace(this.Title)){throw new InvalidOperationException(T("題名を入力してください。","Enter a title.","Escribe un título.","请输入标题。","제목을 입력하세요."));}
        if(this.Seconds is <1 or >60){throw new InvalidOperationException(T("映像の長さは 1～60 秒にしてください。","The video length must be 1 to 60 seconds.","La duración del vídeo debe ser de 1 a 60 segundos.","影片长度须为 1～60 秒。","영상 길이는 1～60초로 하세요."));}
        if(!(this.TitleSeconds>=0f&&this.TitleSeconds<=10f)){throw new InvalidOperationException(T("題名を出す時間は 0～10 秒にしてください。","The title display time must be 0 to 10 seconds.","El tiempo del título debe ser de 0 a 10 segundos.","标题显示时间须为 0～10 秒。","제목 표시 시간은 0～10초로 하세요."));}
    }

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccPublicityRecipe);

    /// <summary>前の設定を読む。なければ、ゲームの名前を題名にして始める。</summary>
    public static DccPublicityRecipe Load(string GameDirectory,string GameName){
        ArgumentException.ThrowIfNullOrWhiteSpace(GameDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(GameName);
        var Full=Path.Combine(GameDirectory,SettingsFile);
        if(!File.Exists(Full)){return new(){Title=GameName};}
        return JsonSerializer.Deserialize(File.ReadAllText(Full),DccRecipeJsonContext.Default.DccPublicityRecipe)??throw new InvalidDataException(T($"「{SettingsFile}」を読めません。",$"Cannot read “{SettingsFile}”.",$"No se puede leer “{SettingsFile}”.",$"无法读取“{SettingsFile}”。",$"'{SettingsFile}'을(를) 읽을 수 없습니다."));
    }

    public void Save(string GameDirectory){
        this.Validate();
        var Full=Path.Combine(GameDirectory,SettingsFile);
        Directory.CreateDirectory(Path.GetDirectoryName(Full)!);
        File.WriteAllText(Full,this.ToJson()+"\n",new UTF8Encoding(false));
    }

    /// <summary>今回の書き出し先。前に書き出した物は残す。</summary>
    public string NewFolder(string GameDirectory){
        var Folder=$"{DccReleaseAudit.Folder}/{DccAssetBridge.SanitizeFileStem(this.Title,T("広報","publicity","publicidad","宣传","홍보"))}_{DateTime.Now:yyyyMMdd_HHmmss}";
        var Free=Folder;
        for(var Number=2;Directory.Exists(Path.Combine(GameDirectory,Free));Number++){Free=Folder+"_"+Number;}
        return Free;
    }

    /// <summary>予告にする演出。保存した演出を選んでいなければ、長さだけの空の演出。</summary>
    public DccTimelineDocument ReadTimeline(string GameDirectory){
        this.Validate();
        if(this.Timeline.Length==0){
            var Empty=new DccTimelineDocument{VideoWidth=1920,VideoHeight=1080};
            Empty.Sequence.LengthTicks=this.Seconds*DccTimelineDocument.TickRate;
            return Empty;
        }
        var Full=DccRecipeFiles.List(GameDirectory,DccTimelineDocument.Folder,DccTimelineDocument.Suffix).FirstOrDefault(Entry=>Entry.Name==this.Timeline)?.FullPath
            ??throw new InvalidOperationException(T($"演出「{this.Timeline}」がありません。選び直してください。",$"There is no cinematic “{this.Timeline}”. Select it again.",$"No existe la secuencia “{this.Timeline}”. Vuelve a elegirla.",$"没有演出“{this.Timeline}”。请重新选择。",$"연출 '{this.Timeline}'이(가) 없습니다. 다시 선택하세요."));
        return DccTimelineDocument.ReadJson(File.ReadAllText(Full));
    }
}

/// <summary>演出がないときの、予告のカメラ。その場で向きだけをゆっくり変えて少し寄るので、壁の中へは入らない。</summary>
public static class DccPublicityCamera{
    private const float TurnDegrees=7f;

    /// <summary>シーンに置いた、奥行きのあるカメラの視点。同じ名前は、先の物だけを返す。</summary>
    public static IReadOnlyList<(string Name,Vector3 Position,Quaternion Rotation,float FovDegrees)> InScene(string SceneText){
        ArgumentException.ThrowIfNullOrWhiteSpace(SceneText);
        var Root=DccTimelineScene.RootOf(SceneText);
        var Found=new List<(string Name,Vector3,Quaternion,float)>();
        foreach(var (Node,_) in SceneEditing.Walk(Root)){
            if(SceneEditing.PartOf(Node,SceneEditing.CameraType) is not {} Members||(string?)Node["name"] is not {Length:>0} Name||Found.Any(Item=>Item.Name==Name)){continue;}
            if(Members["Projection"]?.ToString()=="Orthographic"){continue;}
            var (Position,Rotation,_)=SceneEditing.WorldOf(Root,Node);
            Found.Add((Name,Position,Rotation,(float)SceneEditing.ReadSequenceValue(Node,"Fov")![0]));
        }
        return Found;
    }

    /// <param name="Progress">映像の中の位置（0～1）。</param>
    public static (Vector3 Position,Quaternion Rotation,float FovDegrees) At((Vector3 Position,Quaternion Rotation,float FovDegrees) Start,float Progress){
        var Eased=Math.Clamp(Progress,0f,1f);
        Eased=Eased*Eased*(3f-2f*Eased);
        var Turn=Quaternion.CreateFromAxisAngle(Vector3.UnitY,(Eased-0.5f)*2f*TurnDegrees*MathF.PI/180f);
        return (Start.Position,Quaternion.Normalize(Turn*Start.Rotation),Start.FovDegrees*(1f-0.12f*Eased));
    }

    /// <summary>題名の濃さ。始めと終わりをぼかす。</summary>
    public static float TitleOpacity(float Seconds,float TitleSeconds){
        if(Seconds<0f||Seconds>=TitleSeconds){return 0f;}
        var Fade=MathF.Min(0.5f,TitleSeconds/3f);
        return Math.Clamp(MathF.Min(Seconds,TitleSeconds-Seconds)/Fade,0f,1f);
    }
}
