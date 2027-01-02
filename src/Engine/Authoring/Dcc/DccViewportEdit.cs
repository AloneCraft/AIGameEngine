using System.Numerics;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Authoring.Dcc;

public enum DccViewportEditMode{
    None,
    Sculpt,
    Curve3D,
    BoneRig
}

public sealed record DccViewportBoneOverlay(string BoneName,Vector3 Head,Vector3 Tail,bool Selected);

/// <summary>
/// 粘土・カーブ・骨を、画面を押した方向の線（レイ）で編集する。造形の画面と、3D ビューポートの直接編集の両方が使う。
/// 形は <see cref="AnchorOrigin"/> からの位置で持つので、置く場所を変えても形は崩れない。
/// </summary>
public sealed class DccViewportEditSession{
    /// <summary>粘土の跡の上限。多すぎると、形の計算が編集に追い付かない。</summary>
    public const int MaxStrokes=800;
    private static readonly Vector3[] InitialCurve=[new(-0.85f,-0.25f,0f),new(-0.25f,0.35f,0.15f),new(0.35f,-0.15f,-0.15f),new(0.85f,0.25f,0f)];
    private readonly List<DccShapeStroke> Strokes=[];
    private readonly List<int> StrokeMarks=[];
    private readonly List<Vector3> CurvePoints=[..InitialCurve];
    private readonly Dictionary<string,Vector3> BoneOffsets=new(StringComparer.Ordinal);
    private string BaseShape="sphere";
    private float BaseScale=1f;
    private float BaseBlend=0.22f;
    private bool CurveEdited;
    private int ActiveCurveIndex=-1;
    private string? ActiveBoneName;
    private DccSdfNode? DragSurface;
    private (Vector3 Origin,Vector3 Direction) LastRay;
    private Vector3 LastLocalHit;
    private Vector3 DragPlanePoint;
    private Vector3 DragPlaneNormal=Vector3.UnitZ;
    private float DragDepth=4f;

    public DccViewportEditMode Mode{get;private set;}=DccViewportEditMode.None;
    public Vector3 AnchorOrigin{get;set;}=new(0f,1.0f,0f);
    public float SculptRadius{get;set;}=0.22f;
    /// <summary>1 回で盛り上げる（削り込む）高さを、半径に対する割合で表す。</summary>
    public float SculptStrength{get;set;}=0.6f;
    public bool SculptSubtract{get;set;}
    public float CurveRadius{get;set;}=0.12f;
    public float CharHeight{get;set;}=1.75f;
    public float CharWidth{get;set;}=0.68f;
    public bool GroundFeet{get;set;}=true;
    public Vector3? LastHitWorld{get;private set;}
    public int SelectedCurveIndex=>this.ActiveCurveIndex;
    public string? SelectedBoneName=>this.ActiveBoneName;
    public IReadOnlyList<DccShapeStroke> SculptStrokes=>this.Strokes;
    public IReadOnlyList<Vector3> CurveControlPoints=>[..this.CurvePoints.Select(Point=>Point+this.AnchorOrigin)];
    /// <summary>粘土・カーブ・骨のどれかを、初めの状態から変えてあるか。</summary>
    public bool HasEdits=>this.Strokes.Count>0||this.CurveEdited||this.BoneOffsets.Count>0;

    public void SetMode(DccViewportEditMode NextMode){
        this.Mode=NextMode;
        this.ActiveCurveIndex=-1;
        this.ActiveBoneName=null;
        this.LastHitWorld=null;
        this.DragSurface=null;
    }

    public void ResetCurrentMode(){
        this.LastHitWorld=null;
        if(this.Mode==DccViewportEditMode.Sculpt){
            this.Strokes.Clear();
            this.StrokeMarks.Clear();
            this.BaseShape="sphere";
            this.BaseScale=1f;
            this.BaseBlend=0.22f;
        }else if(this.Mode==DccViewportEditMode.Curve3D){
            this.CurvePoints.Clear();
            this.CurvePoints.AddRange(InitialCurve);
            this.CurveEdited=false;
            this.ActiveCurveIndex=-1;
        }else if(this.Mode==DccViewportEditMode.BoneRig){
            this.BoneOffsets.Clear();
            this.ActiveBoneName=null;
        }
    }

    public bool TryBeginPointer(Vector3 RayOrigin,Vector3 RayDirection,Vector3 CameraForward){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero){return false;}
        this.DragPlaneNormal=NormalizeSafe(-CameraForward);
        if(this.DragPlaneNormal==Vector3.Zero){this.DragPlaneNormal=Vector3.UnitZ;}

        if(this.Mode==DccViewportEditMode.Sculpt){
            // ドラッグの間は、押し始めた時の形に当てる。盛った所へ重ねて盛ると、手前へ伸び続けてしまう。
            this.DragSurface=this.SculptRecipe().BuildSdf();
            var Before=this.Strokes.Count;
            if(!this.TryApplySculptRay(RayOrigin,Dir)){
                this.DragSurface=null;
                return false;
            }
            this.StrokeMarks.Add(Before);
            return true;
        }
        if(this.Mode==DccViewportEditMode.Curve3D){
            var HitIndex=this.FindNearestCurvePoint(RayOrigin,Dir,MathF.Max(0.1f,this.CurveRadius*1.5f));
            if(HitIndex<0){
                if(!IntersectPlane(RayOrigin,Dir,this.AnchorOrigin,this.DragPlaneNormal,out var Added)){return false;}
                this.CurvePoints.Add(Added-this.AnchorOrigin);
                this.CurveEdited=true;
                HitIndex=this.CurvePoints.Count-1;
            }
            this.ActiveCurveIndex=HitIndex;
            this.BeginPlaneDrag(this.CurvePoints[HitIndex]+this.AnchorOrigin,RayOrigin,Dir);
            return true;
        }
        if(this.Mode==DccViewportEditMode.BoneRig){
            var BestDist=0.22f;
            DccViewportBoneOverlay? Best=null;
            foreach(var Bone in this.GetBoneOverlays()){
                var Dist=DistancePointToRay(Bone.Tail,RayOrigin,Dir);
                if(Dist<BestDist){
                    BestDist=Dist;
                    Best=Bone;
                }
            }
            if(Best==null){return false;}
            this.ActiveBoneName=Best.BoneName;
            this.BeginPlaneDrag(Best.Tail,RayOrigin,Dir);
            return true;
        }
        return false;
    }

    public bool TryMovePointer(Vector3 RayOrigin,Vector3 RayDirection){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero){return false;}
        if(this.Mode==DccViewportEditMode.Sculpt){return this.TryDragSculpt(RayOrigin,Dir);}
        var MovesCurve=this.Mode==DccViewportEditMode.Curve3D&&this.ActiveCurveIndex>=0&&this.ActiveCurveIndex<this.CurvePoints.Count;
        if(!MovesCurve&&(this.Mode!=DccViewportEditMode.BoneRig||this.ActiveBoneName==null)){return false;}
        if(!IntersectPlane(RayOrigin,Dir,this.DragPlanePoint,this.DragPlaneNormal,out var Target)){Target=RayOrigin+Dir*this.DragDepth;}
        if(MovesCurve){
            this.CurvePoints[this.ActiveCurveIndex]=Target-this.AnchorOrigin;
            this.CurveEdited=true;
        }else{
            this.BoneOffsets.TryGetValue(this.ActiveBoneName!,out var Prev);
            this.BoneOffsets[this.ActiveBoneName!]=Prev+Target-this.DragPlanePoint;
            this.DragPlanePoint=Target;
        }
        this.LastHitWorld=Target;
        return true;
    }

    /// <summary>ドラッグだけを終える。選んだ点や骨は、強調して見せるために残す。</summary>
    public void EndPointer()=>this.DragSurface=null;

    /// <summary>形の表面の、押した所に 1 つ跡を付ける。形に当たらなければ何もしない。</summary>
    public bool TryApplySculptRay(Vector3 RayOrigin,Vector3 RayDirection){
        var Dir=NormalizeSafe(RayDirection);
        if(Dir==Vector3.Zero||this.Strokes.Count>=MaxStrokes){return false;}
        var Surface=this.DragSurface??this.SculptRecipe().BuildSdf();
        if(!TryHit(Surface,RayOrigin-this.AnchorOrigin,Dir,out var Hit)){return false;}
        // 玉の中心を面から沈める（削る時は浮かせる）と、強さの分だけ面から出る。
        var Sink=this.SculptRadius*(1f-Math.Clamp(this.SculptStrength,0.05f,1f));
        if(!this.SculptSubtract){Sink=-Sink;}
        this.Strokes.Add(new DccShapeStroke(Hit+Surface.SampleNormal(Hit)*Sink,this.SculptRadius,this.SculptSubtract));
        this.LastLocalHit=Hit;
        this.LastRay=(RayOrigin,Dir);
        this.LastHitWorld=Hit+this.AnchorOrigin;
        return true;
    }

    /// <summary>粘土の、最後に押してから離すまでの跡を取り消す。</summary>
    public bool UndoStrokes(){
        if(this.StrokeMarks.Count==0){return false;}
        var From=this.StrokeMarks[^1];
        this.StrokeMarks.RemoveAt(this.StrokeMarks.Count-1);
        this.Strokes.RemoveRange(From,this.Strokes.Count-From);
        this.LastHitWorld=null;
        return true;
    }

    /// <summary>選んだカーブの点を消す。選んでいなければ最後の点を消す。管には 2 点が要るので、それより減らさない。</summary>
    public bool RemoveCurvePoint(){
        if(this.CurvePoints.Count<=2){return false;}
        var Index=this.ActiveCurveIndex;
        if(Index<0||Index>=this.CurvePoints.Count){Index=this.CurvePoints.Count-1;}
        this.CurvePoints.RemoveAt(Index);
        this.ActiveCurveIndex=-1;
        this.CurveEdited=true;
        this.LastHitWorld=null;
        return true;
    }

    public IReadOnlyList<DccViewportBoneOverlay> GetBoneOverlays(){
        var BaseOrigin=new Vector3(this.AnchorOrigin.X,0f,this.AnchorOrigin.Z);
        var Bones=DccAutoRig.FitHumanoid(
            BaseOrigin+new Vector3(-this.CharWidth*0.5f,0f,-0.25f),
            BaseOrigin+new Vector3(this.CharWidth*0.5f,this.CharHeight,0.25f));
        var HipShift=this.BoneOffsets.GetValueOrDefault("Hips");
        var BaseFrame=new DccPoseFrame(
            0,
            BaseOrigin+new Vector3(0f,this.CharHeight*0.5f,0f)+HipShift,
            BaseOrigin+new Vector3(-this.CharWidth*0.22f,-0.02f,0f)+this.BoneOffsets.GetValueOrDefault("LeftFoot"),
            BaseOrigin+new Vector3(this.CharWidth*0.22f,-0.02f,0f)+this.BoneOffsets.GetValueOrDefault("RightFoot"),
            LeftPlanted:true,
            RightPlanted:true,
            TorsoPitchDegrees:0f);
        var Grounded=this.GroundFeet?DccMotionEngine.ApplyFootGrounding([BaseFrame],0f)[0]:BaseFrame;
        var GroundDeltaY=Grounded.HipPosition.Y-(BaseOrigin.Y+this.CharHeight*0.5f);

        var Result=new List<DccViewportBoneOverlay>(Bones.Count);
        foreach(var Bone in Bones){
            var HeadOffset=Vector3.Zero;
            if(Bone.ParentIndex>=0){HeadOffset=this.BoneOffsets.GetValueOrDefault(Bones[Bone.ParentIndex].Name);}
            var Head=Bone.Head+HeadOffset+new Vector3(0f,GroundDeltaY,0f);
            var Tail=Bone.Tail+this.BoneOffsets.GetValueOrDefault(Bone.Name)+new Vector3(0f,GroundDeltaY,0f);
            if(this.GroundFeet){
                Head=Head with{Y=MathF.Max(0f,Head.Y)};
                Tail=Tail with{Y=MathF.Max(0f,Tail.Y)};
            }
            Result.Add(new DccViewportBoneOverlay(Bone.Name,Head,Tail,string.Equals(Bone.Name,this.ActiveBoneName,StringComparison.Ordinal)));
        }
        return Result;
    }

    /// <summary>今編集している粘土かカーブの編集データ。</summary>
    public DccShapeRecipe ToShape(string Name){
        if(this.Mode==DccViewportEditMode.Curve3D){
            return new DccShapeRecipe{Name=Name,Kind=DccShapeKind.Curve,Anchor=this.AnchorOrigin,CurvePoints=[..this.CurvePoints],CurveRadius=this.CurveRadius};
        }
        var Recipe=this.SculptRecipe();
        Recipe.Name=Name;
        Recipe.Anchor=this.AnchorOrigin;
        return Recipe;
    }

    /// <summary>保存した粘土かカーブを開き、その種類の編集に切り替える。</summary>
    public void Open(DccShapeRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        if(Recipe.Kind==DccShapeKind.Parts){throw new InvalidOperationException(T("パーツを合体した形は、造形の「パーツ合体・くり抜き」で開いてください。","Open a merged-part shape with “Merge and cut parts” in sculpting.","Abra las formas de piezas unidas con «Unir y recortar piezas» en modelado.","零件合并形状请用造型中的“零件合并与挖空”打开。","파츠를 합친 형태는 조형의 ‘파츠 합치기·파내기’에서 여세요."));}
        this.AnchorOrigin=Recipe.Anchor;
        if(Recipe.Kind==DccShapeKind.Curve){
            if(Recipe.CurvePoints.Count<2){throw new InvalidDataException(T("カーブの点が足りません。","The curve does not have enough points.","La curva no tiene suficientes puntos.","曲线点数不足。","곡선의 점이 부족합니다."));}
            this.SetMode(DccViewportEditMode.Curve3D);
            this.CurvePoints.Clear();
            this.CurvePoints.AddRange(Recipe.CurvePoints);
            this.CurveRadius=Recipe.CurveRadius;
            this.CurveEdited=true;
            return;
        }
        this.SetMode(DccViewportEditMode.Sculpt);
        this.Strokes.Clear();
        this.Strokes.AddRange(Recipe.Strokes);
        this.StrokeMarks.Clear();
        this.BaseShape=Recipe.BaseShape;
        this.BaseScale=Recipe.Scale;
        this.BaseBlend=Recipe.Blend;
    }

    public DccPoseRecipe ToPose(string Name)=>new(){
        Name=Name,Height=this.CharHeight,Width=this.CharWidth,GroundFeet=this.GroundFeet,
        Offsets=new(this.BoneOffsets,StringComparer.Ordinal)
    };

    public void Open(DccPoseRecipe Recipe){
        ArgumentNullException.ThrowIfNull(Recipe);
        this.SetMode(DccViewportEditMode.BoneRig);
        this.CharHeight=Recipe.Height;
        this.CharWidth=Recipe.Width;
        this.GroundFeet=Recipe.GroundFeet;
        this.BoneOffsets.Clear();
        foreach(var (Bone,Offset) in Recipe.Offsets){this.BoneOffsets[Bone]=Offset;}
    }

    public DccMeshData BuildCurrentMesh()=>this.ToShape("Current").BuildMesh();

    public string BuildSummary()=>this.Mode switch{
        DccViewportEditMode.Sculpt=>T($"粘土 · 跡 {this.Strokes.Count} / {MaxStrokes} · {(this.SculptSubtract?T("削る","Carve","Quitar","削减","깎기"):T("盛る","Add","Añadir","堆叠","쌓기"))} · 太さ {this.SculptRadius:0.00} m · 強さ {this.SculptStrength:0.00}",$"Clay · strokes {this.Strokes.Count} / {MaxStrokes} · {(this.SculptSubtract?T("削る","Carve","Quitar","削减","깎기"):T("盛る","Add","Añadir","堆叠","쌓기"))} · width {this.SculptRadius:0.00} m · strength {this.SculptStrength:0.00}",$"Arcilla · trazos {this.Strokes.Count} / {MaxStrokes} · {(this.SculptSubtract?T("削る","Carve","Quitar","削减","깎기"):T("盛る","Add","Añadir","堆叠","쌓기"))} · grosor {this.SculptRadius:0.00} m · fuerza {this.SculptStrength:0.00}",$"黏土 · 笔迹 {this.Strokes.Count} / {MaxStrokes} · {(this.SculptSubtract?T("削る","Carve","Quitar","削减","깎기"):T("盛る","Add","Añadir","堆叠","쌓기"))} · 粗细 {this.SculptRadius:0.00} m · 强度 {this.SculptStrength:0.00}",$"점토 · 자국 {this.Strokes.Count} / {MaxStrokes} · {(this.SculptSubtract?T("削る","Carve","Quitar","削减","깎기"):T("盛る","Add","Añadir","堆叠","쌓기"))} · 굵기 {this.SculptRadius:0.00} m · 세기 {this.SculptStrength:0.00}"),
        DccViewportEditMode.Curve3D=>T($"カーブ · 点 {this.CurvePoints.Count} · 太さ {this.CurveRadius:0.00} m（点をドラッグで動かす。何もない所を押すと点を足す）",$"Curve · points {this.CurvePoints.Count} · width {this.CurveRadius:0.00} m (drag a point to move it; click empty space to add one)",$"Curva · puntos {this.CurvePoints.Count} · grosor {this.CurveRadius:0.00} m (arrastre un punto para moverlo; pulse en vacío para añadir)",$"曲线 · 点 {this.CurvePoints.Count} · 粗细 {this.CurveRadius:0.00} m（拖动点移动；点击空白处添加点）",$"곡선 · 점 {this.CurvePoints.Count} · 굵기 {this.CurveRadius:0.00} m(점을 끌어 옮기고, 빈 곳을 누르면 점 추가)"),
        DccViewportEditMode.BoneRig=>T($"骨 · 選択 {this.ActiveBoneName??T("なし","None","Ninguno","无","없음")} · 動かした骨 {this.BoneOffsets.Count} · 足を床に付ける {(this.GroundFeet?T("オン","On","Sí","开","켬"):T("オフ","Off","No","关","끔"))}",$"Bones · selected {this.ActiveBoneName??T("なし","None","Ninguno","无","없음")} · moved bones {this.BoneOffsets.Count} · feet on floor {(this.GroundFeet?T("オン","On","Sí","开","켬"):T("オフ","Off","No","关","끔"))}",$"Huesos · elegido {this.ActiveBoneName??T("なし","None","Ninguno","无","없음")} · huesos movidos {this.BoneOffsets.Count} · pies en el suelo {(this.GroundFeet?T("オン","On","Sí","开","켬"):T("オフ","Off","No","关","끔"))}",$"骨骼 · 选中 {this.ActiveBoneName??T("なし","None","Ninguno","无","없음")} · 移动过的骨骼 {this.BoneOffsets.Count} · 脚贴地 {(this.GroundFeet?T("オン","On","Sí","开","켬"):T("オフ","Off","No","关","끔"))}",$"뼈 · 선택 {this.ActiveBoneName??T("なし","None","Ninguno","无","없음")} · 움직인 뼈 {this.BoneOffsets.Count} · 발을 바닥에 붙임 {(this.GroundFeet?T("オン","On","Sí","开","켬"):T("オフ","Off","No","关","끔"))}"),
        _=>T("直接編集を終えています","Direct editing has ended","La edición directa ha terminado","直接编辑已结束","직접 편집을 끝냈습니다"),
    };

    private DccShapeRecipe SculptRecipe()=>new(){
        Name="Current",Kind=DccShapeKind.Sculpt,BaseShape=this.BaseShape,Scale=this.BaseScale,Blend=this.BaseBlend,Strokes=[..this.Strokes]
    };

    /// <summary>動いた分だけ跡を足す。近すぎる所には足さず、速く動かして空いた間は埋める。</summary>
    private bool TryDragSculpt(Vector3 RayOrigin,Vector3 Dir){
        if(this.DragSurface==null||!TryHit(this.DragSurface,RayOrigin-this.AnchorOrigin,Dir,out var Hit)){return false;}
        var Moved=Vector3.Distance(Hit,this.LastLocalHit);
        if(Moved<this.SculptRadius*0.35f){return false;}
        var Start=this.LastRay;
        var Steps=1;
        if(Moved>this.SculptRadius){Steps=Math.Min(24,(int)MathF.Ceiling(Moved/(this.SculptRadius*0.6f)));}
        var Added=false;
        for(var Step=1;Step<=Steps;Step++){
            var Share=Step/(float)Steps;
            Added|=this.TryApplySculptRay(Vector3.Lerp(Start.Origin,RayOrigin,Share),Vector3.Lerp(Start.Direction,Dir,Share));
        }
        return Added;
    }

    private void BeginPlaneDrag(Vector3 Point,Vector3 RayOrigin,Vector3 Dir){
        this.DragPlanePoint=Point;
        this.DragDepth=MathF.Max(0.5f,Vector3.Dot(Point-RayOrigin,Dir));
        this.LastHitWorld=Point;
    }

    /// <summary>線を、形までの距離ずつ進めて表面に当てる。</summary>
    private static bool TryHit(DccSdfNode Surface,Vector3 Origin,Vector3 Dir,out Vector3 Hit){
        var Travelled=0f;
        // 形は中心の近くにしかないので、遠くから見ている時は、近くまでを一度に進む。
        var ToCenter=Vector3.Dot(-Origin,Dir);
        var Farthest=MathF.Max(ToCenter,0f)+40f;
        for(var Step=0;Step<256&&Travelled<Farthest;Step++){
            var Point=Origin+Dir*Travelled;
            var Distance=Surface.Sample(Point);
            if(Distance<0.002f){
                Hit=Point;
                return Step>0;
            }
            Travelled+=MathF.Max(Distance*0.9f,0.001f);
        }
        Hit=default;
        return false;
    }

    private int FindNearestCurvePoint(Vector3 RayOrigin,Vector3 RayDir,float MaxDistance){
        var BestIndex=-1;
        var BestDist=MaxDistance;
        for(var I=0;I<this.CurvePoints.Count;I++){
            var Dist=DistancePointToRay(this.CurvePoints[I]+this.AnchorOrigin,RayOrigin,RayDir);
            if(Dist<BestDist){
                BestDist=Dist;
                BestIndex=I;
            }
        }
        return BestIndex;
    }

    private static Vector3 NormalizeSafe(Vector3 V){
        var Len=V.Length();
        if(Len>1e-6f){return V/Len;}
        return Vector3.Zero;
    }

    private static float DistancePointToRay(Vector3 Point,Vector3 RayOrigin,Vector3 RayDir){
        var Proj=MathF.Max(0f,Vector3.Dot(Point-RayOrigin,RayDir));
        return Vector3.Distance(Point,RayOrigin+RayDir*Proj);
    }

    private static bool IntersectPlane(Vector3 RayOrigin,Vector3 RayDir,Vector3 PlanePoint,Vector3 PlaneNormal,out Vector3 Hit){
        Hit=PlanePoint;
        var Denom=Vector3.Dot(RayDir,PlaneNormal);
        if(MathF.Abs(Denom)<1e-5f){return false;}
        var T=Vector3.Dot(PlanePoint-RayOrigin,PlaneNormal)/Denom;
        if(T<=0.05f){return false;}
        Hit=RayOrigin+RayDir*T;
        return true;
    }
}
