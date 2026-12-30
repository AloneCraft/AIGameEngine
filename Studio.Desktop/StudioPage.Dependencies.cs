using Microsoft.UI.Xaml.Automation;

namespace AIGameEngine.Studio;

// 開いている C# に関係するシステムと部品を、コードの下に並べる。
public sealed partial class StudioPage{
    private void ToggleDependencies(object Sender,RoutedEventArgs Args){
        if(this.DependencyToggle?.IsChecked==true&&this.FlowToggle?.IsChecked==true){this.FlowToggle.IsChecked=false;}
        this.RefreshDependencies();
    }
    private void CloseDependencies(object Sender,RoutedEventArgs Args){
        if(this.DependencyToggle!=null){this.DependencyToggle.IsChecked=false;}
    }

    private void RefreshDependencies(){
        if(this.DependencyPanel==null||this.DependencyToggle==null){return;}
        var Visible=this.CanAnalyze&&this.DependencyToggle.IsChecked==true;
        this.DependencyPanel.Visibility=Visible?Visibility.Visible:Visibility.Collapsed;
        this.DependencyRows.Children.Clear();
        if(!Visible){return;}
        try{
            var Current=this.Current!.Path;
            var Systems=CodeDependencies.Read(this.Workspace.Inspect(this.Game!).Files.Where(Name=>Name.EndsWith(".cs",StringComparison.OrdinalIgnoreCase))
                .Select(Name=>{
                    if(Name==Current){return(Name,this.Code.Text);}
                    return(Name,this.Workspace.Read(this.Game!,Name).Text);
                }));
            // 開いているファイルのシステムと、開いているファイルの型を使う他のファイルのシステムを出す。
            var Declared=Microsoft.CodeAnalysis.CSharp.CSharpSyntaxTree.ParseText(this.Code.Text).GetRoot().DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.TypeDeclarationSyntax>().Select(Type=>Type.Identifier.ValueText).ToHashSet();
            var Shown=Systems.Where(System=>System.File==Current||System.Uses.Any(Use=>Declared.Contains(Use.Component))).ToArray();
            this.AddDependencyText(Shown.Length==0?"このファイルに関係するシステムはありません。":
                "ソースの宣言から読み取った関係です（エンジンに内蔵されたシステムは含みません）。名前を押すとコードへ移ります。",0,true);
            foreach(var System in Shown){
                var Order=new List<string>();
                if(System.Phase!=null){Order.Add(System.Phase);}
                if(System.After.Length!=0){Order.Add(string.Join("、",System.After)+" の後");}
                if(System.Before.Length!=0){Order.Add(string.Join("、",System.Before)+" の前");}
                this.AddDependencyLink(System,System.Name+(Order.Count==0?"":"（"+string.Join("・",Order)+"）"),0);
                foreach(var Use in System.Uses){
                    var Others=Systems.Where(Other=>Other!=System).SelectMany(Other=>Other.Uses.Where(Item=>Item.Component==Use.Component)
                        .Select(Item=>Other.Name+(Item.Writes?"（書く）":"（読む）"))).ToArray();
                    this.AddDependencyText((Use.Writes?"書く　":"読む　")+Use.Component+(Others.Length==0?"":"　← 他に "+string.Join("、",Others)),12,false);
                }
            }
        }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException){
            this.AddDependencyText("依存関係を読めません。 "+Error.Message,0,false);
        }
    }

    private void AddDependencyText(string Text,double Indent,bool Note){
        var Item=new TextBlock{Text=Text,TextWrapping=TextWrapping.Wrap,Margin=new(Indent,0,0,0)};
        if(Note){Item.Foreground=Ui.Brush("UiSub");}
        this.DependencyRows.Children.Add(Item);
    }

    private void AddDependencyLink(SystemInfo System,string Text,double Indent){
        var Link=new HyperlinkButton{Content=Text,Padding=new(0),MinHeight=0,Margin=new(Indent,2,0,0),Foreground=CodeBrushes[CodeKind.Struct]};
        AutomationProperties.SetName(Link,System.Name+" のコードへ移動");
        Link.Click+=(Sender,_)=>this.Command(Sender,()=>{
            if(this.Current?.Path!=System.File){this.SelectFilePath(System.File);}
            if(this.Current?.Path!=System.File){return;}
            this.Code.Focus(FocusState.Programmatic);
            this.Code.Select(Math.Min(System.Offset,this.Code.Text.Length),System.Name.Length);
        });
        this.DependencyRows.Children.Add(Link);
    }
}
