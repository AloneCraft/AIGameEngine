using AIGameEngine.Authoring;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage{
    private readonly Dictionary<string,SceneEditHistory> SceneHistories=new(StringComparer.OrdinalIgnoreCase);

    private SceneEditHistory? CurrentSceneHistory(){
        if(this.Current is not {} Doc||!IsScenePath(Doc.Path)){return null;}
        return this.SceneHistories.GetValueOrDefault(Doc.Path);
    }

    private SceneEditHistory SceneHistoryFor(string PathName){
        if(!this.SceneHistories.TryGetValue(PathName,out var History)){
            History=new();
            this.SceneHistories[PathName]=History;
        }
        return History;
    }

    private void RecordSceneHistory(string PathName,string Icon,string Title,string Detail,string BeforeText,string AfterText,string? SelectedNodeId,string? BeforeNodeId=null){
        var History=this.SceneHistoryFor(PathName);
        if(History.Record(Icon,Title,Detail,BeforeText,AfterText,SelectedNodeId,BeforeNodeId)){
            this.UpdateHistoryButton();
        }
    }

    private void UpdateHistoryButton(){
        if(this.HistoryButton==null){return;}
        var History=this.CurrentSceneHistory();
        var IsScene=this.Current is {} Doc&&IsScenePath(Doc.Path);
        this.HistoryButton.Visibility=IsScene?Visibility.Visible:Visibility.Collapsed;
        var UndoCount=History?.Cursor??0;
        this.UndoMenuItem.IsEnabled=History?.CanUndo==true;
        this.RedoMenuItem.IsEnabled=History?.CanRedo==true;
        var RedoCount=History!=null?Math.Max(0,History.Entries.Count-1-History.Cursor):0;
        Ui.SetLabel(this.HistoryButton,UndoCount>0?T($"履歴 ({UndoCount})",$"History ({UndoCount})",$"Historial ({UndoCount})",$"历史 ({UndoCount})",$"기록 ({UndoCount})"):T("履歴","History","Historial","历史","기록"));
        var Tip=UndoCount>0||RedoCount>0
            ?$"変更履歴（戻す: {UndoCount} / やり直す: {RedoCount}） · Ctrl+Z / Ctrl+Y"
            :"変更履歴（Ctrl+Z / Ctrl+Y）";
        ToolTipService.SetToolTip(this.HistoryButton,Tip);
    }

    private string NodeDisplayName(string? Id)=>Id!=null&&this.FindNode(Id) is {} Node?Node.Entry.Name:"ノード";

    private bool UndoSceneEdit(){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return false;}
        if(this.EndRename!=null){return false;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.Undo() is not {} Entry){
            this.Status.Text="これ以上元に戻せません。";
            return false;
        }
        this.ApplyHistoryEntry(Saved,Entry,"元に戻しました");
        return true;
    }

    private bool RedoSceneEdit(){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return false;}
        if(this.EndRename!=null){return false;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.Redo() is not {} Entry){
            this.Status.Text="これ以上やり直せません。";
            return false;
        }
        this.ApplyHistoryEntry(Saved,Entry,"やり直しました");
        return true;
    }

    private void JumpSceneHistory(int Index){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.JumpTo(Index) is not {} Entry){return;}
        this.ApplyHistoryEntry(Saved,Entry,"履歴を戻しました");
    }

    private void ApplyHistoryEntry(Document Saved,SceneEditEntry Entry,string Verb){
        var BeforeText=this.Code.Text;
        var Next=Saved with{Text=Entry.Text};
        this.Display(Next);
        this.Current=Saved;
        this.DisplayedText=Saved.Text;
        this.ShowUnsaved();
        this.ShowEditedScene();
        if(Entry.SelectedNodeId is {} Id&&this.FindNode(Id)!=null){this.SelectNode(Id);}
        var Restored=this.BringBackAssetsFor(Next.Text);
        this.RefreshSceneViewport(Next,Reload:true);
        this.SyncSceneDiffToGame(BeforeText,Next.Text);
        this.UpdateHistoryButton();
        this.Status.Text=$"{Verb} · {Entry.Title}";
        if(Restored!=null){this.Status.Text+=" · "+Restored;}
    }

    private bool CanHandleSceneHistoryKey(){
        if(this.Current is not {} Doc||!IsScenePath(Doc.Path)){return false;}
        if(!this.ViewportVisible||this.InToolPane||this.EndRename!=null){return false;}
        // テキスト入力中は TextBox 自身の Ctrl+Z / Ctrl+Y を優先する。
        if(this.FocusedElement() is TextBox{IsReadOnly:false}){return false;}
        return true;
    }

    private void OpenHistoryDropdown(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        var History=this.CurrentSceneHistory();
        var Root=new StackPanel{Spacing=UiScale.Gap,Width=UiScale.Size(360)};

        var Quick=new Grid{ColumnSpacing=2};
        Quick.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        Quick.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
        var UndoBtn=Ui.Button("undo","元に戻す");
        UndoBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        UndoBtn.IsEnabled=History?.CanUndo==true;
        ToolTipService.SetToolTip(UndoBtn,"元に戻す（Ctrl+Z）");
        var RedoBtn=Ui.Button("redo","やり直す");
        RedoBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        RedoBtn.IsEnabled=History?.CanRedo==true;
        ToolTipService.SetToolTip(RedoBtn,"やり直す（Ctrl+Y）");
        Grid.SetColumn(RedoBtn,1);
        Quick.Children.Add(UndoBtn);
        Quick.Children.Add(RedoBtn);
        Root.Children.Add(Quick);
        Root.Children.Add(new Border{Height=UiScale.Line,Background=Ui.Brush("UiHover")});

        Flyout? Popup=null;
        UndoBtn.Click+=(_,_)=>{Popup?.Hide();this.UndoSceneEdit();};
        RedoBtn.Click+=(_,_)=>{Popup?.Hide();this.RedoSceneEdit();};

        if(History==null||History.Entries.Count==0){
            Root.Children.Add(new TextBlock{
                Text="まだ変更履歴はありません。\n移動・回転・拡縮・追加・編集するとここに追加されます。",
                Foreground=Ui.Brush("UiSub"),
                TextWrapping=TextWrapping.Wrap,
                Margin=new Thickness(1),
            });
        }else{
            var List=new StackPanel{Spacing=2};
            for(var Index=History.Entries.Count-1;Index>=0;Index--){
                var TargetIndex=Index;
                var Entry=History.Entries[Index];
                var IsCurrent=Index==History.Cursor;
                var IsFuture=Index>History.Cursor;

                var Content=new Grid{ColumnSpacing=2,HorizontalAlignment=HorizontalAlignment.Stretch};
                Content.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
                Content.ColumnDefinitions.Add(new(){Width=new(1,GridUnitType.Star)});
                Content.ColumnDefinitions.Add(new(){Width=GridLength.Auto});

                var Icon=new UiIcon{
                    Kind=UiIcons.Paths.ContainsKey(Entry.Icon)?Entry.Icon:"edit",
                    VerticalAlignment=VerticalAlignment.Center,
                    Foreground=Ui.Brush(IsCurrent?"UiVioletSoft":IsFuture?"UiSub":"UiInk"),
                };
                var Labels=new StackPanel{Spacing=1,VerticalAlignment=VerticalAlignment.Center};
                Labels.Children.Add(new TextBlock{
                    Text=Entry.Title,
                    FontSize=UiScale.Text,
                    Foreground=Ui.Brush(IsFuture?"UiSub":"UiInk"),
                    TextTrimming=TextTrimming.CharacterEllipsis,
                });
                if(!string.IsNullOrWhiteSpace(Entry.Detail)){
                    Labels.Children.Add(new TextBlock{
                        Text=Entry.Detail,
                        FontSize=Math.Max(10,UiScale.Text-2),
                        Foreground=Ui.Brush("UiSub"),
                        TextTrimming=TextTrimming.CharacterEllipsis,
                    });
                }
                var Right=new TextBlock{
                    Text=IsCurrent?"現在":Entry.At.LocalDateTime.ToString("HH:mm:ss"),
                    FontSize=Math.Max(10,UiScale.Text-2),
                    Foreground=Ui.Brush(IsCurrent?"UiVioletSoft":"UiSub"),
                    VerticalAlignment=VerticalAlignment.Center,
                };
                Grid.SetColumn(Labels,1);
                Grid.SetColumn(Right,2);
                Content.Children.Add(Icon);
                Content.Children.Add(Labels);
                Content.Children.Add(Right);

                var Row=new Button{
                    Content=Content,
                    HorizontalAlignment=HorizontalAlignment.Stretch,
                    HorizontalContentAlignment=HorizontalAlignment.Stretch,
                    Padding=new Thickness(1),
                    Background=IsCurrent?Ui.Brush("UiVioletDim"):Ui.Brush("UiClear"),
                    BorderBrush=IsCurrent?Ui.Brush("UiViolet"):Ui.Brush("UiClear"),
                    BorderThickness=new Thickness(1),
                    Opacity=IsFuture?0.62:1.0,
                };
                AutomationProperties.SetName(Row,$"{Entry.Title} {Entry.Detail}");
                Row.Click+=(_,_)=>{
                    Popup?.Hide();
                    if(!IsCurrent){this.JumpSceneHistory(TargetIndex);}
                };
                List.Children.Add(Row);
            }
            Root.Children.Add(new ScrollViewer{
                MaxHeight=UiScale.Size(340),
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
                Content=List,
            });
        }

        Popup=Ui.Flyout(Root);
        Popup.ShowAt((FrameworkElement)Sender);
    });
}
