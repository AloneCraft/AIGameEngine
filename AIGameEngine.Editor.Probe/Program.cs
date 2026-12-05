using AIGameEngine.Authoring;
using AIGameEngine.Editor;
using System.Drawing.Imaging;
namespace AIGameEngine.Editor.Probe;
internal static class Program{
    [STAThread]
    private static int Main(string[]Args){
        var Options=WorkspaceOptions.Parse(Args);
        if(Args.Length<2){throw new ArgumentException("snapshot <output.png> または chat <game>");}
        if(Args[0]=="snapshot"){
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            using var Window=new Studio(Options);Window.CreateControl();
            using var Bitmap=new Bitmap(Window.Width,Window.Height);Window.DrawToBitmap(Bitmap,new Rectangle(Point.Empty,Bitmap.Size));
            Bitmap.Save(Args[1],ImageFormat.Png);return 0;
        }
        if(Args[0]=="chat"){
            using var Timeout=new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var Calls=new List<string>();var Chat=new CodexChat();
            var Answer=Chat.Send(Options,Args[1],"MCP の list_templates を1回使い、テンプレート名だけを列挙してください。ファイルは読み書きしないでください。",Timeout.Token,new Observer(Calls)).GetAwaiter().GetResult();
            Console.WriteLine(Answer);
            if(Calls.Any(s=>s.Contains("list_templates"))&&Options.Open().Templates.All(t=>Answer.Contains(t,StringComparison.Ordinal))){
                return 0;
            }else{
                return 1;
            }
        }
        throw new ArgumentException("不明な試験です。");
    }
    private sealed class Observer(List<string>Calls):IProgress<string>{
        public void Report(string Text){Calls.Add(Text);Console.WriteLine(Text);}
    }
}
