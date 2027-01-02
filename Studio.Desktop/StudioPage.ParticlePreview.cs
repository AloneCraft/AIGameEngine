using System.Globalization;
using AIGameEngine.Numerics;
using AIGameEngine.Runtime.Windows;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Shapes;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>
/// パーティクルの動きのプレビュー。実行側と同じ <see cref="ParticleSimulation.Simulate"/> を固定小数点で進め、
/// 各ティック後の粒子を横または上から描く。ゲームの固定ティック数の既定値（毎秒 60 回）で計算する。
/// </summary>
public sealed partial class StudioPage{
    private const int PreviewTickRate=60;
    private const int PreviewMaxTicks=PreviewTickRate*30;
    private const double PreviewWidth=260;
    private const double PreviewHeight=170;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? ParticlePreviewTimer;

    private void StopParticlePreview(){
        this.ParticlePreviewTimer?.Stop();
        this.ParticlePreviewTimer=null;
    }

    /// <summary>プレビューを作り、設定を読み直して描き直す処理を返す。</summary>
    private Action AddParticlePreview(StackPanel Body,Func<ParticleBurstSettings> Read){
        Body.Children.Add(Ui.Line("motion",T("動きのプレビュー","Motion preview","Vista previa de movimiento","运动预览","움직임 미리보기")));
        var View=new ComboBox{ItemsSource=new List<string>{T("横から（R・U）","From side (R·U)","Lateral (R·U)","侧视（R·U）","옆에서(R·U)"),T("上から（R・F）","From above (R·F)","Superior (R·F)","俯视（R·F）","위에서(R·F)")},SelectedIndex=0};
        AutomationProperties.SetName(View,T("プレビューの向き","Preview direction","Dirección de vista","预览方向","미리보기 방향"));
        var Play=Ui.Button("run",T("再生","Play","Reproducir","播放","재생"));
        AutomationProperties.SetName(Play,T("プレビューを再生","Play preview","Reproducir vista previa","播放预览","미리보기 재생"));
        var Tools=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap};
        Tools.Children.Add(View);
        Tools.Children.Add(Play);
        var Surface=new Canvas{Width=PreviewWidth,Height=PreviewHeight,HorizontalAlignment=HorizontalAlignment.Left,
            Background=new SolidColorBrush(Windows.UI.Color.FromArgb(255,20,38,51))};
        AutomationProperties.SetName(Surface,T("パーティクルのプレビュー","Particle preview","Vista previa de partículas","粒子预览","파티클 미리보기"));
        var Time=new Slider{Minimum=0,Maximum=0,StepFrequency=1,SmallChange=1};
        AutomationProperties.SetName(Time,T("プレビューの時刻","Preview time","Tiempo de vista previa","预览时间","미리보기 시각"));
        var Info=new TextBlock{Opacity=.75,TextWrapping=TextWrapping.Wrap};
        AutomationProperties.SetName(Info,T("プレビューの説明","Preview description","Descripción de la vista previa","预览说明","미리보기 설명"));
        Body.Children.Add(Tools);
        Body.Children.Add(Surface);
        Body.Children.Add(Time);
        Body.Children.Add(Info);

        ParticleFrame[] Frames=[];
        System.Numerics.Vector3[][] Points=[];
        float[][] Sizes=[];
        var Largest=1f;
        var Low=System.Numerics.Vector3.Zero;
        var High=System.Numerics.Vector3.Zero;

        void Draw(){
            Surface.Children.Clear();
            if(Frames.Length==0){return;}
            var Tick=Math.Clamp((int)Math.Round(Time.Value),0,Frames.Length-1);
            var Side=View.SelectedIndex!=1;
            float Vertical(System.Numerics.Vector3 Point){
                if(Side){return Point.Y;}
                return Point.Z;
            }
            var Width=Math.Max(High.X-Low.X,1e-3f);
            var Height=Math.Max(Vertical(High)-Vertical(Low),1e-3f);
            const double Margin=14;
            var Fit=Math.Min((PreviewWidth-2*Margin)/Width,(PreviewHeight-2*Margin)/Height);
            double ScreenX(float X)=>Margin+(X-Low.X)*Fit+((PreviewWidth-2*Margin)-Width*Fit)/2;
            double ScreenY(float Y)=>PreviewHeight-Margin-(Y-Vertical(Low))*Fit-((PreviewHeight-2*Margin)-Height*Fit)/2;
            var Guide=new Line{X1=0,X2=PreviewWidth,Y1=ScreenY(0),Y2=ScreenY(0),Stroke=new SolidColorBrush(Windows.UI.Color.FromArgb(90,255,255,255)),StrokeThickness=1};
            Surface.Children.Add(Guide);
            var Origin=new Ellipse{Width=5,Height=5,Fill=new SolidColorBrush(Windows.UI.Color.FromArgb(255,230,180,80))};
            Canvas.SetLeft(Origin,ScreenX(0)-2.5);
            Canvas.SetTop(Origin,ScreenY(0)-2.5);
            Surface.Children.Add(Origin);
            var Frame=Frames[Tick];
            for(var Index=0;Index<Frame.Particles.Length;Index++){
                var Diameter=Math.Clamp(Sizes[Tick][Index]/Largest*12,2,14);
                var Dot=new Ellipse{Width=Diameter,Height=Diameter,Tag=Frame.Particles[Index].Index,
                    Fill=new SolidColorBrush(Windows.UI.Color.FromArgb(220,102,215,174))};
                Canvas.SetLeft(Dot,ScreenX(Points[Tick][Index].X)-Diameter/2);
                Canvas.SetTop(Dot,ScreenY(Vertical(Points[Tick][Index]))-Diameter/2);
                Surface.Children.Add(Dot);
            }
            var Seconds=(double)Frame.Tick/PreviewTickRate;
            Info.Text=string.Format(CultureInfo.CurrentCulture,T("{0:0.00} 秒 · {1} 個 · 毎秒 {2} 回の固定ティックで計算（ゲームと同じ固定小数点）","{0:0.00} s · {1} · computed at {2} fixed ticks per second (same fixed point as the game)","{0:0.00} s · {1} · calculado a {2} ticks fijos por segundo (mismo punto fijo que el juego)","{0:0.00} 秒 · {1} 个 · 以每秒 {2} 次固定帧计算（与游戏相同的定点数）","{0:0.00}초 · {1}개 · 초당 {2}회 고정 틱으로 계산(게임과 같은 고정 소수점)"),
                Seconds,Frame.Particles.Length,PreviewTickRate);
        }

        void Refresh(){
            this.StopParticlePreview();
            Play.Content=T("再生","Play","Reproducir","播放","재생");
            ParticleBurstSettings Settings;
            try{
                Settings=Read();
            }catch(InvalidDataException Error){
                Frames=[];
                Surface.Children.Clear();
                Time.Maximum=0;
                Info.Text=T("プレビューできません。 ","Cannot preview. ","No se puede previsualizar. ","无法预览。","미리보기를 할 수 없습니다. ")+Error.Message;
                return;
            }
            Frames=ParticleSimulation.Simulate(Settings,PreviewTickRate,PreviewMaxTicks).ToArray();
            Points=new System.Numerics.Vector3[Frames.Length][];
            Sizes=new float[Frames.Length][];
            Largest=1e-3f;
            Low=System.Numerics.Vector3.Zero;
            High=System.Numerics.Vector3.Zero;
            for(var Tick=0;Tick<Frames.Length;Tick++){
                var Particles=Frames[Tick].Particles;
                Points[Tick]=new System.Numerics.Vector3[Particles.Length];
                Sizes[Tick]=new float[Particles.Length];
                for(var Index=0;Index<Particles.Length;Index++){
                    Particles[Index].Position.TryToSingle(out var Point);
                    Particles[Index].Scale.TryToSingle(out var Size);
                    Points[Tick][Index]=Point;
                    Sizes[Tick][Index]=Math.Abs(Size);
                    Low=System.Numerics.Vector3.Min(Low,Point);
                    High=System.Numerics.Vector3.Max(High,Point);
                    Largest=Math.Max(Largest,Math.Abs(Size));
                }
            }
            Time.Maximum=Math.Max(Frames.Length-1,0);
            Time.Value=Math.Min(Time.Value,Time.Maximum);
            Draw();
        }

        Time.ValueChanged+=(_,_)=>Draw();
        View.SelectionChanged+=(_,_)=>Draw();
        Play.Click+=(_,_)=>{
            if(this.ParticlePreviewTimer!=null){
                this.StopParticlePreview();
                Play.Content=T("再生","Play","Reproducir","播放","재생");
                return;
            }
            if(Frames.Length<2){return;}
            if(Time.Value>=Time.Maximum){Time.Value=0;}
            var Timer=this.DispatcherQueue.CreateTimer();
            Timer.Interval=TimeSpan.FromSeconds(1.0/PreviewTickRate);
            Timer.Tick+=(_,_)=>{
                if(Time.Value>=Time.Maximum){
                    this.StopParticlePreview();
                    Play.Content=T("再生","Play","Reproducir","播放","재생");
                    return;
                }
                Time.Value+=1;
            };
            this.ParticlePreviewTimer=Timer;
            Play.Content=T("停止","Stop","Detener","停止","정지");
            Timer.Start();
        };
        Refresh();
        return Refresh;
    }

    /// <summary>カードの各欄の現在値（空欄は実行側の既定値）から、プレビューに渡す設定を作る。</summary>
    private static ParticleBurstSettings ParticleSettings(Func<string,string> Text){
        LogicalScalar Scalar(string Member){
            if(LogicalScalar.TryParseInvariant(Text(Member),out var Value)){return Value;}
            throw new InvalidDataException(Member+T(" に数値を入力してください。"," needs a number."," necesita un número."," 请输入数值。","에 수치를 입력하세요."));
        }
        if(!int.TryParse(Text("Count"),NumberStyles.Integer,CultureInfo.InvariantCulture,out var Count)){
            throw new InvalidDataException(T("個数には整数を入力してください。","Enter an integer for the count.","Introduce un entero para la cantidad.","个数请输入整数。","개수에는 정수를 입력하세요."));
        }
        if(!uint.TryParse(Text("Seed"),NumberStyles.Integer,CultureInfo.InvariantCulture,out var Seed)){
            throw new InvalidDataException(T("乱数シードには 0 以上の整数を入力してください。","Enter an integer of 0 or more for the random seed.","La semilla debe ser un entero de 0 o más.","随机种子请输入 0 以上的整数。","난수 시드에는 0 이상의 정수를 입력하세요."));
        }
        return new(Count,Scalar("Lifetime"),Scalar("Speed"),Scalar("SpeedJitter"),Scalar("Spread"),Scalar("Gravity"),
            Scalar("StartScale"),Scalar("EndScale"),Seed);
    }
}
