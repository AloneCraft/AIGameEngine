using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using AIGameEngine.Authoring;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private readonly List<(string Type,InspectorExpander View)>SystemUsageCards=[];
    private(string Path,DateTime Stamp,long Length)?SystemUsageVersion;
    private XElement?SystemUsageIndex;
    private ILookup<string,XElement>?SystemMethods;
    private JsonObject?UsageNode;
    private JsonObject?UsageParent;
    private bool UsageHasParent;
    private bool UsageParentHasParent;
    private void InitializeSystemUsage(){
        var timer=new DispatcherTimer{Interval=TimeSpan.FromSeconds(1)};
        timer.Tick+=(_,_)=>this.RefreshSystemUsage();
        this.Loaded+=(_,_)=>timer.Start();
        this.Unloaded+=(_,_)=>timer.Stop();
        this.BuildTarget.SelectionChanged+=(_,_)=>this.RefreshSystemUsage(force:true);
    }
    private void RefreshSystemUsage(bool force=false){
        if(this.SystemUsageCards.Count==0||this.Game is not{}game||this.Current==null||
            this.UsageNode==null||this.BuildTarget.SelectedItem is not ComboBoxItem target){return;}
        var path=Path.Combine(this.Workspace.GameDirectory(game),".cge","inspector",target.Tag+".index");
        var file=new FileInfo(path);
        long 選んだ値;
        if(file.Exists){
            選んだ値=file.Length;
        }else{
            選んだ値=0L;
        }
        var version=(path,file.LastWriteTimeUtc,選んだ値);
        if(this.SystemUsageVersion!=version){
            this.SystemUsageIndex=null;
            this.SystemMethods=null;
            try{
                if(file.Exists){
                    var text=File.ReadAllText(path);
                    if(text.StartsWith("//",StringComparison.Ordinal)){
                        var index=XElement.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(text.Substring(2))));
                        if(index.Name=="systems"&&(string?)index.Attribute("version")=="1"){
                            var methods=index.Elements("method").ToArray();
                            if(methods.Any(m=>new[]{"file","signature","symbols","owner"}.Any(a=>m.Attribute(a)==null)
                                ||!bool.TryParse((string?)m.Attribute("conditional"),out _)
                                ||m.Elements("component").Any(p=>p.Attribute("type")==null||p.Attribute("name")==null||(string?)p.Attribute("access")is not("in"or"ref"))
                                ||m.Elements("parent").Any(p=>p.Attribute("type")==null))
                                ||index.Elements("companion").Any(p=>p.Attribute("runtime")==null||p.Attribute("authored")==null)){
                                throw new FormatException("Invalid system index");
                            }
                            this.SystemMethods=methods.SelectMany(m=>m.Elements("component").Select(TypeName).Distinct()
                                .Select(type=>(type,method:m))).ToLookup(p=>p.type,p=>p.method,StringComparer.Ordinal);
                            this.SystemUsageIndex=index;
                        }
                    }
                }
                this.SystemUsageVersion=version;
            }catch(Exception e)when(e is IOException or UnauthorizedAccessException or FormatException or System.Xml.XmlException){
                this.SystemUsageVersion=version;
            }
        }else if(!force){return;}
        var types=this.EffectiveTypes(this.UsageNode,this.UsageHasParent);
        var parentTypes=this.EffectiveTypes(this.UsageParent,this.UsageParentHasParent);
        foreach(var(type,view)in this.SystemUsageCards){
            var methods=this.SystemMethods?[type].ToArray();
            if(methods==null){
                view.Header="使用するシステム";
            }else{
                view.Header=$"使用するシステム（{methods.Length}）";
            }
            var body=new StackPanel{Spacing=2};
            view.Content=body;
            if(methods==null||methods.Length==0){
                string 選んだ値2;
                if(methods==null){
                    選んだ値2="システム情報を取得できません";
                }else{
                    選んだ値2="この型を直接引数に取る Update はありません";
                }
                body.Children.Add(new TextBlock{Text=選んだ値2});
                continue;
            }
            foreach(var method in methods){
                foreach(var parameter in method.Elements("component").Where(p=>TypeName(p)==type)){
                    var name=(string)parameter.Attribute("name")!;
                    var access=(string)parameter.Attribute("access")!;
                    var signature=(string)method.Attribute("signature")!;
                    var declaration=SyntaxFactory.ParseParameterList(signature.Substring("Update".Length));
                    var span=declaration.Parameters.Single(p=>p.Identifier.ValueText==name).Span;
                    var start=span.Start+"Update".Length;
                    var end=span.End+"Update".Length;
                    var title=new TextBlock{TextWrapping=TextWrapping.Wrap};
                    title.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=ShortName((string)method.Attribute("owner")!)+"."+signature[..start]});
                    title.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=signature[start..end],FontWeight=Microsoft.UI.Text.FontWeights.Bold});
                    title.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=signature[end..]+" ↗"});
                    var link=new HyperlinkButton{Content=title,
                        Padding=new Thickness(1),MinHeight=0,HorizontalAlignment=HorizontalAlignment.Left};
                    ToolTipService.SetToolTip(link,(string?)method.Attribute("owner")+"."+(string?)method.Attribute("signature"));
                    link.Click+=async(_,_)=>await this.ShowSystemSource(method,name,link);
                    body.Children.Add(link);
                    string 選んだ値3;
                    if(access=="in"){
                        選んだ値3="読み取り";
                    }else{
                        選んだ値3="読み書き可能";
                    }
                    body.Children.Add(new TextBlock{Text=$"引数名  {name}    {選んだ値3}",FontWeight=Microsoft.UI.Text.FontWeights.SemiBold});
                }
                var missing=method.Elements("component").Select(TypeName).Where(t=>!types.Contains(t)).Select(ShortName)
                    .Concat(method.Elements("parent").Select(TypeName).Where(t=>!parentTypes.Contains(t)).Select(t=>"親の "+ShortName(t))).Distinct().ToArray();
                string 選んだ値4;
                if(missing.Length>0){
                    選んだ値4="不足 · "+string.Join("、",missing);
                }else if((bool?)method.Attribute("conditional")==true){
                    選んだ値4="構成一致 · 実行時に判定";
                }else{
                    選んだ値4="構成一致";
                }
                body.Children.Add(new TextBlock{Text=選んだ値4});
            }
        }
    }
    private static string ShortName(string type)=>type.Split('.').Last();
    private static string TypeName(XElement element)=>((string)element.Attribute("type")!).Replace("global::","");
    private HashSet<string>EffectiveTypes(JsonObject?node,bool hasParent){
        var types=(node?["components"]as JsonArray??[]).OfType<JsonObject>().Select(c=>(string)c["type"]!).ToHashSet(StringComparer.Ordinal);
        if(node==null){return types;}
        if(types.Count==0){types.Add("AIGameEngine.Entities.SceneNodeTag");}
        foreach(var pair in this.SystemUsageIndex?.Elements("companion")??[]){
            if(types.Contains(((string)pair.Attribute("authored")!).Replace("global::",""))){types.Add(((string)pair.Attribute("runtime")!).Replace("global::",""));}
        }
        if(hasParent){types.Add("AIGameEngine.Entities.Parent");}
        return types;
    }
    private async Task ShowSystemSource(XElement method,string name,Control link){
        var file=(string)method.Attribute("file")!;
        var dialog=new ContentDialog{XamlRoot=this.XamlRoot,Title=Path.GetFileName(file),CloseButtonText="閉じる",Content="宣言位置を特定できません"};
        try{
            var source=(await File.ReadAllTextAsync(file)).Replace("\r\n","\n");
            var options=new CSharpParseOptions(preprocessorSymbols:((string)method.Attribute("symbols")!).Split(';',StringSplitOptions.RemoveEmptyEntries));
            var tree=CSharpSyntaxTree.ParseText(source,options);
            var signature=(string)method.Attribute("signature")!;
            var expected=SyntaxFactory.ParseParameterList(signature.Substring("Update".Length));
            var matches=tree.GetRoot().DescendantNodes().OfType<MethodDeclarationSyntax>().Where(m=>
                m.Identifier.ValueText=="Update"&&SyntaxFactory.AreEquivalent(m.ParameterList,expected)&&
                string.Join(".",m.Ancestors().Reverse().Select(a=>a switch{
                    BaseNamespaceDeclarationSyntax ns=>ns.Name.ToString(),TypeDeclarationSyntax t=>t.Identifier.ValueText+t.TypeParameterList?.ToString(),_=>null
                }).OfType<string>())==(string?)method.Attribute("owner")).Take(2).ToArray();
            if(matches.Length==1&&matches[0].ParameterList.Parameters.FirstOrDefault(p=>p.Identifier.ValueText==name)is{}parameter){
                var line=tree.GetLineSpan(matches[0].Identifier.Span).StartLinePosition.Line+1;
                var lines=source.Split('\n');
                var at=tree.GetLineSpan(parameter.Identifier.Span).StartLinePosition;
                var list=new ListView{MinWidth=440,MaxHeight=500,SelectionMode=ListViewSelectionMode.None};
                var highlight=new TextBlock{IsTextSelectionEnabled=true};
                var value=lines[at.Line];
                highlight.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=value[..at.Character]});
                highlight.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=parameter.Identifier.Text,FontWeight=Microsoft.UI.Text.FontWeights.Bold});
                highlight.Inlines.Add(new Microsoft.UI.Xaml.Documents.Run{Text=value[(at.Character+parameter.Identifier.Span.Length)..]});
                var items=lines.Select((v,i)=>{
                    if(i==at.Line){
                        return(object)highlight;
                    }else{
                        return(object)v;
                    }
                }).ToArray();
                list.ItemsSource=items;
                dialog.Title=Path.GetFileName(file)+" · "+line;
                dialog.Content=list;
                dialog.Opened+=(_,_)=>list.DispatcherQueue.TryEnqueue(()=>list.ScrollIntoView(highlight,ScrollIntoViewAlignment.Leading));
            }
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){dialog.Content="ソースを取得できません";}
        await dialog.ShowAsync();
        link.Focus(FocusState.Programmatic);
    }
}
