using System.Text.Json;
using AIGameEngine.Authoring;
namespace AIGameEngine.Studio;
public sealed partial class StudioPage{
    private readonly Dictionary<(string Game,string File),SortedSet<int>>Breakpoints=new();
    private DebugAdapter?DebugSession;
    private int?DebugThread;
    private int?DebugFrame;
    private void ToggleBreakpoint(object Sender,RoutedEventArgs Args)=>this.Command(Sender,()=>{
        if(this.DebugSession!=null){throw new InvalidOperationException("ブレークポイントを変更するにはデバッグを終了してください。");}
        if(this.Game is not{}Game||this.Current is not{}Source||!Source.Path.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)){
            throw new InvalidOperationException("C# ファイルを開いてください。");
        }
        var Line=this.Code.Text[..this.Code.SelectionStart].ReplaceLineEndings("\n").Count(Character=>Character=='\n')+1;
        var Key=(Game,Source.Path);
        if(!this.Breakpoints.TryGetValue(Key,out var Lines)){this.Breakpoints[Key]=Lines=[];}
        var Added=Lines.Add(Line);
        if(!Added){Lines.Remove(Line);}
        this.DebugPanel.Visibility=Visibility.Visible;
        string 選んだ値;
        if(Added){
            選んだ値="設定 · ";
        }else{
            選んだ値="解除 · ";
        }
        this.DebugLocation.Text=選んだ値+Source.Path+" · "+Line+" 行";
        this.DebugBreakpointList.Text=string.Join("   ",this.Breakpoints.Where(P=>P.Key.Game==Game&&P.Value.Count!=0)
            .Select(P=>P.Key.File+" · "+string.Join(", ",P.Value)));
    });
    private async void StartDebug(object Sender,RoutedEventArgs Args)=>await this.Run(Sender,async Name=>{
        if(!OperatingSystem.IsWindows()||this.SelectedTarget.Platform!="Windows"){
            throw new InvalidOperationException("デバッグの実行先に Windows · D3D12 を選んでください。");
        }
        if(this.DebugSession!=null){throw new InvalidOperationException("デバッグは実行中です。");}
        var PathName=Environment.GetEnvironmentVariable("AIGE_NETCOREDBG");
        if(string.IsNullOrWhiteSpace(PathName)||!Path.IsPathFullyQualified(PathName)||!File.Exists(PathName)){
            throw new InvalidOperationException("AIGE_NETCOREDBG に NetCoreDbg 実行ファイルの絶対パスを設定してください。");
        }
        this.Status.Text="デバッグ用にビルドしています…";
        this.DebugPanel.Visibility=Visibility.Visible;
        this.DebugLocation.Text="デバッグ用にビルドしています…";
        var Points=this.Breakpoints.Where(P=>P.Key.Game==Name&&P.Value.Count!=0).ToDictionary(
            P=>Path.GetFullPath(P.Key.File,this.Workspace.GameDirectory(Name)),P=>P.Value.ToArray());
        DebugAdapter?Session=null;
        try{
            await this.BuildForRun(Name,"Windows",false,false);
            this.Lifetime.Token.ThrowIfCancellationRequested();
            Session=new DebugAdapter(PathName);
            this.DebugSession=Session;
            this.DebugStopButton.IsEnabled=true;
            Session.Event+=Message=>this.DispatcherQueue.TryEnqueue(()=>this.DebugEvent(Session,Name,Message));
            Session.Ended+=Error=>this.DispatcherQueue.TryEnqueue(()=>{
                if(this.DebugSession!=Session){return;}
                this.ClearDebugSession();
                this.DebugLocation.Text=Error?.Message??"デバッグが終了しました。";
            });
            this.DebugLocation.Text="デバッグを実行中";
            await Session.Launch(Playtest.AssemblyPath(this.Workspace,Name),Points,this.Lifetime.Token);
            this.Status.Text="Windows ゲームのデバッグを開始しました";
        }catch{
            if(this.DebugSession==Session){this.ClearDebugSession();}
            this.DebugLocation.Text="デバッグを開始できませんでした。";
            throw;
        }
    });
    private async void DebugEvent(DebugAdapter Session,string GameName,JsonElement Message){
        if(this.DebugSession!=Session){return;}
        var Kind=Message.GetProperty("event").GetString();
        if(Kind=="terminated"){
            this.ClearDebugSession();
            this.DebugLocation.Text="デバッグが終了しました。";
            return;
        }
        if(Kind!="stopped"){return;}
        try{
            this.DebugThread=Message.GetProperty("body").GetProperty("threadId").GetInt32();
            var Reply=await Session.Request("stackTrace",new{threadId=this.DebugThread,levels=1},this.Lifetime.Token);
            if(this.DebugSession!=Session){return;}
            var Frame=Reply.GetProperty("body").GetProperty("stackFrames")[0];
            this.DebugFrame=Frame.GetProperty("id").GetInt32();
            this.DebugContinueButton.IsEnabled=true;
            this.DebugEvaluateButton.IsEnabled=true;
            var Line=Frame.GetProperty("line").GetInt32();
            var Location=Frame.GetProperty("name").GetString();
            if(Frame.TryGetProperty("source",out var Source)&&Source.TryGetProperty("path",out var SourcePath)
                &&SourcePath.GetString()is{}FullPath){
                var Relative=Path.GetRelativePath(this.Workspace.GameDirectory(GameName),FullPath).Replace('\\','/');
                Location=Relative;
                if(this.Game==GameName&&this.LibraryFiles.Contains(Relative,StringComparer.OrdinalIgnoreCase)){
                    this.OpenProjectFile(this.LibraryFiles.First(File=>File.Equals(Relative,StringComparison.OrdinalIgnoreCase)));
                    if(Line>0){
                        var Text=this.Code.Text;
                        var Offset=CSharpSession.Offset(Text,JsonSerializer.SerializeToElement(new{line=Line-1,character=0}));
                        var End=Text.IndexOfAny(['\r','\n'],Offset);
                        this.Code.Focus(FocusState.Programmatic);
                        int 選んだ値2;
                        if(End<0){
                            選んだ値2=Text.Length;
                        }else{
                            選んだ値2=End;
                        }
                        this.Code.Select(Offset,選んだ値2-Offset);
                    }
                }
            }
            this.DebugLocation.Text=$"停止 · {Location} · {Line} 行";
        }catch(Exception Error){if(this.DebugSession==Session){this.DebugLocation.Text=Error.Message;}}
    }
    private async void EvaluateDebug(object Sender,RoutedEventArgs Args){
        if(this.DebugSession is not{}Session||this.DebugFrame is not{}Frame){return;}
        var Expression=this.DebugExpression.Text.Trim();
        if(Expression.Length==0){return;}
        try{
            var Reply=await Session.Request("evaluate",new{expression=Expression,frameId=Frame,context="watch"},this.Lifetime.Token);
            if(this.DebugSession==Session&&this.DebugFrame==Frame){
                var Body=Reply.GetProperty("body");
                var Value=Body.GetProperty("result").GetString()??"";
                string?Type;
                if(Body.TryGetProperty("type",out var TypeName)){
                    Type=TypeName.GetString();
                }else{
                    Type=null;
                }
                bool Numeric=Type switch{
                    "byte"or"sbyte"or"short"or"ushort"or"int"or"uint"or"long"or"ulong"or"nint"or"nuint"or"float"or"double"or"decimal"=>true,
                    "System.Byte"or"System.SByte"or"System.Int16"or"System.UInt16"or"System.Int32"or"System.UInt32"or"System.Int64"or"System.UInt64"or"System.IntPtr"or"System.UIntPtr"or"System.Single"or"System.Double"or"System.Decimal"=>true,
                    null or""=>double.TryParse(Value,System.Globalization.NumberStyles.Float,System.Globalization.CultureInfo.InvariantCulture,out _),
                    _=>false
                };
                this.DebugResultExpression.Text=Expression+" =";
                Grid.SetColumn(this.DebugValue,1);
                Grid.SetColumnSpan(this.DebugValue,1);
                if(Numeric){
                    this.DebugValue.TextAlignment=TextAlignment.Right;
                }else{
                    this.DebugValue.TextAlignment=TextAlignment.Left;
                }
                this.DebugValue.Text=Value;
            }
        }catch(Exception Error){
            if(this.DebugSession==Session&&this.DebugFrame==Frame){
                this.DebugResultExpression.Text="";
                Grid.SetColumn(this.DebugValue,0);
                Grid.SetColumnSpan(this.DebugValue,2);
                this.DebugValue.TextAlignment=TextAlignment.Left;
                this.DebugValue.Text=Error.Message;
            }
        }
    }
    private async void ContinueDebug(object Sender,RoutedEventArgs Args){
        if(this.DebugSession is not{}Session||this.DebugThread is not{}Thread){return;}
        var Frame=this.DebugFrame;
        this.ResetDebugSelection();
        this.DebugLocation.Text="デバッグを実行中";
        try{await Session.Request("continue",new{threadId=Thread},this.Lifetime.Token);}catch(Exception Error){
            if(this.DebugSession!=Session){return;}
            this.DebugThread=Thread;
            this.DebugFrame=Frame;
            this.DebugContinueButton.IsEnabled=true;
            this.DebugEvaluateButton.IsEnabled=Frame!=null;
            this.DebugLocation.Text=Error.Message;
        }
    }
    private async void StopDebug(object Sender,RoutedEventArgs Args){
        if(this.DebugSession is not{}Session){return;}
        this.ClearDebugSession(dispose:false);
        try{await Session.Request("disconnect",new{terminateDebuggee=true},this.Lifetime.Token);}catch(Exception Error){this.DebugLocation.Text=Error.Message;return;}finally{Session.Dispose();}
        this.DebugLocation.Text="デバッグを終了しました。";
    }
    private void ResetDebugSelection(){
        this.DebugThread=null;
        this.DebugFrame=null;
        this.DebugContinueButton.IsEnabled=false;
        this.DebugEvaluateButton.IsEnabled=false;
        this.DebugResultExpression.Text="";
        this.DebugValue.Text="";
    }
    private void ClearDebugSession(bool dispose=true){
        var Session=this.DebugSession;
        this.DebugSession=null;
        this.ResetDebugSelection();
        this.DebugStopButton.IsEnabled=false;
        if(dispose){Session?.Dispose();}
    }
}
