using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Input;
using static AIGameEngine.Contracts.UiText;

namespace AIGameEngine.Studio;

/// <summary>左の列。お気に入り、フォルダーの木、コレクション。</summary>
public sealed partial class ContentBrowserPane{
    /// <summary>これより狭いと、左の列をしまってタイルに場所を譲る。</summary>
    private const double SideFrom=620;
    private readonly ScrollViewer Side=new(){VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollMode=ScrollMode.Disabled};
    private readonly StackPanel SideRows=new(){Spacing=2,Padding=new(4,0,4,4)};
    private static string FavoritesName=>T("お気に入り","Favorites","Favoritos","收藏夹","즐겨찾기");
    private static string CollectionsName=>T("コレクション","Collections","Colecciones","合集","컬렉션");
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
            if(this.Favorites.Count==0){this.SideNote(T("フォルダーかファイルを右クリックして足します。","Right-click a folder or file to add it.","Haz clic derecho en una carpeta o archivo para añadirlo.","右键单击文件夹或文件即可添加。","폴더나 파일을 우클릭해 추가합니다."));}
        }
        if(this.Section(this.Game??T("ゲーム","Game","Juego","游戏","게임"),null)){
            foreach(var (Item,Depth,HasFolders) in this.Library.Tree(this.Expanded)){
                var Open=Item.Path==ContentLibrary.Root||this.Expanded.Contains(Item.Path);
                this.SideRow(Item.Path,Item.Name,"foldertile",ContentType.Folder.Color,Depth+1,()=>this.Go(Item.Path),null,HasFolders&&Item.Path!=ContentLibrary.Root?Open:null);
            }
        }
        var More=Ui.IconButton("plus",T("コレクションを作る","Create collection","Crear colección","新建合集","컬렉션 만들기"));
        More.Click+=(_,_)=>this.AskCollection(null);
        if(this.Section(CollectionsName,More)){
            foreach(var Name in this.Collections.Keys.Order(StringComparer.CurrentCulture)){
                this.SideRow(CollectionStart+Name,$"{Name}（{this.Collections[Name].Length}）","collection","#8FA8D9",0,()=>this.Go(CollectionStart+Name),()=>{
                    this.Collections.Remove(Name);
                    this.SaveCollections();
                });
            }
            if(this.Collections.Count==0){this.SideNote(T("よく使う物を、場所に関係なくまとめます。","Group frequently used items wherever they are.","Agrupa lo que más usas esté donde esté.","把常用内容归在一起，不受位置限制。","자주 쓰는 것을 위치에 상관없이 모읍니다."));}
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
            AutomationProperties.SetName(Fold,IsOpen?T($"{Name} を閉じる",$"Close {Name}",$"Cerrar {Name}",$"收起 {Name}",$"{Name} 닫기"):T($"{Name} を開く",$"Open {Name}",$"Abrir {Name}",$"展开 {Name}",$"{Name} 열기"));
            Fold.Click+=(_,_)=>{
                if(!this.Expanded.Remove(Path)){this.Expanded.Add(Path);}
                this.ShowSideRows();
            };
            Row.Children.Add(Fold);
        }
        var Line=new Button{Style=Ui.Style("UiBare"),Content=Ui.Line(Icon,Name,null,Ui.Tint(Color)),Padding=new(2,0,2,0)};
        AutomationProperties.SetName(Line,T($"フォルダー {Name}",$"Folder {Name}",$"Carpeta {Name}",$"文件夹 {Name}",$"폴더 {Name}"));
        Line.Click+=(_,_)=>Pick();
        SetColumn(Line,1);
        Row.Children.Add(Line);
        Line.RightTapped+=(_,Args)=>{
            Args.Handled=true;
            if(Remove!=null){this.ShowMenu(Line,[("trash",T("一覧から外す","Remove from list","Quitar de la lista","从列表中移除","목록에서 빼기"),Remove)]);}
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
            var Name=new TextBox{Header=T("コレクションの名前","Collection name","Nombre de la colección","合集名称","컬렉션 이름")};
            var Dialog=new UiDialog{XamlRoot=this.XamlRoot,Title=T("コレクションを作る","Create collection","Crear colección","新建合集","컬렉션 만들기"),Content=Name,PrimaryButtonText=T("作る","Create","Crear","创建","만들기"),CloseButtonText=T("戻る","Back","Atrás","返回","뒤로")};
            if(await Dialog.ShowAsync()!=ContentDialogResult.Primary){return;}
            var Text=Name.Text.Trim();
            if(Text.Length==0){throw new InvalidDataException(T("コレクションの名前を入力してください。","Enter a collection name.","Escribe un nombre para la colección.","请输入合集名称。","컬렉션 이름을 입력하세요."));}
            if(this.Collections.ContainsKey(Text)){throw new InvalidDataException(T($"「{Text}」はもうあります。",$"“{Text}” already exists.",$"«{Text}» ya existe.",$"“{Text}”已存在。",$"‘{Text}’은(는) 이미 있습니다."));}
            this.Collections[Text]=First==null?[]:[First];
            this.Folded.Remove(CollectionsName);
            this.SaveCollections();
        }catch(Exception Error)when(!global::AIGameEngine.Contracts.ExceptionGuard.IsFatal(Error)){this.Failed(Error);}
    }

    // ---- 右クリックのメニュー ----

    private void ShowItemMenu(FrameworkElement Anchor,ContentItem Item){
        var Rows=new List<(string Icon,string Label,Action Run)>{("goto",Item.IsFolder?T("このフォルダーへ移動","Go to this folder","Ir a esta carpeta","前往此文件夹","이 폴더로 이동"):T("開く","Open","Abrir","打开","열기"),()=>this.Open(Item))};
        Rows.AddRange(this.MenuWanted(Item));
        Rows.Add(("star",this.Favorites.Contains(Item.Path)?T("お気に入りから外す","Remove from favorites","Quitar de favoritos","取消收藏","즐겨찾기에서 빼기"):T("お気に入りに追加","Add to favorites","Añadir a favoritos","添加到收藏夹","즐겨찾기에 추가"),()=>this.Star(Item.Path)));
        if(!Item.IsFolder){
            if(this.IsCollection(this.Trail.Current,out var Now)){
                Rows.Add(("minus",T($"「{Now}」から外す",$"Remove from “{Now}”",$"Quitar de «{Now}»",$"从“{Now}”中移除",$"‘{Now}’에서 빼기"),()=>{
                    this.Collections[Now]=[..this.Collections[Now].Where(Path=>Path!=Item.Path)];
                    this.SaveCollections();
                }));
            }
            foreach(var Name in this.Collections.Keys.Order(StringComparer.CurrentCulture)){
                if(!this.Collections[Name].Contains(Item.Path)){Rows.Add(("collection",T($"コレクション「{Name}」に追加",$"Add to collection “{Name}”",$"Añadir a la colección «{Name}»",$"添加到合集“{Name}”",$"컬렉션 ‘{Name}’에 추가"),()=>this.Collect(Name,Item.Path)));}
            }
            Rows.Add(("plus",T("新しいコレクションに追加…","Add to new collection…","Añadir a una colección nueva…","添加到新合集…","새 컬렉션에 추가…"),()=>this.AskCollection(Item.Path)));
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
