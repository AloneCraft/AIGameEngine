using System.Globalization;
using System.Text.Json.Nodes;
using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private void AddDoorInteractionForm(StackPanel Body,string Type,JsonObject Members){
        if(Type==SceneEditing.DoorSwitchType){
            AddChoice("Activation","起動条件",[("Interact","操作ボタン"),("Enter","範囲に入る")]);
            var Sound=Members["SoundPath"];
            var SoundField=this.PropertyField(Body,"SoundPath",Sound??JsonValue.Create(""));
            this.Fields.Add(new(Type,"SoundPath",Sound,SoundField));
            return;
        }
        var Clip=AddChoice("Clip","開くクリップ",[("Lift","上に持ち上げる"),("SlideRight","右にスライド")]);
        var Travel=AddNumber("TravelMeters","移動距離 (m)",2.4m,.01m,1000,false);
        var Duration=AddNumber("DurationTicks","再生時間 (ティック)",60,1,3600,true);
        var Passage=AddNumber("PassagePercent","通過を許可する進行率 (%)",85,0,100,true);
        var Preview=new Button{Content="開く動きをプレビュー"};
        Preview.Click+=async(_,_)=>{
            try{
                await this.ShowDoorClipPreview(Clip()=="SlideRight",(double)Travel(),(int)Duration(),(int)Passage());
            }catch(Exception Error){this.ShowError(Error);}
        };
        Body.Children.Add(Preview);
        Func<string>AddChoice(string Key,string Label,(string Value,string Label)[]Choices){
            var Original=Members[Key];
            var Selected=Array.FindIndex(Choices,Choice=>Choice.Value==(string?)Original);
            var Box=new ComboBox{Header=Label,HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=Choices.Select(Choice=>Choice.Label).ToArray(),SelectedIndex=Math.Max(0,Selected)};
            AutomationProperties.SetName(Box,Label);
            Body.Children.Add(Box);
            string Current()=>Choices[Math.Max(0,Box.SelectedIndex)].Value;
            Box.SelectionChanged+=(_,_)=>this.InspectorChanged();
            this.Fields.Add(new(Type,Key,Original,()=>JsonValue.Create(Current())));
            return Current;
        }
        Func<decimal>AddNumber(string Key,string Label,decimal Default,decimal Minimum,decimal Maximum,bool Whole){
            var Original=Members[Key];
            var Read=this.PropertyField(Body,Key,Original??JsonValue.Create(Default),Label);
            decimal Current(){
                if(!decimal.TryParse(Read()?.ToString(),NumberStyles.Float,CultureInfo.InvariantCulture,out var Value)||
                    Value<Minimum||Value>Maximum||Whole&&Value!=decimal.Truncate(Value)){
                    string 選んだ値;
                    if(Whole){
                        選んだ値="整数";
                    }else{
                        選んだ値="数値";
                    }
                    throw new InvalidDataException($"{Label} は {Minimum} から {Maximum} の{選んだ値}を入力してください。");
                }
                return Value;
            }
            this.Fields.Add(new(Type,Key,Original,()=>{
                if(Whole){
                    return JsonValue.Create((int)Current());
                }else{
                    return JsonValue.Create(Current());
                }
            }));
            return Current;
        }
    }
    private async Task ShowDoorClipPreview(bool Right,double Travel,int Duration,int Passage){
        const int Width=320,Height=160;
        var Canvas=new Canvas{Width=Width,Height=Height,Clip=new RectangleGeometry{Rect=new Windows.Foundation.Rect(0,0,Width,Height)}};
        double PanelWidth;
        if(Right){
            PanelWidth=Math.Min(76,280/(1+Travel/2.6));
        }else{
            PanelWidth=76;
        }
        double PanelHeight;
        if(Right){
            PanelHeight=76;
        }else{
            PanelHeight=Math.Min(76,144/(1+Travel/2.2));
        }
        double 選んだ値2;
        if(Right){
            選んだ値2=18;
        }else{
            選んだ値2=122;
        }
        double X=選んだ値2,Y=Height-PanelHeight-12;
        double Path;
        if(Right){
            Path=PanelWidth*Travel/2.6;
        }else{
            Path=PanelHeight*Travel/2.2;
        }
        var Opening=new Border{Width=PanelWidth,Height=PanelHeight,BorderThickness=new Thickness(1),
            BorderBrush=new SolidColorBrush(Microsoft.UI.Colors.Gray)};
        var Panel=new Border{Width=PanelWidth,Height=PanelHeight,Background=new SolidColorBrush(Microsoft.UI.Colors.SteelBlue)};
        Canvas.Children.Add(Opening);
        Canvas.Children.Add(Panel);
        Canvas.SetLeft(Opening,X);
        Canvas.SetTop(Opening,Y);
        var Scrub=new Slider{Minimum=0,Maximum=Duration,StepFrequency=1,Header="再生位置",IsThumbToolTipEnabled=false};
        var Status=new TextBlock{TextWrapping=TextWrapping.Wrap};
        var Body=new StackPanel{Spacing=2,Children={Canvas,Scrub,Status}};
        void Sample(){
            double Tick=Scrub.Value,T=Tick/Duration;
            double Distance=Path*T*T*(3-2*T);
            double 選んだ値3;
            if(Right){
                選んだ値3=Distance;
            }else{
                選んだ値3=0;
            }
            Canvas.SetLeft(Panel,X+選んだ値3);
            double 選んだ値4;
            if(Right){
                選んだ値4=0;
            }else{
                選んだ値4=Distance;
            }
            Canvas.SetTop(Panel,Y-選んだ値4);
            var Open=Tick>0&&Tick*100>=(long)Passage*Duration;
            string 選んだ値;
            if(Open){
                選んだ値="通過可";
            }else{
                選んだ値="通過不可";
            }
            Status.Text=$"{Tick:0} / {Duration} ティック · {選んだ値}";
        }
        Scrub.ValueChanged+=(_,_)=>Sample();
        Sample();
        var Dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title="扉クリップのプレビュー",Content=Body,CloseButtonText="閉じる"};
        await Dialog.ShowAsync();
    }
}
