using AIGameEngine.Authoring;
using Microsoft.UI.Xaml.Automation;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private void AddStarterAssetRows(string Query){
        var Templates=new StackPanel{Spacing=2};
        foreach(var Template in this.Workspace.Templates){
            var PathName=this.Workspace.TemplateStartupScene(Template);
            var Label=$"{Template} · {Path.GetFileNameWithoutExtension(PathName)}";
            if(!Label.Contains(Query,StringComparison.OrdinalIgnoreCase)){continue;}
            var Row=this.CreateStarterAssetRow(Label);
            Row.Click+=(_,_)=>this.OpenTemplateLevel(Template,PathName);
            Templates.Children.Add(Row);
        }
        this.AddStarterAssetGroup("テンプレートレベル",Templates);
        var Folder=Environment.GetEnvironmentVariable("AIGE_STUDIO_LOCAL_ASSETS");
        if(string.IsNullOrWhiteSpace(Folder)){
            Folder=Path.Combine(this.Workspace.EngineRoot,".artifacts","local-studio-assets");
        }else{
            Folder=Path.GetFullPath(Folder);
        }
        if(!Directory.Exists(Folder)){return;}
        var Local=new StackPanel{Spacing=2};
        foreach(var File in new DirectoryInfo(Folder).EnumerateFiles().OrderBy(File=>File.Name,StringComparer.OrdinalIgnoreCase)){
            if((File.Attributes&System.IO.FileAttributes.ReparsePoint)!=0||
                File.Extension.ToLowerInvariant()is not(".glb"or".gltf"or".fbx"or".blend"or".wav")||
                !File.Name.Contains(Query,StringComparison.OrdinalIgnoreCase)){continue;}
            var Row=this.CreateStarterAssetRow(File.Name);
            Row.IsEnabled=this.Game!=null;
            object 選んだ値;
            if(this.Game==null){
                選んだ値="ゲームを開くと取り込めます。";
            }else{
                選んだ値="選択中のゲームへ取り込む";
            }
            ToolTipService.SetToolTip(Row,選んだ値);
            Row.Click+=async(_,_)=>{
                try{
                    this.Feedback("click",Row);
                    await this.ImportAssetPath(File.FullName,SelectResult:true);
                }catch(OperationCanceledException)when(this.Lifetime.IsCancellationRequested){}catch(Exception Error){this.ShowError(Error);}
            };
            Local.Children.Add(Row);
        }
        this.AddStarterAssetGroup("ローカル検証素材",Local);
    }
    private void AddStarterAssetGroup(string Title,StackPanel Rows){
        if(Rows.Children.Count==0){return;}
        Rows.Children.Insert(0,new TextBlock{Text=Title,FontSize=this.ContentTextSize,FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
        this.AssetTree.Children.Add(Rows);
    }
    private Button CreateStarterAssetRow(string Label){
        var Row=new Button{Content=new TextBlock{Text=Label,TextTrimming=TextTrimming.CharacterEllipsis,CharacterSpacing=-50},
            HorizontalAlignment=HorizontalAlignment.Stretch,HorizontalContentAlignment=HorizontalAlignment.Left,
            FontSize=this.ContentTextSize,Padding=new Thickness(1),MinHeight=this.ContentTextSize+2};
        AutomationProperties.SetName(Row,Label);
        return Row;
    }
    private async void OpenTemplateLevel(string Template,string PathName){
        try{
            if(this.Game is{}CurrentGame&&
                this.TemplateLevelExists(CurrentGame,Template,PathName)){
                this.OpenProjectFile(PathName);
                return;
            }
            var Games=new ComboBox{Header="開く既存ゲーム",HorizontalAlignment=HorizontalAlignment.Stretch,
                ItemsSource=this.Workspace.Games().Where(Game=>this.TemplateLevelExists(Game,Template,PathName)).ToArray()};
            var Name=new TextBox{Header="新規ゲーム名"};
            var Panel=new StackPanel{Spacing=2};
            if(Games.Items.Count>0){Panel.Children.Add(Games);}
            Panel.Children.Add(Name);
            var 二つ目のボタン="";
            if(Games.Items.Count>0){
                二つ目のボタン="既存を開く";
            }
            var Dialog=new ContentDialog{Title=Path.GetFileNameWithoutExtension(PathName),Content=Panel,XamlRoot=this.XamlRoot,
                PrimaryButtonText="作成して開く",SecondaryButtonText=二つ目のボタン,
                CloseButtonText="戻る",IsPrimaryButtonEnabled=false,IsSecondaryButtonEnabled=false};
            Games.SelectionChanged+=(_,_)=>Dialog.IsSecondaryButtonEnabled=Games.SelectedItem is string;
            Name.TextChanged+=(_,_)=>Dialog.IsPrimaryButtonEnabled=!string.IsNullOrWhiteSpace(Name.Text);
            var Choice=await Dialog.ShowAsync();
            if(Choice==ContentDialogResult.None){return;}
            if(Choice==ContentDialogResult.Primary){
                this.CreateProject(Name.Text.Trim(),Template);
            }else if(Games.SelectedItem is string Existing){
                this.SavePending();
                this.GamesBox.SelectedItem=Existing;
                if(this.Game!=Existing){return;}
            }
            if(this.Game is{}Game&&this.TemplateLevelExists(Game,Template,PathName)){
                this.OpenProjectFile(PathName);
            }
        }catch(Exception Error){this.ShowError(Error);}
    }
    private bool TemplateLevelExists(string Game,string Template,string PathName){
        var Info=this.Workspace.Inspect(Game);
        return Info.Template==Template&&Info.Files.Contains(PathName,StringComparer.OrdinalIgnoreCase);
    }
}
