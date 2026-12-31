using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;

namespace AIGameEngine.Studio;

/// <summary>左の列。お気に入り、フォルダーの木、コレクション。</summary>
public sealed partial class ContentBrowserPane{
    /// <summary>これより狭いと、左の列をしまってタイルに場所を譲る。</summary>
    private const double SideFrom=620;
    private readonly ScrollViewer Side=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled};
    private readonly StackPanel SideRows=new(){Spacing=2,Padding=new(4,0,4,4)};
    private const string FavoritesName="お気に入り",CollectionsName="コレクション";
    private readonly HashSet<string> Folded=new(StringComparer.Ordinal);

    private void InitializeSide(){
        this.Side.Content=this.SideRows;
        this.Body.Children.Add(this.Side);
        this.ShowSide();
    }
    private void ShowSide(){
        this.Side.Width=UiScale.Size(210);
        this.Side.Visibility=this.HideSide||(this.ActualWidth>0&&this.ActualWidth<UiScale.Size(SideFrom))?Visibility.Collapsed:Visibility.Visible;
    }
    /// <summary>ゲームを開いたとき、空の見出しは畳み、フォルダーの木を広く見せる。</summary>
    private void FoldEmpty(){
        this.Folded.Clear();
        if(this.Favorites.Count==0){this.Folded.Add(FavoritesName);}
        if(this.Collections.Count==0){this.Folded.Add(CollectionsName);}
    }
    private void ShowSideRows(){
        this.SideRows.Children.Clear();
        this.ShowSide();
        if(this.Section(FavoritesName,null)){
            foreach(var Path in this.Favorites){
                if(this.Library.Find(Path) is {} Item){this.SideRow(Item.Path,Item.Name,"starred",ContentType.Folder.Color,0,()=>this.OpenFavorite(Item),()=>this.Star(Item.Path));}
            }
            if(this.Favorites.Count==0){this.SideNote("フォルダーかファイルを右クリックして足します。");}
        }
        if(this.Section(this.Game??"ゲーム",null)){
            foreach(var (Item,Depth,HasFolders) in this.Library.Tree(this.Expanded)){
                var Open=Item.Path==ContentLibrary.Root||this.Expanded.Contains(Item.Path);
                this.SideRow(Item.Path,Item.Name,"foldertile",ContentType.Folder.Color,Depth+1,()=>this.Go(Item.Path),null,HasFolders&&Item.Path!=ContentLibrary.Root?Open:null);
            }
        }
        var More=Ui.IconButton("plus","コレクションを作る");
        More.Click+=(_,_)=>this.AskCollection(null);
        if(this.Section(CollectionsName,More)){
            foreach(var Name in this.Collections.Keys.Order(StringComparer.CurrentCulture)){
                this.SideRow(CollectionStart+Name,$"{Name}（{this.Collections[Name].Length}）","collection","#8FA8D9",0,()=>this.Go(CollectionStart+Name),()=>{
                    this.Collections.Remove(Name);
                    this.SaveCollections();
                });
            }
            if(this.Collections.Count==0){this.SideNote("よく使う物を、場所に関係なくまとめます。");}
        }
    }
    private bool Section(string Name,Button? Tool){
        var Open=!this.Folded.Contains(Name);
        var Row=new Grid{Background=Ui.Brush("UiCell"),Margin=new(0,2,0,0)};
        Row.ColumnDefinitions.Add(new());
        Row.ColumnDefinitions.Add(new(){Width=GridLength.Auto});
        var Head=Ui.Button(Open?"down":"right",Name,()=>{
            if(!this.Folded.Remove(Name)){this.Folded.Add(Name);}
            this.ShowSideRows();
        });
        Head.HorizontalAlignment=HorizontalAlignment.Stretch;
        Head.HorizontalContentAlignment=HorizontalAlignment.Stretch;
        Row.Children.Add(Head);
        if(Tool!=null){
            SetColumn(Tool,1);
            Row.Children.Add(Tool);
        }
        this.SideRows.Children.Add(Row);
        return Open;
    }
    private void SideNote(string Text)=>this.SideRows.Children.Add(new TextBlock{Text=Text,Margin=new(8,2),FontSize=UiScale.Small,Foreground=Ui.Brush("UiSub"),TextWrapping=TextWrapping.Wrap});
    /// <param name="Open">中にフォルダーがあるときの、開いているかどうか。なければ null。</param>
    private void SideRow(string Path,string Name,string Icon,string Color,int Depth,Action Pick,Action? Remove,bool? Open=null){
        var Row=new Grid{Height=UiScale.ListRow,Padding=new(Depth*UiScale.Size(12),0,0,0),Background=Ui.Brush(this.Trail.Current==Path?"UiVioletDim":"UiClear")};
        Row.ColumnDefinitions.Add(new(){Width=new(UiScale.Size(18))});
        Row.ColumnDefinitions.Add(new());
        if(Open is {} IsOpen){
            var Fold=new Button{Style=Ui.Style("UiBare"),Content=new UiIcon(IsOpen?"down":"right"){Foreground=Ui.Brush("UiSub")}};
            AutomationProperties.SetName(Fold,Name+(IsOpen?" を閉じる":" を開く"));
            Fold.Click+=(_,_)=>{
                if(!this.Expanded.Remove(Path)){this.Expanded.Add(Path);}
                this.ShowSideRows();
            };
            Row.Children.Add(Fold);
        }
        var Line=new Button{Style=Ui.Style("UiBare"),Content=Ui.Line(Icon,Name,null,Ui.Tint(Color)),Padding=new(2,0,2,0)};
        AutomationProperties.SetName(Line,"フォルダー "+Name);
        Line.Click+=(_,_)=>Pick();
        SetColumn(Line,1);
        Row.Children.Add(Line);
        Line.RightTapped+=(_,Args)=>{
            Args.Handled=true;
            if(Remove!=null){this.ShowMenu(Line,[("trash","一覧から外す",Remove)]);}
            else if(this.Library.Find(Path) is {} Item){this.ShowItemMenu(Line,Item);}
        };
        this.SideRows.Children.Add(Row);
    }
    private void OpenFavorite(ContentItem Item){
        if(Item.IsFolder){this.Go(Item.Path);}else{this.Follow(Item.Path);}
    }

    // ---- お気に入りとコレクション ----

    private void Star(string Path){
        if(!this.Favorites.Remove(Path)){
            this.Favorites.Add(Path);
            this.Folded.Remove(FavoritesName);
        }
        if(this.Game is {} Name){this.Save(()=>StudioSettings.SaveFavorites(Name,this.Favorites));}
        this.ShowSideRows();
    }
    private void SaveCollections(){
        if(this.Game is {} Name){this.Save(()=>StudioSettings.SaveCollections(Name,this.Collections));}
        this.ShowAll();
    }
    private void Save(Action Write){
        try{Write();}
        catch(Exception Error)when(Error is IOException or UnauthorizedAccessException){this.Failed(Error);}
    }
    private void Collect(string Name,string Path){
        var Now=this.Collections.GetValueOrDefault(Name,[]);
        if(!Now.Contains(Path)){this.Collections[Name]=[..Now,Path];}
        this.Folded.Remove(CollectionsName);
        this.SaveCollections();
    }
    /// <summary>名前を聞いてコレクションを作る。物を渡したときは、最初の中身にする。</summary>
    private async void AskCollection(string? First){
        try{
            var Name=new TextBox{Header="コレクションの名前"};
            var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title="コレクションを作る",Content=Name,PrimaryButtonText="作る",CloseButtonText="戻る"};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            var Text=Name.Text.Trim();
            if(Text.Length==0){throw new InvalidDataException("コレクションの名前を入力してください。");}
            if(this.Collections.ContainsKey(Text)){throw new InvalidDataException($"「{Text}」はもうあります。");}
            this.Collections[Text]=First==null?[]:[First];
            this.Folded.Remove(CollectionsName);
            this.SaveCollections();
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Failed(Error);}
    }

    // ---- 右クリックのメニュー ----

    private void ShowItemMenu(FrameworkElement Anchor,ContentItem Item){
        var Rows=new List<(string Icon,string Label,Action Run)>{("goto",Item.IsFolder?"このフォルダーへ移動":"開く",()=>this.Open(Item))};
        Rows.AddRange(this.MenuWanted(Item));
        Rows.Add(("star",this.Favorites.Contains(Item.Path)?"お気に入りから外す":"お気に入りに追加",()=>this.Star(Item.Path)));
        if(!Item.IsFolder){
            if(this.IsCollection(this.Trail.Current,out var Now)){
                Rows.Add(("minus",$"「{Now}」から外す",()=>{
                    this.Collections[Now]=[..this.Collections[Now].Where(Path=>Path!=Item.Path)];
                    this.SaveCollections();
                }));
            }
            foreach(var Name in this.Collections.Keys.Order(StringComparer.CurrentCulture)){
                if(!this.Collections[Name].Contains(Item.Path)){Rows.Add(("collection",$"コレクション「{Name}」に追加",()=>this.Collect(Name,Item.Path)));}
            }
            Rows.Add(("plus","新しいコレクションに追加…",()=>this.AskCollection(Item.Path)));
        }
        this.ShowMenu(Anchor,Rows);
    }
    private void ShowMenu(FrameworkElement Anchor,IEnumerable<(string Icon,string Label,Action Run)> Rows){
        var Panel=new StackPanel{Spacing=UiScale.Gap,MinWidth=UiScale.Size(200)};
        var Popup=Ui.Flyout(Panel);
        foreach(var (Icon,Label,Run) in Rows){
            var Item=Ui.Button(Icon,Label,()=>{
                Popup.Hide();
                Run();
            });
            Item.Style=Ui.Style("UiMenuItem");
            Item.HorizontalAlignment=HorizontalAlignment.Stretch;
            Panel.Children.Add(Item);
        }
        if(Panel.Children.Count>0){Popup.ShowAt(Anchor);}
    }
}
