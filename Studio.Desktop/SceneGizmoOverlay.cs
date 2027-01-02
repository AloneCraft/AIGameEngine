using System.Globalization;
using System.Numerics;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// ギズモの見た目。線、面、軸の名前（R・U・F）は 3D 画面と同じコマに描くので、視点を動かしてもずれない。
/// 角度や「視点右」などのドラッグ中の説明だけを UI で重ねる。
/// </summary>
internal static class SceneGizmoOverlay{
    internal static readonly string[] Names=["R","U","F"];
    internal static readonly uint[] AxisColors=[0xFF7A90,0x8BE08B,0x7DB2FF];
    internal const uint Held=0xFFE45C;

    /// <summary>角度を弧の点の数に変える。1 辺を約 5° にし、輪を滑らかに見せる。</summary>
    internal static Vector3[] Arc(Func<float,Vector3> Point,float From,float To){
        var Steps=Math.Max(2,(int)MathF.Ceiling(MathF.Abs(To-From)/.09f));
        return Enumerable.Range(0,Steps+1).Select(Step=>Point(From+(To-From)*Step/Steps)).ToArray();
    }

    internal static void Draw(SceneMarks Marks,SceneGizmo Gizmo){
        Marks.SetCue(Gizmo.Mode,Gizmo.Direction);
        DrawNames(Marks,Gizmo);
        if(Gizmo.ViewSpace&&Gizmo.Mode=="Position"){DrawViewMove(Marks.Gizmo3D,Gizmo);return;}
        if(Gizmo.ViewSpace&&Gizmo.Mode=="Rotation"){DrawViewTurn(Marks.Gizmo3D,Gizmo);return;}
        if(Gizmo.Mode=="Rotation"){DrawTurn(Marks.Gizmo3D,Gizmo);}else{DrawAxes(Marks.Gizmo3D,Gizmo);}
    }

    /// <summary>軸の名前の線。横と縦を 0〜1 とし、上が 0。</summary>
    private static readonly Vector2[][][] Letters=[
        [[new(0,1),new(0,0),new(.7f,0),new(1,.15f),new(1,.38f),new(.7f,.52f),new(0,.52f)],[new(.5f,.52f),new(1,1)]],
        [[new(0,0),new(0,.7f),new(.22f,1),new(.78f,1),new(1,.7f),new(1,0)]],
        [[new(1,0),new(0,0),new(0,1)],[new(0,.5f),new(.8f,.5f)]],
    ];

    /// <summary>待っている間は 3 軸の名前を、軸をつかんで動かしている間はその軸の名前を出す。回している間と視点の向きの操作は、説明の文字を UI が出す。</summary>
    private static void DrawNames(SceneMarks Marks,SceneGizmo Gizmo){
        if(Gizmo.ViewSpace&&Gizmo.Mode is "Position" or "Rotation"){return;}
        if(Gizmo.Active>=0){
            if(Gizmo.Active<=2&&Gizmo.Mode!="Rotation"){
                DrawName(Marks,Gizmo.Active,Gizmo.Origin+Gizmo.Shift+Gizmo.Direction(Gizmo.Active)*Gizmo.Length*1.16f,Held);
            }
            return;
        }
        for(var Index=0;Index<3;Index++){
            Vector3 At;
            if(Gizmo.Mode=="Rotation"){
                var (From,To)=Gizmo.Quarter(Index);
                At=Gizmo.OnRing(Index,(From+To)*.5f,1.16f);
            }else{
                At=Gizmo.Tip(Index)+Gizmo.Direction(Index)*Gizmo.Length*.16f;
            }
            var Color=AxisColors[Index];
            if(Gizmo.Hover==Index){Color=Held;}
            DrawName(Marks,Index,At,Color);
        }
    }

    private static void DrawName(SceneMarks Marks,int Axis,Vector3 World,uint Rgb){
        if(Marks.Project(World) is not {} Center){return;}
        var Height=(float)UiScale.Text*.74f*Marks.Scale;
        var Size=new Vector2(Height*.68f,Height);
        var Corner=Center-Size*.5f;
        foreach(var Stroke in Letters[Axis]){
            Marks.Flat(Stroke.Select(Point=>Corner+Point*Size),1.8f,new(Rgb),Rimmed:true);
        }
    }

    private static void DrawAxes(SceneGizmo3D Mesh,SceneGizmo Gizmo){
        var From=Gizmo.Origin+Gizmo.Shift;
        var Len=Gizmo.Length;
        var Active=Gizmo.Active;
        var Hover=Gizmo.Hover;
        // 拡縮はピボット位置に白い 3D 立方体（全方向スケール）。移動はジョイント球。
        if(Gizmo.Mode=="Scale"){
            var CenterHighlight=Active==6||Active<0&&Hover==6;
            var CenterColor=new MarkColor(CenterHighlight?Held:0xFFFFFF,Active>=0&&Active!=6?.35f:1f);
            var Half=Len*(CenterHighlight?.088f:.076f);
            Mesh.Box(From,Gizmo.Direction(0),Gizmo.Direction(1),Gizmo.Direction(2),new(Half),CenterColor);
        }else{
            Mesh.Sphere(From,Len*.056f,14,10,new(0xE0DCEB));
        }

        // 単軸（0=R, 1=U, 2=F）
        for(var Index=0;Index<3;Index++){
            var Dir=Gizmo.Direction(Index);
            var Along=Dir*Len;
            var Highlight=Active==Index||Active<0&&Hover==Index
                ||Active is >=3 and <=5&&(SceneGizmo.Planes[Active-3].A==Index||SceneGizmo.Planes[Active-3].B==Index)
                ||Active<0&&Hover is >=3 and <=5&&(SceneGizmo.Planes[Hover-3].A==Index||SceneGizmo.Planes[Hover-3].B==Index)
                ||Gizmo.Mode=="Scale"&&(Active==6||Active<0&&Hover==6);
            var Dim=Active>=0&&!Highlight;
            var Color=new MarkColor(Highlight?Held:AxisColors[Index],Dim?.35f:1f);
            var Thick=Highlight?1.22f:1f;
            if(Gizmo.Mode=="Scale"){
                Mesh.Cylinder(From,From+Along*.86f,Len*.022f*Thick,16,Color);
                var AxisU=Gizmo.Direction((Index+1)%3);
                var AxisV=Gizmo.Direction((Index+2)%3);
                var Half=Len*.072f*Thick;
                Mesh.Box(From+Along*.92f,Dir,AxisU,AxisV,new(Half),Color);
            }else{
                Mesh.Cylinder(From,From+Along*.78f,Len*.022f*Thick,16,Color);
                Mesh.Cone(From+Along*.76f,From+Along,Len*.068f*Thick,20,Color);
            }
        }

        // 2 軸平面ハンドル（3=RF, 4=FU, 5=UR）
        var Min=Len*SceneGizmo.PlaneMin;
        var Max=Len*SceneGizmo.PlaneMax;
        for(var PIdx=0;PIdx<3;PIdx++){
            var PlaneAxis=3+PIdx;
            var P=SceneGizmo.Planes[PIdx];
            var Da=Gizmo.Direction(P.A);
            var Db=Gizmo.Direction(P.B);
            var Highlight=Active==PlaneAxis||Active<0&&Hover==PlaneAxis;
            var Dim=Active>=0&&!Highlight;
            var BaseRgb=AxisColors[P.Normal];
            var Q0=From+Da*Min+Db*Min;
            var Q1=From+Da*Max+Db*Min;
            var Q2=From+Da*Max+Db*Max;
            var Q3=From+Da*Min+Db*Max;
            Mesh.Quad(Q0,Q1,Q2,Q3,new(Highlight?Held:BaseRgb,Highlight?.45f:Dim?.10f:.24f));
            var EdgeColor=new MarkColor(Highlight?Held:BaseRgb,Dim?.3f:1f);
            var EdgeR=Len*(Highlight?.016f:.011f);
            Mesh.Cylinder(Q1,Q2,EdgeR,8,EdgeColor);
            Mesh.Cylinder(Q2,Q3,EdgeR,8,EdgeColor);
        }
    }

    /// <summary>Shift+Ctrl 押下中の移動ギズモ。視点の左右・上下と中央平面だけを表示（奥行軸なし）。</summary>
    private static void DrawViewMove(SceneGizmo3D Mesh,SceneGizmo Gizmo){
        var From=Gizmo.Origin+Gizmo.Shift;
        var Len=Gizmo.Length;
        var Active=Gizmo.Active;
        var Hover=Gizmo.Hover;
        var Right=Gizmo.ViewRight;
        var Up=Gizmo.ViewUp;

        var CenterHighlight=Active==6||Active<0&&Hover==6;
        var Half=Len*(CenterHighlight?.11f:.09f);
        Mesh.Quad(From-Right*Half-Up*Half,From+Right*Half-Up*Half,From+Right*Half+Up*Half,From-Right*Half+Up*Half,
            new(CenterHighlight?Held:0xFFFFFF,CenterHighlight?.48f:.26f));
        var FrameColor=new MarkColor(CenterHighlight?Held:0xFFFFFF);
        var Fr=Len*.014f;
        Mesh.Cylinder(From-Right*Half-Up*Half,From+Right*Half-Up*Half,Fr,8,FrameColor);
        Mesh.Cylinder(From+Right*Half-Up*Half,From+Right*Half+Up*Half,Fr,8,FrameColor);
        Mesh.Cylinder(From+Right*Half+Up*Half,From-Right*Half+Up*Half,Fr,8,FrameColor);
        Mesh.Cylinder(From-Right*Half+Up*Half,From-Right*Half-Up*Half,Fr,8,FrameColor);

        foreach(var (AxisId,Dir,Rgb) in new[]{(7,Right,AxisColors[0]),(8,Up,AxisColors[1])}){
            var Highlight=Active==AxisId||Active==6||Active<0&&(Hover==AxisId||Hover==6);
            var Dim=Active>=0&&!Highlight;
            var Color=new MarkColor(Highlight?Held:Rgb,Dim?.35f:1f);
            var Thick=Highlight?1.22f:1f;
            Mesh.Cylinder(From,From+Dir*(Len*.78f),Len*.022f*Thick,16,Color);
            Mesh.Cone(From+Dir*(Len*.76f),From+Dir*Len,Len*.068f*Thick,20,Color);
        }
    }

    /// <summary>Shift+Ctrl 押下中の回転ギズモ。視点奥行軸（ViewForward）まわりのリングと UE5 風扇表示。</summary>
    private static void DrawViewTurn(SceneGizmo3D Mesh,SceneGizmo Gizmo){
        var Center=Gizmo.Origin;
        var Len=Gizmo.Length;
        var U=Gizmo.ViewRight;
        var V=Gizmo.ViewUp;
        var Active=Gizmo.Active==9;
        var Highlight=Active||Gizmo.Hover==9;
        if(!Active){
            Mesh.TubeArc(Center,U,V,Len,Len*(Highlight?.028f:.022f),0,MathF.Tau,64,12,new(Highlight?Held:0xFFFFFF),RoundEnds:false);
            return;
        }
        DrawFanGauge(Mesh,Center,U,V,Len,Gizmo.TurnFrom,Gizmo.Turned,0xFFFFFF);
    }

    private static void DrawTurn(SceneGizmo3D Mesh,SceneGizmo Gizmo){
        var Center=Gizmo.Origin;
        var Len=Gizmo.Length;
        var Active=Gizmo.Active;
        var Hover=Gizmo.Hover;
        if(Active<0){
            Mesh.Sphere(Center,Len*.036f,12,8,new(0xD8D4E4));
            for(var Index=0;Index<3;Index++){
                var AxisU=Gizmo.Direction((Index+1)%3);
                var AxisV=Gizmo.Direction((Index+2)%3);
                var (From,To)=Gizmo.Quarter(Index);
                var Highlight=Hover==Index
                    ||Hover is >=3 and <=5&&(SceneGizmo.Planes[Hover-3].A==Index||SceneGizmo.Planes[Hover-3].B==Index);
                var Color=new MarkColor(Highlight?Held:AxisColors[Index]);
                var Tube=Len*(Highlight?.030f:.024f);
                Mesh.Fan(Center,AxisU,AxisV,Len,From,To,20,new(AxisColors[Index],Highlight?.28f:.15f));
                Mesh.TubeArc(Center,AxisU,AxisV,Len,Tube,From,To,24,12,Color,RoundEnds:true);
            }
            // 2 軸回転コーナーハンドル（3=RF, 4=FU, 5=UR）
            for(var PIdx=0;PIdx<3;PIdx++){
                var P=SceneGizmo.Planes[PIdx];
                var Corner=Gizmo.RotateCornerPoint(PIdx);
                var Highlight=Hover==3+PIdx;
                var Color=new MarkColor(Highlight?Held:AxisColors[P.Normal]);
                var Half=Len*(Highlight?.068f:.052f);
                Mesh.Box(Corner,Gizmo.Direction(0),Gizmo.Direction(1),Gizmo.Direction(2),new(Half),Color);
            }
            return;
        }
        if(Active is >=3 and <=5){
            // 2 軸回転ドラッグ中：対象の 2 本のリングを扇付きで強調。
            var P=SceneGizmo.Planes[Active-3];
            foreach(var (Axis,Angle) in new[]{(P.A,Gizmo.Turned),(P.B,Gizmo.Turned2)}){
                var U=Gizmo.Direction((Axis+1)%3);
                var V=Gizmo.Direction((Axis+2)%3);
                DrawFanGauge(Mesh,Center,U,V,Len,0,Angle,AxisColors[Axis]);
            }
            return;
        }
        // 単軸ドラッグ中：UE5 参考の扇状表示（全周ガイド＋回した分の扇＋目盛り＋開始/現在マーカー）。
        var ActiveU=Gizmo.Direction((Active+1)%3);
        var ActiveV=Gizmo.Direction((Active+2)%3);
        DrawFanGauge(Mesh,Center,ActiveU,ActiveV,Len,Gizmo.TurnFrom,Gizmo.Turned,AxisColors[Active]);
    }

    private static void DrawFanGauge(SceneGizmo3D Mesh,Vector3 Center,Vector3 U,Vector3 V,float Len,float Start,float Turned,uint Rgb){
        var Color=new MarkColor(Rgb);
        Mesh.TubeArc(Center,U,V,Len,Len*.014f,0,MathF.Tau,64,10,Color.Fade(.28f),RoundEnds:false);
        // 15° ごとの短い目盛り、45°/90° ごとの長い目盛り（UE5 の角度ゲージ風）。
        for(var Step=0;Step<24;Step++){
            var Angle=Start+Step*(MathF.Tau/24);
            var Radial=U*MathF.Cos(Angle)+V*MathF.Sin(Angle);
            var Major=Step%6==0;
            var Mid=Step%3==0;
            var Inner=Major?.84f:Mid?.90f:.94f;
            var Outer=Major?1.08f:1.03f;
            Mesh.Cylinder(Center+Radial*(Len*Inner),Center+Radial*(Len*Outer),Len*(Major?.011f:.006f),6,new(0xFFFFFF,Major?.80f:.42f));
        }
        var Sweep=Math.Clamp(Turned,-MathF.Tau,MathF.Tau);
        var SweepSteps=Math.Max(6,(int)MathF.Ceiling(MathF.Abs(Sweep)/.07f));
        if(MathF.Abs(Sweep)>1e-3f){
            Mesh.Fan(Center,U,V,Len,Start,Start+Sweep,SweepSteps,Color.Fade(.42f));
            Mesh.TubeArc(Center,U,V,Len,Len*.026f,Start,Start+Sweep,SweepSteps,12,Color,RoundEnds:true);
        }
        var Yellow=new MarkColor(Held);
        Vector3 On(float Angle,float Scale=1)=>Center+(U*MathF.Cos(Angle)+V*MathF.Sin(Angle))*(Len*Scale);
        var Now=Start+Turned;
        Mesh.Cylinder(Center,On(Start),Len*.011f,8,new(0xFFFFFF,.9f));
        Mesh.Cylinder(Center,On(Now),Len*.014f,8,Yellow);
        Mesh.Cone(On(Now,1.18f),On(Now,1.01f),Len*.050f,12,Yellow);
    }

    /// <summary>2 軸ハンドル名、回している角度、視点の向きの操作の説明（UE5 風）。軸の名前は <see cref="Draw"/> が描く。</summary>
    internal static void Label(Canvas Target,SceneGizmo? Gizmo,Func<Vector3,Windows.Foundation.Point?> Project){
        // スロット 0..2 = 軸ラベル/回転角度、3..5 = 2 軸ラベル。
        for(var Slot=0;Slot<6;Slot++){Hide(Slot);}
        if(Gizmo==null){return;}

        if(Gizmo.ViewSpace&&Gizmo.Mode=="Position"){
            if(Gizmo.Active is <0 or 7){PutAt(0,T("視点右","View right","Vista der.","视图右","시점 오른쪽"),Gizmo.Origin+Gizmo.Shift+Gizmo.ViewRight*Gizmo.Length*1.16f,UiScale.Text,Gizmo.Active==7||Gizmo.Hover==7?Held:AxisColors[0]);}
            if(Gizmo.Active is <0 or 8){PutAt(1,T("視点上","View up","Vista arriba","视图上","시점 위"),Gizmo.Origin+Gizmo.Shift+Gizmo.ViewUp*Gizmo.Length*1.16f,UiScale.Text,Gizmo.Active==8||Gizmo.Hover==8?Held:AxisColors[1]);}
            if(Gizmo.Active==6||Gizmo.Active<0&&Gizmo.Hover==6){PutAt(3,T("視点平面","View plane","Plano de vista","视图平面","시점 평면"),Gizmo.Origin+Gizmo.Shift+Gizmo.ViewUp*Gizmo.Length*-.18f,UiScale.Text,Held);}
            return;
        }
        if(Gizmo.ViewSpace&&Gizmo.Mode=="Rotation"){
            if(Gizmo.Active==9){
                var Deg=(Gizmo.Turned*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"°";
                PutAt(0,T("視点奥行 ","View depth ","Profundidad ","视图深度 ","시점 깊이 ")+Deg,Gizmo.OnRing(9,Gizmo.TurnFrom+Gizmo.Turned,1.38f),UiScale.Title,Held);
            }else{
                PutAt(0,T("視点奥行","View depth","Profundidad","视图深度","시점 깊이"),Gizmo.OnRing(9,MathF.PI*.25f,1.16f),UiScale.Text,Gizmo.Hover==9?Held:0xFFFFFF);
            }
            return;
        }

        if(Gizmo.Active>=0){
            if(Gizmo.Mode=="Rotation"&&Gizmo.Active is >=0 and <=2){
                var Index=Gizmo.Active;
                var Deg=(Gizmo.Turned*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"°";
                var Mid=Gizmo.OnRing(Index,Gizmo.TurnFrom+Gizmo.Turned*.5f,1.32f);
                if(Project(Mid) is {} Place){
                    // 輪が真横に近いときは現在位置の外側へ逃がす。
                    if(Project(Gizmo.Origin) is {} Center&&Project(Gizmo.OnRing(Index,Gizmo.TurnFrom+Gizmo.Turned,1.2f)) is {} Mark){
                        var Away=new Vector2((float)(Mark.X-Center.X),(float)(Mark.Y-Center.Y));
                        Away=Away.LengthSquared()<1?-Vector2.UnitY:Vector2.Normalize(Away);
                        var Least=(float)UiScale.Size(18)+MathF.Abs(Away.X)*(float)UiScale.Size(34);
                        if(Vector2.Distance(new((float)Place.X,(float)Place.Y),new((float)Mark.X,(float)Mark.Y))<Least){
                            Place=new(Mark.X+Away.X*Least,Mark.Y+Away.Y*Least);
                        }
                    }
                    Put(Target,0,$"{Names[Index]} {Deg}",Place,UiScale.Title,Held);
                }
                return;
            }
            if(Gizmo.Mode=="Rotation"&&Gizmo.Active is >=3 and <=5){
                var P=SceneGizmo.Planes[Gizmo.Active-3];
                var DegA=(Gizmo.Turned*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"°";
                var DegB=(Gizmo.Turned2*180/MathF.PI).ToString("+0.0;-0.0;0.0",CultureInfo.InvariantCulture)+"°";
                PutAt(0,$"{SceneGizmo.AxisNames[Gizmo.Active]} {Names[P.A]}:{DegA} {Names[P.B]}:{DegB}",Gizmo.Origin+Gizmo.Direction(P.Normal)*Gizmo.Length*-.2f,UiScale.Title,Held);
                return;
            }
            if(Gizmo.Active==6){
                PutAt(0,T("全方向","All axes","Todos los ejes","全方向","전방향"),Gizmo.Origin+Gizmo.Shift+Gizmo.Direction(1)*Gizmo.Length*-.22f,UiScale.Text,Held);
                return;
            }
            if(Gizmo.Active is >=3 and <=5){
                var P=SceneGizmo.Planes[Gizmo.Active-3];
                var Mid=(SceneGizmo.PlaneMin+SceneGizmo.PlaneMax)*.5f*Gizmo.Length;
                PutAt(Gizmo.Active,SceneGizmo.AxisNames[Gizmo.Active],Gizmo.Origin+Gizmo.Shift+(Gizmo.Direction(P.A)+Gizmo.Direction(P.B))*Mid,UiScale.Text,Held);
                return;
            }
            return;
        }

        // 待機中：2 軸ラベル（ホバー中に出すか、回転のコーナーハンドル横）
        if(Gizmo.Hover is >=3 and <=5){
            var PIdx=Gizmo.Hover-3;
            var P=SceneGizmo.Planes[PIdx];
            var At=Gizmo.Mode=="Rotation"
                ?Gizmo.RotateCornerPoint(PIdx)+Gizmo.Direction(P.Normal)*Gizmo.Length*.04f
                :Gizmo.Origin+(Gizmo.Direction(P.A)+Gizmo.Direction(P.B))*((SceneGizmo.PlaneMin+SceneGizmo.PlaneMax)*.5f*Gizmo.Length);
            PutAt(Gizmo.Hover,SceneGizmo.AxisNames[Gizmo.Hover],At,UiScale.Text,Held);
        }else if(Gizmo.Mode=="Scale"&&Gizmo.Hover==6){
            PutAt(3,T("全方向","All axes","Todos los ejes","全方向","전방향"),Gizmo.Origin-Gizmo.ViewUp*Gizmo.Length*.2f,UiScale.Text,Held);
        }

        void PutAt(int Slot,string Text,Vector3 World,double Size,uint Rgb){
            if(Project(World) is {} Place){Put(Target,Slot,Text,Place,Size,Rgb);}
        }
        void Hide(int Index){
            if(Index<Target.Children.Count){Target.Children[Index].Visibility=Visibility.Collapsed;}
        }
    }
    private static readonly Dictionary<uint,SolidColorBrush> BrushCache=new();
    private static SolidColorBrush CachedBrush(uint Rgb){
        if(BrushCache.TryGetValue(Rgb,out var Cached)){return Cached;}
        var Created=new SolidColorBrush(Windows.UI.Color.FromArgb(255,(byte)(Rgb>>16),(byte)(Rgb>>8),(byte)Rgb));
        BrushCache[Rgb]=Created;
        return Created;
    }
    /// <summary>暗い縁を付けた文字を、中心をそろえて置く。</summary>
    internal static void Put(Canvas Target,int Index,string Text,Windows.Foundation.Point Place,double Size,uint Rgb){
        while(Target.Children.Count<=Index){
            var Holder=new Grid{Width=0,Height=0};
            for(var Layer=0;Layer<5;Layer++){
                var Part=new TextBlock{HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,
                    TextWrapping=TextWrapping.NoWrap,Margin=new Thickness(-200)};
                Part.RenderTransform=new TranslateTransform{X=Layer switch{0=>-1,1=>1,_=>0},Y=Layer switch{2=>-1,3=>1,_=>0}};
                Holder.Children.Add(Part);
            }
            Target.Children.Add(Holder);
        }
        var Shown=(Grid)Target.Children[Index];
        Shown.Visibility=Visibility.Visible;
        for(var Layer=0;Layer<5;Layer++){
            var Part=(TextBlock)Shown.Children[Layer];
            Part.Text=Text;
            Part.FontSize=Size;
            uint Ink=Rgb;
            if(Layer<4){Ink=0x0B0A0F;}
            Part.Foreground=CachedBrush(Ink);
        }
        Canvas.SetLeft(Shown,Place.X);
        Canvas.SetTop(Shown,Place.Y);
    }
}
