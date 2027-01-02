using System.Numerics;
using System.Text.Json;
using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// 空と連動する太陽を動かすギズモ。3D 画面の右下に出し、左右で向き、上下で高さを変える。
/// 保存するのは光源の回転だけで、空の色、影、明るさはその向きから計算する。
/// </summary>
public sealed partial class StudioPage{
    /// <summary>1 ピクセルで回す角度。</summary>
    private const float SunTurnPerPixel=.01f;
    private const double SunStaysSeconds=3;

    private double SunUntil=double.NegativeInfinity;
    private bool SunByKey,SunDragging,SunDrawn;
    private readonly object SunCursorOwner=new();
    private Point? SunFrom;
    private Vector2 SunTurn;
    private (string Id,JsonElement Value)? SunEdit;

    private bool SunShown=>this.SceneGeometry?.SkySun is {} Sun&&this.NavigationPreview.IsWebGpuInitialized==true&&
        (this.ActiveNodeId==Sun||this.SunByKey||this.SunDragging||UiMotion.Now<this.SunUntil);
    /// <summary>ギズモの中心と半径。画面が狭いときは小さくする。</summary>
    private (Vector2 Center,float Radius) SunPlace(){
        var (Width,Height)=((float)this.NavigationPreview.ActualWidth,(float)this.NavigationPreview.ActualHeight);
        var Radius=MathF.Min((float)UiScale.Size(46),MathF.Min(Width*.12f,Height*.13f));
        return (new(Width-Radius*2.35f,Height-Radius*2.1f-(float)UiScale.Row),Radius);
    }

    // ---- 操作 ----

    /// <summary>「探す」から出す。キーが届かない環境でも太陽を動かせるようにする。</summary>
    private void ShowSun(){
        if(this.SceneGeometry?.SkySun==null){this.Status.Text=T("このシーンには、空と連動する太陽がありません。","This scene has no sky-linked sun.","Esta escena no tiene un sol ligado al cielo.","此场景没有与天空联动的太阳。","이 씬에는 하늘과 연동하는 태양이 없습니다.");return;}
        this.SetViewportMode(true);
        this.NavigationPreview.InputHost.Focus(FocusState.Programmatic);
        this.SunUntil=UiMotion.Now+15;
        this.Status.Text=T("右下のギズモをドラッグすると、太陽が動きます。左右で向き、上下で高さが変わります。","Drag the gizmo at the bottom right to move the sun. Left/right changes direction, up/down height.","Arrastra el gizmo abajo a la derecha para mover el sol: horizontal cambia la dirección, vertical la altura.","拖动右下角的控制器可移动太阳。左右改变方向，上下改变高度。","오른쪽 아래 기즈모를 끌면 태양이 움직입니다. 좌우는 방향, 상하는 높이입니다.");
        this.DrawGizmo();
    }
    private void HoldSun(){
        if(this.SunByKey){return;}
        if(this.SceneGeometry?.SkySun==null){this.Status.Text=T("このシーンには、空と連動する太陽がありません。","This scene has no sky-linked sun.","Esta escena no tiene un sol ligado al cielo.","此场景没有与天空联动的太阳。","이 씬에는 하늘과 연동하는 태양이 없습니다.");return;}
        this.SunByKey=true;
        this.SunFrom=null;
        this.BeginSun();
        this.Status.Text=T("Ctrl を押したまま、マウスを動かすと太陽が動きます。","Move the mouse while holding Ctrl to move the sun.","Mueve el ratón manteniendo Ctrl para mover el sol.","按住 Ctrl 移动鼠标即可移动太阳。","Ctrl을 누른 채 마우스를 움직이면 태양이 움직입니다.");
    }
    private void ReleaseSunKey(){
        if(!this.SunByKey){return;}
        this.SunByKey=false;
        this.EndSun();
    }
    private bool BeginSunDrag(PointerRoutedEventArgs Args,Point At){
        if(!this.SunShown||this.SunByKey){return false;}
        var (Center,Radius)=this.SunPlace();
        if(Vector2.Distance(new((float)At.X,(float)At.Y),Center)>Radius*1.5f||!this.NavigationPreview.InputHost.CapturePointer(Args.Pointer)){return false;}
        this.SunDragging=true;
        this.SunFrom=At;
        this.NavigationPreview.BeginCursorLock(this.SunCursorOwner);
        this.BeginSun();
        Args.Handled=true;
        return true;
    }
    private void BeginSun(){
        this.SunTurn=default;
        this.SunEdit=null;
        this.NavigationPreview.Adjusting=true;
        this.DrawGizmo();
    }
    /// <summary>太陽を動かしている間は真を返す。ほかの操作へは渡さない。</summary>
    private bool MoveSun(Point At){
        if(!this.SunByKey&&!this.SunDragging){return false;}
        float Dx=0,Dy=0;
        var UsedLock=false;
        if(this.SunDragging){
            (Dx,Dy,UsedLock)=this.NavigationPreview.ConsumeCursorLockDelta(this.SunCursorOwner);
            if(UsedLock&&Dx==0&&Dy==0){return true;}
        }
        if(this.SunFrom is {} From&&this.SceneGeometry?.SkySun is {} Sun&&this.CreateGizmo(this.GizmoScene,Sun) is {} Scene){
            if(!UsedLock){(Dx,Dy)=((float)(At.X-From.X),(float)(At.Y-From.Y));}
            this.SunTurn+=new Vector2(Dx,Dy)*SunTurnPerPixel;
            if(Scene.TurnLight(Sun,this.SunTurn.X,this.SunTurn.Y) is {} Turned){
                this.SunTurn.Y=Turned.Pitch;
                this.SunEdit=(Sun,Turned.Value);
                this.DragValue=Scene.Override(Sun,"Rotation",Turned.Value);
                this.NavigationPreview.Preview(null,-Turned.Forward);
                this.LabelGizmo();
            }else{
                this.Status.Text=T("この太陽には Transform がないため、動かせません。","This sun has no Transform and cannot be moved.","Este sol no tiene Transform y no se puede mover.","此太阳没有 Transform，无法移动。","이 태양에는 Transform이 없어 움직일 수 없습니다.");
            }
        }
        if(!UsedLock){this.SunFrom=At;}
        return true;
    }
    private void EndSun(){
        this.SunUntil=UiMotion.Now+SunStaysSeconds;
        this.DragValue=null;
        var Before=this.ViewportDocument;
        if(this.SunEdit is {} Edit){
            this.SunEdit=null;
            this.Command(this.NavigationPreview.InputHost,()=>{
                var Scene=this.SceneForEdit();
                var Detail=this.DescribeSun();
                // 選んでいた物は、そのまま選んでおく。
                this.ShowSceneEdit(Scene,SceneEditing.SetTransform(Scene,Edit.Id,"Rotation",Edit.Value),this.ActiveNodeId??Edit.Id,"light",T("太陽の向きを変更","Change sun direction","Cambiar dirección del sol","更改太阳方向","태양 방향 변경"),Detail);
                this.Status.Text=T("太陽を ","Sun set to ","Sol ajustado a ","太阳已设为 ","태양을 ")+Detail+T(" にしました。",".",".","。","(으)로 바꿨습니다.");
            });
        }
        if(this.ViewportDocument==Before){this.NavigationPreview.Preview(null);}
        this.FinishGizmoDrag();
    }
    private bool EndSunDrag(PointerRoutedEventArgs Args){
        if(!this.SunDragging){return false;}
        this.SunDragging=false;
        this.NavigationPreview.EndCursorLock(this.SunCursorOwner);
        this.NavigationPreview.InputHost.ReleasePointerCapture(Args.Pointer);
        Args.Handled=true;
        this.EndSun();
        return true;
    }
    private void CancelSun(){
        if(!this.SunDragging&&!this.SunByKey){return;}
        this.SunDragging=false;
        this.NavigationPreview.EndCursorLock(this.SunCursorOwner);
        this.SunByKey=false;
        this.SunEdit=null;
        this.EndSun();
    }
    /// <summary>Ctrl+L の後の数秒が過ぎたら、ギズモを消す。</summary>
    private void AnimateSun(){
        if(this.SunShown!=this.SunDrawn){this.DrawGizmo();}
    }

    // ---- 見た目 ----

    private string DescribeSun(){
        var Toward=this.NavigationPreview.TowardLight;
        var Height=Math.Round(Math.Asin(Math.Clamp(Toward.Y,-1,1))*180/Math.PI);
        // 向きは、F を 0° とし、R へ向かう角度。
        var Heading=(Math.Round(Math.Atan2(Toward.X,Toward.Z)*180/Math.PI)+360)%360;
        return T($"高さ {Height}°　向き {Heading}°",$"Height {Height}°　Heading {Heading}°",$"Altura {Height}°　Dirección {Heading}°",$"高度 {Height}°　方向 {Heading}°",$"높이 {Height}°　방향 {Heading}°");
    }
    private void LabelSun(){
        this.SunDrawn=this.SunShown;
        const int Slot=3;
        if(!this.SunDrawn){
            if(this.GizmoCanvas.Children.Count>Slot){this.GizmoCanvas.Children[Slot].Visibility=Visibility.Collapsed;}
            return;
        }
        var (Center,Radius)=this.SunPlace();
        SceneGizmoOverlay.Put(this.GizmoCanvas,Slot,this.DescribeSun(),
            new(Center.X,Math.Min(this.NavigationPreview.ActualHeight-UiScale.Line,Center.Y+Radius*1.62)),UiScale.Text,0xFFFFFF);
    }

    /// <summary>水平の円、縦の半円、世界の軸、光の来る向きの矢印を描く。</summary>
    private void DrawSun(SceneMarks Marks){
        if(!this.SunShown){return;}
        var (Center,Radius)=this.SunPlace();
        var View=this.NavigationPreview.ViewPose.Rotation;
        var Back=Quaternion.Inverse(View);
        Vector2 At(Vector3 World){
            var Local=Vector3.Transform(World,Back);
            var Zoom=Radius*5/(5+Local.Z);
            return (Center+new Vector2(Local.X,-Local.Y)*Zoom)*Marks.Scale;
        }
        void Path(IEnumerable<Vector3> Points,uint Rgb,float Width,float Alpha=1)=>Marks.Flat(Points.Select(At),Width,new(Rgb,Alpha),Rimmed:true);
        void Arrow(Vector3 From,Vector3 To,MarkColor Color,float Width){
            var (A,B)=(At(From),At(To));
            var Length=Vector2.Distance(A,B);
            if(Length<1){return;}
            var Neck=Vector2.Lerp(B,A,MathF.Min(1,Radius*.24f*Marks.Scale/Length));
            Marks.Flat([A,Neck],Width,Color,Rimmed:true);
            Marks.Flat([Neck,B],Radius*.22f,Color,0,Rimmed:true);
        }
        IEnumerable<Vector3> Round(Vector3 A,Vector3 B,float Size,float From=0,float To=MathF.Tau)=>
            SceneGizmoOverlay.Arc(Angle=>(A*MathF.Cos(Angle)+B*MathF.Sin(Angle))*Size,From,To);
        var (R,U,F)=(Vector3.UnitX,Vector3.UnitY,Vector3.UnitZ);
        var Axes=SceneGizmoOverlay.AxisColors;
        Path(Round(F,R,1),Axes[1],2.5f);
        foreach(var Part in new[]{.75f,.5f,.25f}){Path(Round(F,R,Part),Axes[1],1,Part*.8f);}
        Path(Round(U,F,1,-MathF.PI/2,MathF.PI/2),Axes[0],1.5f);
        Path(Round(U,R,1,-MathF.PI/2,MathF.PI/2),Axes[2],1.5f);
        Arrow(default,R,new(Axes[0]),2.5f);
        Arrow(default,U,new(Axes[1]),2.5f);
        Arrow(default,F,new(Axes[2]),2.5f);
        var Toward=this.NavigationPreview.TowardLight;
        // 中心から、光の向きを R・F・U に分けてたどる細い線。
        Path([default,new(Toward.X,0,0)],Axes[0],1.5f);
        Path([new(Toward.X,0,0),new(Toward.X,0,Toward.Z)],Axes[2],1.5f);
        Path([new(Toward.X,0,Toward.Z),Toward],Axes[1],1.5f);
        var Tint=(Toward*.5f+new Vector3(.5f))*255;
        var (Far,Near)=(Toward*2.25f,Toward*1.25f);
        Arrow(Far,Near,new((uint)Tint.X<<16|(uint)Tint.Y<<8|(uint)Tint.Z),4);
        // 矢印の上を、光の進む向きに短い線が流れる。
        if(!UiMotion.Enabled||this.EditingByDrag){return;}
        var (Start,End)=(At(Far),At(Near));
        var Total=Vector2.Distance(Start,End)/Marks.Scale;
        if(Total<1){return;}
        for(var From=(float)(UiMotion.Now%1.2/1.2)*17-17;From<Total;From+=17){
            var (A,B)=(Math.Clamp(From,0,Total)/Total,Math.Clamp(From+5,0,Total)/Total);
            if(B>A){Marks.Flat([Vector2.Lerp(Start,End,A),Vector2.Lerp(Start,End,B)],2,new(0xFFFFFF));}
        }
    }

    /// <summary>空と連動しない平行光源。場所に意味がないので、光の向きを 3D 矢印で示す。</summary>
    private static void DrawLightArrow(SceneMarks Marks,SceneGizmo Gizmo){
        var From=Gizmo.Origin;
        var Len=Gizmo.Length;
        var Along=Gizmo.Facing*Len*1.7f;
        var Color=new MarkColor(0xFFF1B8);
        Marks.Gizmo3D.Cylinder(From,From+Along*.86f,Len*.024f,14,Color);
        Marks.Gizmo3D.Cone(From+Along*.84f,From+Along,Len*.076f,18,Color);
    }
    /// <summary>詳細の欄に、空との関係を出す。</summary>
    private void ShowSunNotice(){
        this.SunNotice.Visibility=Visibility.Collapsed;
        if(this.ActiveNodeId is not {} Id||this.SceneGeometry is not {} Scene||!Scene.Lights.Contains(Id)){return;}
        this.SunNotice.Text=T("空と連動していません。明るい平行光源が 1 つだけ、空の太陽になります。","Not linked to the sky. The single bright directional light is used as the sky's sun.","Sin ligar al cielo. Solo una luz direccional brillante actúa como sol del cielo.","未与天空联动。仅有的一个明亮平行光会成为天空的太阳。","하늘과 연동하지 않습니다. 밝은 평행광 하나만 하늘의 태양이 됩니다.");
        if(Scene.SkySun==Id){this.SunNotice.Text=T("空の太陽として連動中。右下のギズモか、Ctrl+L で動かせます。","Linked as the sky's sun. Move it with the bottom-right gizmo or Ctrl+L.","Ligado como sol del cielo. Muévelo con el gizmo abajo a la derecha o Ctrl+L.","已作为天空太阳联动。可用右下控制器或 Ctrl+L 移动。","하늘의 태양으로 연동 중. 오른쪽 아래 기즈모나 Ctrl+L로 움직일 수 있습니다.");}
        else if(Scene.AtmosphereRadiance==null){this.SunNotice.Text=T("このシーンには空がないため、太陽としては連動していません。","This scene has no sky, so it is not linked as a sun.","Esta escena no tiene cielo; no se liga como sol.","此场景没有天空，因此未作为太阳联动。","이 씬에는 하늘이 없어 태양으로 연동하지 않습니다.");}
        this.SunNotice.Visibility=Visibility.Visible;
    }
}
