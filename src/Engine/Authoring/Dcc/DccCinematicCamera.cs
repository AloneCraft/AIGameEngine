using System.Numerics;
using System.Text.Json;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccCameraRailKind{
    HeroRevealOrbit,
    BossLowAngleCrane,
    DialogueOverShoulder,
    PanoramicDolly
}

/// <summary>
/// #4 シネマティック・カメラワーク＆構図ディレクターのレシピ。
/// 焦点距離、F 値、ピント、軌道、画面の中での被写体の位置を持つ。
/// </summary>
public sealed class DccCinematicCameraRecipe{
    public const string Folder="Assets/Cameras";
    public const string Suffix=".camrail.json";
    public required string Name{get;set;}
    public DccCameraRailKind RailKind{get;set;}=DccCameraRailKind.HeroRevealOrbit;
    public float FocalLengthMm{get;set;}=50f;
    public float ApertureFStop{get;set;}=2.8f;
    public float FocusDistanceMeters{get;set;}=4.2f;
    public float DurationSeconds{get;set;}=4.0f;
    /// <summary>カメラを、被写体の足元からこの高さより下げない。</summary>
    public float CollisionGuardRadiusMeters{get;set;}=0.35f;
    /// <summary>被写体を写す場所。画面の左端が 0、右端が 1。</summary>
    public float SubjectScreenX{get;set;}=0.333f;
    /// <summary>被写体を写す場所。画面の上端が 0、下端が 1。</summary>
    public float SubjectScreenY{get;set;}=0.38f;
    /// <summary>手ぶれの大きさ（度）。</summary>
    public float HandheldShakeAmount{get;set;}=0.08f;
    /// <summary>写す物の、シーンでの名前。空なら原点を写す。</summary>
    public string SubjectName{get;set;}="";
    /// <summary>軌道の大きさ。大きな物を写すときに広げる。</summary>
    public float RailScale{get;set;}=1f;

    public string ToJson()=>JsonSerializer.Serialize(this,DccRecipeJsonContext.Default.DccCinematicCameraRecipe);

    public static DccCinematicCameraRecipe ReadJson(string Json){
        ArgumentNullException.ThrowIfNull(Json);
        return JsonSerializer.Deserialize(Json,DccRecipeJsonContext.Default.DccCinematicCameraRecipe)
            ??throw new InvalidOperationException(T("シネマティックカメラレシピの読み込みに失敗しました。","Failed to load the cinematic camera recipe.","No se pudo cargar la receta de cámara cinematográfica.","读取电影镜头配方失败。","시네마틱 카메라 레시피를 불러오지 못했습니다."));
    }

    public static DccCinematicCameraRecipe CreatePreset(string Preset="orbit",string? Name=null){
        var Key=(Preset??"").Trim().ToLowerInvariant();
        return Key switch{
            "crane" or "boss" or "仰角" or "low angle" or "contrapicado" or "grúa" or "앙각"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"BossLowAngleCrane":Name,
                RailKind=DccCameraRailKind.BossLowAngleCrane,
                FocalLengthMm=28f,ApertureFStop=4.0f,FocusDistanceMeters=6.5f,DurationSeconds=3.5f,
                SubjectScreenX=0.50f,SubjectScreenY=0.333f,HandheldShakeAmount=0.14f
            },
            "dialogue" or "ots" or "肩越し" or "over the shoulder" or "sobre el hombro" or "过肩" or "어깨너머"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"DialogueOverShoulder":Name,
                RailKind=DccCameraRailKind.DialogueOverShoulder,
                FocalLengthMm=85f,ApertureFStop=1.8f,FocusDistanceMeters=2.4f,DurationSeconds=4.0f,
                SubjectScreenX=0.667f,SubjectScreenY=0.333f,HandheldShakeAmount=0.04f
            },
            "dolly" or "panoramic" or "ドリー" or "travelling" or "推轨" or "돌리"=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"PanoramicDolly":Name,
                RailKind=DccCameraRailKind.PanoramicDolly,
                FocalLengthMm=35f,ApertureFStop=5.6f,FocusDistanceMeters=12.0f,DurationSeconds=5.0f,
                SubjectScreenX=0.333f,SubjectScreenY=0.333f,HandheldShakeAmount=0.02f
            },
            "orbit" or "hero" or "回り込み" or "órbita" or "环绕" or "회전" or ""=>new DccCinematicCameraRecipe{
                Name=string.IsNullOrWhiteSpace(Name)?"HeroRevealOrbit":Name,
                RailKind=DccCameraRailKind.HeroRevealOrbit,
                FocalLengthMm=50f,ApertureFStop=2.8f,FocusDistanceMeters=4.2f,DurationSeconds=4.0f,
                SubjectScreenX=0.333f,SubjectScreenY=0.36f,HandheldShakeAmount=0.06f
            },
            _=>throw new ArgumentException(T($"カメラワークの見本「{Preset}」はありません。orbit、crane、dialogue、dolly から選んでください。",$"There is no camera work sample “{Preset}”. Choose orbit, crane, dialogue, or dolly.",$"No existe la muestra de cámara “{Preset}”. Elige orbit, crane, dialogue o dolly.",$"没有运镜示例“{Preset}”。请从 orbit、crane、dialogue、dolly 中选择。",$"카메라 워크 견본 '{Preset}'은(는) 없습니다. orbit, crane, dialogue, dolly 중에서 선택하세요."),nameof(Preset))
        };
    }
}

/// <param name="Position">被写体の足元から見た位置（R、U、F。m）。</param>
/// <param name="LookAt">被写体の見る点。</param>
/// <param name="TurnDegrees">カメラの向き（R、U、F。度）。</param>
/// <param name="BokehBlurStrength">とても遠い物のぼけの大きさ。画面の高さに対する割合。</param>
/// <param name="Screen">被写体が実際に写る場所。画面の左上が 0、右下が 1。</param>
public sealed record DccCameraRailPoint(float TimeSeconds,Vector3 Position,Vector3 LookAt,Vector3 TurnDegrees,float VerticalFovDegrees,float BokehBlurStrength,Vector2 Screen,float DistanceMeters);

/// <param name="RuleOfThirdsScore">被写体が写る場所の、三分割の交点への近さ（0～1）。全部の時刻の平均。</param>
/// <param name="FramingPassed">どの時刻も被写体が画面に入り、ピントも合うか。</param>
/// <param name="InFocus">どの時刻も、被写体がピントの合う範囲に入るか。</param>
public sealed record DccCinematicCameraEvaluation(
    IReadOnlyList<DccCameraRailPoint> RailPoints,
    float VerticalFovDegrees,
    float BokehBlurStrength,
    float RuleOfThirdsScore,
    bool FramingPassed,
    bool InFocus,
    (float Near,float Far) FocusRange,
    string Summary);

/// <summary>軌道、画角、ピントの範囲、被写体が写る場所を計算する。遮る物や壁は調べない。</summary>
public static class DccCinematicCameraEngine{
    private const float Aspect=16f/9f;
    /// <summary>36×24 mm の撮像面で、ぼけて見え始める点の大きさ（mm）。</summary>
    private const float BlurLimitMm=0.03f;

    public static DccCinematicCameraEvaluation Evaluate(DccCinematicCameraRecipe Recipe,int Samples=16){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Count=Math.Clamp(Samples,2,1200);
        var Fov=FovOf(Recipe);
        var (Near,Far)=FocusRange(Recipe);
        var FocusMm=Math.Max(Recipe.FocusDistanceMeters*1000f,Recipe.FocalLengthMm+1f);
        var Blur=Recipe.FocalLengthMm*Recipe.FocalLengthMm/(Recipe.ApertureFStop*(FocusMm-Recipe.FocalLengthMm))/24f;
        var Points=new List<DccCameraRailPoint>(Count);
        for(var Index=0;Index<Count;Index++){
            var Along=Index/(float)(Count-1);
            var Time=Along*Recipe.DurationSeconds;
            var (Position,Target)=RailAt(Recipe.RailKind,Along);
            Position*=Recipe.RailScale;
            Target*=Recipe.RailScale;
            Position.Y=MathF.Max(Position.Y,Recipe.CollisionGuardRadiusMeters);
            var Turn=Aim(Position,Target,Recipe,Fov)+Shake(Recipe,Time);
            Points.Add(new(Time,Position,Target,Turn,Fov,Blur,Project(Position,Turn,Target,Fov),Vector3.Distance(Position,Target)));
        }
        var Score=Points.Average(static Point=>NearThird(Point.Screen));
        var Inside=Points.All(static Point=>Point.Screen.X is >=0f and <=1f&&Point.Screen.Y is >=0f and <=1f);
        var Sharp=Points.All(Point=>Point.DistanceMeters>=Near&&Point.DistanceMeters<=Far);
        var FarText=$"{Far:0.0}m";
        if(float.IsPositiveInfinity(Far)){FarText=T("無限遠","infinity","infinito","无限远","무한대");}
        var InsideText=T("被写体は画面の中","subject stays in frame","el sujeto está en pantalla","被摄体在画面内","피사체가 화면 안에 있음");
        if(!Inside){InsideText=T("被写体が画面の外に出る","subject leaves the frame","el sujeto sale de la pantalla","被摄体超出画面","피사체가 화면 밖으로 나감");}
        var SharpText=T("ピントが合う","in focus","enfocado","合焦","초점이 맞음");
        if(!Sharp){SharpText=T("ピントが外れる時刻がある","out of focus at some times","hay momentos desenfocados","有时失焦","초점이 벗어나는 시점이 있음");}
        var Summary=T($"「{Recipe.Name}」{Recipe.FocalLengthMm:0}mm（画角 {Fov:0.0}°）/ F{Recipe.ApertureFStop:0.0} / ピント {Near:0.0}m～{FarText}、被写体まで {Points.Min(static Point=>Point.DistanceMeters):0.0}～{Points.Max(static Point=>Point.DistanceMeters):0.0}m：{SharpText} / {InsideText}、三分割の交点への近さ {Score*100f:0}% / 遮る物と壁は未測定",$"“{Recipe.Name}” {Recipe.FocalLengthMm:0}mm (angle {Fov:0.0}°) / F{Recipe.ApertureFStop:0.0} / focus {Near:0.0}m–{FarText}, subject at {Points.Min(static Point=>Point.DistanceMeters):0.0}–{Points.Max(static Point=>Point.DistanceMeters):0.0}m: {SharpText} / {InsideText}, closeness to rule-of-thirds points {Score*100f:0}% / occluders and walls not measured",$"“{Recipe.Name}” {Recipe.FocalLengthMm:0} mm (ángulo {Fov:0.0}°) / F{Recipe.ApertureFStop:0.0} / foco {Near:0.0} m–{FarText}, sujeto a {Points.Min(static Point=>Point.DistanceMeters):0.0}–{Points.Max(static Point=>Point.DistanceMeters):0.0} m: {SharpText} / {InsideText}, cercanía a los puntos de tercios {Score*100f:0} % / obstáculos y muros sin medir",$"“{Recipe.Name}”{Recipe.FocalLengthMm:0}mm（视角 {Fov:0.0}°）/ F{Recipe.ApertureFStop:0.0} / 焦点 {Near:0.0}m～{FarText}，到被摄体 {Points.Min(static Point=>Point.DistanceMeters):0.0}～{Points.Max(static Point=>Point.DistanceMeters):0.0}m：{SharpText} / {InsideText}，与三分法交点的接近度 {Score*100f:0}% / 未测量遮挡物和墙壁",$"'{Recipe.Name}' {Recipe.FocalLengthMm:0}mm(화각 {Fov:0.0}°) / F{Recipe.ApertureFStop:0.0} / 초점 {Near:0.0}m～{FarText}, 피사체까지 {Points.Min(static Point=>Point.DistanceMeters):0.0}～{Points.Max(static Point=>Point.DistanceMeters):0.0}m: {SharpText} / {InsideText}, 삼분할 교점 근접도 {Score*100f:0}% / 가리는 물체와 벽은 미측정");
        return new(Points,Fov,Blur,Score,Inside&&Sharp,Sharp,(Near,Far),Summary);
    }

    /// <summary>軌道を、ゲームで流せる演出にする。</summary>
    /// <param name="Subject">被写体の足元の場所。</param>
    /// <param name="SubjectTurn">被写体の向き（+U のまわり。度）。</param>
    public static DccTimelineDocument BuildTimeline(DccCinematicCameraRecipe Recipe,Vector3 Subject=default,float SubjectTurn=0f){
        ArgumentNullException.ThrowIfNull(Recipe);
        var Ticks=Math.Max(1L,(long)Math.Round(Recipe.DurationSeconds*DccTimelineDocument.TickRate));
        // キーの間は直線で結ばれるので、1 秒に 12 個打つ。
        var Eval=Evaluate(Recipe,Math.Max(2,(int)Math.Ceiling(Recipe.DurationSeconds*12f)+1));
        var Document=new DccTimelineDocument{Sequence=new(){SequenceId=Recipe.Name,LengthTicks=Ticks}};
        var Camera=CameraName(Recipe);
        var Around=Quaternion.CreateFromYawPitchRoll(SubjectTurn*MathF.PI/180f,0f,0f);
        double Last=0;
        for(var Index=0;Index<Eval.RailPoints.Count;Index++){
            var Point=Eval.RailPoints[Index];
            var Tick=(long)Math.Round(Index*(double)Ticks/(Eval.RailPoints.Count-1));
            var Place=Subject+Vector3.Transform(Point.Position,Around);
            // -180 度と 180 度の間を飛ぶと、途中で 1 周まわってしまう。
            double Yaw=Point.TurnDegrees.Y+SubjectTurn;
            if(Index>0){Yaw+=Math.Round((Last-Yaw)/360)*360;}
            Last=Yaw;
            DccTimelineScene.SetKey(Document,Camera,"Position",Tick,[Round(Place.X),Round(Place.Y),Round(Place.Z)]);
            DccTimelineScene.SetKey(Document,Camera,"Rotation",Tick,[Round(Point.TurnDegrees.X),Round(Yaw),Round(Point.TurnDegrees.Z)]);
        }
        DccTimelineEdits.InsertCut(Document.CameraCuts,new(0,Ticks,Camera,Eval.VerticalFovDegrees));
        return Document;
    }

    /// <summary>シーンに置くカメラの名前。</summary>
    public static string CameraName(DccCinematicCameraRecipe Recipe)=>"Cam_"+Recipe.Name;

    /// <summary>使えない値を断る。</summary>
    public static void Check(DccCinematicCameraRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        static void Within(string Label,float Value,float Low,float High){
            if(!(Value>=Low&&Value<=High)){throw new InvalidOperationException(T($"{Label}は {Low:0.##}～{High:0.##} にしてください。",$"Set {Label} to a value from {Low:0.##} to {High:0.##}.",$"{Label} debe estar entre {Low:0.##} y {High:0.##}.",$"请将{Label}设为 {Low:0.##}～{High:0.##}。",$"{Label}은(는) {Low:0.##}～{High:0.##}(으)로 하세요."));}
        }
        Within(T("焦点距離","Focal length","Distancia focal","焦距","초점 거리"),Recipe.FocalLengthMm,8f,400f);
        Within(T("F 値","F-number","Número F","光圈值","F값"),Recipe.ApertureFStop,0.7f,32f);
        Within(T("ピントの距離","Focus distance","Distancia de enfoque","对焦距离","초점 거리"),Recipe.FocusDistanceMeters,0.1f,10000f);
        Within(T("長さ","Duration","Duración","时长","길이"),Recipe.DurationSeconds,0.1f,600f);
        Within(T("地面からの高さ","Height above ground","Altura sobre el suelo","离地高度","지면에서의 높이"),Recipe.CollisionGuardRadiusMeters,0f,100f);
        Within(T("画面の横の位置","Horizontal screen position","Posición horizontal en pantalla","画面横向位置","화면 가로 위치"),Recipe.SubjectScreenX,0f,1f);
        Within(T("画面の縦の位置","Vertical screen position","Posición vertical en pantalla","画面纵向位置","화면 세로 위치"),Recipe.SubjectScreenY,0f,1f);
        Within(T("手ぶれ","Camera shake","Temblor de cámara","手抖","손떨림"),Recipe.HandheldShakeAmount,0f,10f);
        Within(T("軌道の大きさ","Rail size","Tamaño de la trayectoria","轨道大小","궤도 크기"),Recipe.RailScale,0.05f,100f);
    }

    /// <summary>縦 24 mm の撮像面での、縦の画角。</summary>
    private static float FovOf(DccCinematicCameraRecipe Recipe)=>2f*MathF.Atan(12f/Recipe.FocalLengthMm)*(180f/MathF.PI);

    private static (float Near,float Far) FocusRange(DccCinematicCameraRecipe Recipe){
        var Focal=Recipe.FocalLengthMm;
        var Focus=Recipe.FocusDistanceMeters*1000f;
        var Hyper=Focal*Focal/(Recipe.ApertureFStop*BlurLimitMm)+Focal;
        var Near=Focus*(Hyper-Focal)/(Hyper+Focus-2f*Focal)/1000f;
        if(Focus>=Hyper){return (Near,float.PositiveInfinity);}
        return (Near,Focus*(Hyper-Focal)/(Hyper-Focus)/1000f);
    }

    private static (Vector3 Position,Vector3 Target) RailAt(DccCameraRailKind Kind,float Along){
        switch(Kind){
            case DccCameraRailKind.BossLowAngleCrane:
                return (new(float.Lerp(-1.5f,1.5f,Along),float.Lerp(0.65f,3.4f,Along),float.Lerp(6.2f,4.8f,Along)),new(0f,2.2f,0f));
            case DccCameraRailKind.DialogueOverShoulder:
                return (new(float.Lerp(-1.1f,-0.8f,Along),1.55f,float.Lerp(2.3f,1.95f,Along)),new(0f,1.5f,0f));
            case DccCameraRailKind.PanoramicDolly:
                return (new(float.Lerp(-6f,6f,Along),2.8f,8f),new(0f,1.2f,0f));
            default:
                var Angle=float.Lerp(-0.9f,0.9f,Along);
                return (new(MathF.Sin(Angle)*4.2f,1.65f+MathF.Sin(Along*MathF.PI)*0.35f,MathF.Cos(Angle)*4.2f),new(0f,1.25f,0f));
        }
    }

    /// <summary>被写体が、頼んだ場所に写る向き。</summary>
    private static Vector3 Aim(Vector3 Position,Vector3 Target,DccCinematicCameraRecipe Recipe,float Fov){
        var Tall=MathF.Tan(Fov*MathF.PI/360f);
        var Turn=DccTimelineScene.LookTurn(Position,Target);
        // 横と縦は互いに少し影響するので、写る場所を見ながら直す。
        for(var Pass=0;Pass<8;Pass++){
            var Seen=Project(Position,Turn,Target,Fov);
            Turn.Y+=MathF.Atan((Seen.X-Recipe.SubjectScreenX)*2f*Tall*Aspect)*180f/MathF.PI;
            Turn.X+=MathF.Atan((Seen.Y-Recipe.SubjectScreenY)*2f*Tall)*180f/MathF.PI;
        }
        return Turn;
    }

    /// <summary>その点が画面のどこに写るか。後ろにあれば画面の外を返す。</summary>
    internal static Vector2 Project(Vector3 Position,Vector3 TurnDegrees,Vector3 Target,float FovDegrees){
        var Turn=TurnDegrees*(MathF.PI/180f);
        var Local=Vector3.Transform(Target-Position,Quaternion.Inverse(Quaternion.CreateFromYawPitchRoll(Turn.Y,Turn.X,Turn.Z)));
        if(Local.Z<=1e-4f){return new(-1f,-1f);}
        var Tall=MathF.Tan(FovDegrees*MathF.PI/360f)*Local.Z;
        return new(0.5f+Local.X/(2f*Tall*Aspect),0.5f-Local.Y/(2f*Tall));
    }

    /// <summary>決まった波を重ねた手ぶれ。同じ設定なら、いつも同じ動きになる。</summary>
    private static Vector3 Shake(DccCinematicCameraRecipe Recipe,float Time){
        var Size=Recipe.HandheldShakeAmount;
        return new Vector3(
            MathF.Sin(Time*5.3f)*0.6f+MathF.Sin(Time*11.7f+1.3f)*0.4f,
            MathF.Sin(Time*4.1f+0.7f)*0.6f+MathF.Sin(Time*9.1f+2.1f)*0.4f,
            MathF.Sin(Time*3.3f+1.9f)*0.3f)*Size;
    }

    private static float NearThird(Vector2 Screen){
        var Across=MathF.Min(MathF.Abs(Screen.X-1f/3f),MathF.Abs(Screen.X-2f/3f));
        var Down=MathF.Min(MathF.Abs(Screen.Y-1f/3f),MathF.Abs(Screen.Y-2f/3f));
        return Math.Clamp(1f-(Across+Down)*2.2f,0f,1f);
    }

    private static double Round(double Value)=>Math.Round(Value,4);
}
