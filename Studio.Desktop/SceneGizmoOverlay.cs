using System.Globalization;
using System.Numerics;
using AIGameEngine.Editor;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace AIGameEngine.Studio;

/// <summary>ギズモの見た目。線と面は 3D 画面のシェーダーで描き、文字だけを UI で重ねる。</summary>
internal static class SceneGizmoOverlay {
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
        if(Gizmo.Mode=="Rotation"){DrawTurn(Marks,Gizmo);}else{DrawAxes(Marks,Gizmo);}
        DrawCue(Marks,Gizmo);
    }

    private static void DrawAxes(SceneMarks Marks,SceneGizmo Gizmo){
        var From=Gizmo.Origin+Gizmo.Shift;
        for(var Index=0;Index<3;Index++){
            var Along=Gizmo.Direction(Index)*Gizmo.Length;
            var Color=new MarkColor(AxisColors[Index]);
            var Width=3f;
            if(Gizmo.Active==Index||Gizmo.Active<0&&Gizmo.Hover==Index){(Color,Width)=(new(Held),5);}
            else if(Gizmo.Active>=0){Color=Color.Fade(.35f);}
            if(Gizmo.Mode=="Scale"){
                Marks.Line(From,From+Along*.92f,Width,Color,true);
                Marks.Taper(From+Along*.9f,From+Along,10,10,Color,true);
            }else{
                Marks.Line(From,From+Along*.84f,Width,Color,true);
                Marks.Taper(From+Along*.82f,From+Along,13,0,Color,true);
            }
        }
    }

    private static void DrawTurn(SceneMarks Marks,SceneGizmo Gizmo){
        var Center=Gizmo.Origin;
        if(Gizmo.Active<0){
            for(var Index=0;Index<3;Index++){
                var Axis=Index;
                var (From,To)=Gizmo.Quarter(Index);
                var Rim=Arc(Angle=>Gizmo.OnRing(Axis,Angle),From,To);
                Marks.Fan(Center,Rim,new(AxisColors[Index],.2f));
                Marks.Line(Rim,6,new(Gizmo.Hover==Index?Held:AxisColors[Index]),true);
            }
            return;
        }
        // ドラッグ中は、つかんだ軸だけを残す。回した分を扇で塗り、始まりは中抜き、今の向きは塗った印で示す。
        var Active=Gizmo.Active;
        Vector3 On(float Angle,float Scale=1)=>Gizmo.OnRing(Active,Angle,Scale);
        var Color=new MarkColor(AxisColors[Active]);
        Marks.Line(Arc(Angle=>On(Angle),0,MathF.Tau),6,Color.Fade(.35f));
        for(var Index=0;Index<4;Index++){Marks.Line(On(Index*MathF.PI/2,.88f),On(Index*MathF.PI/2,1.08f),2,new(0xFFFFFF,.7f));}
        var Start=Gizmo.TurnFrom;
        var Now=Start+Gizmo.Turned;
        var Sweep=Arc(Angle=>On(Angle),Start,Start+Math.Clamp(Gizmo.Turned,-MathF.Tau,MathF.Tau));
        Marks.Fan(Center,Sweep,Color.Fade(.42f));
        Marks.Line(Sweep,6,Color);
        var Yellow=new MarkColor(Held);
        Marks.Line([On(Start),Center,On(Now)],2,Yellow);
        Marks.Line([On(Start,1.03f),On(Start-.07f,1.2f),On(Start+.07f,1.2f),On(Start,1.03f)],2,Yellow,true);
        Marks.Fan(On(Now,1.03f),[On(Now-.07f,1.2f),On(Now+.07f,1.2f)],Yellow);
        Marks.Line([On(Now,1.03f),On(Now-.07f,1.2f),On(Now+.07f,1.2f),On(Now,1.03f)],2,Yellow);
    }

    /// <summary>面を通る光と同じ進みで、軸の上にも光を通す。</summary>
    private static void DrawCue(SceneMarks Marks,SceneGizmo Gizmo){
        if(Marks.Cue is not { } Cue){return;}
        var White=new MarkColor(0xFFFFFF,.9f);
        if(Gizmo.Mode=="Rotation"){
            var Ring=Cue.Axis;
            Marks.Line(Arc(Angle=>Gizmo.OnRing(Ring,Angle),0,MathF.Tau),1.5f,new(AxisColors[Ring],.55f));
            Marks.Line(Arc(Angle=>Gizmo.OnRing(Ring,Angle),(Cue.Part-.2f)*MathF.Tau,Cue.Part*MathF.Tau),5,White);
            return;
        }
        for(var Index=0;Index<3;Index++){
            if(Cue.Axis>=0&&Cue.Axis!=Index){continue;}
            var Along=Gizmo.Direction(Index)*Gizmo.Length;
            Marks.Line(Gizmo.Origin+Along*MathF.Max(0,Cue.Part-.3f),Gizmo.Origin+Along*Cue.Part,5,White);
        }
    }

    /// <summary>軸の名前と、回している角度。<paramref name="Project"/> は世界の点を画面の場所へ移す。</summary>
    internal static void Label(Canvas Target,SceneGizmo? Gizmo,Func<Vector3,Windows.Foundation.Point?> Project){
        for(var Index=0;Index<3;Index++){
            if(Gizmo==null){Hide(Index);continue;}
            var Name=Names[Index];
            Vector3 At;
            var Size=UiScale.Text;
            if(Gizmo.Active>=0){
                if(Index!=Gizmo.Active){Hide(Index);continue;}
                if(Gizmo.Mode=="Rotation"){
                    // 小数 2 桁の度数を、今の向きの外側に出す。
                    At=Gizmo.OnRing(Index,Gizmo.TurnFrom+Gizmo.Turned,1.42f);
                    Name+=" "+(Gizmo.Turned*180/MathF.PI).ToString("0.00",CultureInfo.InvariantCulture)+"°";
                    Size=UiScale.Title;
                }else{
                    At=Gizmo.Origin+Gizmo.Shift+Gizmo.Direction(Index)*Gizmo.Length*1.14f;
                }
            }else if(Gizmo.Mode=="Rotation"){
                var (From,To)=Gizmo.Quarter(Index);
                At=Gizmo.OnRing(Index,(From+To)*.5f,1.16f);
            }else{
                At=Gizmo.Tip(Index)+Gizmo.Direction(Index)*Gizmo.Length*.14f;
            }
            if(Project(At) is not { } Place){Hide(Index);continue;}
            if(Gizmo.Turning&&Project(Gizmo.Origin) is { } Center&&Project(Gizmo.OnRing(Index,Gizmo.TurnFrom+Gizmo.Turned,1.2f)) is { } Mark){
                // 輪が真横に近いと外側へ離れないので、画面の上で印から離す。
                var Away=new Vector2((float)(Mark.X-Center.X),(float)(Mark.Y-Center.Y));
                Away=Away.LengthSquared()<1?-Vector2.UnitY:Vector2.Normalize(Away);
                var Least=(float)UiScale.Size(16)+MathF.Abs(Away.X)*(float)UiScale.Size(34);
                if(Vector2.Distance(new((float)Place.X,(float)Place.Y),new((float)Mark.X,(float)Mark.Y))<Least){
                    Place=new(Mark.X+Away.X*Least,Mark.Y+Away.Y*Least);
                }
            }
            Put(Target,Index,Name,Place,Size,Gizmo.Active>=0?Held:AxisColors[Index]);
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
