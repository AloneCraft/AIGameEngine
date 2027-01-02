using Microsoft.UI.Xaml.Automation;
using static AIGameEngine.Contracts.UiText;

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
            this.AddDependencyText(Shown.Length==0?T("このファイルに関係するシステムはありません。","No systems relate to this file.","Ningún sistema está relacionado con este archivo.","没有与此文件相关的系统。","이 파일과 관련된 시스템이 없습니다."):
                T("ソースの宣言から読み取った関係です（エンジンに内蔵されたシステムは含みません）。名前を押すとコードへ移ります。","Relations read from source declarations (engine built-in systems excluded). Press a name to jump to the code.","Relaciones leídas de las declaraciones del código (sin los sistemas internos del motor). Pulsa un nombre para ir al código.","从源码声明读取的关系（不含引擎内置系统）。点击名称跳转到代码。","소스 선언에서 읽은 관계입니다(엔진 내장 시스템 제외). 이름을 누르면 코드로 이동합니다."),0,true);
            foreach(var System in Shown){
                var Order=new List<string>();
                if(System.Phase!=null){Order.Add(System.Phase);}
                if(System.After.Length!=0){Order.Add(string.Join(T("、",", ",", ","、",", "),System.After)+T(" の後"," (after)"," (después)"," 之后"," 뒤"));}
                if(System.Before.Length!=0){Order.Add(string.Join(T("、",", ",", ","、",", "),System.Before)+T(" の前"," (before)"," (antes)"," 之前"," 앞"));}
                this.AddDependencyLink(System,System.Name+(Order.Count==0?"":T("（"," ("," (","（","(")+string.Join(T("・",")",")","）",")"),Order)+T("）",", "," · ","・","·")),0);
                foreach(var Use in System.Uses){
                    var Others=Systems.Where(Other=>Other!=System).SelectMany(Other=>Other.Uses.Where(Item=>Item.Component==Use.Component)
                        .Select(Item=>Other.Name+(Item.Writes?T("（書く）"," (writes)"," (escribe)","（写）","(쓰기)"):T("（読む）"," (reads)"," (lee)","（读）","(읽기)")))).ToArray();
                    this.AddDependencyText((Use.Writes?T("書く　","Writes  ","Escribe  ","写　","쓰기　"):T("読む　","Reads  ","Lee  ","读　","읽기　"))+Use.Component+(Others.Length==0?"":T("　← 他に ","　← also: ","　← también: ","　← 另有 ","　← 그 외: ")+string.Join(T("、",", ",", ","、",", "),Others)),12,false);
                }
            }
        }catch(Exception Error)when(Error is IOException or InvalidDataException or UnauthorizedAccessException){
            this.AddDependencyText(T("依存関係を読めません。 ","Cannot read dependencies. ","No se pueden leer las dependencias. ","无法读取依赖关系。","의존 관계를 읽을 수 없습니다. ")+Error.Message,0,false);
        }
    }

    private void AddDependencyText(string Text,double Indent,bool Note){
        var Item=new TextBlock{Text=Text,TextWrapping=TextWrapping.Wrap,Margin=new(Indent,0,0,0)};
        if(Note){Item.Foreground=Ui.Brush("UiSub");}
        this.DependencyRows.Children.Add(Item);
    }

    private void AddDependencyLink(SystemInfo System,string Text,double Indent){
        var Link=new HyperlinkButton{Content=Text,Padding=new(0),MinHeight=0,Margin=new(Indent,2,0,0),Foreground=CodeBrushes[CodeKind.Struct]};
        AutomationProperties.SetName(Link,System.Name+T(" のコードへ移動","Go to code of {0}","Ir al código de {0}","跳转到 {0} 的代码","{0} 코드로 이동"));
        Link.Click+=(Sender,_)=>this.Command(Sender,()=>{
            if(!this.OpenFile(System.File)){return;}
            this.Code.Focus(FocusState.Programmatic);
            this.Code.Select(Math.Min(System.Offset,this.Code.Text.Length),System.Name.Length);
        });
        this.DependencyRows.Children.Add(Link);
    }
}
