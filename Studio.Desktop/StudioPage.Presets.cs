using Microsoft.UI.Xaml.Input;
using Windows.System;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>「ウィンドウ」メニューの「並び」。用意した並びと作者の並びを選ぶ、初めの形へ戻す、ひとつ前へ戻す。</summary>
public sealed partial class StudioPage{
    private string PresetId=DockPresets.Standard.Id;
    private DockPreset[] MyPresets=[];
    /// <summary>並びをまとめて替える前の並び。もう一度戻すと、戻す前に戻る。</summary>
    private (string Id,DockLayout Layout)? PreviousDocks;
    private readonly Dictionary<string,Button> PresetItems=new(StringComparer.Ordinal);

    private IEnumerable<DockPreset> Presets=>DockPresets.BuiltIn.Concat(this.MyPresets);
    /// <summary>選んでいる並び。消された並びを選んでいたときは「標準」。</summary>
    private DockPreset Preset=>this.Presets.FirstOrDefault(Item=>Item.Id==this.PresetId)??DockPresets.Standard;
    private bool PresetChanged=>!this.Docks.Layout.SameAs(this.Preset.Layout);

    private void InitializePresets(){
        this.PresetId=StudioSettings.DockPreset;
        this.MyPresets=StudioSettings.MyDockPresets;
        this.Docks.Begin(this.Preset.Layout,StudioSettings.Docks,DockPresets.Guide(DockPresets.Standard.Layout,MiddlePanes),DockPresets.Guide(this.Preset.Layout,MiddlePanes));
        this.ListPresets();
    }
    /// <summary>並びの一覧を作り直す。並びが増えたか減ったときに呼ぶ。</summary>
    private void ListPresets(){
        this.PresetItems.Clear();
        this.PresetList.Children.Clear();
        foreach(var Item in this.Presets){
            if(Item.IsMine&&!this.PresetList.Children.OfType<Border>().Any()){this.PresetList.Children.Add(Ui.Divider());}
            var Row=new Button{Style=Ui.Style("UiMenuItem")};
            Ui.SetIcon(Row,Item.Icon);
            Ui.SetLabel(Row,Item.Title);
            Row.Click+=(_,_)=>{
                this.CloseMenus();
                this.UsePreset(Item.Id);
            };
            this.PresetItems.Add(Item.Id,Row);
            this.PresetList.Children.Add(Row);
        }
    }
    /// <summary>選んでいる並びの印と、今は使えない操作を合わせる。</summary>
    private void ShowPresets(){
        var (Now,Changed)=(this.Preset,this.PresetChanged);
        foreach(var (Id,Row) in this.PresetItems){
            var Chosen=Id==Now.Id;
            Row.Background=Ui.Brush(Chosen?"UiVioletDim":"UiCell");
            Ui.SetNote(Row,Chosen?Changed?T("変更あり","Modified","Modificado","有更改","변경됨"):T("使用中","In use","En uso","使用中","사용 중"):null);
        }
        Ui.SetLabel(this.PresetsButton,T("並び：","Layout: ","Diseño: ","布局：","배치: ")+Now.Title+(Changed?T("（変更あり）"," (modified)"," (modificado)","（有更改）","(변경됨)"):""));
        this.ResetPresetButton.IsEnabled=Changed;
        this.PreviousDocksButton.IsEnabled=this.PreviousDocks!=null;
        this.BringInButton.IsEnabled=this.Docks.HasOutside;
        this.EditPresetsButton.IsEnabled=this.MyPresets.Length>0;
    }

    /// <summary>並びを選ぶ。今の並びは「ひとつ前の並びに戻す」で戻せる。</summary>
    internal void UsePreset(string Id){
        var Next=this.Presets.First(Item=>Item.Id==Id);
        this.ArrangeDocks(Next.Id,Next.Layout);
    }
    private void ResetPreset(object Sender,RoutedEventArgs Args)=>this.UsePreset(this.Preset.Id);
    private void RestoreDocks(object Sender,RoutedEventArgs Args){
        if(this.PreviousDocks is {} Old){this.ArrangeDocks(Old.Id,Old.Layout);}
    }
    private void ArrangeDocks(string Id,DockLayout Layout){
        this.PreviousDocks=(this.Preset.Id,this.Docks.Layout);
        this.ChoosePreset(Id);
        this.ShowHome(false);
        this.Docks.Use(Layout,DockPresets.Guide(this.Preset.Layout,MiddlePanes));
        // メニューが閉じると入力先が画面の先頭へ飛ぶので、3D 画面へ移す。
        if(this.ViewportVisible){this.NavigationPreview.InputHost.Focus(FocusState.Programmatic);}
    }
    private void BringInDocks(object Sender,RoutedEventArgs Args){
        this.PreviousDocks=(this.Preset.Id,this.Docks.Layout);
        this.Docks.BringIn();
    }
    private void ChoosePreset(string Id){
        this.PresetId=Id;
        this.SavePresets(()=>StudioSettings.DockPreset=this.Preset.Id);
    }
    private void SavePresets(Action Write){
        try{Write();}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.ShowError(Error);}
    }

    // ---- メニュー ----

    private void OpenPresets(object Sender,RoutedEventArgs Args)=>this.PresetPage.Visibility=Visibility.Visible;
    /// <summary>右矢印で並びの一覧へ入り、左矢印で戻る。扱わなかったときは偽。</summary>
    private bool MoveInPresetMenu(VirtualKey Key){
        if(this.WindowMenu.Visibility!=Visibility.Visible||this.XamlRoot is not {} Screen||FocusManager.GetFocusedElement(Screen) is not Button Focused){return false;}
        if(Key==VirtualKey.Right&&Focused==this.PresetsButton){
            this.OpenPresets(Focused,new RoutedEventArgs());
            this.PresetPage.UpdateLayout();
            this.PresetItems[this.Preset.Id].Focus(FocusState.Keyboard);
            return true;
        }
        if(Key!=VirtualKey.Left||!MenuButtons(this.PresetPage).Contains(Focused)){return false;}
        this.PresetsButton.Focus(FocusState.Keyboard);
        return true;
    }

    // ---- 作者の並び ----

    private async void SavePreset(object Sender,RoutedEventArgs Args){
        try{
            var Others=this.MyPresets.Select(static Item=>Item.Title).ToArray();
            var Name=new TextBox{Header=T("並びの名前","Layout name","Nombre del diseño","布局名称","배치 이름"),Text=DockPresets.FreeTitle(Others)};
            var Reason=Ui.Text("",Quiet:true);
            var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("今の並びを保存","Save current layout","Guardar diseño actual","保存当前布局","지금 배치 저장"),Content=new StackPanel{Spacing=2,Children={Name,Reason}},PrimaryButtonText=T("保存","Save","Guardar","保存","저장"),CloseButtonText=T("戻る","Back","Volver","返回","뒤로")};
            Dialog.PrimaryButtonClick+=(_,Click)=>{
                Reason.Text=DockPresets.Problem(Name.Text.Trim(),Others)??"";
                Click.Cancel=Reason.Text.Length>0;
            };
            Name.SelectAll();
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            this.AddPreset(Name.Text.Trim());
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    /// <summary>今の並びに名前を付けて残し、それを選ぶ。</summary>
    internal void AddPreset(string Title){
        var Added=new DockPreset(DockPresets.MineId(Title),Title,"user",this.Docks.Layout);
        this.ReplaceMyPresets([..this.MyPresets,Added],Added.Id);
    }
    private void ReplaceMyPresets(DockPreset[] Next,string Chosen){
        this.MyPresets=Next;
        this.SavePresets(()=>StudioSettings.MyDockPresets=Next);
        this.ChoosePreset(Chosen);
        this.ListPresets();
        this.ShowPresets();
    }

    /// <summary>名前の変更、今の並びでの上書き、削除をまとめて行う。「決める」まで、何も変えない。</summary>
    private async void EditPresets(object Sender,RoutedEventArgs Args){
        try{
            var Rows=this.MyPresets.Select(static Item=>new PresetRow(Item)).ToArray();
            var Reason=Ui.Text("",Quiet:true);
            var List=new StackPanel{Spacing=2};
            foreach(var Row in Rows){List.Children.Add(Row.Line);}
            List.Children.Add(Reason);
            var Dialog=new UiDialog{XamlRoot=this.DialogRoot,Title=T("自分の並びを整理","Manage my layouts","Organizar mis diseños","整理我的布局","내 배치 정리"),Content=new ScrollViewer{Content=List,MaxHeight=UiScale.Size(360)},PrimaryButtonText=T("決める","OK","Aceptar","确定","확인"),CloseButtonText=T("戻る","Back","Volver","返回","뒤로")};
            Dialog.PrimaryButtonClick+=(_,Click)=>{
                var Kept=Rows.Where(static Row=>!Row.Removed).ToArray();
                Reason.Text=Kept.Select(Row=>DockPresets.Problem(Row.Title,Kept.Where(Other=>Other!=Row).Select(static Other=>Other.Title))).FirstOrDefault(static Text=>Text!=null)??"";
                Click.Cancel=Reason.Text.Length>0;
            };
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            var Left=Rows.Where(static Row=>!Row.Removed).ToArray();
            string NewId(string Id)=>Left.FirstOrDefault(Row=>Row.Old.Id==Id) is {} Found?DockPresets.MineId(Found.Title):
                Rows.Any(Row=>Row.Old.Id==Id)?DockPresets.Standard.Id:Id;
            if(this.PreviousDocks is {} Before){this.PreviousDocks=(NewId(Before.Id),Before.Layout);}
            this.ReplaceMyPresets([..Left.Select(Row=>new DockPreset(DockPresets.MineId(Row.Title),Row.Title,Row.Old.Icon,Row.Overwritten?this.Docks.Layout:Row.Old.Layout))],NewId(this.Preset.Id));
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.ShowError(Error);}
    }
    /// <summary>「自分の並びを整理」の 1 行。</summary>
    private sealed class PresetRow{
        private readonly TextBox Name;
        private readonly CheckBox Replace=new(),Delete=new();
        internal PresetRow(DockPreset Old){
            this.Old=Old;
            this.Name=new TextBox{Text=Old.Title,MinWidth=UiScale.Size(180)};
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this.Name,T(Old.Title+"の名前",Old.Title+" name","Nombre de "+Old.Title,Old.Title+"的名称",Old.Title+" 이름"));
            Ui.SetLabel(this.Replace,T("今の並びで上書き","Overwrite with current","Sobrescribir con el actual","用当前布局覆盖","지금 배치로 덮어쓰기"));
            Ui.SetLabel(this.Delete,T("削除","Delete","Borrar","删除","삭제"));
            this.Delete.Click+=(_,_)=>this.Name.IsEnabled=this.Replace.IsEnabled=!this.Removed;
            this.Line=new Grid{ColumnSpacing=2};
            foreach(var Part in new FrameworkElement[]{this.Name,this.Replace,this.Delete}){
                Grid.SetColumn(Part,this.Line.ColumnDefinitions.Count);
                this.Line.ColumnDefinitions.Add(new(){Width=Part==this.Name?new GridLength(1,GridUnitType.Star):GridLength.Auto});
                this.Line.Children.Add(Part);
            }
        }
        internal DockPreset Old{get;}
        internal Grid Line{get;}
        internal string Title=>this.Name.Text.Trim();
        internal bool Overwritten=>this.Replace.IsChecked==true;
        internal bool Removed=>this.Delete.IsChecked==true;
    }
}
