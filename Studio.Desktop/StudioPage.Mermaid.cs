using System.IO.Compression;
using System.Net;
using System.Text;
using PreviewWebView=Microsoft.UI.Xaml.Controls.WebView2;

namespace AIGameEngine.Studio;

public sealed partial class StudioPage {
    private PreviewWebView? MermaidView;
    private string? MermaidDirectory;

    private async void ToggleMermaidPreview(object Sender,RoutedEventArgs Args){
        if(this.MermaidToggle.IsChecked!=true){this.CloseMermaidPreview();return;}
        var DiagramBlocks=FindMermaidDiagrams(this.Code.Text);
        if(DiagramBlocks.Count==0){
            this.CloseMermaidPreview();
            this.Status.Text="Mermaid のコードブロックがありません。";
            return;
        }
        var DirectoryName=Path.Combine(Path.GetTempPath(),"aigameengine-mermaid-"+Guid.NewGuid().ToString("N"));
        var View=new PreviewWebView();
        this.MermaidView=View;
        this.MermaidDirectory=DirectoryName;
        try{
            Directory.CreateDirectory(DirectoryName);
            var HtmlPath=Path.Combine(DirectoryName,"preview.html");
            File.WriteAllText(HtmlPath,MermaidPage(DiagramBlocks));
            using(var Bundle=typeof(StudioPage).Assembly.GetManifestResourceStream("Studio.Mermaid")!){
                using var Script=new GZipStream(Bundle,CompressionMode.Decompress);
                using var Output=File.Create(Path.Combine(DirectoryName,"mermaid.js"));
                Script.CopyTo(Output);
            }
            var Address=new Uri(HtmlPath);
            View.NavigationStarting+=(_,Event)=>{
                if(!Uri.TryCreate(Event.Uri,UriKind.Absolute,out var Destination)||Destination!=Address){Event.Cancel=true;}
            };
            View.NavigationCompleted+=(_,Event)=>{
                if(!Event.IsSuccess&&this.MermaidView==View){
                    this.CloseMermaidPreview();
                    this.Status.Text="Mermaid プレビューを開けませんでした。";
                }
            };
            this.MermaidPreviewHost.Children.Add(View);
            this.MermaidPreviewHost.Visibility=Visibility.Visible;
            await View.EnsureCoreWebView2Async();
            if(this.MermaidView!=View){return;}
            View.Source=Address;
            this.Code.Visibility=Visibility.Collapsed;
        }catch(Exception Error){
            if(this.MermaidView!=View){return;}
            this.CloseMermaidPreview();
            this.Status.Text="Mermaid プレビューを開けませんでした。 "+Error.GetBaseException().Message;
        }
    }

    private void CloseMermaidPreview(){
        this.MermaidToggle.IsChecked=false;
        this.MermaidPreviewHost.Visibility=Visibility.Collapsed;
        this.Code.Visibility=Visibility.Visible;
        var View=this.MermaidView;
        this.MermaidView=null;
        if(View==null){return;}
        this.MermaidPreviewHost.Children.Clear();
        if(this.MermaidDirectory is not { } DirectoryName){return;}
        this.MermaidDirectory=null;
        try{
            File.Delete(Path.Combine(DirectoryName,"preview.html"));
            File.Delete(Path.Combine(DirectoryName,"mermaid.js"));
            if(Directory.Exists(DirectoryName)){Directory.Delete(DirectoryName);}
        }catch(IOException){}
        catch(UnauthorizedAccessException){}
    }

    internal static List<string> FindMermaidDiagrams(string Markdown){
        var Diagrams=new List<string>();
        using var Reader=new StringReader(Markdown);
        var Diagram=new StringBuilder();
        char Fence='\0';
        int Length=0;
        bool Mermaid=false;
        while(Reader.ReadLine() is { } Line){
            var Trimmed=Line.TrimStart(' ');
            int Count=0;
            if(Line.Length-Trimmed.Length<=3&&Trimmed.Length>0&&Trimmed[0] is '`' or '~'){
                while(Count<Trimmed.Length&&Trimmed[Count]==Trimmed[0]){Count++;}
            }
            if(Fence=='\0'){
                if(Count<3){continue;}
                Fence=Trimmed[0];
                Length=Count;
                Mermaid=Trimmed[Count..].Trim().Equals("mermaid",StringComparison.OrdinalIgnoreCase);
            }else if(Count>=Length&&Trimmed[0]==Fence&&string.IsNullOrWhiteSpace(Trimmed[Count..])){
                if(Mermaid){Diagrams.Add(Diagram.ToString());Diagram.Clear();}
                Fence='\0';
            }else if(Mermaid){Diagram.AppendLine(Line);}
        }
        if(Mermaid&&Diagram.Length>0){Diagrams.Add(Diagram.ToString());}
        return Diagrams;
    }

    internal static string MermaidPage(IReadOnlyList<string> Diagrams){
        var Body=string.Join("\n",Diagrams.Select(Diagram=>"<section><pre>"+WebUtility.HtmlEncode(Diagram)+"</pre></section>"));
        return $$"""
            <!doctype html>
            <html lang="ja"><head><meta charset="utf-8">
            <meta http-equiv="Content-Security-Policy" content="default-src 'none'; script-src file: 'nonce-preview'; style-src 'unsafe-inline'; img-src data:; base-uri 'none'; form-action 'none'">
            <title>Mermaid プレビュー</title>
            <style>
            html { color-scheme: dark; }
            body { margin: 12px; font-family: system-ui, sans-serif; background: #1c1c1c; color: #eee; }
            section { margin-bottom: 12px; overflow: auto; }
            svg { max-width: 100%; height: auto; }
            pre { white-space: pre-wrap; }
            </style>
            </head><body>
            {{Body}}
            <script src="mermaid.js"></script>
            <script nonce="preview">
            (async () => {
                const renderer = globalThis.mermaid;
                renderer?.initialize({ startOnLoad: false, securityLevel: "strict", theme: "dark", htmlLabels: false });
                for (const [index, source] of [...document.querySelectorAll("section > pre")].entries()) {
                    try {
                        if (!renderer) throw new Error("Mermaid を読み込めませんでした。");
                        const { svg } = await renderer.render("studio-diagram-" + index, source.textContent);
                        source.parentElement.innerHTML = svg;
                    } catch (error) {
                        const message = document.createElement("p");
                        message.textContent = "図を表示できません。 " + String(error.message ?? error);
                        source.before(message);
                    }
                }
            })();
            </script></body></html>
            """;
    }
}
