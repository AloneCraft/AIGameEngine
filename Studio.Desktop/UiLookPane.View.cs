using System.Globalization;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Media.Imaging;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>絵をどの状態と時刻で映すか。動きの再生は、道具が撮った連続の絵をめくる。</summary>
internal sealed partial class UiLookPane{
    private const float PlaySeconds=2f;
    private static (string Label,string State)[] States=>[(T("ふだん","Normal","Normal","常态","기본"),""),(T("選んでいる","Selected","Seleccionado","选中","선택됨"),"selected"),(T("乗っている","Hovered","Al pasar","悬停","마우스 올림"),"hover"),(T("押している","Pressed","Pulsado","按下","누름"),"pressed"),(T("無効","Disabled","Desactivado","禁用","비활성"),"disabled"),(T("下位を開く","Submenu open","Submenú abierto","展开下级","하위 열림"),"open")];
    private readonly ComboBox State_=new(){MinWidth=130};
    private readonly TextBox Seconds=new(){MinWidth=90,PlaceholderText=T("秒（空は終わり）","Sec. (empty = end)","Seg. (vacío = fin)","秒（空为结束）","초(비우면 끝)")};
    private readonly DispatcherTimer Player=new(){Interval=TimeSpan.FromSeconds(UiPreviewRunner.Every/60.0)};
    private readonly List<BitmapImage> Played=[];
    private int PlayedIndex;
    private bool WantsPlay;

    private readonly ComboBox PartList=new(){MinWidth=160,PlaceholderText=T("部品を選ぶ","Pick a part","Elige una parte","选择部件","부품 선택")};
    private bool Listing;
    /// <summary>絵を押す代わりに、名前の一覧からも部品を選べる。</summary>
    private void ListParts(){
        this.Listing=true;
        this.PartList.Items.Clear();
        foreach(var Name in this.Parts.Select(static Part=>Part.Kind+"#"+Part.Name).Distinct()){this.PartList.Items.Add(Name);}
        this.Listing=false;
        this.ShowChosen();
    }
    private void ShowChosen(){
        this.Listing=true;
        this.PartList.SelectedItem=this.Parts.Where(Item=>Item.Name==this.Chosen).Select(static Item=>Item.Kind+"#"+Item.Name).FirstOrDefault();
        this.Listing=false;
    }
    private StackPanel InitializeView(){
        AutomationProperties.SetName(this.PartList,T("直す部品","Part to edit","Parte a editar","要修改的部件","수정할 부품"));
        this.PartList.SelectionChanged+=(_,_)=>{
            if(!this.Listing&&this.PartList.SelectedItem is string Item){this.Select(Item[(Item.IndexOf('#')+1)..]);}
        };
        AutomationProperties.SetName(this.State_,T("選んでいる部品の状態","Selected part state","Estado de la parte","所选部件的状态","선택한 부품의 상태"));
        AutomationProperties.SetName(this.Seconds,T("画面を開いてからの秒数","Seconds since screen opened","Segundos desde abrir la pantalla","打开界面后的秒数","화면을 연 뒤의 초"));
        foreach(var (Label,_) in States){this.State_.Items.Add(Label);}
        this.State_.SelectedIndex=0;
        this.State_.SelectionChanged+=(_,_)=>this.Reshoot();
        this.Seconds.LostFocus+=(_,_)=>this.Reshoot();
        this.Seconds.Tag=(Action)this.Reshoot;
        this.Seconds.KeyDown+=(_,Args)=>{
            if(Args.Key==Windows.System.VirtualKey.Enter){
                Args.Handled=true;
                this.Reshoot();
            }
        };
        this.Player.Tick+=(_,_)=>{
            if(this.PlayedIndex>=this.Played.Count){
                this.Player.Stop();
                return;
            }
            this.Picture.Source=this.Played[this.PlayedIndex++];
        };
        var Row=new StackPanel{Orientation=Orientation.Horizontal,Spacing=UiScale.Gap,Padding=new Thickness(4,0)};
        foreach(var Item in new FrameworkElement[]{this.PartList,this.State_,this.Seconds,Ui.Button("play",T("再生","Play","Reproducir","播放","재생"),this.Play),Ui.Button("close",T("停止","Stop","Detener","停止","정지"),this.Stop)}){Row.Children.Add(Item);}
        return Row;
    }
    private string LastView="";
    /// <summary>映し方が変わった時だけ撮り直す。</summary>
    private void Reshoot(){
        var Now=this.State_.SelectedIndex+" "+this.Seconds.Text.Trim();
        if(Now==this.LastView){return;}
        this.LastView=Now;
        this.Player.Stop();
        this.Refresh();
    }
    internal void Play(){
        this.Player.Stop();
        this.WantsPlay=true;
        this.Say(T("動きを撮っています。","Capturing motion.","Grabando el movimiento.","正在拍摄动态。","움직임을 촬영하고 있습니다."));
        this.Refresh();
    }
    private void Stop(){
        this.WantsPlay=false;
        this.Player.Stop();
        this.Refresh();
    }
    /// <summary>今の欄の値から、撮り方を作る。秒数が数でなければ、知らせを出して終わりの姿にする。</summary>
    private UiPreviewView CurrentView(){
        var State=States[Math.Max(0,this.State_.SelectedIndex)].State;
        if(this.WantsPlay){
            this.WantsPlay=false;
            return new(State,null,PlaySeconds);
        }
        var Text=this.Seconds.Text.Trim();
        if(Text.Length==0){return new(State);}
        if(float.TryParse(Text,NumberStyles.Float,CultureInfo.InvariantCulture,out var Time)&&Time is >=0f and <=60f){return new(State,Time);}
        this.Say(T("秒数は、0 から 60 の数で書いてください。","Enter seconds as a number from 0 to 60.","Escribe los segundos como un número de 0 a 60.","秒数请填 0 到 60 的数字。","초는 0에서 60 사이의 수로 입력하세요."),Wrong:true);
        return new(State);
    }
    private async Task ShowPlayed(IReadOnlyList<string> Frames){
        this.Played.Clear();
        foreach(var File_ in Frames){
            var Bitmap=new BitmapImage();
            using(var Stream_=File.OpenRead(File_)){await Bitmap.SetSourceAsync(Stream_.AsRandomAccessStream());}
            this.Played.Add(Bitmap);
            File.Delete(File_);
        }
        this.PlayedIndex=0;
        this.Player.Start();
    }
}
