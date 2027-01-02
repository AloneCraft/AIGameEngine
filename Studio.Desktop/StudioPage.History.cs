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
            ?T($"変更履歴（戻す: {UndoCount} / やり直す: {RedoCount}） · Ctrl+Z / Ctrl+Y",$"Change history (undo: {UndoCount} / redo: {RedoCount}) · Ctrl+Z / Ctrl+Y",$"Historial (deshacer: {UndoCount} / rehacer: {RedoCount}) · Ctrl+Z / Ctrl+Y",$"更改历史（撤销：{UndoCount} / 重做：{RedoCount}） · Ctrl+Z / Ctrl+Y",$"변경 기록(취소: {UndoCount} / 다시: {RedoCount}) · Ctrl+Z / Ctrl+Y")
            :T("変更履歴（Ctrl+Z / Ctrl+Y）","Change history (Ctrl+Z / Ctrl+Y)","Historial (Ctrl+Z / Ctrl+Y)","更改历史（Ctrl+Z / Ctrl+Y）","변경 기록(Ctrl+Z / Ctrl+Y)");
        ToolTipService.SetToolTip(this.HistoryButton,Tip);
    }

    private string NodeDisplayName(string? Id)=>Id!=null&&this.FindNode(Id) is {} Node?Node.Entry.Name:T("ノード","Node","Nodo","节点","노드");

    private bool UndoSceneEdit(){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return false;}
        if(this.EndRename!=null){return false;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.Undo() is not {} Entry){
            this.Status.Text=T("これ以上元に戻せません。","Nothing more to undo.","No hay más que deshacer.","无法继续撤销。","더 이상 되돌릴 수 없습니다.");
            return false;
        }
        this.ApplyHistoryEntry(Saved,Entry,T("元に戻しました","Undone","Deshecho","已撤销","실행을 취소했습니다"));
        return true;
    }

    private bool RedoSceneEdit(){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return false;}
        if(this.EndRename!=null){return false;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.Redo() is not {} Entry){
            this.Status.Text=T("これ以上やり直せません。","Nothing more to redo.","No hay más que rehacer.","无法继续重做。","더 이상 다시 실행할 수 없습니다.");
            return false;
        }
        this.ApplyHistoryEntry(Saved,Entry,T("やり直しました","Redone","Rehecho","已重做","다시 실행했습니다"));
        return true;
    }

    private void JumpSceneHistory(int Index){
        if(this.Current is not {} Saved||!IsScenePath(Saved.Path)){return;}
        this.FlushInspector();
        var History=this.CurrentSceneHistory();
        if(History?.JumpTo(Index) is not {} Entry){return;}
        this.ApplyHistoryEntry(Saved,Entry,T("履歴を戻しました","Restored from history","Restaurado del historial","已按历史还原","기록을 되돌렸습니다"));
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
        var UndoBtn=Ui.Button("undo",T("元に戻す","Undo","Deshacer","撤销","실행 취소"));
        UndoBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        UndoBtn.IsEnabled=History?.CanUndo==true;
        ToolTipService.SetToolTip(UndoBtn,T("元に戻す（Ctrl+Z）","Undo (Ctrl+Z)","Deshacer (Ctrl+Z)","撤销（Ctrl+Z）","실행 취소(Ctrl+Z)"));
        var RedoBtn=Ui.Button("redo",T("やり直す","Redo","Rehacer","重做","다시 실행"));
        RedoBtn.HorizontalAlignment=HorizontalAlignment.Stretch;
        RedoBtn.IsEnabled=History?.CanRedo==true;
        ToolTipService.SetToolTip(RedoBtn,T("やり直す（Ctrl+Y）","Redo (Ctrl+Y)","Rehacer (Ctrl+Y)","重做（Ctrl+Y）","다시 실행(Ctrl+Y)"));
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
                Text=T("まだ変更履歴はありません。\n移動・回転・拡縮・追加・編集するとここに追加されます。","No change history yet.\nMoving, rotating, scaling, adding and editing appear here.","Aún no hay historial.\nAquí aparecen al mover, girar, escalar, añadir o editar.","还没有更改历史。\n移动、旋转、缩放、添加、编辑后会显示在这里。","아직 변경 기록이 없습니다.\n이동·회전·크기·추가·편집하면 여기에 추가됩니다."),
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
                    Text=IsCurrent?T("現在","Now","Actual","当前","현재"):Entry.At.LocalDateTime.ToString("HH:mm:ss"),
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
