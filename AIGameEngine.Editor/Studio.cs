using System.Diagnostics;
using System.Numerics;
using System.Text.Json;
using System.Text.RegularExpressions;
using AIGameEngine.Authoring;
using AIGameEngine.Studio;
using AIGameEngine.Contracts;
namespace AIGameEngine.Editor;
internal sealed class Studio:Form{
    private WorkspaceOptions Options;
    private GameWorkspace Workspace;
    private readonly TextCanvas Code=new(),Transcript=new(){Locked=true},Prompt=new();
    private sealed class CameraSurface:Panel{
        public CameraSurface(){this.SetStyle(ControlStyles.Selectable,true);this.TabStop=true;this.BackColor=Color.Black;}
    }
    private readonly CameraSurface Surface=new();
    private readonly List<(Rectangle Area,Action Click)>Buttons=[];
    private readonly CancellationTokenSource Lifetime=new();
    private CancellationTokenSource?Operation;
    private CancellationToken ActiveToken=>this.Operation?.Token??this.Lifetime.Token;
    private readonly List<string>Messages=[];
    private readonly System.Windows.Forms.Timer Clock=new(){Interval=200};
    private readonly System.Windows.Forms.Timer FlightClock=new(){Interval=16};
    private FlightKeys HeldFlightKeys;
    private long FlightTime;
    private readonly FileSystemWatcher Changes;
    private int FilesChanged;
    private CodexChat Chat=new();
    private GameInfo?Game;
    private Document?Current;
    private string Status="ゲームを選択または作成してください。";
    private string[]Games=[];
    private int Offset;
    private double SplitRatio=.68;
    private bool DragDivider;
    private bool Busy,PreviewMode;
    private RenderPreviewHostClient?Preview;
    private SceneGizmo?Gizmo;
    private readonly RenderPreviewCamera Camera=new(){Position=[0,4,-12],FovYRadians=1,NearZ=.1f,FarZ=1000};
    private string GizmoMode="Position";
    private Point OrbitAnchor;
    private float Yaw,Pitch;
    private SceneEntry[]Nodes=[];
    private string?SelectedNode;
    private Process?Player;
    private readonly List<string>OpenTabs=[];
    public Studio(WorkspaceOptions Options,string?InitialGame=null,string?InitialScene=null){
        this.Options=Options;this.Workspace=Options.Open();this.Games=this.Workspace.Games();
        this.Text="AIGameEngine Studio";this.ClientSize=new Size(1320,830);this.MinimumSize=new Size(960,640);
        this.BackColor=Color.FromArgb(17,21,27);this.ForeColor=Color.Gainsboro;this.DoubleBuffered=true;this.KeyPreview=true;
        this.Controls.AddRange([this.Code,this.Prompt,this.Transcript,this.Surface]);this.Surface.Visible=false;
        this.Changes=new FileSystemWatcher(Options.Games){IncludeSubdirectories=true,NotifyFilter=NotifyFilters.FileName|NotifyFilters.DirectoryName|NotifyFilters.LastWrite};
        this.Changes.Changed+=this.OnWorkspaceChange;this.Changes.Created+=this.OnWorkspaceChange;this.Changes.Deleted+=this.OnWorkspaceChange;this.Changes.Renamed+=this.OnWorkspaceChange;
        this.Changes.Error+=(_,_)=>Interlocked.Exchange(ref this.FilesChanged,1);this.Changes.EnableRaisingEvents=true;
        this.Clock.Tick+=(_,_)=>{
            if(this.Busy){return;}
            if(Interlocked.Exchange(ref this.FilesChanged,0)!=0){this.Guard(()=>{
                this.Games=this.Workspace.Games();
                if(this.Game!=null){this.Game=this.Workspace.Inspect(this.Game.Name);}
                if(!this.Code.Dirty){this.ReloadClean();}else{this.Status="外部の変更を検出しました。保存時にファイルの版を確認します。";}
            });}
            if(this.Preview!=null){try{this.Preview.Render(false);}catch(Exception Error){this.ClosePreview();this.Status=Error.Message;this.Invalidate();}}
        };
        this.Surface.MouseDown+=(_,e)=>{
            this.Surface.Focus();
            if(e.Button==MouseButtons.Right){this.OrbitAnchor=e.Location;this.Surface.Capture=true;return;}
            if(e.Button==MouseButtons.Left&&this.Gizmo!=null){this.Guard(()=>{this.Gizmo.PointerDown(e.Location);this.SelectedNode=this.Gizmo.Selection;this.Preview?.UpdateFrame(this.Gizmo.Frame());});}
        };
        this.Surface.MouseMove+=(_,e)=>{
            if(e.Button!=MouseButtons.Right||this.Gizmo==null){return;}
            this.Yaw+=(e.X-this.OrbitAnchor.X)*.006f;this.Pitch=Math.Clamp(this.Pitch+(e.Y-this.OrbitAnchor.Y)*.006f,-1.5f,1.5f);this.OrbitAnchor=e.Location;
            var Q=System.Numerics.Quaternion.CreateFromYawPitchRoll(this.Yaw,this.Pitch,0);this.Camera.Rotation=[Q.X,Q.Y,Q.Z,Q.W];this.Guard(()=>this.Preview?.UpdateFrame(this.Gizmo.Frame()));
        };
        this.Surface.MouseWheel+=(_,e)=>{
            if(this.Gizmo==null){return;}var Q=this.Camera.Rotation;
            var D=System.Numerics.Vector3.Transform(System.Numerics.Vector3.UnitZ,new System.Numerics.Quaternion(Q[0],Q[1],Q[2],Q[3]))*Math.Sign(e.Delta);
            this.Camera.Position[0]+=D.X;this.Camera.Position[1]+=D.Y;this.Camera.Position[2]+=D.Z;this.Guard(()=>this.Preview?.UpdateFrame(this.Gizmo.Frame()));
        };
        this.Surface.MouseUp+=(_,e)=>{
            if(e.Button==MouseButtons.Right){this.Surface.Capture=false;}
            if(e.Button==MouseButtons.Left){this.Guard(()=>this.ApplyGizmo(e.Location));}
        };
        this.Surface.LostFocus+=(_,_)=>this.StopFlight();
        this.Deactivate+=(_,_)=>this.StopFlight();
        this.KeyDown+=(_,e)=>{
            if(!this.Surface.Focused||e.Control||e.Alt||this.Preview==null){return;}
            var Key=FlightKey(e.KeyCode);
            if(Key==FlightKeys.None){return;}
            this.HeldFlightKeys|=Key;e.Handled=true;
            if(this.FlightClock.Enabled){return;}
            this.FlightTime=Stopwatch.GetTimestamp();this.FlightClock.Start();
        };
        this.KeyUp+=(_,e)=>{
            this.HeldFlightKeys&=~FlightKey(e.KeyCode);
            if(this.HeldFlightKeys==FlightKeys.None){this.StopFlight();}
        };
        this.FlightClock.Tick+=(_,_)=>this.MovePreviewCamera();
        this.Clock.Start();
        this.Resize+=(_,_)=>{this.LayoutPanels();if(this.Preview!=null){this.Guard(()=>this.Preview.Resize(this.Surface.Width,this.Surface.Height));}};
        this.MouseDown+=(_,e)=>{
            if(Math.Abs(e.X-this.ClientSize.Width*this.SplitRatio)<6&&e.Y>56){this.DragDivider=true;this.Capture=true;return;}
            var Hit=this.Buttons.LastOrDefault(b=>b.Area.Contains(e.Location));if(Hit.Click!=null){this.Guard(Hit.Click);}
        };
        this.MouseMove+=(_,e)=>{if(this.DragDivider){this.SplitRatio=Math.Clamp((double)e.X/this.ClientSize.Width,.48,.82);this.LayoutPanels();}};
        this.MouseUp+=(_,_)=>{if(this.DragDivider){this.DragDivider=false;this.Capture=false;if(this.Preview!=null){this.Guard(()=>this.Preview.Resize(this.Surface.Width,this.Surface.Height));}}};
        this.MouseWheel+=(_,e)=>{this.Offset=Math.Max(0,this.Offset-Math.Sign(e.Delta)*3);this.Invalidate();};
        this.FormClosing+=(_,e)=>{if(!this.SaveDirty()){e.Cancel=true;return;}this.Lifetime.Cancel();this.Clock.Stop();this.Changes.Dispose();this.ClosePreview();this.FlightClock.Dispose();this.StopPlayer();};
        this.Activated+=(_,_)=>{if(!this.Busy&&this.Current!=null&&!this.Code.Dirty){this.Guard(this.ReloadClean);}};
        this.LayoutPanels();if(InitialGame!=null){this.OpenGame(InitialGame);}else if(this.Games.Length>0){this.OpenGame(this.Games[0]);}
        if(InitialScene!=null){this.OpenDocument(InitialScene);this.Shown+=(_,_)=>this.Work(this.TogglePreview);}
    }
    private static FlightKeys FlightKey(Keys Key)=>Key switch{
        Keys.W=>FlightKeys.Forward,Keys.S=>FlightKeys.Back,Keys.A=>FlightKeys.Left,Keys.D=>FlightKeys.Right,
        Keys.E=>FlightKeys.Up,Keys.Q=>FlightKeys.Down,Keys.ShiftKey=>FlightKeys.Fast,_=>FlightKeys.None,
    };
    private void StopFlight(){this.HeldFlightKeys=FlightKeys.None;this.FlightClock.Stop();}
    private void MovePreviewCamera(){
        if(this.Preview==null||this.Gizmo==null||!this.Surface.Focused||this.Busy){this.StopFlight();return;}
        var Now=Stopwatch.GetTimestamp();
        var Delta=CameraFlight.Step(this.HeldFlightKeys,this.Yaw,(float)Stopwatch.GetElapsedTime(this.FlightTime,Now).TotalSeconds,6);
        this.FlightTime=Now;
        if(Delta==Vector3.Zero){return;}
        this.Camera.Position[0]+=Delta.X;this.Camera.Position[1]+=Delta.Y;this.Camera.Position[2]+=Delta.Z;
        try{this.Preview.UpdateFrame(this.Gizmo.Frame());this.Preview.Render(false);}catch(Exception Error){this.ClosePreview();this.Status=Error.Message;this.Invalidate();}
    }
    private void OnWorkspaceChange(object Sender,FileSystemEventArgs Event){
        var Parts=(Event.Name??"").Split(Path.DirectorySeparatorChar);
        if(Parts.Any(p=>p.StartsWith('.')||p is"obj"or"bin"or"Assets"or"Generated")){return;}
        if(Parts.Length==1||Event.FullPath.EndsWith(".cs",StringComparison.OrdinalIgnoreCase)||Event.FullPath.EndsWith(".json",StringComparison.OrdinalIgnoreCase)){
            Interlocked.Exchange(ref this.FilesChanged,1);
        }
    }
    private void LayoutPanels(){
        if(this.Code==null){return;}
        var Split=(int)(this.ClientSize.Width*this.SplitRatio);
        this.Code.Bounds=new Rectangle(226,105,Math.Max(90,Split-234),Math.Max(100,this.ClientSize.Height-145));
        this.Surface.Bounds=this.Code.Bounds;
        this.Transcript.Bounds=new Rectangle(Split+8,107,this.ClientSize.Width-Split-18,this.ClientSize.Height-294);
        this.Prompt.Bounds=new Rectangle(Split+8,this.ClientSize.Height-149,this.ClientSize.Width-Split-18,108);
        this.Invalidate();
    }
    protected override void OnPaint(PaintEventArgs E){
        base.OnPaint(E);var G=E.Graphics;this.Buttons.Clear();
        void Label(string S,int X,int Y,int W,int H,Color Color){
            TextRenderer.DrawText(G,S,this.Font,new Rectangle(X+5,Y,W-8,H),Color,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix);
        }
        void Button(string S,int X,int Y,int W,int H,Action Click,bool Active=false){
            var Rect=new Rectangle(X,Y,W,H);Color 選んだ値;
            if(Active){
                選んだ値=Color.FromArgb(44,85,88);
            }else{
                選んだ値=Color.FromArgb(36,43,52);
            }
            using var Fill=new SolidBrush(選んだ値);
            G.FillRectangle(Fill,Rect);Label(S,X,Y,W,H,Color.WhiteSmoke);this.Buttons.Add((Rect,Click));
        }
        Label("AIGameEngine Studio",8,6,212,38,Color.White);
        var X=226;
        void Tool(string S,int W,Action A){Button(S,X,10,W,31,A);X+=W+4;}
        Tool("新規ゲーム",80,this.CreateGame);Tool("素材",48,this.Assets);Tool("保存",48,()=>this.SaveDirty());Tool("ビルド",56,()=>this.Work(this.Build));
        Tool("3D",42,()=>this.Work(this.TogglePreview));Tool("再生",48,()=>this.Work(this.Play));Tool("停止",48,()=>{this.StopPlayer();this.ClosePreview();});
        if(this.Player is{HasExited:false}Live){
            Tool("一時停止",67,()=>Live.StandardInput.WriteLine("pause"));Tool("1 tick",52,()=>Live.StandardInput.WriteLine("step"));
            Tool("再開",48,()=>Live.StandardInput.WriteLine("resume"));Tool("ECS 状態",70,()=>Live.StandardInput.WriteLine("state"));
        }
        if(this.Preview!=null){
            foreach(var(Caption,Mode)in new[]{("移動","Position"),("回転","Rotation"),("拡縮","Scale")}){Tool(Caption,48,()=>{this.GizmoMode=Mode;if(this.Gizmo!=null){this.Gizmo.Mode=Mode;}this.Status=Caption+" · 軸をドラッグ";});}
            Tool("詳細",48,()=>{var Node=this.Nodes.FirstOrDefault(n=>n.Id==this.SelectedNode);if(Node!=null){this.InspectNode(Node);}});
        }
        var Split=(int)(this.ClientSize.Width*this.SplitRatio);
        Label(this.Game?.Name??"ゲーム",8,52,208,34,Color.Turquoise);
        Label("AI チャット",Split+8,61,152,33,Color.Turquoise);
        string 選んだ値2;
        if(this.Busy){
            選んだ値2="取消";
        }else{
            選んだ値2="送信";
        }
        Button(選んだ値2,this.ClientSize.Width-80,this.ClientSize.Height-182,70,27,()=>{if(this.Busy){this.Operation?.Cancel();}else{this.Work(this.SendChat);}});
        string 選んだ値3;
        if(this.Busy){
            選んだ値3="処理中…";
        }else{
            選んだ値3="メッセージ";
        }
        Label(選んだ値3,Split+8,this.ClientSize.Height-182,163,27,Color.Silver);
        var TabX=226;
        foreach(var Tab in this.OpenTabs.AsEnumerable().Reverse().Take(Math.Max(1,(Split-226)/111))){
            Button(Path.GetFileName(Tab),TabX,62,108,31,()=>this.OpenDocument(Tab),this.Current?.Path==Tab);TabX+=111;
        }
        var Items=new List<(string Text,Action Click,bool Active)>();
        Items.AddRange(this.Games.Select(n=>(n,(Action)(()=>this.OpenGame(n)),n==this.Game?.Name)));
        if(this.Game!=null){
            Items.Add(("── ファイル ──",()=>{},false));
            Items.AddRange(this.Game.Files.Select(p=>(p,(Action)(()=>this.OpenDocument(p)),p==this.Current?.Path)));
        }
        if(this.Nodes.Length>0){
            Items.Add(("── シーン階層 ──",()=>{},false));
            var Depth=new Dictionary<string,int>();
            foreach(var Node in this.Nodes){
                int Level;
                if(Node.Parent!=null&&Depth.TryGetValue(Node.Parent,out var ParentDepth)){
                    Level=ParentDepth+1;
                }else{
                    Level=0;
                }
                Depth[Node.Id]=Level;Items.Add((new string(' ',Math.Min(12,Level*2))+Node.Name,()=>{
                    if(this.Gizmo!=null&&this.Preview!=null){this.SelectedNode=Node.Id;this.Gizmo.Select(Node.Id);this.Preview.UpdateFrame(this.Gizmo.Frame());}else{this.InspectNode(Node);}
                },Node.Id==this.SelectedNode));
            }
        }
        this.Offset=Math.Clamp(this.Offset,0,Math.Max(0,Items.Count-(this.Height-170)/25));
        var Y=94;foreach(var Item in Items.Skip(this.Offset)){if(Y>this.ClientSize.Height-68){break;}Button(Item.Text,8,Y,208,23,Item.Click,Item.Active);Y+=25;}
        Label(this.Status,8,this.ClientSize.Height-33,this.ClientSize.Width-16,26,Color.Silver);
    }
    private void Guard(Action A){try{A();}catch(Exception E){this.Status=E.Message;this.Log(E.Message);}this.Invalidate();}
    private async void Work(Func<Task>Action){
        if(this.Busy){return;}using var Active=CancellationTokenSource.CreateLinkedTokenSource(this.Lifetime.Token);this.Busy=true;this.Operation=Active;this.Invalidate();
        try{await Action();}catch(Exception E){if(!this.IsDisposed){this.Status=E.Message;this.Log(E.Message);}}finally{this.Operation=null;this.Busy=false;if(!this.IsDisposed){this.Invalidate();}}
    }
    private void Log(string S){
        this.Messages.Add(S);
        var Width=Math.Max(60,this.Transcript.ClientSize.Width-16);
        var Lines=new List<string>();
        foreach(var Line in string.Join("\n\n",this.Messages).Replace("\r\n","\n").Split('\n')){
            var Remaining=Line;
            while(Remaining.Length>0&&TextRenderer.MeasureText(Remaining,this.Transcript.Font).Width>Width){
                var Lo=1;var Hi=Remaining.Length;
                while(Lo<Hi){var Mid=(Lo+Hi+1)/2;if(TextRenderer.MeasureText(Remaining[..Mid],this.Transcript.Font).Width<=Width){Lo=Mid;}else{Hi=Mid-1;}}
                var Break=Remaining.LastIndexOf(' ',Lo-1);int End;
                if(Break>Lo/2){
                    End=Break+1;
                }else{
                    End=Lo;
                }
                Lines.Add(Remaining[..End]);Remaining=Remaining[End..];
            }
            Lines.Add(Remaining);
        }
        this.Transcript.LoadValue(string.Join("\n",Lines));this.Transcript.GoTo(int.MaxValue,0);
    }
    private void CreateGame(){
        if(this.Busy||!this.SaveDirty()){return;}
        var Menu=new ContextMenuStrip();
        foreach(var Kind in this.Workspace.Templates){Menu.Items.Add(Kind,null,(_,_)=>{
            this.Guard(()=>{var Name=Ask("ゲーム名",Kind);if(Name==null){return;}this.Workspace.Create(Name,Kind);this.Games=this.Workspace.Games();this.OpenGame(Name);});
        });}
        // The popup owns its lifetime while it is displayed.
        Menu.Closed+=(_,_)=>this.BeginInvoke(Menu.Dispose);Menu.Show(this,new Point(226,42));
    }
    private void OpenGame(string Name){
        if(this.Busy||!this.SaveDirty()){return;}
        this.ClosePreview();this.StopPlayer();this.Current=null;this.Game=this.Workspace.Inspect(Name);this.Offset=0;this.Nodes=[];
        this.Chat=new();this.Messages.Clear();this.Transcript.LoadValue("");this.Prompt.LoadValue("");this.OpenTabs.Clear();this.Code.LoadValue("");
        if(this.Game.AssetsAvailable){
            this.Status=Name;
        }else{
            this.Status="素材の場所を指定してください。";
        }
        var Scene=this.Game.Files.FirstOrDefault(p=>p.StartsWith("Scenes/Lvl_",StringComparison.Ordinal));
        if(Scene!=null){this.OpenDocument(Scene);}this.Invalidate();
    }
    private void OpenDocument(string PathName){
        if(this.Game==null||this.Busy||!this.SaveDirty()){return;}this.ClosePreview();var Doc=this.Workspace.Read(this.Game.Name,PathName);
        this.Current=Doc;this.Code.LoadValue(Doc.Text);if(PathName.EndsWith(".json")){
            this.Nodes=SceneEditing.Outline(Doc);
        }else{
            this.Nodes=[];
        }
        this.SelectedNode=null;this.OpenTabs.Remove(PathName);this.OpenTabs.Add(PathName);this.Code.Focus();this.Invalidate();
    }
    private void ReloadClean(){
        if(this.Current==null||this.Game==null){return;}
        var Doc=this.Workspace.Read(this.Game.Name,this.Current.Path);
        if(Doc.Revision!=this.Current.Revision){
            this.Current=Doc;this.Code.LoadValue(Doc.Text);if(Doc.Path.EndsWith(".json")){
                this.Nodes=SceneEditing.Outline(Doc);
            }else{
                this.Nodes=[];
            }this.Status="外部で保存した変更を読み込みました。";
            if(this.Preview!=null){
                var Updated=this.Preview.ReplaceScene(new RenderPreviewScene{Camera=this.Camera},Doc.Text);
                if(Updated.BuildRequired){this.Status="シーン構造が変わりました。3D ビューを開き直すと再ビルドします。";this.ClosePreview();}else{this.RefreshGizmo();}
            }
        }
        this.Game=this.Workspace.Inspect(this.Game.Name);this.Invalidate();
    }
    private bool SaveDirty(){
        if(!this.Code.Dirty||this.Current==null||this.Game==null){return true;}
        try{this.Current=this.Workspace.Save(this.Game.Name,this.Current.Path,this.Code.Value,this.Current.Revision);this.Code.MarkSaved();this.Status="保存しました。";return true;}catch(IOException E)when(File.Exists(Path.Combine(this.Workspace.GameDirectory(this.Game.Name),this.Current.Path))&&this.Workspace.Read(this.Game.Name,this.Current.Path).Revision!=this.Current.Revision){
            var Response=MessageBox.Show(this,E.Message+"\n手元の編集を .cge/recovery に保存して、最新版を読み込みますか？","編集の競合",MessageBoxButtons.YesNo);
            if(Response==DialogResult.Yes){
                var Dir=Directory.CreateDirectory(Path.Combine(this.Workspace.GameDirectory(this.Game.Name),".cge","recovery"));
                var Copy=Path.Combine(Dir.FullName,Guid.NewGuid().ToString("N")+"-"+Path.GetFileName(this.Current.Path));File.WriteAllText(Copy,this.Code.Value);
                this.ReloadClean();this.Log("作業中の内容を保存しました。 "+Copy);
            }
            return false;
        }catch(Exception E){this.Status=E.Message;this.Invalidate();return false;}
    }
    private void InspectNode(SceneEntry Node){
        if(!this.SaveDirty()||this.Current==null||this.Game==null){return;}this.SelectedNode=Node.Id;
        var Entry=SceneEditing.Inspect(this.Current,Node.Id);
        var Editor=Ask(Node.Name+" · コンポーネント",Entry["components"]!.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),true);
        if(Editor==null){return;}
        var Json=System.Text.Json.Nodes.JsonNode.Parse(this.Current.Text)!;
        var Doc=new Document(this.Current.Path,Json.ToJsonString(),this.Current.Revision);
        var Parsed=System.Text.Json.Nodes.JsonNode.Parse(Editor)?.AsArray()??throw new InvalidDataException("配列を入力してください。");
        void Update(System.Text.Json.Nodes.JsonNode N){
            if((string?)N["id"]==Node.Id){N["components"]=Parsed;return;}
            foreach(var C in N["children"]?.AsArray()??[]){if(C!=null){Update(C);}}
        }
        Update(Json["root"]!);
        this.Current=this.Workspace.Save(this.Game.Name,Doc.Path,Json.ToJsonString(new JsonSerializerOptions{WriteIndented=true}),Doc.Revision);
        this.Code.LoadValue(this.Current.Text);this.ClosePreview();this.Status="コンポーネントを保存しました。";
    }
    private void Assets(){
        if(this.Game==null||this.Busy){return;}
        using var Dialog=new FolderBrowserDialog{Description="4 種のテンプレートが含まれる素材フォルダーを選択",UseDescriptionForTitle=true};
        if(Dialog.ShowDialog(this)!=DialogResult.OK){return;}
        var NewOptions=this.Options with{Assets=Dialog.SelectedPath};var NewWorkspace=NewOptions.Open();
        NewWorkspace.BindAssets(this.Game.Name);File.WriteAllText(Path.Combine(NewOptions.Games,".asset-library"),Dialog.SelectedPath);
        this.Options=NewOptions;this.Workspace=NewWorkspace;this.Game=this.Workspace.Inspect(this.Game.Name);this.Status="素材を接続しました。";
    }
    private async Task<bool>Compile(){
        if(this.Game==null||!this.SaveDirty()){return false;}this.ClosePreview();this.StopPlayer();this.Status="コンパイル中…";this.Invalidate();
        var Result=await this.Workspace.Build(this.Game.Name,this.ActiveToken);this.Log(Result.Output);if(Result.ExitCode==0){
            this.Status="ビルド成功";
        }else{
            this.Status="ビルド失敗";
        }
        if(Result.ExitCode!=0&&Regex.Match(Result.Output,@"(?m)^(.+?\.cs)\((\d+),(\d+)\):\s*error")is{Success:true}Hit){
            var PathName=Path.GetRelativePath(this.Workspace.GameDirectory(this.Game.Name),Hit.Groups[1].Value).Replace('\\','/');
            if(this.Game.Files.Contains(PathName)){this.Current=this.Workspace.Read(this.Game.Name,PathName);this.Code.LoadValue(this.Current.Text);this.Code.GoTo(int.Parse(Hit.Groups[2].Value)-1,int.Parse(Hit.Groups[3].Value)-1);this.Nodes=[];}
        }
        return Result.ExitCode==0;
    }
    private async Task Build(){await this.Compile();}
    private async Task Play(){
        if(!await this.Compile()||this.Game==null){return;}var Dll=Playtest.AssemblyPath(this.Workspace,this.Game.Name);
        var Info=new ProcessStartInfo("dotnet"){WorkingDirectory=Path.GetDirectoryName(Dll)!,UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true};Info.ArgumentList.Add(Dll);Info.Environment["AIGE_STUDIO_PLAYBACK"]="1";
        this.Player=Process.Start(Info)!;
        this.Player.OutputDataReceived+=(_,e)=>{if(e.Data is{}Line&&!this.IsDisposed&&this.IsHandleCreated){this.BeginInvoke(()=>this.Log(Line));}};
        this.Player.BeginOutputReadLine();this.Player.StandardInput.AutoFlush=true;this.Player.StandardInput.WriteLine("state");this.Status="ゲームを再生中";
    }
    private void StopPlayer(){
        if(this.Player==null){return;}
        try{
            if(!this.Player.HasExited){
                try{this.Player.StandardInput.WriteLine("stop");}catch(IOException){}
                if(!this.Player.WaitForExit(2000)&&!this.Player.HasExited){this.Player.Kill(true);this.Player.WaitForExit();}
            }
        }finally{this.Player.Dispose();this.Player=null;}
    }
    private async Task TogglePreview(){
        if(this.PreviewMode){this.ClosePreview();return;}
        if(this.Game==null||this.Current==null||!this.Current.Path.EndsWith(".json")){throw new InvalidOperationException("シーンを開いてください。");}
        if(!await this.Compile()){return;}
        var Dll=Playtest.AssemblyPath(this.Workspace,this.Game.Name);var Content=Path.GetDirectoryName(Dll)!;
        using var Data=JsonDocument.Parse(this.Current.Text);
        var SceneName=Data.RootElement.GetProperty("namespace").GetString()+"."+Data.RootElement.GetProperty("className").GetString();
        this.Surface.Visible=true;this.Surface.BringToFront();var Hwnd=this.Surface.Handle.ToInt64();var Size=this.Surface.ClientSize;var Json=this.Current.Text;
        var Client=RenderPreviewHostClient.Start(Path.Combine(AppContext.BaseDirectory,"preview","AIGameEngine.EditorPreview.Host.dll"),TimeSpan.FromSeconds(120));
        try{await Task.Run(()=>Client.Open(Hwnd,Size.Width,Size.Height,Path.Combine(Content,"Shaders","Stage.cgeshaderartifact"),
            new RenderPreviewScene{Camera=this.Camera},new RenderPreviewRuntimeView{AssemblyPath=Dll,ContentDirectory=Content,SceneName=SceneName},Json));
            this.Preview=Client;this.PreviewMode=true;this.RefreshGizmo();this.Surface.Focus();
            this.Status="3D プレビュー · WASD で移動、右ドラッグで視点、Q / E で昇降、Shift で加速";
        }catch{Client.Abort();this.Surface.Visible=false;throw;}
    }
    private void RefreshGizmo(){
        if(this.Current==null||this.Preview==null){return;}
        this.Gizmo=new SceneGizmo(this.Current,this.Surface.ClientSize,this.Camera){Mode=this.GizmoMode};
        this.Gizmo.Select(this.SelectedNode);this.Preview.UpdateFrame(this.Gizmo.Frame());
    }
    private void ApplyGizmo(Point P){
        if(this.Current==null||this.Game==null||this.Preview==null||this.Gizmo?.PointerUp(P)is not{}Change){return;}
        this.Current=SceneEditing.SetMember(this.Workspace,this.Game.Name,this.Current.Path,this.Current.Revision,Change.Id,"AIGameEngine.Entities.Transform",Change.Member,Change.Value);
        this.Code.LoadValue(this.Current.Text);this.Preview.ReplaceScene(new RenderPreviewScene{Camera=this.Camera},this.Current.Text);this.RefreshGizmo();
    }
    private void ClosePreview(){this.StopFlight();this.Preview?.Dispose();this.Preview=null;this.Gizmo=null;this.PreviewMode=false;this.Surface.Visible=false;}
    private async Task SendChat(){
        if(this.Game==null||string.IsNullOrWhiteSpace(this.Prompt.Value)||!this.SaveDirty()){return;}
        var Prompt=this.Prompt.Value;this.Prompt.LoadValue("");this.Log("あなた\n"+Prompt);this.Status="AI が作業中…";
        var Progress=new Progress<string>(S=>{if(!this.IsDisposed){this.Status=S;this.Invalidate();}});
        var Answer=await this.Chat.Send(this.Options,this.Game.Name,Prompt,this.ActiveToken,Progress);
        this.Log("Codex\n"+Answer);this.Status="AI の応答を受信しました。";if(!this.Code.Dirty){this.ReloadClean();}
    }
    private static string?Ask(string Title,string Initial,bool Multiline=false){
        Size 選んだ値;
        if(Multiline){
            選んだ値=new Size(680,460);
        }else{
            選んだ値=new Size(430,125);
        }
        using var Dialog=new Form{Text=Title,StartPosition=FormStartPosition.CenterParent,ClientSize=選んだ値,KeyPreview=true};
        var Input=new TextCanvas{Dock=DockStyle.Fill};Input.LoadValue(Initial);
        var Actions=new FlowLayoutPanel{Dock=DockStyle.Bottom,Height=41,FlowDirection=FlowDirection.RightToLeft};
        var Ok=new Button{Text="決定",DialogResult=DialogResult.OK};var Cancel=new Button{Text="取消",DialogResult=DialogResult.Cancel};
        Actions.Controls.AddRange([Ok,Cancel]);Dialog.Controls.Add(Input);Dialog.Controls.Add(Actions);Dialog.CancelButton=Cancel;
        if(!Multiline){Dialog.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Dialog.DialogResult=DialogResult.OK;}};}
        if(Dialog.ShowDialog()==DialogResult.OK){
            return Input.Value;
        }else{
            return null;
        }
    }
    protected override bool ProcessCmdKey(ref Message Msg,Keys Key){
        if(Key==(Keys.Control|Keys.S)){this.SaveDirty();return true;}
        if(Key==(Keys.Control|Keys.Enter)&&this.Prompt.Focused){this.Work(this.SendChat);return true;}
        if(Key==(Keys.Control|Keys.F)&&this.Current!=null){
            var Query=Ask("検索","");if(!string.IsNullOrEmpty(Query)&&this.Code.Value.IndexOf(Query,StringComparison.OrdinalIgnoreCase)is var Pos&&Pos>=0){
                var Prefix=this.Code.Value[..Pos];this.Code.GoTo(Prefix.Count(c=>c=='\n'),Pos-Prefix.LastIndexOf('\n')-1);}
            return true;
        }
        return base.ProcessCmdKey(ref Msg,Key);
    }
}
